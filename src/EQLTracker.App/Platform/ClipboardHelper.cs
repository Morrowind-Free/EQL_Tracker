using System.Runtime.InteropServices;
using System.Windows;

namespace EQLTracker.App.Platform;

public static class ClipboardHelper
{
    /// <summary>
    /// Writes text to the Windows clipboard, retrying briefly if another process holds a transient lock.
    /// </summary>
    public static bool TrySetText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) return false;

        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (ExternalException)
            {
                if (attempt < 3)
                    Thread.Sleep(10);
            }
        }
        return false;
    }
}
