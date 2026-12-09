using System.Runtime;

namespace MechCtrl.EcProbe.Services;

/// <summary>
/// 空闲内存整理器。
///
/// 仅在界面长期不可见且工作集明显偏高时，触发一次非阻塞的托管堆整理，
/// 把已死的 UI 对象还给 GC。刻意不调用 EmptyWorkingSet：
/// WinUI 的 TrackMemory 以工作集为触发条件，把工作集压到极低会让它误判
/// 「内存突增」，从而在 UI 线程上强制阻塞式 GC，反而造成卡顿。
/// </summary>
internal static class WorkingSetTrimmer
{
    private static readonly object Gate = new();
    private static readonly HashSet<string> ActiveSources = new(StringComparer.Ordinal);
    private const int MinTrimIntervalMs = 60000;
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

            if (Environment.TickCount64 - _lastTrimMs < MinTrimIntervalMs)
            {
                return false;
            }

            _lastTrimMs = Environment.TickCount64;
        }

        var beforeMb = WorkingSetMb();

        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
        }
        catch
        {
        }

        var afterMb = WorkingSetMb();
        Log.Info($"memory compacted ({reason}): {beforeMb:F1} MB -> {afterMb:F1} MB");

        return true;
    }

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
