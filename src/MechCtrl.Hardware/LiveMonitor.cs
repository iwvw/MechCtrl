using System.Diagnostics;

namespace MechCtrl.Hardware;

public sealed record LiveSnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.Now;

    // EC — 高频（每 tick）
    public PowerMode Mode { get; init; }
    public byte RawModeByte { get; init; }
    public bool FanBoost { get; init; }
    public byte FanBoostClamp { get; init; }
    public byte StatusByte { get; init; }
    public byte TriggerByte { get; init; }
    public byte ApOemByte { get; init; }
    public byte CustomMode { get; init; }
    public int CpuFanRpm { get; init; }
    public int GpuFanRpm { get; init; }
    public byte BatteryProtectionMode { get; init; }
    public byte BatteryLimitUp { get; init; }
    public byte BatteryLimitDown { get; init; }
    public byte PlatformRealId { get; init; }
    public byte AcRecovery { get; init; }
    public byte CameraCutoff { get; init; }
    public byte SupportByte1 { get; init; }
    public byte SupportByte2 { get; init; }
    public byte SupportByte6 { get; init; }

    // Windows — 高频
    public bool AcOnline { get; init; }
    public bool Charging { get; init; }
    public int BatteryPercent { get; init; }
    public double CpuUsagePercent { get; init; }
    public double CpuCurrentMhz { get; init; }
    public double CpuMaxMhz { get; init; }
    public double? CpuPowerWatts { get; init; }

    // WMI 温度 — 中频
    public double? ThermalCelsius { get; init; }
    public string ThermalZone { get; init; } = string.Empty;

    public double? CpuPackageWatts => CpuPowerWatts;

    /// <summary>CPU 温度（WMI ThermalZone）</summary>
    public double? CpuCelsius => ThermalCelsius;

    // nvidia-smi — 低频
    public GpuTelemetry? Gpu { get; init; }

    public double? CpuUsageSmoothed { get; init; }

}

public sealed class LiveMonitor : IDisposable
{
    private readonly EcTransport _ec;
    private readonly CpuUsageSampler _cpuUsage = new();
    private readonly CpuFrequencySampler _cpuFreq = new();
    private readonly CpuPowerSampler _cpuPower = new();
    private readonly GpuSampler _gpuSampler = new();
    private readonly object _snapshotLock = new();

    private LiveSnapshot _snapshot = new();
    private CancellationTokenSource? _cts;
    private Thread? _ecThread;
    private Thread? _thermalThread;
    private Thread? _gpuThread;
    private Thread? _powerThread;
    private Thread? _publishThread;
    private volatile bool _dirty;
    private double _smoothedUsage;

    public TimeSpan EcInterval { get; set; } = TimeSpan.FromMilliseconds(1500);
    public TimeSpan ThermalInterval { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan GpuInterval { get; set; } = TimeSpan.FromMilliseconds(1500);
    public TimeSpan CpuPowerInterval { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan PublishInterval { get; set; } = TimeSpan.FromMilliseconds(1000);


    /// <summary>
    /// 后台模式开关。窗口不可见时设为 true。
    /// 采样与发布间隔在 BackgroundMode 下统一放大。
    /// </summary>
    private volatile bool _backgroundMode;

    public bool BackgroundMode
    {
        get => _backgroundMode;
        set => _backgroundMode = value;
    }

    private TimeSpan Effective(TimeSpan normal) =>
        _backgroundMode ? TimeSpan.FromTicks(normal.Ticks * 8) : normal;

    public bool GpuUsesNvml => _gpuSampler.UsingNvml;

    public event Action<LiveSnapshot>? Updated;

    public event Action? FirmwareResetDetected;

    private const ushort CustomModeAddress = 0x0706;

    private byte _lastApOem;
    private long _lastResetTriggerMs;

    public LiveSnapshot Current
    {
        get
        {
            lock (_snapshotLock)
            {
                return _snapshot;
            }
        }
    }

    public LiveMonitor(EcTransport ec)
    {
        _ec = ec;
    }

    public void Start()
    {
        if (_cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ecThread = StartThread("live-ec", () => EcLoop(token));
        _thermalThread = StartThread("live-thermal", () => ThermalLoop(token));
        _gpuThread = StartThread("live-gpu", () => GpuLoop(token));
        _powerThread = StartThread("live-cpu-power", () => CpuPowerLoop(token));
        _publishThread = StartThread("live-publish", () => PublishLoop(token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _ecThread?.Join(1000);
        _thermalThread?.Join(1000);
        _gpuThread?.Join(1000);
        _powerThread?.Join(1000);
        _publishThread?.Join(1000);
        _cts?.Dispose();
        _cts = null;
    }

    private static Thread StartThread(string name, Action action)
    {
        var thread = new Thread(() => action())
        {
            Name = name,
            IsBackground = true,
            Priority = ThreadPriority.Normal,
        };
        thread.Start();
        return thread;
    }

    private void EcLoop(CancellationToken token)
    {
        var addrs = new ushort[]
        {
            EcRegisters.ModeIndex,
            EcRegisters.FanBoostClamp,
            EcRegisters.StatusByte,
            EcRegisters.TriggerByte,
            EcRegisters.ApOemByte,
            EcRegisters.MainFanRpmHigh,
            EcRegisters.MainFanRpmLow,
            EcRegisters.SecondFanRpmHigh,
            EcRegisters.SecondFanRpmLow,
            EcRegisters.BatteryProtectionMode,
            EcRegisters.BatteryLimitUp,
            EcRegisters.BatteryLimitDown,
            EcRegisters.PlatformRealId,
            CustomModeAddress,
            EcRegisters.AcRecovery,
            EcRegisters.CameraCutoff,
            EcRegisters.SupportByte1,
            EcRegisters.SupportByte2,
            EcRegisters.SupportByte6,
        };

        while (!token.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();

            try
            {
                var b = _ec.ReadMany(addrs);

                var cpuRpm = (b[5] << 8) | b[6];
                var gpuRpm = (b[7] << 8) | b[8];

                var power = SystemPowerInfo.Read();
                var usage = _cpuUsage.Sample();
                var (curMhz, maxMhz) = _cpuFreq.Sample();

                _smoothedUsage = _smoothedUsage * 0.6 + usage * 0.4;

                Merge(s => s with
                {
                    Timestamp = DateTime.Now,
                    RawModeByte = b[0],
                    Mode = PowerTelemetry.DecodeMode(b[0], b[1], b[13]),
                    FanBoostClamp = b[1],
                    FanBoost = (b[1] & EcMasks.FanBoostClampBit) != 0,
                    StatusByte = b[2],
                    TriggerByte = b[3],
                    ApOemByte = b[4],
                    CpuFanRpm = cpuRpm is > 0 and < 8000 ? cpuRpm : 0,
                    GpuFanRpm = gpuRpm is > 0 and < 8000 ? gpuRpm : 0,
                    BatteryProtectionMode = b[9],
                    BatteryLimitUp = b[10],
                    BatteryLimitDown = b[11],
                    PlatformRealId = b[12],
                    CustomMode = b[13],
                    AcRecovery = b[14],
                    CameraCutoff = b[15],
                    SupportByte1 = b[16],
                    SupportByte2 = b[17],
                    SupportByte6 = b[18],
                    AcOnline = power.AcOnline,
                    Charging = power.Charging,
                    BatteryPercent = power.BatteryPercent,
                    CpuUsagePercent = usage,
                    CpuUsageSmoothed = _smoothedUsage,
                    CpuCurrentMhz = curMhz,
                    CpuMaxMhz = maxMhz,
                });

                var curAp = b[4];
                if ((curAp & 0x01) == 0 && (_lastApOem & 0x01) != 0)
                {
                    var now = Environment.TickCount64;
                    if (now - _lastResetTriggerMs > 3000)
                    {
                        _lastResetTriggerMs = now;
                        try
                        {
                            FirmwareResetDetected?.Invoke();
                        }
                        catch
                        {
                        }
                    }
                }
                _lastApOem = curAp;
            }
            catch (EcAccessException)
            {
                // EC 瞬时不可用时跳过本次采样
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            SleepUntil(started, Effective(EcInterval), token);
        }
    }

    private void ThermalLoop(CancellationToken token)
    {
        // WMI 温度查询约 9.4ms，是全流程最慢的数据源。
        // 温度变化本就缓慢，5 秒一次足以覆盖，同时把开销压到 1.9 ms/s。
        while (!token.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();

            try
            {
                var thermal = ThermalInfo.Query();
                if (thermal is not null)
                {
                    Merge(s => s with
                    {
                        ThermalCelsius = thermal.MaxCelsius,
                        ThermalZone = thermal.Zone,
                    });
                }
            }
            catch
            {
            }

            SleepUntil(started, Effective(ThermalInterval), token);
        }
    }

    private void GpuLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();

            if (!_backgroundMode || HasConsumers)
            {
                try
                {
                    var gpu = _gpuSampler.Sample();
                    if (gpu is not null)
                    {
                        Merge(s => s with { Gpu = gpu });
                    }
                }
                catch
                {
                }
            }

            SleepUntil(started, Effective(GpuInterval), token);
        }
    }

    private void CpuPowerLoop(CancellationToken token)
    {
        // PDH 计数器本身需要时间窗口累积，2 秒采样一次足够
        while (!token.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();

            if (!_backgroundMode || HasConsumers)
            {
                try
                {
                    var watts = _cpuPower.Sample();
                    if (watts is not null)
                    {
                        Merge(s => s with { CpuPowerWatts = watts });
                    }
                }
                catch
                {
                }
            }

            SleepUntil(started, Effective(CpuPowerInterval), token);
        }
    }

    private bool HasConsumers => Updated is not null;

    private void Merge(Func<LiveSnapshot, LiveSnapshot> mutate)
    {
        lock (_snapshotLock)
        {
            _snapshot = mutate(_snapshot);
            _dirty = true;
        }
    }

    private void PublishLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();

            LiveSnapshot? snapshot = null;
            lock (_snapshotLock)
            {
                if (_dirty)
                {
                    _dirty = false;
                    snapshot = _snapshot;
                }
            }

            if (snapshot is not null)
            {
                try
                {
                    Updated?.Invoke(snapshot);
                }
                catch
                {
                }
            }

            SleepUntil(started, Effective(PublishInterval), token);
        }
    }

    private static void SleepUntil(long startedTimestamp, TimeSpan interval, CancellationToken token)
    {
        var elapsed = Stopwatch.GetElapsedTime(startedTimestamp);
        var remaining = interval - elapsed;

        if (remaining > TimeSpan.Zero)
        {
            try
            {
                token.WaitHandle.WaitOne(remaining);
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    public void Dispose()
    {
        Stop();
        _gpuSampler.Dispose();
        _cpuPower.Dispose();
    }
}


