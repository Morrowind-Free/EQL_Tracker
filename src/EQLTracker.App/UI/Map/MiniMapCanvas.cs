using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EQLTracker.Core.Map;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App.UI.Map;

public sealed class MiniMapCanvas : FrameworkElement
{
    private static readonly Typeface LabelFace = new(new FontFamily("Microsoft YaHei UI, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface BoldFace = new(new FontFamily("Microsoft YaHei UI, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly StreamGeometry UnitArrowGeo = CreateUnitArrowGeometry();

    private readonly VisualCollection _visuals;
    private readonly DrawingVisual _mapLayer = new();
    private readonly DrawingVisual _overlayLayer = new();

    private EqMapData? _mapData;
    private bool _isLightTheme;
    private string _accentColorKey = "Default";
    private readonly List<(Brush Brush, StreamGeometry Geo)> _lineBuckets = [];
    private readonly List<Pen> _scaledPens = [];
    private double _cachedPenScale = double.NaN;

    private FormattedText?[] _cachedMapLabelTexts = [];
    private bool _labelsDirty = true;
    private double _cachedLabelDpi = double.NaN;
    private double _cachedHitLabelDpi = double.NaN;
    private readonly Dictionary<string, (double FontSize, FormattedText Text)> _pillTextCache = new(StringComparer.Ordinal);
    private (string Title, string? Sub, double Dpi, FormattedText FtTitle, FormattedText? FtSub)? _cachedHoverText;

    private bool? _cachedPaletteIsLight;
    private string? _cachedPaletteAccent;
    private Brush _labelBrush = Brushes.Gray;
    private Brush _mobBrush = Brushes.IndianRed;
    private Brush _playerBrush = Brushes.CornflowerBlue;
    private Brush _petBrush = Brushes.MediumSeaGreen;
    private Brush _goodBrush = Brushes.LimeGreen;
    private Brush _accentBrush = Brushes.Gold;
    private Brush _dangerBrush = Brushes.IndianRed;
    private Brush _textBrush = Brushes.White;
    private Brush _pillBgBrush = Brushes.Black;
    private Brush _haloBrush = Brushes.Transparent;
    private Pen _playerPen = null!;
    private Pen _ringPen = null!;
    private Pen _leaderPen = null!;

    private float _playerY;
    private float _playerX;
    private double _playerHeading;
    private bool _hasPlayer;
    private IReadOnlyList<SpawnRow> _rows = [];
    private IReadOnlyList<TrackedHit> _hits = [];
    private string _nameMode = "display";
    private bool _showLabels = true;
    private bool _showAllSpawns;
    private bool _autoCenter = true;
    private string _labelMode = "smart";
    private double _labelFontSize = 10.0;
    private Point? _hoverPoint;
    private uint? _hoveredSpawnId;

    private double _zoom = 1.0;
    private double _centerMapX;
    private double _centerMapY;
    private Point? _dragStart;
    private double _dragStartCenterX;
    private double _dragStartCenterY;
    private bool _didDrag;

    private bool _mapDirty = true;
    private bool _overlayDirty = true;
    private double _renderedZoom = double.NaN;
    private double _renderedCenterX = double.NaN;
    private double _renderedCenterY = double.NaN;
    private bool _renderedShowLabels;
    private bool _renderedHasPlayer;
    private float _renderedPlayerY;
    private float _renderedPlayerX;
    private double _renderedHeading;
    private string _renderedNameMode = string.Empty;
    private bool _renderedShowAllSpawns;
    private string _renderedLabelMode = string.Empty;
    private double _renderedLabelFontSize = double.NaN;
    private readonly List<MiniMapHitMarker> _markersScratch = [];
    private readonly Dictionary<string, FormattedText> _framePillTexts = new(StringComparer.Ordinal);
    private (uint Id, int YQ, int XQ, int DistInt, bool IsAnnotated)[] _renderedHitFingerprint = [];
    private (uint Id, int YQ, int XQ, SpawnKind Kind)[] _renderedSpawnFingerprint = [];

    public event Action<double>? ZoomChanged;
    public event Action? AutoCenterDisabled;
    public event Action<SpawnRow>? SpawnClicked;
    public event Action<string>? TrackedHitClicked;

    public MiniMapCanvas()
    {
        _visuals = new VisualCollection(this) { _mapLayer, _overlayLayer };
        ClipToBounds = true;
        Cursor = Cursors.Hand;
    }

    protected override int VisualChildrenCount => _visuals.Count;

    protected override Visual GetVisualChild(int index) => _visuals[index];

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth > 0 && ActualHeight > 0)
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _mapDirty = true;
        _overlayDirty = true;
        RedrawDirtyLayers();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _labelsDirty = true;
        _mapDirty = true;
        _overlayDirty = true;
        RedrawDirtyLayers();
    }

    public void SetMapData(EqMapData? data, bool isLightTheme, string accentColorKey = "Default")
    {
        if (ReferenceEquals(_mapData, data) && _isLightTheme == isLightTheme &&
            string.Equals(_accentColorKey, accentColorKey, StringComparison.OrdinalIgnoreCase))
            return;

        bool zoneChanged = !string.Equals(_mapData?.ZoneFile, data?.ZoneFile, StringComparison.OrdinalIgnoreCase);
        bool packChanged = !string.Equals(_mapData?.PackName, data?.PackName, StringComparison.OrdinalIgnoreCase);
        bool themeChanged = _isLightTheme != isLightTheme;
        _mapData = data;
        _isLightTheme = isLightTheme;
        _accentColorKey = accentColorKey;
        if (zoneChanged)
        {
            if (_hasPlayer && float.IsFinite(_playerX) && float.IsFinite(_playerY))
            {
                _centerMapX = -_playerX;
                _centerMapY = -_playerY;
            }
            else if (data is not null && float.IsFinite(data.MinX) && float.IsFinite(data.MaxX) &&
                     float.IsFinite(data.MinY) && float.IsFinite(data.MaxY))
            {
                _centerMapX = (data.MinX + data.MaxX) * 0.5;
                _centerMapY = (data.MinY + data.MaxY) * 0.5;
            }
            else
            {
                _centerMapX = 0;
                _centerMapY = 0;
            }
        }
        if (zoneChanged || packChanged || themeChanged)
            RebuildLineBuckets();
        if (zoneChanged || packChanged || themeChanged || data is null)
            _cachedMapLabelTexts = [];
        _labelsDirty = true;
        _mapDirty = true;
        _overlayDirty = true;
        RedrawDirtyLayers();
    }

    public void UpdateFrame(
        bool hasPlayer, float playerY, float playerX, double heading,
        IReadOnlyList<SpawnRow> rows, IReadOnlyList<TrackedHit> hits,
        string nameMode, bool showLabels, bool showAllSpawns,
        bool autoCenter, double zoom,
        string labelMode = "smart", double labelFontSize = 10.0)
    {
        bool validPlayer = hasPlayer && float.IsFinite(playerY) && float.IsFinite(playerX);
        double safeHeading = double.IsFinite(heading) ? heading : 0.0;
        double clampedZoom = Math.Clamp(double.IsFinite(zoom) ? zoom : 1.0, 0.2, 20.0);
        double nextCenterX = double.IsFinite(_centerMapX) ? _centerMapX : 0.0;
        double nextCenterY = double.IsFinite(_centerMapY) ? _centerMapY : 0.0;
        if (autoCenter && validPlayer)
        {
            nextCenterX = -playerX;
            nextCenterY = -playerY;
        }
        else if (_mapData is not null && nextCenterX == 0 && nextCenterY == 0 && !validPlayer)
        {
            nextCenterX = (_mapData.MinX + _mapData.MaxX) * 0.5;
            nextCenterY = (_mapData.MinY + _mapData.MaxY) * 0.5;
        }

        double scale = BaseScale * clampedZoom;
        bool mapDirty = _mapDirty ||
                        _renderedShowLabels != showLabels ||
                        double.IsNaN(_renderedZoom) ||
                        Math.Abs(clampedZoom - _renderedZoom) > 1e-4 ||
                        Math.Abs(nextCenterX - _renderedCenterX) * scale >= 0.4 ||
                        Math.Abs(nextCenterY - _renderedCenterY) * scale >= 0.4;

        bool hitsChanged = HitsFingerprintChanged(hits);
        bool spawnsChanged = showAllSpawns && SpawnsFingerprintChanged(rows);

        bool overlayDirty = mapDirty ||
                            _overlayDirty ||
                            _renderedHasPlayer != validPlayer ||
                            (validPlayer && (Math.Abs(playerY - _renderedPlayerY) >= 0.25f ||
                                             Math.Abs(playerX - _renderedPlayerX) >= 0.25f ||
                                             Math.Abs(DirectionMath.HeadingDelta(_renderedHeading, safeHeading)) >= 1.0)) ||
                            !string.Equals(_renderedNameMode, nameMode, StringComparison.Ordinal) ||
                            _renderedShowAllSpawns != showAllSpawns ||
                            !string.Equals(_renderedLabelMode, labelMode, StringComparison.Ordinal) ||
                            Math.Abs(_renderedLabelFontSize - labelFontSize) > 0.05 ||
                            hitsChanged ||
                            spawnsChanged;

        _hasPlayer = validPlayer;
        _playerY = validPlayer ? playerY : 0f;
        _playerX = validPlayer ? playerX : 0f;
        _playerHeading = safeHeading;
        _rows = rows;
        _hits = hits;
        _nameMode = nameMode;
        _showLabels = showLabels;
        _showAllSpawns = showAllSpawns;
        _autoCenter = autoCenter;
        _zoom = clampedZoom;
        _centerMapX = nextCenterX;
        _centerMapY = nextCenterY;
        _labelMode = labelMode;
        _labelFontSize = Math.Clamp(labelFontSize, 8.5, 12.0);

        if (!mapDirty && !overlayDirty)
            return;

        _mapDirty = mapDirty;
        _overlayDirty = overlayDirty;
        RedrawDirtyLayers();
    }

    public void CenterOnPlayer()
    {
        if (_hasPlayer)
        {
            _centerMapX = -_playerX;
            _centerMapY = -_playerY;
            _mapDirty = true;
            _overlayDirty = true;
            RedrawDirtyLayers();
        }
    }

    private double BaseScale
    {
        get
        {
            double w = Math.Max(100, ActualWidth);
            double h = Math.Max(100, ActualHeight);
            if (_mapData is null || _mapData.IsEmpty)
                return Math.Min(w, h) / 1000.0;

            double spanX = Math.Max(100.0, _mapData.MaxX - _mapData.MinX);
            double spanY = Math.Max(100.0, _mapData.MaxY - _mapData.MinY);
            return Math.Min((w - 24) / spanX, (h - 24) / spanY);
        }
    }

    private Point MapToScreen(double mapX, double mapY)
    {
        if (!double.IsFinite(mapX) || !double.IsFinite(mapY) ||
            !double.IsFinite(_centerMapX) || !double.IsFinite(_centerMapY))
            return new Point(ActualWidth * 0.5, ActualHeight * 0.5);

        double s = BaseScale * _zoom;
        double sx = ActualWidth * 0.5 + (mapX - _centerMapX) * s;
        double sy = ActualHeight * 0.5 + (mapY - _centerMapY) * s;
        return new Point(sx, sy);
    }

    private (double MapX, double MapY) ScreenToMap(Point pt)
    {
        double s = BaseScale * _zoom;
        if (s <= 1e-6) return (_centerMapX, _centerMapY);
        return (_centerMapX + (pt.X - ActualWidth * 0.5) / s,
                _centerMapY + (pt.Y - ActualHeight * 0.5) / s);
    }

    /// <summary>
    /// Converts EverQuest 0..512 heading (0 = +Y North, 128 = +X West) to screen unit vector
    /// where +screenX = -locX (East) and +screenY = -locY (South).
    /// </summary>
    public static (double Dx, double Dy) HeadingToScreenVector(double heading)
    {
        double safeHeading = double.IsFinite(heading) ? heading : 0.0;
        double rad = safeHeading * (Math.PI / 256.0);
        return (-Math.Sin(rad), -Math.Cos(rad));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Point pos = e.GetPosition(this);
        var (mx, my) = ScreenToMap(pos);

        double factor = e.Delta > 0 ? 1.2 : 1.0 / 1.2;
        double nextZoom = Math.Clamp(_zoom * factor, 0.2, 20.0);
        if (Math.Abs(nextZoom - _zoom) < 0.001) return;

        _zoom = nextZoom;
        if (!_autoCenter)
        {
            double s = BaseScale * _zoom;
            if (s > 1e-6)
            {
                _centerMapX = mx - (pos.X - ActualWidth * 0.5) / s;
                _centerMapY = my - (pos.Y - ActualHeight * 0.5) / s;
            }
        }

        ZoomChanged?.Invoke(_zoom);
        _mapDirty = true;
        _overlayDirty = true;
        RedrawDirtyLayers();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2)
        {
            CenterOnPlayer();
            e.Handled = true;
            return;
        }

        _dragStart = e.GetPosition(this);
        _dragStartCenterX = _centerMapX;
        _dragStartCenterY = _centerMapY;
        _didDrag = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStart is not Point start || e.LeftButton != MouseButtonState.Pressed)
        {
            UpdateHoverAt(e.GetPosition(this));
            return;
        }

        Point cur = e.GetPosition(this);
        double dx = cur.X - start.X;
        double dy = cur.Y - start.Y;
        if (!_didDrag && Math.Abs(dx) + Math.Abs(dy) < 4)
            return;

        _hoveredSpawnId = null;
        _hoverPoint = null;
        _didDrag = true;
        Cursor = Cursors.SizeAll;
        if (_autoCenter)
        {
            _autoCenter = false;
            AutoCenterDisabled?.Invoke();
        }

        double s = BaseScale * _zoom;
        if (s > 1e-6)
        {
            _centerMapX = _dragStartCenterX - dx / s;
            _centerMapY = _dragStartCenterY - dy / s;
            _mapDirty = true;
            _overlayDirty = true;
            RedrawDirtyLayers();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredSpawnId is not null)
        {
            _hoveredSpawnId = null;
            _hoverPoint = null;
            _overlayDirty = true;
            RedrawDirtyLayers();
        }
    }

    private void UpdateHoverAt(Point pt)
    {
        uint? bestId = null;
        double bestDistSq = 11.0 * 11.0;
        double s = BaseScale * _zoom;
        double halfW = ActualWidth * 0.5;
        double halfH = ActualHeight * 0.5;

        foreach (var hit in _hits)
        {
            double sx = halfW + (-hit.X - _centerMapX) * s;
            double sy = halfH + (-hit.Y - _centerMapY) * s;
            double dSq = (sx - pt.X) * (sx - pt.X) + (sy - pt.Y) * (sy - pt.Y);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestId = hit.SpawnId;
            }
        }

        if (bestId is null && _showAllSpawns)
        {
            foreach (var row in _rows)
            {
                double sx = halfW + (-row.X - _centerMapX) * s;
                double sy = halfH + (-row.Y - _centerMapY) * s;
                double dSq = (sx - pt.X) * (sx - pt.X) + (sy - pt.Y) * (sy - pt.Y);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestId = row.SpawnId;
                }
            }
        }

        if (bestId != _hoveredSpawnId)
        {
            _hoveredSpawnId = bestId;
            _hoverPoint = bestId is not null ? pt : null;
            _overlayDirty = true;
            RedrawDirtyLayers();
        }
        else if (bestId is not null)
        {
            _hoverPoint = pt;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
            ReleaseMouseCapture();

        bool wasClick = !_didDrag && _dragStart is not null;
        _dragStart = null;
        _didDrag = false;
        Cursor = Cursors.Hand;

        if (!wasClick) return;

        Point click = e.GetPosition(this);
        const double hitRadiusSq = 12 * 12;

        TrackedHit? nearestHit = null;
        double bestHitDistSq = hitRadiusSq;
        foreach (var hit in _hits)
        {
            Point pt = MapToScreen(-hit.X, -hit.Y);
            double dSq = (pt.X - click.X) * (pt.X - click.X) + (pt.Y - click.Y) * (pt.Y - click.Y);
            if (dSq < bestHitDistSq)
            {
                bestHitDistSq = dSq;
                nearestHit = hit;
            }
        }
        if (nearestHit is not null)
        {
            SpawnRow? matchingRow = null;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].SpawnId == nearestHit.SpawnId)
                {
                    matchingRow = _rows[i];
                    break;
                }
            }
            if (matchingRow is not null)
                SpawnClicked?.Invoke(matchingRow);
            else
                TrackedHitClicked?.Invoke(nearestHit.MatchedEntryKey);
            return;
        }

        if (!_showAllSpawns) return;

        SpawnRow? nearest = null;
        double bestDistSq = hitRadiusSq;

        foreach (var row in _rows)
        {
            Point pt = MapToScreen(-row.X, -row.Y);
            double dSq = (pt.X - click.X) * (pt.X - click.X) + (pt.Y - click.Y) * (pt.Y - click.Y);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                nearest = row;
            }
        }

        if (nearest is not null)
            SpawnClicked?.Invoke(nearest);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragStart = null;
        _didDrag = false;
        Cursor = Cursors.Hand;
    }

    private void RedrawDirtyLayers()
    {
        if (ActualWidth <= 4 || ActualHeight <= 4)
            return;

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        EnsurePaletteResources();

        if (_mapDirty)
        {
            RedrawMapLayer(dpi);
            _mapDirty = false;
            _renderedZoom = _zoom;
            _renderedCenterX = _centerMapX;
            _renderedCenterY = _centerMapY;
            _renderedShowLabels = _showLabels;
        }

        if (_overlayDirty)
        {
            RedrawOverlayLayer(dpi);
            _overlayDirty = false;
            _renderedHasPlayer = _hasPlayer;
            _renderedPlayerY = _playerY;
            _renderedPlayerX = _playerX;
            _renderedHeading = _playerHeading;
            _renderedNameMode = _nameMode;
            _renderedShowAllSpawns = _showAllSpawns;
            _renderedLabelMode = _labelMode;
            _renderedLabelFontSize = _labelFontSize;
            CaptureFingerprints();
        }
    }

    private void RedrawMapLayer(double dpi)
    {
        using var dc = _mapLayer.RenderOpen();
        double s = BaseScale * _zoom;
        double halfW = ActualWidth * 0.5;
        double halfH = ActualHeight * 0.5;

        if (_lineBuckets.Count > 0)
        {
            if (_scaledPens.Count != _lineBuckets.Count || Math.Abs(s - _cachedPenScale) > 1e-4)
            {
                _scaledPens.Clear();
                double strokeW = Math.Max(1e-4, 1.15 / Math.Max(0.005, s));
                foreach (var (brush, _) in _lineBuckets)
                {
                    var pen = new Pen(brush, strokeW);
                    pen.Freeze();
                    _scaledPens.Add(pen);
                }
                _cachedPenScale = s;
            }

            var matrix = new MatrixTransform(
                s, 0, 0, s,
                halfW - _centerMapX * s,
                halfH - _centerMapY * s);
            matrix.Freeze();
            dc.PushTransform(matrix);
            for (int i = 0; i < _lineBuckets.Count; i++)
                dc.DrawGeometry(null, _scaledPens[i], _lineBuckets[i].Geo);
            dc.Pop();
        }

        if (_showLabels && _mapData is not null && _mapData.Labels.Count > 0)
        {
            var labels = _mapData.Labels;
            if (_labelsDirty || Math.Abs(dpi - _cachedLabelDpi) > 1e-3 || _cachedMapLabelTexts.Length != labels.Count)
            {
                _cachedMapLabelTexts = new FormattedText?[labels.Count];
                _cachedLabelDpi = dpi;
                _labelsDirty = false;
            }

            for (int i = 0; i < labels.Count; i++)
            {
                var lbl = labels[i];
                double sx = halfW + (lbl.X - _centerMapX) * s;
                double sy = halfH + (lbl.Y - _centerMapY) * s;
                if (sx < -40 || sx > ActualWidth + 40 || sy < -20 || sy > ActualHeight + 20)
                    continue;
                var ft = _cachedMapLabelTexts[i] ??= new FormattedText(
                    lbl.Text,
                    CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    LabelFace,
                    9.5,
                    _labelBrush,
                    dpi);
                dc.DrawText(ft, new Point(sx + 3, sy - 6));
            }
        }
    }

    private void RedrawOverlayLayer(double dpi)
    {
        using var dc = _overlayLayer.RenderOpen();
        double s = BaseScale * _zoom;
        double halfW = ActualWidth * 0.5;
        double halfH = ActualHeight * 0.5;
        bool validCenter = double.IsFinite(_centerMapX) && double.IsFinite(_centerMapY);

        Point FastMapToScreen(double mapX, double mapY) =>
            validCenter && double.IsFinite(mapX) && double.IsFinite(mapY)
                ? new Point(halfW + (mapX - _centerMapX) * s, halfH + (mapY - _centerMapY) * s)
                : new Point(halfW, halfH);

        if (_showAllSpawns && _rows.Count > 0)
        {
            foreach (var row in _rows)
            {
                Point pt = FastMapToScreen(-row.X, -row.Y);
                if (pt.X < -8 || pt.X > ActualWidth + 8 || pt.Y < -8 || pt.Y > ActualHeight + 8)
                    continue;
                var b = row.Kind switch
                {
                    SpawnKind.Mob => _mobBrush,
                    SpawnKind.Player => _playerBrush,
                    _ => _petBrush,
                };
                dc.DrawEllipse(b, null, pt, 2.5, 2.5);
            }
        }

        Point playerPt = default;
        if (_hasPlayer)
        {
            playerPt = FastMapToScreen(-_playerX, -_playerY);
            var (dx, dy) = HeadingToScreenVector(_playerHeading);
            var arrowXform = new MatrixTransform(new Matrix(-dy, dx, -dx, -dy, playerPt.X, playerPt.Y));
            arrowXform.Freeze();
            dc.PushTransform(arrowXform);
            dc.DrawGeometry(_goodBrush, _playerPen, UnitArrowGeo);
            dc.Pop();
        }

        if (_hits.Count > 0)
        {
            if (Math.Abs(dpi - _cachedHitLabelDpi) > 1e-3 || _pillTextCache.Count > 512)
            {
                _pillTextCache.Clear();
                _cachedHitLabelDpi = dpi;
            }

            double effectiveFont = _labelMode == "compact_all"
                ? Math.Max(8.5, _labelFontSize - 1.5)
                : _labelFontSize;

            _markersScratch.Clear();
            if (_markersScratch.Capacity < _hits.Count)
                _markersScratch.Capacity = _hits.Count;

            for (int i = 0; i < _hits.Count; i++)
            {
                var hit = _hits[i];
                Point pt = FastMapToScreen(-hit.X, -hit.Y);
                if (i == 0 && _hasPlayer)
                    dc.DrawLine(_leaderPen, playerPt, pt);

                bool isAnnotated = IsHitAnnotated(hit);
                dc.DrawEllipse(_haloBrush, _ringPen, pt, i == 0 ? 8 : (isAnnotated ? 7 : 5.5), i == 0 ? 8 : (isAnnotated ? 7 : 5.5));
                dc.DrawEllipse(i == 0 ? _accentBrush : _dangerBrush, null, pt, i == 0 ? 4.0 : 3.5, i == 0 ? 4.0 : 3.5);

                string name = hit.Label(_nameMode);
                _markersScratch.Add(new MiniMapHitMarker(
                    hit.SpawnId,
                    pt.X,
                    pt.Y,
                    name,
                    NameMatcher.FoldName(name),
                    hit.Distance,
                    i == 0,
                    i == 0 ? 0 : (isAnnotated ? 1 : 2),
                    0,
                    0));
            }

            _framePillTexts.Clear();
            var layout = MiniMapLabelLayout.Compute(
                _markersScratch,
                ActualWidth,
                ActualHeight,
                _labelMode,
                (label, count, dist) =>
                {
                    string pillText = count > 1 ? $"{label} ×{count} · {dist:F0}" : $"{label} · {dist:F0}";
                    var ft = GetOrCreatePillText(pillText, effectiveFont, dpi);
                    _framePillTexts[pillText] = ft;
                    return (pillText, ft.Width, ft.Height);
                });

            foreach (var placed in layout.PlacedLabels)
            {
                var ft = _framePillTexts.TryGetValue(placed.PillText, out var cachedFt)
                    ? cachedFt
                    : GetOrCreatePillText(placed.PillText, effectiveFont, dpi);
                var r = new Rect(placed.PillRect.X, placed.PillRect.Y, placed.PillRect.Width, placed.PillRect.Height);
                dc.DrawRoundedRectangle(_pillBgBrush, _ringPen, r, 3, 3);
                dc.DrawText(ft, new Point(r.X + 4, r.Y + 1));
            }
        }
        else if (_pillTextCache.Count > 0)
        {
            _pillTextCache.Clear();
        }

        if (_hoveredSpawnId is uint hoveredId)
            DrawHoverPeek(dc, hoveredId, dpi);
    }

    private FormattedText GetOrCreatePillText(string text, double fontSize, double dpi)
    {
        if (_pillTextCache.TryGetValue(text, out var cached) && Math.Abs(cached.FontSize - fontSize) < 0.05)
            return cached.Text;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, BoldFace, fontSize, _textBrush, dpi);
        _pillTextCache[text] = (fontSize, ft);
        return ft;
    }

    private void DrawHoverPeek(DrawingContext dc, uint hoveredId, double dpi)
    {
        TrackedHit? hit = null;
        for (int i = 0; i < _hits.Count; i++)
        {
            if (_hits[i].SpawnId == hoveredId)
            {
                hit = _hits[i];
                break;
            }
        }

        string title;
        string? sub = null;
        Point anchor;

        if (hit is not null)
        {
            anchor = MapToScreen(-hit.X, -hit.Y);
            string lv = hit.Level > 0 ? $"Lv{hit.Level} " : string.Empty;
            title = $"{lv}{hit.Label(_nameMode)} · {hit.Distance:F0}";
            string note = TrackEntry.FormatNoteSummary(hit.Annotations, 2);
            if (!string.IsNullOrEmpty(note)) sub = note;
        }
        else
        {
            SpawnRow? row = null;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].SpawnId == hoveredId)
                {
                    row = _rows[i];
                    break;
                }
            }
            if (row is null)
            {
                _hoveredSpawnId = null;
                _hoverPoint = null;
                return;
            }
            anchor = MapToScreen(-row.X, -row.Y);
            string lv = row.Level > 0 ? $"Lv{row.Level} " : string.Empty;
            title = $"{lv}{row.Label(_nameMode)} · {row.Distance:F0}";
        }

        if (_hoverPoint is Point hp)
        {
            double dx = anchor.X - hp.X;
            double dy = anchor.Y - hp.Y;
            if (dx * dx + dy * dy > 18.0 * 18.0)
            {
                _hoveredSpawnId = null;
                _hoverPoint = null;
                return;
            }
        }

        FormattedText ftTitle;
        FormattedText? ftSub;
        if (_cachedHoverText is { } cached &&
            string.Equals(cached.Title, title, StringComparison.Ordinal) &&
            string.Equals(cached.Sub, sub, StringComparison.Ordinal) &&
            Math.Abs(cached.Dpi - dpi) <= 1e-3)
        {
            ftTitle = cached.FtTitle;
            ftSub = cached.FtSub;
        }
        else
        {
            ftTitle = new FormattedText(title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, BoldFace, 10.5, _textBrush, dpi);
            ftSub = string.IsNullOrEmpty(sub)
                ? null
                : new FormattedText(sub, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFace, 9.5, _accentBrush, dpi)
                {
                    MaxTextWidth = 220,
                    MaxLineCount = 2,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
            _cachedHoverText = (title, sub, dpi, ftTitle, ftSub);
        }

        double ax = double.IsFinite(anchor.X) ? anchor.X : ActualWidth * 0.5;
        double ay = double.IsFinite(anchor.Y) ? anchor.Y : ActualHeight * 0.5;
        double boxW = Math.Max(ftTitle.Width, ftSub?.Width ?? 0) + 12;
        double boxH = ftTitle.Height + (ftSub is not null ? ftSub.Height + 3 : 0) + 6;
        double px = Math.Clamp(ax + 10, 2, Math.Max(2, ActualWidth - boxW - 2));
        double py = Math.Clamp(ay - boxH - 6, 2, Math.Max(2, ActualHeight - boxH - 2));

        dc.DrawRoundedRectangle(_pillBgBrush, _ringPen, new Rect(px, py, boxW, boxH), 4, 4);
        dc.DrawText(ftTitle, new Point(px + 6, py + 3));
        if (ftSub is not null)
            dc.DrawText(ftSub, new Point(px + 6, py + 4 + ftTitle.Height));
    }

    private void EnsurePaletteResources()
    {
        if (_cachedPaletteIsLight == _isLightTheme &&
            string.Equals(_cachedPaletteAccent, _accentColorKey, StringComparison.OrdinalIgnoreCase))
            return;

        _cachedPaletteIsLight = _isLightTheme;
        _cachedPaletteAccent = _accentColorKey;
        _labelsDirty = true;
        _pillTextCache.Clear();
        _cachedHoverText = null;

        var lbl = new SolidColorBrush(_isLightTheme
            ? Color.FromArgb(185, 30, 41, 59)
            : Color.FromArgb(180, 148, 163, 184));
        lbl.Freeze();
        _labelBrush = lbl;

        _mobBrush = UiHelpers.TryBrush("MobDotBrush", Colors.IndianRed);
        _playerBrush = UiHelpers.TryBrush("PlayerDotBrush", Colors.CornflowerBlue);
        _petBrush = UiHelpers.TryBrush("PetDotBrush", Colors.MediumSeaGreen);
        _goodBrush = UiHelpers.TryBrush("GoodBrush", Colors.LimeGreen);
        _accentBrush = UiHelpers.TryBrush("AccentBrush", Colors.Gold);
        _dangerBrush = UiHelpers.TryBrush("DangerBrush", Colors.IndianRed);
        _textBrush = UiHelpers.TryBrush("TextPrimaryBrush", Colors.White);

        var pillBg = new SolidColorBrush(_isLightTheme
            ? Color.FromArgb(225, 255, 255, 255)
            : Color.FromArgb(215, 15, 19, 28));
        pillBg.Freeze();
        _pillBgBrush = pillBg;

        Color haloColor = _accentBrush is SolidColorBrush scb
            ? Color.FromArgb(55, scb.Color.R, scb.Color.G, scb.Color.B)
            : Color.FromArgb(55, 240, 184, 73);
        var halo = new SolidColorBrush(haloColor);
        halo.Freeze();
        _haloBrush = halo;

        var pPen = new Pen(Brushes.White, 1.0);
        pPen.Freeze();
        _playerPen = pPen;

        var rPen = new Pen(_accentBrush, 1.6);
        rPen.Freeze();
        _ringPen = rPen;

        var lPen = new Pen(_accentBrush, 1.1) { DashStyle = new DashStyle([4, 3], 0) };
        lPen.Freeze();
        _leaderPen = lPen;
    }

    private static StreamGeometry CreateUnitArrowGeometry()
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(0, -10), true, true);
            ctx.LineTo(new Point(-5, 4), true, false);
            ctx.LineTo(new Point(0, 0), true, false);
            ctx.LineTo(new Point(5, 4), true, false);
        }
        geo.Freeze();
        return geo;
    }

    private static bool IsHitAnnotated(TrackedHit hit)
    {
        if (hit.Annotations is not { Count: > 0 } anns) return false;
        for (int i = 0; i < anns.Count; i++)
        {
            if (anns[i].Kind != TrackAnnotationKind.Manual)
                return true;
        }
        return false;
    }

    private static int SafeRoundInt(double value) =>
        double.IsFinite(value) ? (int)Math.Clamp(Math.Round(value), int.MinValue + 1, int.MaxValue - 1) : int.MinValue;

    private bool HitsFingerprintChanged(IReadOnlyList<TrackedHit> hits)
    {
        if (hits.Count != _renderedHitFingerprint.Length)
            return true;
        for (int i = 0; i < hits.Count; i++)
        {
            var h = hits[i];
            var prev = _renderedHitFingerprint[i];
            if (h.SpawnId != prev.Id ||
                SafeRoundInt(h.Y * 4.0) != prev.YQ ||
                SafeRoundInt(h.X * 4.0) != prev.XQ ||
                SafeRoundInt(h.Distance) != prev.DistInt ||
                IsHitAnnotated(h) != prev.IsAnnotated)
            {
                return true;
            }
        }
        return false;
    }

    private bool SpawnsFingerprintChanged(IReadOnlyList<SpawnRow> rows)
    {
        if (rows.Count != _renderedSpawnFingerprint.Length)
            return true;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var prev = _renderedSpawnFingerprint[i];
            if (r.SpawnId != prev.Id ||
                SafeRoundInt(r.Y) != prev.YQ ||
                SafeRoundInt(r.X) != prev.XQ ||
                r.Kind != prev.Kind)
            {
                return true;
            }
        }
        return false;
    }

    private void CaptureFingerprints()
    {
        if (_hits.Count == 0)
        {
            _renderedHitFingerprint = [];
        }
        else
        {
            var arr = _renderedHitFingerprint.Length == _hits.Count
                ? _renderedHitFingerprint
                : new (uint, int, int, int, bool)[_hits.Count];
            for (int i = 0; i < _hits.Count; i++)
            {
                var h = _hits[i];
                arr[i] = (h.SpawnId, SafeRoundInt(h.Y * 4.0), SafeRoundInt(h.X * 4.0), SafeRoundInt(h.Distance), IsHitAnnotated(h));
            }
            _renderedHitFingerprint = arr;
        }

        if (!_showAllSpawns || _rows.Count == 0)
        {
            _renderedSpawnFingerprint = [];
        }
        else
        {
            var arr = _renderedSpawnFingerprint.Length == _rows.Count
                ? _renderedSpawnFingerprint
                : new (uint, int, int, SpawnKind)[_rows.Count];
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                arr[i] = (r.SpawnId, SafeRoundInt(r.Y), SafeRoundInt(r.X), r.Kind);
            }
            _renderedSpawnFingerprint = arr;
        }
    }

    private void RebuildLineBuckets()
    {
        _lineBuckets.Clear();
        _scaledPens.Clear();
        _cachedPenScale = double.NaN;
        if (_mapData is null || _mapData.Lines.Count == 0)
            return;

        var grouped = new Dictionary<uint, StreamGeometryContext>();
        var geos = new Dictionary<uint, StreamGeometry>();

        try
        {
            foreach (var l in _mapData.Lines)
            {
                var (r, g, b) = NormalizeLineColor(l.R, l.G, l.B, _isLightTheme);
                uint key = ((uint)r << 16) | ((uint)g << 8) | b;
                if (!grouped.TryGetValue(key, out var ctx))
                {
                    var geo = new StreamGeometry();
                    geos[key] = geo;
                    ctx = geo.Open();
                    grouped[key] = ctx;
                }
                ctx.BeginFigure(new Point(l.X1, l.Y1), false, false);
                ctx.LineTo(new Point(l.X2, l.Y2), true, false);
            }

            foreach (var (key, ctx) in grouped)
            {
                ctx.Close();
                var geo = geos[key];
                geo.Freeze();
                byte r = (byte)((key >> 16) & 0xFF);
                byte g = (byte)((key >> 8) & 0xFF);
                byte b = (byte)(key & 0xFF);
                var brush = new SolidColorBrush(Color.FromArgb(200, r, g, b));
                brush.Freeze();
                _lineBuckets.Add((brush, geo));
            }
            grouped.Clear();
        }
        finally
        {
            foreach (var ctx in grouped.Values)
            {
                try { ctx.Close(); }
                catch { }
            }
        }
    }

    private static (byte R, byte G, byte B) NormalizeLineColor(byte r, byte g, byte b, bool isLight)
    {
        int lum = (r * 299 + g * 587 + b * 114) / 1000;
        if (isLight && lum > 175)
            return ((byte)(r * 0.45), (byte)(g * 0.45), (byte)(b * 0.45));
        if (!isLight && lum < 65)
            return ((byte)Math.Min(255, r + 130), (byte)Math.Min(255, g + 130), (byte)Math.Min(255, b + 130));
        return (r, g, b);
    }
}
