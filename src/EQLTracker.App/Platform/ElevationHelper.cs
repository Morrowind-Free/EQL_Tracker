using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace EQLTracker.App.Platform;

public static class ElevationHelper
{
    public static bool TryRelaunchAsAdmin()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
            UseShellExecute = true,
            Verb = "runas",
        };

        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string? entryDll = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(entryDll) || !File.Exists(entryDll))
                return false;
            psi.Arguments = $"\"{entryDll}\"";
            psi.WorkingDirectory = Path.GetDirectoryName(entryDll) ?? psi.WorkingDirectory;
        }

        try
        {
            using var proc = Process.Start(psi);
            return proc is not null;
        }
        catch
        {
            return false;
        }
    }
}
