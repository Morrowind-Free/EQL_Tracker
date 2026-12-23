using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using EQLTracker.Core.Data;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App.UI.Controls;

public static class WikiLauncher
{
    public const string EpicAtlasUrl = "https://morrowind-free.github.io/eql-epic-atlas/";

    public static void OpenTitle(string? titleOrSearch)
    {
        if (string.IsNullOrWhiteSpace(titleOrSearch)) return;
        string url = EqlWikiClient.BuildWikiUrl(titleOrSearch);
        OpenUrl(url);
    }

    public static void OpenUrl(string? url)
    {
        if (!EqlWikiClient.IsAllowedWikiUrl(url)) return;
        LaunchShellUrl(url!);
    }

    public static bool IsAllowedExternalToolUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttps &&
               uri.IsDefaultPort &&
               string.IsNullOrEmpty(uri.UserInfo) &&
               string.Equals(uri.Host, "morrowind-free.github.io", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.StartsWith("/eql-epic-atlas/", StringComparison.Ordinal);
    }

    public static void OpenEpicAtlas()
    {
        if (!IsAllowedExternalToolUrl(EpicAtlasUrl)) return;
        LaunchShellUrl(EpicAtlasUrl);
    }

    private static void LaunchShellUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors on systems without a default browser
        }
    }
}

public sealed record LiveSpawnContext(
    string DisplayName,
    string InternalName,
    SpawnKind Kind,
    uint SpawnId,
    int Level,
    int? HpPercent,
    float Y,
    float X,
    float Z,
    double Distance,
    string DirectionText);

/// <summary>
/// Unified non-activating rich hover card popup for NPCs, Spawns, and Items.
/// Combines live spawn telemetry (when hovering a live row/hit) with cached Wiki/BiS details
/// near the pointer so native ToolTips never overlap it.
/// </summary>
public sealed class WikiHoverCardService : IDisposable
{
    private readonly GameDataCacheStore _cacheStore;
    private readonly GameDataSyncService _syncService;
    private readonly Popup _popup;
    private readonly Border _cardBorder;
    private readonly StackPanel _contentStack;
    private readonly DispatcherTimer _openTimer;
    private readonly DispatcherTimer _closeTimer;

    private string _language = "zh-CN";
    private PendingRequest? _pending;
    private CancellationTokenSource? _fetchCts;
    private bool _pointerInsideCard;
    private bool _disposed;

    private static readonly ControlTemplate SmallButtonTemplate = CreateSmallButtonTemplate();

    private sealed record PendingRequest(
        FrameworkElement Anchor,
        object? ExpectedDataContext,
        string EntityName,
        string? WikiTitle,
        bool IsItem,
        IReadOnlyList<TrackAnnotation>? ActiveAnnotations,
        string? ZoneName,
        LiveSpawnContext? LiveContext);

    public WikiHoverCardService(GameDataCacheStore cacheStore, GameDataSyncService syncService)
    {
        _cacheStore = cacheStore;
        _syncService = syncService;

        _contentStack = new StackPanel { MaxWidth = 330 };
        var shadow = new DropShadowEffect
        {
            BlurRadius = 12,
            ShadowDepth = 2,
            Opacity = 0.28,
            Color = Colors.Black,
        };
        shadow.Freeze();
        _cardBorder = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(6),
            Child = _contentStack,
            SnapsToDevicePixels = true,
            Effect = shadow,
        };
        _popup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.MousePoint,
            HorizontalOffset = 10,
            VerticalOffset = 10,
            StaysOpen = true,
            Focusable = false,
            Child = _cardBorder,
        };

        _openTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _openTimer.Tick += (_, _) =>
        {
            _openTimer.Stop();
            ShowPendingNow();
        };

        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (!_pointerInsideCard)
            {
                CancelActiveFetch();
                _pending = null;
                _popup.IsOpen = false;
                _popup.PlacementTarget = null;
            }
        };

        _cardBorder.MouseEnter += (_, _) =>
        {
            _pointerInsideCard = true;
            _closeTimer.Stop();
        };
        _cardBorder.MouseLeave += (_, _) =>
        {
            _pointerInsideCard = false;
            ScheduleClose(120);
        };
    }

    public void SetLanguage(string language) => _language = language;

    public void ScheduleSpawnHover(
        FrameworkElement anchor,
        LiveSpawnContext liveContext,
        string? wikiTitle = null,
        IReadOnlyList<TrackAnnotation>? activeAnnotations = null,
        string? zoneName = null)
    {
        if (_disposed) return;
        string name = string.IsNullOrWhiteSpace(liveContext.DisplayName)
            ? liveContext.InternalName
            : liveContext.DisplayName;
        if (string.IsNullOrWhiteSpace(name)) return;

        _closeTimer.Stop();
        CancelActiveFetch();
        _pending = new PendingRequest(anchor, anchor.DataContext, name.Trim(), wikiTitle, false, activeAnnotations, zoneName, liveContext);
        _openTimer.Stop();
        _openTimer.Start();
    }

    public void ScheduleNpcHover(
        FrameworkElement anchor,
        string npcName,
        string? wikiTitle = null,
        IReadOnlyList<TrackAnnotation>? activeAnnotations = null,
        string? zoneName = null,
        LiveSpawnContext? liveContext = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(npcName)) return;
        _closeTimer.Stop();
        CancelActiveFetch();
        _pending = new PendingRequest(anchor, anchor.DataContext, npcName.Trim(), wikiTitle, false, activeAnnotations, zoneName, liveContext);
        _openTimer.Stop();
        _openTimer.Start();
    }

    public void ScheduleItemHover(
        FrameworkElement anchor,
        string itemName,
        string? wikiTitle = null,
        string? zoneName = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(itemName)) return;
        _closeTimer.Stop();
        CancelActiveFetch();
        _pending = new PendingRequest(anchor, anchor.DataContext, itemName.Trim(), wikiTitle, true, null, zoneName, null);
        _openTimer.Stop();
        _openTimer.Start();
    }

    public void CancelOrScheduleClose()
    {
        _openTimer.Stop();
        if (_popup.IsOpen)
            ScheduleClose(180);
    }

    public void HideImmediate()
    {
        _openTimer.Stop();
        _closeTimer.Stop();
        CancelActiveFetch();
        _pending = null;
        _pointerInsideCard = false;
        _popup.IsOpen = false;
        _popup.PlacementTarget = null;
    }

    private void CancelActiveFetch()
    {
        var old = _fetchCts;
        _fetchCts = null;
        if (old is not null)
        {
            try { old.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    private void ScheduleClose(int ms)
    {
        _closeTimer.Stop();
        _closeTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _closeTimer.Start();
    }

    private void ShowPendingNow()
    {
        if (_disposed || _pending is null) return;
        var req = _pending;
        if (!req.Anchor.IsVisible || !req.Anchor.IsMouseOver) return;
        if (PresentationSource.FromVisual(req.Anchor) is null) return;
        if (!ReferenceEquals(req.Anchor.DataContext, req.ExpectedDataContext))
            return;
        // Guard against recycled virtualized ListViewItem rows showing a stale spawn
        if (req.LiveContext is not null && req.Anchor.DataContext is ViewModels.SpawnItemVm svm && svm.Row.SpawnId != req.LiveContext.SpawnId)
            return;
        if (req.LiveContext is not null && req.Anchor.DataContext is ViewModels.TrackedHitVm thvm && thvm.SpawnId != req.LiveContext.SpawnId)
            return;

        PopulateCard(req, fetchedOverride: null);
        if (_popup.IsOpen)
            _popup.IsOpen = false;
        _popup.PlacementTarget = req.Anchor;
        _popup.IsOpen = true;
    }

    private void PopulateCard(PendingRequest req, WikiEntitySummary? fetchedOverride = null)
    {
        _cardBorder.Background = UiHelpers.TryBrush("CardElevatedBrush", Color.FromRgb(27, 33, 46));
        _cardBorder.BorderBrush = UiHelpers.TryBrush("BorderBrush", Colors.Gray);

        var accent = UiHelpers.TryBrush("AccentBrush", Colors.Gold);
        var primary = UiHelpers.TryBrush("TextPrimaryBrush", Colors.White);
        var secondary = UiHelpers.TryBrush("TextSecondaryBrush", Colors.LightGray);
        var muted = UiHelpers.TryBrush("TextMutedBrush", Colors.Gray);
        var divider = UiHelpers.TryBrush("DividerBrush", Color.FromArgb(40, 255, 255, 255));
        var softAccent = UiHelpers.TryBrush("AccentSoftBrush", Color.FromArgb(40, 240, 184, 73));
        var good = UiHelpers.TryBrush("GoodBrush", Colors.LimeGreen);

        _contentStack.Children.Clear();
        string lang = _language;
        string targetWikiTitle = !string.IsNullOrWhiteSpace(req.WikiTitle)
            ? req.WikiTitle.Trim()
            : NpcNameSanitizer.CleanSingleTrackLabel(req.EntityName);
        if (string.IsNullOrEmpty(targetWikiTitle))
            targetWikiTitle = req.EntityName;
        string cleanFallbackTitle = NpcNameSanitizer.CleanSingleTrackLabel(targetWikiTitle);
        if (string.IsNullOrEmpty(cleanFallbackTitle))
            cleanFallbackTitle = req.EntityName;

        bool supportsWiki = req.IsItem || req.LiveContext is null || req.LiveContext.Kind == SpawnKind.Mob;

        WikiEntitySummary? summary = fetchedOverride;
        if (supportsWiki && summary is null)
        {
            summary = req.IsItem
                ? _cacheStore.FindItem(req.EntityName)
                  ?? (!string.IsNullOrEmpty(req.WikiTitle) ? _cacheStore.FindItem(req.WikiTitle) : null)
                : _cacheStore.FindNpc(req.EntityName)
                  ?? (!string.IsNullOrEmpty(req.WikiTitle) ? _cacheStore.FindNpc(req.WikiTitle) : null)
                  ?? _cacheStore.FindNpc(cleanFallbackTitle);
        }

        // Header row: Entity Name + Wiki link button
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
        if (supportsWiki)
        {
            var wikiBtn = CreateSmallButton(Strings.Get("WikiOpenBtn", lang), accent, softAccent, () =>
            {
                WikiLauncher.OpenUrl(summary?.WikiUrl ?? EqlWikiClient.BuildWikiUrl(targetWikiTitle));
            });
            DockPanel.SetDock(wikiBtn, Dock.Right);
            header.Children.Add(wikiBtn);
        }

        string headerTitle = req.LiveContext is not null ? req.EntityName : (summary?.Title ?? req.EntityName);
        header.Children.Add(new TextBlock
        {
            Text = headerTitle,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = accent,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        _contentStack.Children.Add(header);

        // Live spawn telemetry block (unified replacement for overlapping ToolTip)
        if (req.LiveContext is { } live)
        {
            string kindLabel = Strings.KindLabel(live.Kind, lang);
            string typeId = string.Format(Strings.Get("HoverTypeIdFmt", lang), kindLabel, live.SpawnId);
            string internalPart = string.IsNullOrWhiteSpace(live.InternalName) ? typeId : $"{live.InternalName} · {typeId}";
            _contentStack.Children.Add(new TextBlock
            {
                Text = internalPart,
                FontSize = 10.5,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4),
            });

            var metricsParts = new List<string>(3);
            if (live.Level > 0) metricsParts.Add($"Lv{live.Level}");
            if (live.HpPercent is int hp) metricsParts.Add(string.Format(Strings.Get("HoverHpFmt", lang), hp));
            if (!string.IsNullOrWhiteSpace(live.DirectionText))
                metricsParts.Add($"{live.DirectionText} ({live.Distance:F0})");

            if (metricsParts.Count > 0)
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", metricsParts),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = primary,
                    TextWrapping = TextWrapping.Wrap,
                });
            }

            _contentStack.Children.Add(new TextBlock
            {
                Text = string.Format(Strings.Get("HoverCoordsFmt", lang), $"{live.Y:F2}, {live.X:F2}, {live.Z:F2}"),
                FontSize = 11,
                Foreground = secondary,
                Margin = new Thickness(0, 1, 0, 2),
            });
        }

        // Active tracking annotations (EPIC / Race / BiS)
        if (req.ActiveAnnotations is { Count: > 0 })
        {
            bool anyNote = false;
            foreach (var ann in req.ActiveAnnotations)
            {
                if (ann.Kind == TrackAnnotationKind.Manual) continue;
                anyNote = true;
                string line = string.IsNullOrWhiteSpace(ann.Tag) ? ann.Summary : $"[{ann.Tag}] {ann.Summary}";
                _contentStack.Children.Add(new TextBlock
                {
                    Text = line,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = good,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0),
                });
            }
            if (anyNote && supportsWiki)
                _contentStack.Children.Add(new Border { Height = 1, Background = divider, Margin = new Thickness(0, 6, 0, 5) });
        }
        else if (req.LiveContext is not null && supportsWiki)
        {
            _contentStack.Children.Add(new Border { Height = 1, Background = divider, Margin = new Thickness(0, 5, 0, 5) });
        }

        if (!supportsWiki)
            return;

        if (summary is not null)
        {
            var wikiStats = new List<string>(2);
            if (!req.IsItem && req.LiveContext is null && !string.IsNullOrEmpty(summary.LevelText))
                wikiStats.Add(summary.LevelText);
            if (!req.IsItem && !string.IsNullOrEmpty(summary.HpText))
                wikiStats.Add(summary.HpText);

            if (wikiStats.Count > 0)
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", wikiStats),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = primary,
                    Margin = new Thickness(0, 0, 0, 2),
                });
            }

            foreach (string rawLine in summary.SummaryLines.Take(8))
            {
                string cleanLine = EqlWikiClient.CleanWikiMarkup(rawLine);
                if (string.IsNullOrEmpty(cleanLine)) continue;
                _contentStack.Children.Add(new TextBlock
                {
                    Text = cleanLine,
                    FontSize = 11,
                    Foreground = secondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 0),
                });
            }

            if (!string.IsNullOrEmpty(summary.RespawnText) &&
                !summary.SummaryLines.Any(l => l.Contains("Respawn", StringComparison.OrdinalIgnoreCase)))
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = string.Format(Strings.Get("HoverRespawnFmt", lang), summary.RespawnText),
                    FontSize = 11,
                    Foreground = secondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 0),
                });
            }

            if (!string.IsNullOrEmpty(summary.PlaceholderNote))
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = summary.PlaceholderNote,
                    FontSize = 10.5,
                    Foreground = muted,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0),
                });
            }

            if (summary.PlaceholderNpcs is { Count: > 0 } phNpcs)
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = Strings.Get("HoverPhLabel", lang),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = muted,
                    Margin = new Thickness(0, 5, 0, 3),
                });

                var phWrap = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (string ph in phNpcs.Take(4))
                {
                    var chip = CreateSmallButton(ph, primary, softAccent, () => WikiLauncher.OpenTitle(ph));
                    chip.Margin = new Thickness(0, 0, 4, 3);
                    chip.Padding = new Thickness(6, 2, 6, 2);
                    chip.FontWeight = FontWeights.Normal;
                    phWrap.Children.Add(chip);
                }
                _contentStack.Children.Add(phWrap);
            }

            if (summary.NotableDrops.Count > 0)
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = req.IsItem ? Strings.Get("HoverDropsFrom", lang) : Strings.Get("HoverNotableDrops", lang),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = muted,
                    Margin = new Thickness(0, 6, 0, 3),
                });

                var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (string d in summary.NotableDrops.Take(6))
                {
                    var chip = CreateSmallButton(d, primary, softAccent, () => WikiLauncher.OpenTitle(d));
                    chip.Margin = new Thickness(0, 0, 4, 3);
                    chip.Padding = new Thickness(6, 2, 6, 2);
                    chip.FontWeight = FontWeights.Normal;
                    wrap.Children.Add(chip);
                }
                _contentStack.Children.Add(wrap);
            }
        }
        else
        {
            var footerRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 1, 0, 0) };
            var statusText = new TextBlock
            {
                Text = Strings.Get("HoverNotCached", lang),
                FontSize = 10.5,
                Foreground = muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            footerRow.Children.Add(statusText);

            Button? fetchBtn = null;
            fetchBtn = CreateSmallButton(Strings.Get("HoverFetchNow", lang), accent, softAccent, async () =>
            {
                if (_disposed || fetchBtn is null || !fetchBtn.IsEnabled) return;
                CancellationTokenSource? cts = null;
                CancellationToken ct = CancellationToken.None;
                try
                {
                    CancelActiveFetch();
                    cts = new CancellationTokenSource();
                    _fetchCts = cts;
                    ct = cts.Token;
                    fetchBtn.IsEnabled = false;
                    statusText.Text = Strings.Get("BtnSyncingShort", _language);

                    var fetched = await _syncService.FetchSingleEntityAsync(targetWikiTitle, req.IsItem, ct);
                    if (_disposed || ct.IsCancellationRequested) return;
                    _ = _cardBorder.Dispatcher.BeginInvoke(() =>
                    {
                        if (_disposed || ct.IsCancellationRequested || !_popup.IsOpen || !ReferenceEquals(_pending, req))
                            return;
                        if (fetched is not null)
                        {
                            PopulateCard(req, fetchedOverride: fetched);
                        }
                        else
                        {
                            statusText.Text = Strings.Get("HoverNotCached", _language);
                            fetchBtn.IsEnabled = true;
                        }
                    });
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // Cancelled because hover target changed or popup closed
                }
                catch (Exception ex)
                {
                    Program.WriteErrorLog(ex);
                    if (_disposed || ct.IsCancellationRequested) return;
                    _ = _cardBorder.Dispatcher.BeginInvoke(() =>
                    {
                        if (_disposed || ct.IsCancellationRequested || !_popup.IsOpen || !ReferenceEquals(_pending, req))
                            return;
                        statusText.Text = Strings.Get("SyncError", _language);
                        fetchBtn.IsEnabled = true;
                    });
                }
                finally
                {
                    if (cts is not null)
                    {
                        if (ReferenceEquals(_fetchCts, cts))
                            _fetchCts = null;
                        cts.Dispose();
                    }
                }
            });
            footerRow.Children.Add(fetchBtn);
            _contentStack.Children.Add(footerRow);
        }
    }

    private static Button CreateSmallButton(
        string text,
        Brush fg,
        Brush bg,
        Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = fg,
            Background = bg,
            BorderBrush = Brushes.Transparent,
            Padding = new Thickness(7, 2, 7, 2),
            Cursor = Cursors.Hand,
            Focusable = false,
            FocusVisualStyle = null,
            Template = SmallButtonTemplate,
        };
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return btn;
    }

    private static ControlTemplate CreateSmallButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var bdFactory = new FrameworkElementFactory(typeof(Border));
        bdFactory.Name = "bd";
        bdFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        bdFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        bdFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        bdFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        bdFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bdFactory.AppendChild(contentFactory);
        template.VisualTree = bdFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("RowHoverBrush"), "bd"));
        hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "bd"));
        template.Triggers.Add(hoverTrigger);

        template.Seal();
        return template;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _openTimer.Stop();
        _closeTimer.Stop();
        CancelActiveFetch();
        _popup.IsOpen = false;
        _popup.PlacementTarget = null;
    }
}
