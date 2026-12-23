using System.IO;
using System.Windows;
using EQLTracker.Core.Config;

namespace EQLTracker.App;

public static class Program
{
    private static readonly object LogLock = new();

    [STAThread]
    public static int Main(string[] args)
    {
        bool smokeTest = args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        try
        {
            var app = new App { SmokeTestMode = smokeTest };
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception ex)
        {
            HandleFatalException(ex, smokeTest);
            return 1;
        }
    }

    internal static void HandleFatalException(Exception ex, bool smokeTest)
    {
        string logPath = WriteErrorLog(ex);
        if (smokeTest)
        {
            Console.Error.WriteLine(ex.ToString());
            Environment.Exit(1);
            return;
        }

        try
        {
            MessageBox.Show(
                $"EQL Tracker encountered an unhandled error / EQL Tracker 发生未处理异常:\n{ex.Message}\n\nLog saved to / 详细日志已保存至:\n{logPath}",
                "EQL Tracker Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // Ignore if UI cannot be shown
        }
    }

    internal static string WriteErrorLog(Exception ex)
    {
        const long maxLogBytes = 1024 * 1024;
        string logPath = FileStorage.GetDefaultPath("error.log");
        try
        {
            lock (LogLock)
            {
                string? dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                if (File.Exists(logPath) && new FileInfo(logPath).Length > maxLogBytes)
                {
                    string prevPath = logPath + ".1";
                    File.Move(logPath, prevPath, overwrite: true);
                }
                File.AppendAllText(
                    logPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n{new string('-', 60)}\n");
            }
        }
        catch
        {
            // Best effort logging
        }
        return logPath;
    }
}
