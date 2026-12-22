using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EQLTracker.App.UI.Themes;
using EQLTracker.Core.Data;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Tracking;

namespace EQLTracker.App.UI.Controls;

public static class WikiLauncher
{
    public static void OpenTitle(string? titleOrSearch)
    {
        if (string.IsNullOrWhiteSpace(titleOrSearch)) return;
        string url = EqlWikiClient.BuildWikiUrl(titleOrSearch);
        OpenUrl(url);
    }

    public static void OpenUrl(string? url)
    {
        if (!EqlWikiClient.IsAllowedWikiUrl(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors on systems without a default browser
        }
    }
}

/// <summary>
/// Non-activating rich hover card popup for NPCs and Items.
/// Displays cached Wiki/BiS details near the pointer, with clickable Wiki links and on-demand single-entry fetch.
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
    private bool _pointerInsideCard;
    private bool _disposed;

    private sealed record PendingRequest(
        FrameworkElement Anchor,
        string EntityName,
        string? WikiTitle,
        bool IsItem,
        IReadOnlyList<TrackAnnotation>? ActiveAnnotations,
        string? ZoneName);

    public WikiHoverCardService(GameDataCacheStore cacheStore, GameDataSyncService syncService)
    {
        _cacheStore = cacheStore;
        _syncService = syncService;

        _contentStack = new StackPanel { MaxWidth = 320 };
        _cardBorder = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 9, 11, 9),
            Child = _contentStack,
            SnapsToDevicePixels = true,
        };
        _popup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.MousePoint,
            HorizontalOffset = 14,
            VerticalOffset = 14,
            StaysOpen = true,
            Focusable = false,
            Child = _cardBorder,
        };

        _openTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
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
                _popup.IsOpen = false;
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

    public void ScheduleNpcHover(
        FrameworkElement anchor,
        string npcName,
        string? wikiTitle = null,
        IReadOnlyList<TrackAnnotation>? activeAnnotations = null,
        string? zoneName = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(npcName)) return;
        _closeTimer.Stop();
        _pending = new PendingRequest(anchor, npcName.Trim(), wikiTitle, false, activeAnnotations, zoneName);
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
        _pending = new PendingRequest(anchor, itemName.Trim(), wikiTitle, true, null, zoneName);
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
        _pointerInsideCard = false;
        _popup.IsOpen = false;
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
        if (!req.Anchor.IsVisible) return;

        PopulateCard(req);
        _popup.PlacementTarget = req.Anchor;
        _popup.IsOpen = true;
    }

    private void PopulateCard(PendingRequest req)
    {
        _cardBorder.Background = UiHelpers.TryBrush("CardElevatedBrush", Color.FromRgb(27, 33, 46));
        _cardBorder.BorderBrush = UiHelpers.TryBrush("BorderBrush", Colors.Gray);

        var accent = UiHelpers.TryBrush("AccentBrush", Colors.Gold);
        var primary = UiHelpers.TryBrush("TextPrimaryBrush", Colors.White);
        var secondary = UiHelpers.TryBrush("TextSecondaryBrush", Colors.LightGray);
        var muted = UiHelpers.TryBrush("TextMutedBrush", Colors.Gray);
        var softAccent = UiHelpers.TryBrush("AccentSoftBrush", Color.FromArgb(40, 240, 184, 73));
        var good = UiHelpers.TryBrush("GoodBrush", Colors.LimeGreen);

        _contentStack.Children.Clear();
        string lang = _language;
        string titleForWiki = !string.IsNullOrWhiteSpace(req.WikiTitle) ? req.WikiTitle! : req.EntityName;

        WikiEntitySummary? summary = req.IsItem
            ? _cacheStore.FindItem(req.EntityName) ?? (!string.IsNullOrEmpty(req.WikiTitle) ? _cacheStore.FindItem(req.WikiTitle) : null)
            : _cacheStore.FindNpc(req.EntityName) ?? (!string.IsNullOrEmpty(req.WikiTitle) ? _cacheStore.FindNpc(req.WikiTitle) : null);

        // Header row: Entity Name + Wiki link button
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };
        var wikiBtn = CreateSmallButton(Strings.Get("WikiOpenBtn", lang), accent, softAccent, () =>
        {
            WikiLauncher.OpenUrl(summary?.WikiUrl ?? EqlWikiClient.BuildWikiUrl(titleForWiki));
        });
        DockPanel.SetDock(wikiBtn, Dock.Right);
        header.Children.Add(wikiBtn);

        header.Children.Add(new TextBlock
        {
            Text = summary?.Title ?? req.EntityName,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = accent,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        _contentStack.Children.Add(header);

        // Active tracking annotations (for NPCs)
        if (req.ActiveAnnotations is { Count: > 0 })
        {
            foreach (var ann in req.ActiveAnnotations)
            {
                if (ann.Kind == TrackAnnotationKind.Manual) continue;
                string line = string.IsNullOrWhiteSpace(ann.Tag) ? ann.Summary : $"[{ann.Tag}] {ann.Summary}";
                _contentStack.Children.Add(new TextBlock
                {
                    Text = line,
                    FontSize = 11,
                    Foreground = good,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 2),
                });
            }
        }

        if (summary is not null)
        {
            if (!req.IsItem && (!string.IsNullOrEmpty(summary.LevelText) || !string.IsNullOrEmpty(summary.HpText)))
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", new[] { summary.LevelText, summary.HpText }.Where(s => !string.IsNullOrEmpty(s))),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = primary,
                    Margin = new Thickness(0, 1, 0, 2),
                });
            }

            foreach (string line in summary.SummaryLines.Take(8))
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = line,
                    FontSize = 11,
                    Foreground = secondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 0),
                });
            }

            if (summary.NotableDrops.Count > 0)
            {
                _contentStack.Children.Add(new TextBlock
                {
                    Text = req.IsItem ? Strings.Get("HoverDropsFrom", lang) : Strings.Get("HoverNotableDrops", lang),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = muted,
                    Margin = new Thickness(0, 5, 0, 2),
                });

                var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (string d in summary.NotableDrops.Take(6))
                {
                    var chip = new Button
                    {
                        Content = d,
                        FontSize = 10.5,
                        Padding = new Thickness(5, 1, 5, 1),
                        Margin = new Thickness(0, 0, 4, 3),
                        Cursor = Cursors.Hand,
                        Background = softAccent,
                        Foreground = primary,
                        BorderThickness = new Thickness(0),
                    };
                    chip.Click += (_, _) => WikiLauncher.OpenTitle(d);
                    wrap.Children.Add(chip);
                }
                _contentStack.Children.Add(wrap);
            }
        }
        else
        {
            _contentStack.Children.Add(new TextBlock
            {
                Text = Strings.Get("HoverNotCached", lang),
                FontSize = 11,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 6),
            });

            var fetchBtn = CreateSmallButton(Strings.Get("HoverFetchNow", lang), primary, softAccent, async () =>
            {
                try
                {
                    var fetched = await _syncService.FetchSingleEntityAsync(titleForWiki, req.IsItem, CancellationToken.None);
                    if (fetched is not null && !_disposed && _popup.IsOpen)
                    {
                        _cardBorder.Dispatcher.Invoke(() => PopulateCard(req));
                    }
                }
                catch { }
            });
            fetchBtn.HorizontalAlignment = HorizontalAlignment.Left;
            _contentStack.Children.Add(fetchBtn);
        }
    }

    private static Button CreateSmallButton(string text, Brush fg, Brush bg, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = fg,
            Background = bg,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(7, 2, 7, 2),
            Cursor = Cursors.Hand,
            Focusable = false,
        };
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return btn;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _openTimer.Stop();
        _closeTimer.Stop();
        _popup.IsOpen = false;
    }
}
