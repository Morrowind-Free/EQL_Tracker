using System.Windows;
using System.Windows.Threading;
using EQLTracker.App.UI.Themes;
using EQLTracker.Core.Config;

namespace EQLTracker.App;

public partial class App : Application
{
    private int _handlingFatal;

    public bool SmokeTestMode { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        base.OnStartup(e);

        var store = new SettingsStore();
        var settings = store.Load();
        ThemeManager.Apply(settings.Theme, settings.BackgroundOpacity, settings.AccentColor);

        var window = new MainWindow(store, settings, SmokeTestMode);
        MainWindow = window;

        if (SmokeTestMode)
        {
            // Verify Dark + Light theme & Accent swap, MainWindow, MiniMapWindow, SettingsWindow, and GuideWindow layout pass
            ThemeManager.Apply("Light", settings.BackgroundOpacity, "Sky");
            ThemeManager.Apply("Dark", settings.BackgroundOpacity, "Emerald");
            ThemeManager.Apply("Dark", settings.BackgroundOpacity, settings.AccentColor);
            window.Show();
            window.UpdateLayout();

            var miniMap = new UI.Map.MiniMapWindow(settings);
            miniMap.Show();
            miniMap.UpdateLayout();
            miniMap.ForceClose();

            window.RunSmokeTestChildWindows();

            window.Close();
            Shutdown(0);
            return;
        }

        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (e.Exception is KeyNotFoundException &&
            e.Exception.ToString().Contains("System.Windows.Automation.Peers", StringComparison.Ordinal))
        {
            e.Handled = true;
            Program.WriteErrorLog(e.Exception);
            return;
        }

        e.Handled = true;
        if (Interlocked.Exchange(ref _handlingFatal, 1) != 0)
            return;
        Program.HandleFatalException(e.Exception, SmokeTestMode);
        Shutdown(1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            Program.WriteErrorLog(ex);
    }
}
