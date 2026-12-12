using System.Diagnostics;

namespace EQLTracker.App.Platform;

public static class ElevationHelper
{
    public static bool TryRelaunchAsAdmin()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas",
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
