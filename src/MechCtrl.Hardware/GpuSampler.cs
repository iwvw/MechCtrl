using System.Diagnostics;
using System.Text;

namespace MechCtrl.Hardware;

/// <summary>
/// NVML 直连 GPU 遥测（微秒级），失败时自动回退到 nvidia-smi 子进程。
/// </summary>
public sealed class GpuSampler : IDisposable
{
    private IntPtr _handle = IntPtr.Zero;
    private bool _nvmlReady;
    private bool _initAttempted;
    private string _name = string.Empty;
    private string _driver = string.Empty;
    private readonly object _gate = new();

    private static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FallbackUnavailableInterval = TimeSpan.FromMinutes(2);
    private TimeSpan _fallbackInterval = FallbackInterval;
    private long _lastFallbackMs;
    private GpuTelemetry? _lastFallback;

    public bool IsAvailable => _nvmlReady || _handle != IntPtr.Zero;
    public bool UsingNvml => _nvmlReady;
    public string Name => _name;
    public string DriverVersion => _driver;

    public GpuTelemetry? Sample()
    {
        lock (_gate)
        {
            if (!_initAttempted)
            {
                TryInitNvml();
                _initAttempted = true;
            }

            if (_nvmlReady && _handle != IntPtr.Zero)
            {
                return SampleNvml();
            }
        }

        return SampleFallback();
    }

    private GpuTelemetry? SampleFallback()
    {
        lock (_gate)
        {
            if (_lastFallbackMs != 0 &&
                Environment.TickCount64 - _lastFallbackMs < (long)_fallbackInterval.TotalMilliseconds)
            {
                return _lastFallback;
            }

            _lastFallbackMs = Environment.TickCount64;
        }

        var result = GpuTelemetry.Query();

        lock (_gate)
        {
            _lastFallback = result;
            _fallbackInterval = result is null ? FallbackUnavailableInterval : FallbackInterval;
        }

        return result;
    }

    private void TryInitNvml()
    {
        try
        {
            if (Nvml.Init() != Nvml.Success)
            {
                return;
            }

            if (Nvml.GetCount(out var count) != Nvml.Success || count == 0)
            {
                Nvml.Shutdown();
                return;
            }

            if (Nvml.GetHandleByIndex(0, out var handle) != Nvml.Success)
            {
                Nvml.Shutdown();
                return;
            }

            _handle = handle;

            var nameBuf = new StringBuilder(96);
            if (Nvml.GetName(handle, nameBuf, (uint)nameBuf.Capacity) == Nvml.Success)
            {
                _name = nameBuf.ToString();
            }

            var drvBuf = new StringBuilder(80);
            if (Nvml.GetDriverVersion(drvBuf, (uint)drvBuf.Capacity) == Nvml.Success)
            {
                _driver = drvBuf.ToString();
            }

            _nvmlReady = true;
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    private GpuTelemetry? SampleNvml()
    {
        try
        {
            Nvml.GetTemperature(_handle, Nvml.TemperatureGpu, out var temp);
            Nvml.GetUtilization(_handle, out var util);
            Nvml.GetPowerUsage(_handle, out var powerMw);
            Nvml.GetPowerLimit(_handle, out var limitMw);
            Nvml.GetPowerDefaultLimit(_handle, out var defaultMw);
            Nvml.GetPowerLimitConstraints(_handle, out var minMw, out var maxMw);
            Nvml.GetClockInfo(_handle, Nvml.ClockGraphics, out var coreMhz);
            Nvml.GetClockInfo(_handle, Nvml.ClockMemory, out var memMhz);

            ulong totalMb = 0;
            ulong usedMb = 0;

            var memV2 = new Nvml.NvmlMemoryV2();
            if (Nvml.GetMemoryInfoV2(_handle, ref memV2) == Nvml.Success)
            {
                totalMb = memV2.Total / 1024 / 1024;
                usedMb = memV2.Used / 1024 / 1024;
            }
            else if (Nvml.GetMemoryInfo(_handle, out var mem) == Nvml.Success)
            {
                totalMb = mem.Total / 1024 / 1024;
                usedMb = mem.Used / 1024 / 1024;
            }

            return new GpuTelemetry(
                Name: _name,
                DriverVersion: _driver,
                TemperatureC: (int)temp,
                UtilizationPercent: (int)util.Gpu,
                MemoryTotalMb: (int)totalMb,
                MemoryUsedMb: (int)usedMb,
                PowerWatts: powerMw / 1000.0,
                PowerLimitWatts: limitMw / 1000.0,
                PowerDefaultWatts: defaultMw / 1000.0,
                PowerMaxWatts: maxMw / 1000.0,
                CoreClockMhz: (int)coreMhz,
                MemClockMhz: (int)memMhz);
        }
        catch
        {
            return SampleFallback();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_nvmlReady)
            {
                try
                {
                    Nvml.Shutdown();
                }
                catch
                {
                }

                _nvmlReady = false;
                _handle = IntPtr.Zero;
            }
        }
    }
}
