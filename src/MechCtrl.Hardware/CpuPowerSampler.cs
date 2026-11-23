using System.Runtime.InteropServices;

namespace MechCtrl.Hardware;

/// <summary>
/// CPU 封装功耗采样器（Intel RAPL via PDH）。
///
/// 数据源：\Energy Meter(rapl_package0_pkg)\Power
/// CookedValue 单位是 **mW**，需要除以 1000 得到瓦特。
///
/// 实测验证（i7-13700HX）：
///   空载 50~58 W，24 线程满载 74~101 W，恢复后 49.8 W。
///
/// 注意：PDH 计数器的绝对值偶尔会出现尖峰（>500W），
/// 因此需要做合理性过滤，与 open-revo 的 500W 上限保护一致。
/// </summary>
public sealed class CpuPowerSampler : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(
        IntPtr counter, uint format, out uint type, out PdhFmtCounterValue value);

    [StructLayout(LayoutKind.Explicit)]
    private struct PdhFmtCounterValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    private const uint PdhFmtDouble = 0x00000200;
    private const double MaxReasonableWatts = 500.0;
    private const int MaxStaleSamples = 3;

    private IntPtr _query;
    private IntPtr _counter;
    private bool _ready;
    private double _lastValidWatts;
    private int _staleSamples;
    private readonly object _gate = new();

    public bool IsAvailable => _ready;
    public double LastWatts => _lastValidWatts;
    public bool IsStale => _staleSamples >= MaxStaleSamples;

    public CpuPowerSampler()
    {
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0)
            {
                return;
            }

            if (PdhAddEnglishCounterW(_query,
                    @"\Energy Meter(rapl_package0_pkg)\Power",
                    IntPtr.Zero, out _counter) != 0)
            {
                PdhCloseQuery(_query);
                _query = IntPtr.Zero;
                return;
            }

            _ready = true;

            _ = Task.Run(Prime);
        }
        catch
        {
            _ready = false;
        }
    }

    private void Prime()
    {
        try
        {
            lock (_gate)
            {
                if (!_ready)
                {
                    return;
                }

                PdhCollectQueryData(_query);
                Thread.Sleep(120);
                PdhCollectQueryData(_query);
            }
        }
        catch
        {
        }
    }

    /// <summary>返回 CPU 封装功耗（瓦特）。不可用时返回 null。</summary>
    public double? Sample()
    {
        lock (_gate)
        {
            if (!_ready)
            {
                return null;
            }

            try
            {
                if (PdhCollectQueryData(_query) != 0)
                {
                    return MarkStale();
                }

                if (PdhGetFormattedCounterValue(_counter, PdhFmtDouble, out _, out var value) != 0)
                {
                    return MarkStale();
                }

                var watts = value.DoubleValue / 1000.0;

                if (watts <= 0 || watts > MaxReasonableWatts)
                {
                    return MarkStale();
                }

                _lastValidWatts = watts;
                _staleSamples = 0;
                return watts;
            }
            catch
            {
                return MarkStale();
            }
        }
    }

    private double? MarkStale()
    {
        _staleSamples++;
        return _staleSamples <= MaxStaleSamples && _lastValidWatts > 0 ? _lastValidWatts : null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_ready && _query != IntPtr.Zero)
            {
                PdhCloseQuery(_query);
                _query = IntPtr.Zero;
                _ready = false;
            }
        }
    }
}
