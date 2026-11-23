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
        var initialized = false;

        try
        {
            if (Nvml.Init() != Nvml.Success)
            {
                return;
            }

            initialized = true;

            if (Nvml.GetCount(out var count) != Nvml.Success || count == 0)
            {
                return;
            }

            if (Nvml.GetHandleByIndex(0, out var handle) != Nvml.Success)
            {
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
        finally
        {
            if (initialized && !_nvmlReady)
            {
                try
                {
                    Nvml.Shutdown();
                }
                catch
                {
                }
            }
        }
    }

    private GpuTelemetry? SampleNvml()
    {
        try
        {
            var temperature = -1;
            if (Nvml.GetTemperature(_handle, Nvml.TemperatureGpu, out var tempValue) == Nvml.Success)
            {
                temperature = (int)tempValue;
            }

            var utilization = -1;
            if (Nvml.GetUtilization(_handle, out var utilValue) == Nvml.Success)
            {
                utilization = (int)utilValue.Gpu;
            }

            var powerWatts = -1.0;
            if (Nvml.GetPowerUsage(_handle, out var powerValue) == Nvml.Success)
            {
                powerWatts = powerValue / 1000.0;
            }

            var limitWatts = -1.0;
            if (Nvml.GetPowerLimit(_handle, out var limitValue) == Nvml.Success)
            {
                limitWatts = limitValue / 1000.0;
            }

            var defaultWatts = -1.0;
            if (Nvml.GetPowerDefaultLimit(_handle, out var defaultValue) == Nvml.Success)
            {
                defaultWatts = defaultValue / 1000.0;
            }

            var maxWatts = -1.0;
            if (Nvml.GetPowerLimitConstraints(_handle, out _, out var maxValue) == Nvml.Success)
            {
                maxWatts = maxValue / 1000.0;
            }

            var coreMhz = -1;
            if (Nvml.GetClockInfo(_handle, Nvml.ClockGraphics, out var coreValue) == Nvml.Success)
            {
                coreMhz = (int)coreValue;
            }

            var memMhz = -1;
            if (Nvml.GetClockInfo(_handle, Nvml.ClockMemory, out var memValue) == Nvml.Success)
            {
                memMhz = (int)memValue;
            }

            ulong totalMb = 0;
            ulong usedMb = 0;

            var memV2 = new Nvml.NvmlMemoryV2 { Version = Nvml.MemoryV2Version };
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
                TemperatureC: temperature,
                UtilizationPercent: utilization,
                MemoryTotalMb: (int)totalMb,
                MemoryUsedMb: (int)usedMb,
                PowerWatts: powerWatts,
                PowerLimitWatts: limitWatts,
                PowerDefaultWatts: defaultWatts,
                PowerMaxWatts: maxWatts,
                CoreClockMhz: coreMhz,
                MemClockMhz: memMhz);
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
