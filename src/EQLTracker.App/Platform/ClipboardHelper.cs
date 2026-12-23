using System.Runtime.InteropServices;
using System.Windows;

namespace EQLTracker.App.Platform;

public static class ClipboardHelper
{
    /// <summary>
    /// Writes text to the Windows clipboard without multiplying WPF's internal retry loop.
    /// </summary>
    public static bool TrySetText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) return false;

        try
        {
            Clipboard.SetDataObject(text, copy: true);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }
}
