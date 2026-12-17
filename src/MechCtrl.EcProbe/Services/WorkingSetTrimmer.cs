using System.Runtime;
using System.Runtime.InteropServices;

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
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        uint processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(
        IntPtr hProcess,
        UIntPtr dwMinimumWorkingSetSize,
        UIntPtr dwMaximumWorkingSetSize,
        uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
    private const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;
    private const uint QUOTA_LIMITS_HARDWS_MIN_DISABLE = 0x2;
    private const uint QUOTA_LIMITS_HARDWS_MAX_DISABLE = 0x8;
    private static int _responsivenessConfigured;

    /// <summary>
    /// 关闭 Windows 11 自动 EcoQoS 后台降频，并设置工作集软下限，
    /// 防止托盘常驻长时间无交互后被系统把 WinUI / D3D 页换出导致再次唤起卡顿。
    /// </summary>
    public static void ConfigureResponsiveness()
    {
        if (Interlocked.Exchange(ref _responsivenessConfigured, 1) != 0) return;

        var proc = GetCurrentProcess();
        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION,
                StateMask = 0,
            };
            SetProcessInformation(proc, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        catch
        {
        }

        try
        {
            SetProcessWorkingSetSizeEx(
                proc,
                (UIntPtr)(140UL * 1024 * 1024),
                (UIntPtr)(448UL * 1024 * 1024),
                QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_DISABLE);
        }
        catch
        {
        }
    }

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
