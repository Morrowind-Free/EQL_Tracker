using System.IO;
using EQLTracker.App.Platform;
using EQLTracker.Core.Config;
using EQLTracker.Core.Data;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App;

public sealed record TrackerUiSnapshot(
    TrackerConnectionState State,
    string BuildId,
    IReadOnlyList<GameProcessInfo> Clients,
    int SelectedPid,
    IntPtr GameWindowHandle,
    string GameDir,
    string ZoneName,
    string ZoneFile,
    string HeldName,
    int InstanceId,
    string CharacterName,
    int Level,
    float PlayerY,
    float PlayerX,
    float PlayerZ,
    string LocText,
    double Heading,
    int Hp,
    int HpMax,
    double? HpRatio,
    int Mana,
    int ManaMax,
    double? ManaRatio,
    IReadOnlyList<TrackedHit> Hits,
    IReadOnlyList<TrackEntry> MissingTrackedEntries,
    IReadOnlyList<SpawnRow> Rows,
    int TotalLivingCount,
    IReadOnlySet<uint> TrackedSpawnIds,
    bool IsPartialSnapshot,
    string MapZoneFile = "",
    string CanonicalZoneKey = "",
    string CanonicalZoneName = "",
    bool IsRaidInstance = false,
    string ActivePresetZoneKey = "",
    IReadOnlyList<TrackEntry>? ActiveTrackEntries = null,
    string OffsetSource = "")
{
    public string EffectiveZoneName =>
        InstanceId != 0 && !string.IsNullOrEmpty(HeldName) ? HeldName : ZoneName;
}

/// <summary>
/// Background polling engine: process discovery -> auto PE locate / cache -> runtime validation -> snapshot.
/// </summary>
public sealed class TrackerEngine : IDisposable
{
    private readonly object _sync = new();
    private readonly OffsetCache _offsetCache = new();
    private readonly PresenceChimeTracker _chimeTracker = new();
    private readonly TrackSet _trackSet = new();
    private readonly AutoRelocationMonitor _relocationMonitor = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly AutoResetEvent _wakeEvent = new(false);

    private AppSettings _settings;
    private Win32ProcessMemory? _process;
    private MemoryOffsets? _offsets;
    private bool _offsetsPersisted;
    private int _preferredPid;
    private bool _relocateRequested;
    private bool _pidSwitchRequested;
    private string? _skipSignatureForBuildSha;
    private ConnectedCache? _lastConnected;
    private TrackerUiSnapshot? _lastNonConnected;
    private string _activeZoneKey = string.Empty;
    private bool _hasPendingPreZoneAdds;
    private Thread? _thread;
    private volatile bool _disposed;
    private int _cleanupRefs = 1;
    private long _snapshotSeq;
    private long _lastEmittedSeq;
    private UiPresenceState _presence = new(true, true, false, false, true);
    private Func<bool>? _isAppForegroundProvider;
    private IReadOnlyList<GameProcessInfo> _cachedClients = [];
    private long _lastClientEnumTickMs;
    private int _ticksSinceValidation;
    private int _consecutiveIdleTicks;
    private int _lastHitCount;
    private uint _lastNearestHitId;
    private float _lastNearestHitY;
    private float _lastNearestHitX;

    private static readonly IReadOnlySet<uint> EmptyTrackedIds = new HashSet<uint>();

    private sealed record ConnectedCache(
        WorldFrame World,
        MemoryOffsets Offsets,
        IReadOnlyList<GameProcessInfo> Clients,
        int Pid,
        IntPtr Hwnd,
        string GameDir,
        IReadOnlyList<SpawnRow>? AllCandidates = null);

    public event Action<TrackerUiSnapshot>? SnapshotUpdated;
    public event Action<IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>>? ZonePresetsChanged;

    public TrackerEngine(AppSettings initialSettings)
    {
        _settings = initialSettings.Clamp();
    }

    public AppSettings CurrentSettings
    {
        get { lock (_sync) return _settings; }
    }

    public void SetAppForegroundProvider(Func<bool> provider)
    {
        lock (_sync) _isAppForegroundProvider = provider;
    }

    private void SignalWakeLocked()
    {
        if (_disposed) return;
        try { _wakeEvent.Set(); }
        catch (ObjectDisposedException) { }
    }

    public void SetUiPresence(UiPresenceState presence)
    {
        lock (_sync)
        {
            if (_disposed || _presence == presence) return;
            var prevMode = RefreshScheduler.ResolveMode(_presence, _trackSet.Count > 0, _settings.SoundEnabled);
            bool becameVisible = (!_presence.MainWindowVisible && presence.MainWindowVisible) ||
                                 (!_presence.ChildToolVisible && presence.ChildToolVisible);
            _presence = presence;
            var nextMode = RefreshScheduler.ResolveMode(presence, _trackSet.Count > 0, _settings.SoundEnabled);
            _consecutiveIdleTicks = 0;
            if (nextMode != RefreshMode.Paused &&
                (prevMode == RefreshMode.Paused || nextMode != prevMode ||
                 becameVisible || presence.MainWindowExpanded || presence.MiniMapVisible))
            {
                SignalWakeLocked();
            }
        }
    }

    public void UpdateSettings(AppSettings settings)
    {
        var clamped = settings.Clamp();
        bool recompute = false;
        lock (_sync)
        {
            if (_disposed) return;
            var prev = _settings;
            _settings = clamped with { ZoneTrackPresets = _settings.ZoneTrackPresets };
            if (prev.PauseWhenCollapsed != clamped.PauseWhenCollapsed ||
                prev.AdaptiveRefresh != clamped.AdaptiveRefresh ||
                prev.SoundEnabled != clamped.SoundEnabled)
            {
                _consecutiveIdleTicks = 0;
                if (RefreshScheduler.ResolveMode(_presence, _trackSet.Count > 0, clamped.SoundEnabled) != RefreshMode.Paused)
                    SignalWakeLocked();
            }
            if (_lastConnected is not null &&
                (prev.NameMode != clamped.NameMode ||
                 prev.SortBy != clamped.SortBy ||
                 prev.SortAscending != clamped.SortAscending ||
                 prev.TrackedOnTop != clamped.TrackedOnTop ||
                 prev.ShowMob != clamped.ShowMob ||
                 prev.ShowPlayer != clamped.ShowPlayer ||
                 prev.ShowPet != clamped.ShowPet ||
                 prev.OnlyTracked != clamped.OnlyTracked ||
                 prev.LevelMin != clamped.LevelMin ||
                 prev.LevelMax != clamped.LevelMax ||
                 prev.DistMin != clamped.DistMin ||
                 prev.DistMax != clamped.DistMax ||
                 !string.Equals(prev.Contain, clamped.Contain, StringComparison.Ordinal) ||
                 !string.Equals(prev.Exclude, clamped.Exclude, StringComparison.Ordinal)))
            {
                recompute = true;
            }
        }
        if (recompute)
            EmitRecomputedFromLastState();
    }

    public static string NormalizeZoneKey(string? zoneFile, string? zoneName, string? mapZoneFile = null)
    {
        string raw = !string.IsNullOrWhiteSpace(zoneFile)
            ? zoneFile
            : (!string.IsNullOrWhiteSpace(mapZoneFile) ? mapZoneFile : (zoneName ?? string.Empty));
        return raw.Trim().ToLowerInvariant();
    }

    public int AddTrackedNames(string rawInput, TrackMatchMode matchMode = TrackMatchMode.Exact)
    {
        var names = NameMatcher.ParseTargetInputs(rawInput);
        if (names.Count == 0) return 0;

        int added;
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets = null;
        lock (_sync)
        {
            if (_disposed) return 0;
            added = _trackSet.AddEntries(names, matchMode);
            if (added == 0) return 0;

            if (string.IsNullOrEmpty(_activeZoneKey))
                _hasPendingPreZoneAdds = true;
            else
                updatedPresets = CommitCurrentZonePresetLocked();

            _consecutiveIdleTicks = 0;
            SignalWakeLocked();
        }

        if (updatedPresets is not null)
            ZonePresetsChanged?.Invoke(updatedPresets);
        EmitRecomputedFromLastState();
        return added;
    }

    public void ToggleTrackRow(SpawnRow row)
    {
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets;
        lock (_sync)
        {
            if (_disposed) return;
            _trackSet.ToggleRow(row, _settings.NameMode);
            if (_trackSet.Count == 0)
            {
                _hasPendingPreZoneAdds = false;
                _chimeTracker.Reset();
            }
            updatedPresets = CommitCurrentZonePresetLocked();
            _consecutiveIdleTicks = 0;
            SignalWakeLocked();
        }
        if (updatedPresets is not null)
            ZonePresetsChanged?.Invoke(updatedPresets);
        EmitRecomputedFromLastState();
    }

    public void UntrackEntry(string entryKey)
    {
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets;
        lock (_sync)
        {
            if (_disposed) return;
            _trackSet.Remove(entryKey);
            if (_trackSet.Count == 0)
            {
                _hasPendingPreZoneAdds = false;
                _chimeTracker.Reset();
            }
            updatedPresets = CommitCurrentZonePresetLocked();
            _consecutiveIdleTicks = 0;
            SignalWakeLocked();
        }
        if (updatedPresets is not null)
            ZonePresetsChanged?.Invoke(updatedPresets);
        EmitRecomputedFromLastState();
    }

    public void ClearTracked()
    {
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets;
        lock (_sync)
        {
            if (_disposed) return;
            _trackSet.Clear();
            _hasPendingPreZoneAdds = false;
            _chimeTracker.Reset();
            updatedPresets = CommitCurrentZonePresetLocked();
            _consecutiveIdleTicks = 0;
        }
        if (updatedPresets is not null)
            ZonePresetsChanged?.Invoke(updatedPresets);
        EmitRecomputedFromLastState();
    }

    public bool SetAnnotatedTarget(string label, TrackAnnotation annotation, TrackMatchMode matchMode = TrackMatchMode.Exact)
    {
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets = null;
        bool changed;
        lock (_sync)
        {
            if (_disposed) return false;
            changed = _trackSet.AddOrMergeAnnotation(label, matchMode, annotation);
            if (!changed) return false;

            if (string.IsNullOrEmpty(_activeZoneKey))
                _hasPendingPreZoneAdds = true;
            else
                updatedPresets = CommitCurrentZonePresetLocked();

            _consecutiveIdleTicks = 0;
            SignalWakeLocked();
        }
        if (updatedPresets is not null)
            ZonePresetsChanged?.Invoke(updatedPresets);
        EmitRecomputedFromLastState();
        return true;
    }

    public bool RemoveAnnotationSource(string entryKey, string sourceId)
    {
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets;
        bool changed;
        lock (_sync)
        {
            if (_disposed) return false;
            changed = _trackSet.RemoveAnnotationSource(entryKey, sourceId);
            if (!changed) return false;
            if (_trackSet.Count == 0)
            {
                _hasPendingPreZoneAdds = false;
                _chimeTracker.Reset();
            }
            updatedPresets = CommitCurrentZonePresetLocked();
            _consecutiveIdleTicks = 0;
            SignalWakeLocked();
        }
        if (updatedPresets is not null)
            ZonePresetsChanged?.Invoke(updatedPresets);
        EmitRecomputedFromLastState();
        return true;
    }

    public int ClearTrackedByKind(TrackAnnotationKind kind)
    {
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets;
        int removed;
        lock (_sync)
        {
            if (_disposed) return 0;
            removed = _trackSet.RemoveByAnnotationKind(kind);
            if (removed == 0) return 0;
            if (_trackSet.Count == 0)
            {
                _hasPendingPreZoneAdds = false;
                _chimeTracker.Reset();
            }
            updatedPresets = CommitCurrentZonePresetLocked();
            _consecutiveIdleTicks = 0;
            SignalWakeLocked();
        }
        if (updatedPresets is not null)
            ZonePresetsChanged?.Invoke(updatedPresets);
        EmitRecomputedFromLastState();
        return removed;
    }

    public IReadOnlyList<TrackEntry> GetCurrentTrackEntries()
    {
        lock (_sync) return _trackSet.Entries;
    }

    public void SelectPid(int pid)
    {
        lock (_sync)
        {
            if (_disposed || _preferredPid == pid) return;
            _preferredPid = pid;
            _pidSwitchRequested = true;
            _skipSignatureForBuildSha = null;
            _relocationMonitor.Reset();
            _lastConnected = null;
            _activeZoneKey = string.Empty;
            _hasPendingPreZoneAdds = false;
            _trackSet.Clear();
            _chimeTracker.Reset();
            SignalWakeLocked();
        }
    }

    public void RequestRelocate()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _relocateRequested = true;
            _skipSignatureForBuildSha = null;
            _relocationMonitor.Reset();
            SignalWakeLocked();
        }
    }

    public void RequestRecompute() => EmitRecomputedFromLastState();

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || _thread is not null) return;
            Interlocked.Increment(ref _cleanupRefs);
            _thread = new Thread(RunLoop)
            {
                Name = "EQLTracker.Engine",
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
            };
            _thread.Start();
        }
    }

    private void RunLoop()
    {
        try
        {
            WaitHandle[] handles = [_cts.Token.WaitHandle, _wakeEvent];
            while (!_cts.IsCancellationRequested)
            {
                RefreshMode currentMode;
                lock (_sync)
                {
                    if (_disposed) break;
                    currentMode = RefreshScheduler.ResolveMode(_presence, _trackSet.Count > 0, _settings.SoundEnabled);
                }
                if (currentMode == RefreshMode.Paused)
                {
                    if (WaitHandle.WaitAny(handles, Timeout.Infinite) == 0)
                        break;
                    continue;
                }

                int delayMs = 250;
                try
                {
                    delayMs = StepOnce();
                }
                catch
                {
                    delayMs = 1000;
                }

                if (WaitHandle.WaitAny(handles, delayMs) == 0)
                    break;
            }
        }
        catch (ObjectDisposedException)
        {
            // Engine disposed while stopping
        }
        finally
        {
            DisposeProcess();
            ReleaseCleanupRef();
        }
    }

    private void ReleaseCleanupRef()
    {
        if (Interlocked.Decrement(ref _cleanupRefs) == 0)
        {
            _wakeEvent.Dispose();
            _cts.Dispose();
        }
    }

    private int StepOnce()
    {
        AppSettings settings;
        bool switchPid;
        lock (_sync)
        {
            settings = _settings;
            switchPid = _pidSwitchRequested;
            _pidSwitchRequested = false;
        }
        if (switchPid)
        {
            DisposeProcess();
            _lastClientEnumTickMs = 0;
        }

        IReadOnlyList<GameProcessInfo> clients;
        long nowMs = Environment.TickCount64;
        if (_process is not null && _process.IsProcessAlive() && !switchPid &&
            _cachedClients.Count > 0 && nowMs - _lastClientEnumTickMs < 4000)
        {
            clients = _cachedClients;
        }
        else
        {
            clients = Win32ProcessMemory.EnumerateClients();
            _cachedClients = clients;
            _lastClientEnumTickMs = nowMs;
        }
        if (clients.Count == 0)
        {
            DisposeProcess();
            EmitNonConnected(TrackerConnectionState.WaitingForGame, clients, 0, IntPtr.Zero, string.Empty);
            return 1000;
        }

        GameProcessInfo target = PickClient(clients);
        if (_process is null || _process.Pid != target.Pid || !_process.IsProcessAlive())
        {
            DisposeProcess();
            try
            {
                _process = Win32ProcessMemory.Open(target);
                _offsets = null;
                _offsetsPersisted = false;
                _ticksSinceValidation = 0;
                lock (_sync)
                {
                    _relocationMonitor.Reset();
                    _skipSignatureForBuildSha = null;
                    _consecutiveIdleTicks = 0;
                }
            }
            catch (AccessDeniedException)
            {
                EmitNonConnected(TrackerConnectionState.AccessDenied, clients, target.Pid, target.MainWindowHandle, string.Empty);
                return 1000;
            }
            catch
            {
                EmitNonConnected(TrackerConnectionState.WaitingForGame, clients, 0, IntPtr.Zero, string.Empty);
                return 1000;
            }
        }
        else if (target.MainWindowHandle != IntPtr.Zero && target.MainWindowHandle != _process.MainWindowHandle)
        {
            _process.UpdateMainWindowHandle(target.MainWindowHandle);
        }
        else if (!Win32ProcessMemory.IsWindowValid(_process.MainWindowHandle))
        {
            IntPtr refreshedHwnd = Win32ProcessMemory.RefreshMainWindowHandle(_process.Pid, _process.MainWindowHandle);
            if (refreshedHwnd != _process.MainWindowHandle)
                _process.UpdateMainWindowHandle(refreshedHwnd);
        }

        var proc = _process;
        bool forceRelocate;
        string? skipSigSha;
        lock (_sync)
        {
            forceRelocate = _relocateRequested;
            _relocateRequested = false;
            skipSigSha = _skipSignatureForBuildSha;
        }

        if (forceRelocate && _offsets is not null)
        {
            _offsetCache.Invalidate(_offsets.Build.Sha256);
            _offsets = null;
            _offsetsPersisted = false;
            _ticksSinceValidation = 0;
        }

        if (_offsets is null || forceRelocate)
        {
            try
            {
                var build = ClientBuildIdentity.FromFile(proc.ExePath);
                EmitNonConnected(TrackerConnectionState.LocatingMemory, clients, proc.Pid, proc.MainWindowHandle, build.ShortBuildId);

                if (!forceRelocate && skipSigSha != build.Sha256 && _offsetCache.TryGet(build) is { } cached)
                {
                    _offsets = cached;
                    _offsetsPersisted = true;
                }
                else
                {
                    var pe = PeImage.LoadFromFile(proc.ExePath);
                    MemoryOffsets? located = skipSigSha == build.Sha256
                        ? null
                        : PeSignatureLocator.TryLocate(pe, build);
                    located ??= RuntimeFallbackLocator.TryLocateFromLiveMemory(proc, proc.ModuleBase, pe, build, _cts.Token);
                    if (_cts.IsCancellationRequested || _disposed) return 0;

                    if (located is null)
                    {
                        EmitNonConnected(TrackerConnectionState.LocateFailed, clients, proc.Pid, proc.MainWindowHandle, build.ShortBuildId);
                        return 1200;
                    }

                    _offsets = located;
                    _offsetsPersisted = false;
                }
            }
            catch
            {
                EmitNonConnected(TrackerConnectionState.LocateFailed, clients, proc.Pid, proc.MainWindowHandle, string.Empty);
                return 1200;
            }
        }

        var offsets = _offsets;
        bool validatedThisTick = false;
        if (_ticksSinceValidation == 0)
        {
            var validation = RuntimeFallbackLocator.ValidateLiveFrame(proc, proc.ModuleBase, offsets);
            if (validation == LiveValidationResult.PlayerUnavailable)
            {
                _ticksSinceValidation = 0;
                lock (_sync)
                {
                    _relocationMonitor.RecordPlayerUnavailable();
                    _chimeTracker.ObserveEntries(null, null);
                }
                EmitNonConnected(TrackerConnectionState.WaitingForWorld, clients, proc.Pid, proc.MainWindowHandle, offsets.Build.ShortBuildId);
                return 500;
            }
            if (validation != LiveValidationResult.Valid)
            {
                _ticksSinceValidation = 0;
                return HandleCorruptionOrIncomplete(isCorrupt: true, clients, proc, offsets);
            }
            validatedThisTick = true;
        }

        var world = SnapshotReader.TryReadWorld(proc, proc.ModuleBase, offsets);
        if (world is null)
        {
            _ticksSinceValidation = 0;
            var validation = RuntimeFallbackLocator.ValidateLiveFrame(proc, proc.ModuleBase, offsets);
            if (validation == LiveValidationResult.PlayerUnavailable)
            {
                lock (_sync)
                {
                    _relocationMonitor.RecordPlayerUnavailable();
                    _chimeTracker.ObserveEntries(null, null);
                }
                EmitNonConnected(TrackerConnectionState.WaitingForWorld, clients, proc.Pid, proc.MainWindowHandle, offsets.Build.ShortBuildId);
                return 500;
            }

            return HandleCorruptionOrIncomplete(isCorrupt: true, clients, proc, offsets);
        }

        var integrity = WorldFrameValidator.Evaluate(world, offsets);
        if (integrity.Kind != FrameIntegrityKind.Valid)
        {
            _ticksSinceValidation = 0;
            return HandleCorruptionOrIncomplete(integrity.Kind == FrameIntegrityKind.Corrupt, clients, proc, offsets);
        }

        lock (_sync) _relocationMonitor.RecordValidFrame();
        if (!_offsetsPersisted)
        {
            // Keep degraded runtime-fallback session-only so full signature discovery is retried next launch
            if (!string.Equals(offsets.Source, "runtime-fallback", StringComparison.OrdinalIgnoreCase))
                _offsetCache.Save(offsets);
            _offsetsPersisted = true;
        }
        _ticksSinceValidation = validatedThisTick ? 1 : _ticksSinceValidation + 1;

        UiPresenceState presence;
        bool hasTracked;
        bool soundEnabled;
        Func<bool>? isAppFgProvider;
        WorldFrame? prevWorld;
        lock (_sync)
        {
            presence = _presence;
            hasTracked = _trackSet.Count > 0;
            soundEnabled = _settings.SoundEnabled;
            isAppFgProvider = _isAppForegroundProvider;
            prevWorld = _lastConnected?.World;
        }

        var mode = RefreshScheduler.ResolveMode(presence, hasTracked, soundEnabled);
        if (mode == RefreshMode.Paused)
            return Timeout.Infinite;

        string gameDir = Path.GetDirectoryName(proc.ExePath) ?? string.Empty;
        var snapshot = BuildConnectedSnapshotCore(
            world,
            offsets,
            clients,
            proc.Pid,
            proc.MainWindowHandle,
            gameDir,
            mode,
            updateChime: true,
            commitLiveFrame: true,
            cachedCandidates: null,
            out long seq,
            out bool shouldChime,
            out _);

        if (shouldChime && soundEnabled)
            ChimePlayer.Play();

        bool activeChange = HasActiveWorldChange(prevWorld, world, snapshot.Hits);
        int idleTicks;
        lock (_sync)
        {
            _consecutiveIdleTicks = activeChange ? 0 : Math.Min(_consecutiveIdleTicks + 1, 100);
            idleTicks = _consecutiveIdleTicks;
        }

        if (presence.MainWindowVisible || presence.MiniMapVisible || presence.ChildToolVisible)
            RaiseSnapshotIfCurrent(snapshot, seq);

        bool isFg = Win32ProcessMemory.IsForegroundPid(proc.Pid) ||
                    (isAppFgProvider?.Invoke() ?? false);
        return RefreshScheduler.ComputeNext(presence, hasTracked, soundEnabled, isFg, activeChange, idleTicks, settings.AdaptiveRefresh).DelayMs;
    }

    private int HandleCorruptionOrIncomplete(
        bool isCorrupt,
        IReadOnlyList<GameProcessInfo> clients,
        Win32ProcessMemory proc,
        MemoryOffsets offsets)
    {
        long nowMs = Environment.TickCount64;
        bool shouldRelocate;
        bool skipSignatureNext;
        lock (_sync)
        {
            shouldRelocate = isCorrupt
                ? _relocationMonitor.RecordCorruptFrame(nowMs, offsets.Source, out skipSignatureNext)
                : _relocationMonitor.RecordIncompleteFrame(nowMs, offsets.Source, out skipSignatureNext);
            _chimeTracker.ObserveEntries(null, null);
        }

        if (shouldRelocate)
        {
            if (skipSignatureNext)
            {
                lock (_sync) _skipSignatureForBuildSha = offsets.Build.Sha256;
            }
            _offsetCache.Invalidate(offsets.Build.Sha256);
            _offsets = null;
            _offsetsPersisted = false;
            _ticksSinceValidation = 0;
            EmitNonConnected(TrackerConnectionState.LocatingMemory, clients, proc.Pid, proc.MainWindowHandle, offsets.Build.ShortBuildId);
            return 150;
        }

        EmitNonConnected(TrackerConnectionState.WaitingForWorld, clients, proc.Pid, proc.MainWindowHandle, offsets.Build.ShortBuildId);
        return 300;
    }

    private bool HasActiveWorldChange(WorldFrame? prev, WorldFrame curr, IReadOnlyList<TrackedHit> hits)
    {
        bool changed = false;
        if (prev is null ||
            RefreshScheduler.HasSignificantMotion(prev.Self, curr.Self) ||
            prev.Actors.Count != curr.Actors.Count ||
            !string.Equals(prev.ZoneFile, curr.ZoneFile, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(prev.MapZoneFile, curr.MapZoneFile, StringComparison.OrdinalIgnoreCase) ||
            prev.InstanceId != curr.InstanceId)
        {
            changed = true;
        }

        int hitCount = hits.Count;
        uint nearestId = hitCount > 0 ? hits[0].SpawnId : 0;
        float nearestY = hitCount > 0 ? hits[0].Y : 0f;
        float nearestX = hitCount > 0 ? hits[0].X : 0f;

        if (hitCount != _lastHitCount || nearestId != _lastNearestHitId ||
            (hitCount > 0 && (Math.Abs(nearestY - _lastNearestHitY) >= 1.0f || Math.Abs(nearestX - _lastNearestHitX) >= 1.0f)))
        {
            changed = true;
        }

        _lastHitCount = hitCount;
        _lastNearestHitId = nearestId;
        _lastNearestHitY = nearestY;
        _lastNearestHitX = nearestX;
        return changed;
    }

    private IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? CommitCurrentZonePresetLocked()
    {
        if (string.IsNullOrEmpty(_activeZoneKey))
            return null;

        var updated = new Dictionary<string, IReadOnlyList<TrackRuleSetting>>(
            _settings.ZoneTrackPresets,
            StringComparer.OrdinalIgnoreCase);

        if (_trackSet.Count == 0)
        {
            if (!updated.Remove(_activeZoneKey))
                return null;
        }
        else
        {
            updated[_activeZoneKey] = _trackSet.Entries.Select(TrackRuleSetting.FromEntry).ToArray();
        }

        _settings = _settings with { ZoneTrackPresets = updated };
        return updated;
    }

    private void ApplyZoneTransitionLocked(
        string nextZoneKey,
        out IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets)
    {
        updatedPresets = null;
        if (string.IsNullOrEmpty(nextZoneKey) ||
            string.Equals(_activeZoneKey, nextZoneKey, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        bool wasUnassigned = string.IsNullOrEmpty(_activeZoneKey);
        _activeZoneKey = nextZoneKey;
        _chimeTracker.Reset();

        _settings.ZoneTrackPresets.TryGetValue(nextZoneKey, out var savedRules);

        if (wasUnassigned && _hasPendingPreZoneAdds && _trackSet.Count > 0)
        {
            var preZoneEntries = _trackSet.Entries.ToArray();
            _trackSet.ReplaceAll(savedRules is null
                ? []
                : savedRules.Select(r => new TrackEntry(r.Label, r.ToMatchMode(), r.Annotations)));
            foreach (var entry in preZoneEntries)
            {
                if (entry.Annotations is { Count: > 0 })
                {
                    foreach (var ann in entry.Annotations)
                    {
                        if (ann.Kind == TrackAnnotationKind.Manual)
                            _trackSet.AddEntry(entry.Label, entry.MatchMode);
                        else
                            _trackSet.AddOrMergeAnnotation(entry.Label, entry.MatchMode, ann);
                    }
                }
                else
                {
                    _trackSet.AddEntry(entry.Label, entry.MatchMode);
                }
            }
            _hasPendingPreZoneAdds = false;
            updatedPresets = CommitCurrentZonePresetLocked();
        }
        else
        {
            _hasPendingPreZoneAdds = false;
            _trackSet.ReplaceAll(savedRules is null
                ? []
                : savedRules.Select(r => new TrackEntry(r.Label, r.ToMatchMode(), r.Annotations)));
        }
    }

    private void EmitRecomputedFromLastState()
    {
        ConnectedCache? cached;
        TrackerUiSnapshot? nonConnected;
        IReadOnlyList<TrackEntry> entriesSnapshot;
        RefreshMode mode;
        long seq = 0;
        lock (_sync)
        {
            if (_disposed) return;
            cached = _lastConnected;
            nonConnected = _lastNonConnected;
            entriesSnapshot = _trackSet.Entries;
            mode = RefreshScheduler.ResolveMode(_presence, _trackSet.Count > 0, _settings.SoundEnabled);
            if (cached is null && nonConnected is not null)
            {
                seq = Interlocked.Increment(ref _snapshotSeq);
                nonConnected = nonConnected with { MissingTrackedEntries = entriesSnapshot };
                _lastNonConnected = nonConnected;
            }
        }
        if (cached is not null)
        {
            var effectiveMode = mode == RefreshMode.Paused ? RefreshMode.TrackedOnly : mode;
            var snapshot = BuildConnectedSnapshotCore(
                cached.World,
                cached.Offsets,
                cached.Clients,
                cached.Pid,
                cached.Hwnd,
                cached.GameDir,
                effectiveMode,
                updateChime: false,
                commitLiveFrame: false,
                cachedCandidates: cached.AllCandidates,
                out seq,
                out _,
                out _);
            RaiseSnapshotIfCurrent(snapshot, seq);
            return;
        }
        if (nonConnected is not null)
            RaiseSnapshotIfCurrent(nonConnected, seq);
    }

    private void RaiseSnapshotIfCurrent(TrackerUiSnapshot snapshot, long seq)
    {
        if (_disposed) return;
        lock (_sync)
        {
            if (_disposed || seq < _lastEmittedSeq) return;
            _lastEmittedSeq = seq;
        }
        SnapshotUpdated?.Invoke(snapshot);
    }

    internal TrackerUiSnapshot BuildConnectedSnapshot(
        WorldFrame world,
        MemoryOffsets offsets,
        IReadOnlyList<GameProcessInfo> clients,
        int pid,
        IntPtr hwnd,
        string gameDir,
        RefreshMode mode,
        bool updateChime,
        out bool shouldChime,
        out bool soundEnabled) =>
        BuildConnectedSnapshotCore(
            world,
            offsets,
            clients,
            pid,
            hwnd,
            gameDir,
            mode,
            updateChime,
            commitLiveFrame: true,
            cachedCandidates: null,
            out _,
            out shouldChime,
            out soundEnabled);

    private TrackerUiSnapshot BuildConnectedSnapshotCore(
        WorldFrame world,
        MemoryOffsets offsets,
        IReadOnlyList<GameProcessInfo> clients,
        int pid,
        IntPtr hwnd,
        string gameDir,
        RefreshMode mode,
        bool updateChime,
        bool commitLiveFrame,
        IReadOnlyList<SpawnRow>? cachedCandidates,
        out long seq,
        out bool shouldChime,
        out bool soundEnabled)
    {
        IReadOnlyList<SpawnRow> rows;
        IReadOnlyList<TrackedHit> hits;
        IReadOnlyList<TrackEntry> missingEntries;
        IReadOnlySet<uint> trackedIds;
        IReadOnlyDictionary<string, IReadOnlyList<TrackRuleSetting>>? updatedPresets = null;
        AppSettings settings;
        int totalLiving;
        bool isPartial = mode == RefreshMode.TrackedOnly;
        shouldChime = false;

        IReadOnlyList<TrackEntry> activeEntries;
        var zoneIdentity = ZoneAliasRegistry.Resolve(world.ZoneFile, world.MapZoneFile, world.ZoneName, world.HeldName, world.InstanceId);
        lock (_sync)
        {
            settings = _settings;
            soundEnabled = settings.SoundEnabled;
            if (commitLiveFrame)
            {
                _lastConnected = new ConnectedCache(world, offsets, clients, pid, hwnd, gameDir);
                _lastNonConnected = null;

                string zoneKey = string.IsNullOrEmpty(zoneIdentity.PresetZoneKey)
                    ? NormalizeZoneKey(world.ZoneFile, world.ZoneName, world.MapZoneFile)
                    : zoneIdentity.PresetZoneKey;
                ApplyZoneTransitionLocked(zoneKey, out updatedPresets);
            }

            hits = FilterSortEngine.CollectHits(world, _trackSet, out var matchedEntryKeys);

            if (updateChime)
            {
                if (_trackSet.Count == 0)
                {
                    _chimeTracker.Reset();
                }
                else
                {
                    shouldChime = _chimeTracker.ObserveEntries(_trackSet.EntryKeySet, matchedEntryKeys);
                }
            }

            if (_trackSet.Count == 0)
            {
                missingEntries = [];
            }
            else
            {
                var missingList = new List<TrackEntry>();
                foreach (var entry in _trackSet.Entries)
                {
                    if (!matchedEntryKeys.Contains(entry.NormalizedKey))
                        missingList.Add(entry);
                }
                missingEntries = missingList;
            }
            activeEntries = _trackSet.Entries;
            seq = Interlocked.Increment(ref _snapshotSeq);
        }

        var trackedSet = hits.Count > 0 ? new HashSet<uint>(hits.Count) : new HashSet<uint>();
        foreach (var h in hits)
            trackedSet.Add(h.SpawnId);
        trackedIds = trackedSet;

        if (isPartial)
        {
            totalLiving = world.Actors.Count;
            rows = [];
        }
        else
        {
            var allCandidates = cachedCandidates ?? FilterSortEngine.Candidates(world);
            if (cachedCandidates is null)
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_lastConnected?.World, world) && _lastConnected.AllCandidates is null)
                        _lastConnected = _lastConnected with { AllCandidates = allCandidates };
                }
            }
            totalLiving = allCandidates.Count;
            rows = FilterSortEngine.Apply(allCandidates, settings, trackedSet);
        }

        if (updatedPresets is not null && !_disposed)
            ZonePresetsChanged?.Invoke(updatedPresets);

        var me = world.Self;
        string charName = !string.IsNullOrEmpty(me.DisplayName) ? me.DisplayName : me.InternalName;
        string locText = $"{me.Y:F2}, {me.X:F2}, {me.Z:F2}";

        return new TrackerUiSnapshot(
            TrackerConnectionState.Connected,
            offsets.Build.ShortBuildId,
            clients,
            pid,
            hwnd,
            gameDir,
            world.ZoneName,
            world.ZoneFile,
            world.HeldName,
            world.InstanceId,
            charName,
            me.Level,
            me.Y,
            me.X,
            me.Z,
            locText,
            me.Heading,
            me.Hp,
            me.HpMax,
            me.HpRatio,
            me.Mana,
            me.ManaMax,
            me.ManaRatio,
            hits,
            missingEntries,
            rows,
            totalLiving,
            trackedIds,
            isPartial,
            world.MapZoneFile,
            zoneIdentity.BaseZoneKey,
            zoneIdentity.CanonicalName,
            zoneIdentity.Mode == ZoneInstanceMode.Raid,
            zoneIdentity.PresetZoneKey,
            activeEntries,
            offsets.Source);
    }

    private GameProcessInfo PickClient(IReadOnlyList<GameProcessInfo> clients)
    {
        lock (_sync)
        {
            if (_preferredPid != 0)
            {
                var match = clients.FirstOrDefault(c => c.Pid == _preferredPid);
                if (match is not null) return match;
            }
        }
        return clients[0];
    }

    private void DisposeProcess()
    {
        _process?.Dispose();
        _process = null;
        _offsets = null;
        _offsetsPersisted = false;
        _ticksSinceValidation = 0;
        _cachedClients = [];
        _lastClientEnumTickMs = 0;
        _lastHitCount = 0;
        _lastNearestHitId = 0;
        _lastNearestHitY = 0;
        _lastNearestHitX = 0;
        lock (_sync)
        {
            _relocationMonitor.Reset();
            _consecutiveIdleTicks = 0;
            _lastConnected = null;
            _activeZoneKey = string.Empty;
            if (!_hasPendingPreZoneAdds)
                _trackSet.Clear();
            _chimeTracker.Reset();
        }
    }

    private void EmitNonConnected(
        TrackerConnectionState state,
        IReadOnlyList<GameProcessInfo> clients,
        int selectedPid,
        IntPtr gameHwnd,
        string buildId)
    {
        IReadOnlyList<TrackEntry> entriesSnapshot;
        lock (_sync)
        {
            _lastConnected = null;
            entriesSnapshot = _trackSet.Entries;
        }

        var snap = new TrackerUiSnapshot(
            state,
            buildId,
            clients,
            selectedPid,
            gameHwnd,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            0,
            string.Empty,
            0,
            0,
            0,
            0,
            "—",
            0,
            0,
            0,
            null,
            0,
            0,
            null,
            [],
            entriesSnapshot,
            [],
            0,
            EmptyTrackedIds,
            false);
        long seq = Interlocked.Increment(ref _snapshotSeq);
        lock (_sync) _lastNonConnected = snap;
        RaiseSnapshotIfCurrent(snap, seq);
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            thread = _thread;
            try { _cts.Cancel(); }
            catch (ObjectDisposedException) { }
            try { _wakeEvent.Set(); }
            catch (ObjectDisposedException) { }
        }

        bool joined = thread is null || thread.Join(1500);
        if (joined && thread is null)
            DisposeProcess();
        ReleaseCleanupRef();
    }
}
