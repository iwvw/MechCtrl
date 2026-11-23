using System;
using System.Runtime.InteropServices;
using System.Text;

internal static class WinState
{
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int count);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    public static string Describe(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        GetWindowRect(hwnd, out var r);

        return $"标题='{sb}'  Visible={IsWindowVisible(hwnd)}  Minimized={IsIconic(hwnd)}  " +
               $"Rect=({r.Left},{r.Top})-({r.Right},{r.Bottom})  Size={r.Right - r.Left}x{r.Bottom - r.Top}";
    }
}
