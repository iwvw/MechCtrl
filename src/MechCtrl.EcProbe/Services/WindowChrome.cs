using System.Runtime.InteropServices;

namespace MechCtrl.EcProbe.Services;

internal static class WindowChrome
{
    private const int GwlExStyle = -20;
    private const int WsExTopmost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExAppWindow = 0x00040000;
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExNoActivate = 0x08000000;

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    private const uint WmNcCalcSize = 0x0083;
    private const uint WmNcDestroy = 0x0082;

    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoSendChanging = 0x0400;
    private const int SwShowNoActivate = 4;

    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndTop = IntPtr.Zero;

    public static void SetToolWindow(IntPtr hwnd)
    {
        var ex = GetWindowLong(hwnd, GwlExStyle);
        ex |= WsExToolWindow;
        ex &= ~WsExAppWindow;
        SetWindowLong(hwnd, GwlExStyle, ex);
    }

    public static void RemoveNonClientFrame(IntPtr hwnd)
    {
        if (_subclassProc is null)
        {
            _subclassProc = SubclassProc;
        }

        _ = SetWindowSubclass(hwnd, _subclassProc, 1, IntPtr.Zero);
    }

    private static SUBCLASSPROC? _subclassProc;

    private static IntPtr SubclassProc(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint id, IntPtr data)
    {
        if (msg == WmNcCalcSize && wParam != IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        if (msg == WmNcDestroy)
        {
            _ = RemoveWindowSubclass(hWnd, _subclassProc ?? (SUBCLASSPROC)SubclassProc, id);
            return DefSubclassProc(hWnd, msg, wParam, lParam);
        }

        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private delegate IntPtr SUBCLASSPROC(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint id, IntPtr data);

    public static void SetOverlay(IntPtr hwnd)
    {
        var ex = GetWindowLong(hwnd, GwlExStyle);
        ex |= WsExToolWindow;
        ex &= ~WsExAppWindow;
        ex &= ~WsExTransparent;
        ex &= ~WsExLayered;
        ex &= ~WsExNoActivate;
        SetWindowLong(hwnd, GwlExStyle, ex);
    }

    public static void SetRoundCorner(IntPtr hwnd)
    {
        try
        {
            var pref = DwmwcpRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref pref, sizeof(int));
        }
        catch
        {
        }
    }

    public static void SetBorderless(IntPtr hwnd)
    {
        const int DwmwaBorderColor = 34;
        const int DwmColorNone = unchecked((int)0xFFFFFFFE);

        try
        {
            var none = DwmColorNone;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref none, sizeof(int));
        }
        catch
        {
        }
    }

    public static void ShowNoActivate(IntPtr hwnd)
    {
        _ = ShowWindow(hwnd, SwShowNoActivate);
        SetTopmost(hwnd);
    }

    public static void SetTopmost(IntPtr hwnd)
    {
        _ = SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoSendChanging);
    }

    public static bool IsTopmost(IntPtr hwnd)
    {
        var ex = GetWindowLong(hwnd, GwlExStyle);
        return (ex & WsExTopmost) != 0;
    }

    public static void ReassertTopmost(IntPtr hwnd)
    {
        SetTopmost(hwnd);
        _ = SetWindowPos(hwnd, HwndTop, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoSendChanging);
    }

    public static void PlaceBelowTaskbar(IntPtr hwnd)
    {
        var taskbar = FindTaskbarForWindow(hwnd);

        if (taskbar == IntPtr.Zero)
        {
            SetTopmost(hwnd);
            return;
        }

        SetTopmost(hwnd);
        _ = SetWindowPos(hwnd, taskbar, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoSendChanging);
    }

    private static readonly Dictionary<IntPtr, (IntPtr Taskbar, Rect Bounds)> TaskbarCache = new();

    private static IntPtr FindTaskbarForWindow(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var bounds = GetMonitorBounds(monitor);

        lock (TaskbarCache)
        {
            if (TaskbarCache.TryGetValue(monitor, out var cached)
                && cached.Taskbar != IntPtr.Zero
                && IsWindow(cached.Taskbar)
                && cached.Bounds.Left == bounds.Left
                && cached.Bounds.Top == bounds.Top
                && cached.Bounds.Right == bounds.Right
                && cached.Bounds.Bottom == bounds.Bottom)
            {
                return cached.Taskbar;
            }
        }

        var primary = FindWindowW("Shell_TrayWnd", null);
        var result = IntPtr.Zero;

        if (primary != IntPtr.Zero && MonitorFromWindow(primary, MonitorDefaultToNearest) == monitor)
        {
            result = primary;
        }
        else
        {
            var found = IntPtr.Zero;

            _ = EnumWindows((candidate, _) =>
            {
                var name = new System.Text.StringBuilder(64);
                _ = GetClassNameW(candidate, name, name.Capacity);

                if (name.ToString() != "Shell_SecondaryTrayWnd")
                {
                    return true;
                }

                if (MonitorFromWindow(candidate, MonitorDefaultToNearest) != monitor)
                {
                    return true;
                }

                found = candidate;
                return false;
            }, IntPtr.Zero);

            result = found != IntPtr.Zero ? found : primary;
        }

        lock (TaskbarCache)
        {
            TaskbarCache[monitor] = (result, bounds);
        }

        return result;
    }

    private static Rect GetMonitorBounds(IntPtr monitor)
    {
        if (monitor == IntPtr.Zero)
        {
            return default;
        }

        var info = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfoW(monitor, ref info) ? info.RcMonitor : default;
    }

    private const int MonitorDefaultToNearest = 2;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    public static Windows.Graphics.RectInt32 GetCurrentRect(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var r))
        {
            return new Windows.Graphics.RectInt32(0, 0, 0, 0);
        }

        return new Windows.Graphics.RectInt32(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    public static IntPtr GetForegroundWindow() => NativeGetForegroundWindow();

    public static uint GetDpiForWindowSafe(IntPtr hwnd)
    {
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            return dpi == 0 ? 96u : dpi;
        }
        catch
        {
            return 96;
        }
    }

    public static bool GetCursorPos(out Point point) => NativeGetCursorPos(out point);
    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    public static void BringToForeground(IntPtr hwnd)
    {
        _ = SetForegroundWindow(hwnd);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int CbSize;
        public Rect RcMonitor;
        public Rect RcWork;
        public int DwFlags;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern IntPtr NativeGetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(
        IntPtr hwnd, SUBCLASSPROC proc, uint id, IntPtr data);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(
        IntPtr hwnd, SUBCLASSPROC proc, uint id);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, System.Text.StringBuilder name, int capacity);

    [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
    private static extern bool NativeGetCursorPos(out Point point);
}

internal static class DpiLayout
{
    private const int BaseDpi = 96;
    private const int MdtEffectiveDpi = 0;

    public static Windows.Graphics.RectInt32 ComputeBottomRight(
        Microsoft.UI.Windowing.AppWindow window, int widthDip, int heightDip,
        int marginRightDip, int marginBottomDip)
    {
        var display = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
            window.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);

        if (display is null)
        {
            return new Windows.Graphics.RectInt32(0, 0, widthDip, heightDip);
        }

        return BottomRightIn(display, widthDip, heightDip, marginRightDip, marginBottomDip);
    }

    public static Windows.Graphics.RectInt32 ComputeBottomRight(
        Microsoft.UI.Windowing.AppWindow window, int anchorX, int anchorY,
        int widthDip, int heightDip, int marginRightDip, int marginBottomDip)
    {
        var display = Microsoft.UI.Windowing.DisplayArea.GetFromPoint(
            new Windows.Graphics.PointInt32(anchorX, anchorY),
            Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);

        if (display is null)
        {
            return ComputeBottomRight(window, widthDip, heightDip, marginRightDip, marginBottomDip);
        }

        return BottomRightIn(display, widthDip, heightDip, marginRightDip, marginBottomDip);
    }

    private static Windows.Graphics.RectInt32 BottomRightIn(
        Microsoft.UI.Windowing.DisplayArea display, int widthDip, int heightDip,
        int marginRightDip, int marginBottomDip)
    {
        var scale = GetScale(display);
        var work = display.WorkArea;

        var w = (int)Math.Ceiling(widthDip * scale);
        var h = (int)Math.Ceiling(heightDip * scale);
        var mr = (int)Math.Ceiling(marginRightDip * scale);
        var mb = (int)Math.Ceiling(marginBottomDip * scale);

        w = Math.Min(w, Math.Max(0, work.Width - mr));
        h = Math.Min(h, Math.Max(0, work.Height - mb));

        var x = work.X + work.Width - w - mr;
        var y = work.Y + work.Height - h - mb;

        return new Windows.Graphics.RectInt32(x, y, w, h);
    }

    public static Windows.Graphics.RectInt32 ComputeBottomCenter(
        Microsoft.UI.Windowing.AppWindow window, int widthDip, int heightDip, int marginBottomDip)
    {
        var display = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
            window.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);

        if (display is null)
        {
            return new Windows.Graphics.RectInt32(0, 0, widthDip, heightDip);
        }

        return BottomCenterIn(display, widthDip, heightDip, marginBottomDip);
    }

    public static Windows.Graphics.RectInt32 ComputeBottomCenter(
        Microsoft.UI.Windowing.AppWindow window, int anchorX, int anchorY,
        int widthDip, int heightDip, int marginBottomDip)
    {
        var display = Microsoft.UI.Windowing.DisplayArea.GetFromPoint(
            new Windows.Graphics.PointInt32(anchorX, anchorY),
            Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);

        if (display is null)
        {
            return new Windows.Graphics.RectInt32(0, 0, widthDip, heightDip);
        }

        return BottomCenterIn(display, widthDip, heightDip, marginBottomDip);
    }

    private static Windows.Graphics.RectInt32 BottomCenterIn(
        Microsoft.UI.Windowing.DisplayArea display, int widthDip, int heightDip, int marginBottomDip)
    {
        var scale = GetScale(display);
        var work = display.WorkArea;

        var w = (int)Math.Ceiling(widthDip * scale);
        var h = (int)Math.Ceiling(heightDip * scale);
        var mb = (int)Math.Ceiling(marginBottomDip * scale);

        w = Math.Min(w, Math.Max(0, work.Width));
        h = Math.Min(h, Math.Max(0, work.Height - mb));

        var x = work.X + (work.Width - w) / 2;
        var y = work.Y + work.Height - h - mb;

        return new Windows.Graphics.RectInt32(x, y, w, h);
    }

    private static double GetScale(Microsoft.UI.Windowing.DisplayArea display)
    {
        var hMonitor = Microsoft.UI.Win32Interop.GetMonitorFromDisplayId(display.DisplayId);
        if (hMonitor == IntPtr.Zero)
        {
            return 1.0;
        }

        var hr = GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out var dpiX, out _);
        return hr >= 0 && dpiX > 0 ? dpiX / (double)BaseDpi : 1.0;
    }

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(
        IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}

internal static class AnimationSettings
{
    private const uint SpiGetClientAreaAnimation = 0x1042;
    private const uint SpiGetAnimation = 0x0048;
    private const int CacheMs = 5000;

    private static bool _cached = true;
    private static long _cachedAt;

    [StructLayout(LayoutKind.Sequential)]
    private struct AnimationInfo
    {
        public uint CbSize;
        public int IMinAnimate;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint action, uint param, out bool value, uint winIni);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint action, uint param, ref AnimationInfo value, uint winIni);

    public static bool Enabled
    {
        get
        {
            var now = Environment.TickCount64;
            if (_cachedAt != 0 && now - _cachedAt < CacheMs)
            {
                return _cached;
            }

            _cached = Read();
            _cachedAt = now;
            return _cached;
        }
    }

    private static bool Read()
    {
        try
        {
            if (SystemParametersInfoW(SpiGetClientAreaAnimation, 0, out var clientArea, 0) && !clientArea)
            {
                return false;
            }

            var info = new AnimationInfo { CbSize = (uint)Marshal.SizeOf<AnimationInfo>() };
            if (SystemParametersInfoW(SpiGetAnimation, info.CbSize, ref info, 0) && info.IMinAnimate == 0)
            {
                return false;
            }
        }
        catch
        {
        }

        return true;
    }

    public static int Scale(int durationMs) => Enabled ? durationMs : 0;
}
