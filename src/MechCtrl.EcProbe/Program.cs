using MechCtrl.EcProbe.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinRT;

namespace MechCtrl.EcProbe;

public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (!SingleInstance.TryAcquire())
        {
            SingleInstance.NotifyExisting();
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Trace("domain", e.ExceptionObject as Exception);

        var startMinimized = args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        try
        {
            ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(
                    DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App(startMinimized);
            });
        }
        catch (Exception ex)
        {
            Trace("main", ex);
            return 1;
        }

        return 0;
    }

    private static void Trace(string stage, Exception? ex)
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                "mechctrl_crash.log");

            File.AppendAllText(path,
                $"[{DateTime.Now:HH:mm:ss.fff}] {stage}\n{ex}\n\n");
        }
        catch
        {
        }
    }
}
