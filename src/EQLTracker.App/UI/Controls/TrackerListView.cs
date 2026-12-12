using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace EQLTracker.App.UI.Controls;

/// <summary>
/// ListView with a lightweight FrameworkElementAutomationPeer so rapid 4 Hz updates
/// never hit WPF's ItemsControlAutomationPeer WeakDictionary KeyNotFoundException bug.
/// </summary>
public sealed class TrackerListView : ListView
{
    protected override AutomationPeer OnCreateAutomationPeer() =>
        new FrameworkElementAutomationPeer(this);
}

/// <summary>
/// ItemsControl with a lightweight FrameworkElementAutomationPeer for rapid live updates.
/// </summary>
public sealed class TrackerItemsControl : ItemsControl
{
    protected override AutomationPeer OnCreateAutomationPeer() =>
        new FrameworkElementAutomationPeer(this);
}
