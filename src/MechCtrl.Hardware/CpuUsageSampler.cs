using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MechCtrl.Hardware;

public sealed class CpuUsageSampler
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;

        public ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasPrevious;
    private readonly object _gate = new();

    public double Sample()
    {
        lock (_gate)
        {
            return SampleCore();
        }
    }

    private double SampleCore()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0;
        }

        var idleTime = idle.ToUInt64();
        var kernelTime = kernel.ToUInt64();
        var userTime = user.ToUInt64();

        if (!_hasPrevious)
        {
            _prevIdle = idleTime;
            _prevKernel = kernelTime;
            _prevUser = userTime;
            _hasPrevious = true;
            return 0;
        }

        var idleDelta = idleTime - _prevIdle;
        var kernelDelta = kernelTime - _prevKernel;
        var userDelta = userTime - _prevUser;

        _prevIdle = idleTime;
        _prevKernel = kernelTime;
        _prevUser = userTime;

        // kernel time includes idle time
        var total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0;
        }

        var busy = total - idleDelta;
        return Math.Clamp(busy * 100.0 / total, 0, 100);
    }
}

public sealed class CpuFrequencySampler
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessorPowerInformation
    {
        public uint Number;
        public uint MaxMhz;
        public uint CurrentMhz;
        public uint MhzLimit;
        public uint MaxIdleState;
        public uint CurrentIdleState;
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint CallNtPowerInformation(
        int informationLevel,
        IntPtr inputBuffer,
        uint inputBufferSize,
        IntPtr outputBuffer,
        uint outputBufferSize);

    private const int ProcessorInformation = 11;

    public (double CurrentMhz, double MaxMhz) Sample()
    {
        try
        {
            var size = Marshal.SizeOf<ProcessorPowerInformation>();
            var count = Environment.ProcessorCount;
            var bytes = size * count;
            var buffer = Marshal.AllocCoTaskMem(bytes);

            try
            {
                Marshal.Copy(new byte[bytes], 0, buffer, bytes);

                var status = CallNtPowerInformation(
                    ProcessorInformation,
                    IntPtr.Zero,
                    0,
                    buffer,
                    (uint)bytes);

                if (status != 0)
                {
                    return (0, 0);
                }

                double totalCurrent = 0;
                double maxMhz = 0;

                for (var i = 0; i < count; i++)
                {
                    var info = Marshal.PtrToStructure<ProcessorPowerInformation>(
                        IntPtr.Add(buffer, i * size));
                    totalCurrent += info.CurrentMhz;
                    if (info.MaxMhz > maxMhz)
                    {
                        maxMhz = info.MaxMhz;
                    }
                }

                return (totalCurrent / count, maxMhz);
            }
            finally
            {
                Marshal.FreeCoTaskMem(buffer);
            }
        }
        catch
        {
            return (0, 0);
        }
    }
}
