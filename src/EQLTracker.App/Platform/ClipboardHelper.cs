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
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, false);
                return true;
            }
            catch
            {
                Thread.Sleep(15);
            }
        }
        return false;
    }
}
