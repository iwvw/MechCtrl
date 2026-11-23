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
        {
            var ex = e.ExceptionObject as Exception;
            Log.Error(ex, "unhandled domain exception");
            Trace("domain", ex);
        };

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
            Log.Flush();
            ReleaseHardwareSession();
            ShowStartupFailure(ex);
            return 1;
        }

        return 0;
    }

    private static void ShowStartupFailure(Exception ex)
    {
        try
        {
            MessageBox(
                IntPtr.Zero,
                "MechCtrl 启动失败,程序即将退出。\n\n详细信息见:\n" + CrashLogPath +
                "\n\n错误:" + ex.Message,
                "MechCtrl 启动失败",
                MboxIconError);
        }
        catch
        {
        }
    }

    private static void ReleaseHardwareSession()
    {
        try
        {
            HardwareSession.Current.Dispose();
        }
        catch
        {
        }
    }

    private static string CrashLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        "mechctrl_crash.log");

    private static void Trace(string stage, Exception? ex)
    {
        try
        {
            File.AppendAllText(CrashLogPath,
                $"[{DateTime.Now:HH:mm:ss.fff}] {stage}\n{ex}\n\n");
        }
        catch
        {
        }
    }

    private const uint MboxIconError = 0x00000010;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);
}
