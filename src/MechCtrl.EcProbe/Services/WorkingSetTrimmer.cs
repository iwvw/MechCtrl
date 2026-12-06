using System.Runtime;
using System.Runtime.InteropServices;

namespace MechCtrl.EcProbe.Services;

/// <summary>
/// 内存与工作集修剪器。
///
/// WinUI 3 / DirectX 渲染器在创建视觉树、编译着色器和分配交换链时，
/// 会在进程中占用大量原生物理内存（WorkingSet）。
/// 单纯依靠 GC 无法回收这些原生内存。
/// 通过在界面不可见或空闲时调用 EmptyWorkingSet，可将非活跃页交还给操作系统。
/// </summary>
internal static class WorkingSetTrimmer
{
    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private static readonly object Gate = new();
    private static readonly HashSet<string> ActiveSources = new(StringComparer.Ordinal);
    private const int MinTrimIntervalMs = 10000;
    private static long _lastTrimMs = Environment.TickCount64 - 60000;

    public static bool IsUiActive
    {
        get
        {
            lock (Gate)
            {
                return ActiveSources.Count > 0;
            }
        }
    }

    public static void BeginActivity(string source)
    {
        lock (Gate)
        {
            ActiveSources.Add(source);
        }
    }

    public static void EndActivity(string source)
    {
        lock (Gate)
        {
            ActiveSources.Remove(source);
        }
    }

    public static bool TryTrim(string reason, bool force = false)
    {
        lock (Gate)
        {
            if (!force && ActiveSources.Count > 0)
            {
                Log.Info($"trim skipped ({reason}): active sources = [{string.Join(", ", ActiveSources)}]");
                return false;
            }

            if (!force && Environment.TickCount64 - _lastTrimMs < MinTrimIntervalMs)
            {
                return false;
            }

            _lastTrimMs = Environment.TickCount64;
        }

        try
        {
            var beforeMb = WorkingSetMb();
            var ok = EmptyWorkingSet(GetCurrentProcess());
            var afterMb = WorkingSetMb();
            Log.Info($"memory trimmed ({reason}): {beforeMb:F1} MB -> {afterMb:F1} MB (ok={ok})");
            return ok;
        }
        catch (Exception ex)
        {
            Log.Warn($"empty working set failed: {ex.Message}");
            return false;
        }
    }

    public static void CompactAndTrim(string reason) => _ = Task.Run(() => CompactAndTrimCore(reason));

    public static bool TryTrimIfAbove(double thresholdMb, string reason)
    {
        lock (Gate)
        {
            if (ActiveSources.Count > 0)
            {
                return false;
            }
        }

        if (WorkingSetMb() < thresholdMb)
        {
            return false;
        }

        return TryTrim(reason);
    }

    private static void CompactAndTrimCore(string reason)
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
            GC.WaitForPendingFinalizers();
        }
        catch
        {
        }

        TryTrim(reason, force: true);
    }

    private static double WorkingSetMb()
    {
        try
        {
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            return proc.WorkingSet64 / (1024.0 * 1024.0);
        }
        catch
        {
            return 0;
        }
    }
}
