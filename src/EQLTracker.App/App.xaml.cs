using System.Windows;
using System.Windows.Threading;
using EQLTracker.App.UI.Themes;
using EQLTracker.Core.Config;

namespace EQLTracker.App;

public partial class App : Application
{
    public bool SmokeTestMode { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        base.OnStartup(e);

        var store = new SettingsStore();
        var settings = store.Load();
        ThemeManager.Apply(settings.Theme, settings.BackgroundOpacity);

        var window = new MainWindow(store, settings, SmokeTestMode);
        MainWindow = window;

        if (SmokeTestMode)
        {
            // Verify Dark + Light theme swap, MainWindow, and MiniMapWindow layout pass
            ThemeManager.Apply("Light", settings.BackgroundOpacity);
            ThemeManager.Apply("Dark", settings.BackgroundOpacity);
            window.Show();
            window.UpdateLayout();

            var miniMap = new UI.Map.MiniMapWindow(settings);
            miniMap.Show();
            miniMap.UpdateLayout();
            miniMap.ForceClose();

            window.Close();
            Shutdown(0);
            return;
        }

        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        string stack = e.Exception.ToString();
        if (stack.Contains("System.Windows.Automation.Peers", StringComparison.Ordinal))
        {
            e.Handled = true;
            Program.WriteErrorLog(e.Exception);
            return;
        }

        e.Handled = true;
        Program.HandleFatalException(e.Exception, SmokeTestMode);
        Shutdown(1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            Program.WriteErrorLog(ex);
    }
}
