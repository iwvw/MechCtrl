using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MechCtrl.EcProbe.Services;

internal static class SingleInstance
{
    private static Mutex? _mutex;
    private static EventWaitHandle? _showEvent;

    private static string Identity
    {
        get
        {
            try
            {
                var dir = (AppContext.BaseDirectory ?? "").TrimEnd('\\', '/').ToLowerInvariant();
                return dir.Length == 0 ? "root" : dir;
            }
            catch
            {
                return "root";
            }
        }
    }

    private static string Suffix =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Identity)))[..16];

    private static string MutexName => $@"Global\MechCtrl.SingleInstance.v1.{Suffix}";

    private static string EventName => $@"Local\MechCtrl.SingleInstance.v1.{Suffix}.Show";

    public static bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            if (createdNew)
            {
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
                return true;
            }

            _mutex.Dispose();
            _mutex = null;
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"single instance mutex failed: {ex.Message}");
            return true;
        }
    }

    public static void NotifyExisting()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(EventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }

                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"single instance notify failed: {ex.Message}");
        }

        ActivateByWindow();
    }

    public static void Listen(Action show)
    {
        var signal = _showEvent;

        try
        {
            signal ??= new EventWaitHandle(false, EventResetMode.AutoReset, EventName);

            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        signal.WaitOne();
                        show();
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"single instance listener failed: {ex.Message}");
                    }
                }
            })
            {
                IsBackground = true,
                Name = "MechCtrl.SingleInstance",
            };

            thread.Start();
        }
        catch (Exception ex)
        {
            Log.Warn($"single instance listener start failed: {ex.Message}");
        }
    }

    private static void ActivateByWindow()
    {
        try
        {
            var own = Environment.ProcessId;
            IntPtr fallback = IntPtr.Zero;

            EnumWindows((hwnd, _) =>
            {
                try
                {
                    GetWindowThreadProcessId(hwnd, out var pid);
                    if (pid == own || !IsWindowVisible(hwnd))
                    {
                        return true;
                    }

                    if (!string.Equals(GetProcessName(pid), "MechCtrl.EcProbe", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (GetWindowTitle(hwnd).Contains("MechCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowWindow(hwnd, SW_RESTORE);
                        SetForegroundWindow(hwnd);
                        fallback = IntPtr.Zero;
                        return false;
                    }

                    if (fallback == IntPtr.Zero)
                    {
                        fallback = hwnd;
                    }

                    return true;
                }
                catch
                {
                    return true;
                }
            }, IntPtr.Zero);

            if (fallback != IntPtr.Zero)
            {
                ShowWindow(fallback, SW_RESTORE);
                SetForegroundWindow(fallback);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"single instance window activation failed: {ex.Message}");
        }
    }

    private static string? GetProcessName(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var length = GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return "";
        }

        var buffer = new StringBuilder(length + 1);
        GetWindowText(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private const int SW_RESTORE = 9;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}