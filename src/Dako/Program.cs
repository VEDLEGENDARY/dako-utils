using System;
using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace Dako;

internal static class Program
{
    internal const string AppName = "Dako";

    [STAThread]
    private static void Main(string[] args)
    {
        if (Array.IndexOf(args, "--remove-startup") >= 0)
        {
            TrayApp.SetStartup(false);
            return;
        }
        using var identity = WindowsIdentity.GetCurrent();
        var scope = $@"Local\{AppName}-{identity.User?.Value}";
        using var instance = new Mutex(true, scope, out bool first);
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, scope + "-quit");
        using var settings = new EventWaitHandle(false, EventResetMode.AutoReset, scope + "-settings");
        var stop = Array.IndexOf(args, "--shutdown") >= 0;
        if (!first)
        {
            if (stop)
            {
                quit.Set();
                try
                {
                    if (instance.WaitOne(TimeSpan.FromSeconds(12)))
                        instance.ReleaseMutex();
                }
                catch (AbandonedMutexException) { instance.ReleaseMutex(); }
            }
            else
                settings.Set();
            return;
        }

        try
        {
            if (stop)
                return;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using var scheduler = new UiScheduler();
            using var theme = new Theme.ThemeService(app);
            using var tray = new TrayApp();
            var closeWait = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) =>
                app.Dispatcher.BeginInvoke(tray.Quit), null, Timeout.Infinite, true);
            var settingsWait = ThreadPool.RegisterWaitForSingleObject(settings, (_, _) =>
                app.Dispatcher.BeginInvoke(tray.ShowSettings), null, Timeout.Infinite, false);
            try
            {
                if (Array.IndexOf(args, "--settings") >= 0)
                    tray.ShowSettings();
                app.Run();
            }
            finally
            {
                closeWait.Unregister(null);
                settingsWait.Unregister(null);
            }
        }
        finally { instance.ReleaseMutex(); }
    }
}
