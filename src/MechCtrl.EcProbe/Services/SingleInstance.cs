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
    private static Thread? _listener;
    private static CancellationTokenSource? _listenerCts;
    private static readonly object Gate = new();
    private static bool _disposed;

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
            lock (Gate)
            {
                if (_disposed)
                {
                    return false;
                }

                var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
                if (!createdNew)
                {
                    mutex.Dispose();
                    return false;
                }

                _mutex = mutex;

                try
                {
                    _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
                }
                catch (Exception ex)
                {
                    Log.Warn($"single instance event create failed: {ex.Message}");
                }

                AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "single instance mutex failed");
            return false;
        }
    }

    public static void NotifyExisting()
    {
        for (var attempt = 0; attempt < 10; attempt++)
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
                break;
            }

            Thread.Sleep(50);
        }

        ActivateByWindow();
    }

    public static void Listen(Action show)
    {
        lock (Gate)
        {
            if (_disposed || _listener is not null)
            {
                return;
            }

            try
            {
                var signal = _showEvent;
                if (signal is null)
                {
                    signal = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
                    _showEvent = signal;
                }

                var cts = new CancellationTokenSource();
                _listenerCts = cts;

                var listener = new Thread(() => ListenLoop(signal, show, cts.Token))
                {
                    IsBackground = true,
                    Name = "MechCtrl.SingleInstance",
                };

                _listener = listener;
                listener.Start();
            }
            catch (Exception ex)
            {
                Log.Warn($"single instance listener start failed: {ex.Message}");
            }
        }
    }

    private static void ListenLoop(EventWaitHandle signal, Action show, CancellationToken token)
    {
        var waits = new WaitHandle[] { signal, token.WaitHandle };

        while (!token.IsCancellationRequested)
        {
            try
            {
                var index = WaitHandle.WaitAny(waits);
                if (index != 0)
                {
                    return;
                }

                show();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Warn($"single instance listener failed: {ex.Message}");
            }
        }
    }

    public static void Dispose()
    {
        Thread? listener;
        CancellationTokenSource? cts;
        EventWaitHandle? showEvent;
        Mutex? mutex;

        lock (Gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            listener = _listener;
            _listener = null;
            cts = _listenerCts;
            _listenerCts = null;
            showEvent = _showEvent;
            _showEvent = null;
            mutex = _mutex;
            _mutex = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            if (listener is not null && listener.IsAlive && listener != Thread.CurrentThread)
            {
                listener.Join(1000);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"single instance listener stop failed: {ex.Message}");
        }

        SafeDispose("listener cts", cts);
        SafeDispose("show event", showEvent);
        SafeDispose("mutex", mutex);
    }

    private static void SafeDispose(string stage, IDisposable? disposable)
    {
        try
        {
            disposable?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"single instance dispose failed ({stage}): {ex.Message}");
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