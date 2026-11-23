using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class MsrTest
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint IoctlReadMsr = 0x80002030;
    private const uint MsrRaplPkgEnergyStatus = 0x611;
    private const uint MsrRaplPkgPowerLimit = 0x610;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
        IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code,
        byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint ret, IntPtr ov);

    public static int Run(string[] args)
    {
        Console.WriteLine("=== MSR 直读 RAPL 测试 ===");
        Console.WriteLine();

        string[] paths =
        {
            @"\\.\EnergyDriver",
            @"\\.\WinRing0_1_2_0",
            @"\\.\Global\WinRing0_1_2_0",
            @"\\.\RTCore64",
            @"\\.\LibreHardwareMonitor",
            @"\\.\PhysicalMemory",
        };

        SafeFileHandle? handle = null;
        string? workingPath = null;

        foreach (var path in paths)
        {
            try
            {
                var h = CreateFileW(path, GenericRead, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (!h.IsInvalid)
                {
                    var ok = ReadMsr(h, MsrRaplPkgEnergyStatus, out _, out _);
                    Console.WriteLine($"  {path,-32} 打开成功  MSR读取={(ok ? "✓" : "✗")}");

                    if (ok && handle is null)
                    {
                        handle = h;
                        workingPath = path;
                    }
                    else
                    {
                        h.Dispose();
                    }
                }
                else
                {
                    Console.WriteLine($"  {path,-32} 打开失败 (err={Marshal.GetLastWin32Error()})");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  {path,-32} 异常: {ex.GetType().Name}");
            }
        }

        if (handle is null)
        {
            Console.WriteLine();
            Console.WriteLine(">>> 没有任何 MSR 驱动可用，无法走 MSR 路线。");
            Console.WriteLine(">>> PDH + Energy Meter 是唯一可行方案。");
            return 1;
        }

        Console.WriteLine();
        Console.WriteLine($">>> 可用驱动: {workingPath}");

        // 读 TDP 配置
        if (ReadMsr(handle, MsrRaplPkgPowerLimit, out var limitLow, out var limitHigh))
        {
            var tdp = (limitLow & 0x7FFF) / 8.0;
            Console.WriteLine($">>> RAPL 功耗墙 (MSR 0x610) = {tdp:F1} W");
        }

        // 测能量差分
        Console.WriteLine();
        Console.WriteLine("=== 能量差分测功耗 ===");

        ReadMsr(handle, MsrRaplPkgEnergyStatus, out var e1, out var _);
        var t1 = Environment.TickCount64;

        Thread.Sleep(2000);

        ReadMsr(handle, MsrRaplPkgEnergyStatus, out var e2, out var _);
        var t2 = Environment.TickCount64;

        var deltaEnergy = (double)((e2 - e1) & 0xFFFFFFFF);

        var deltaTime = (t2 - t1) / 1000.0;
        var watts = deltaEnergy / 1000000.0 / deltaTime;   // µJ -> J

        Console.WriteLine($"  ΔEnergy = {deltaEnergy:N0} µJ");
        Console.WriteLine($"  ΔTime   = {deltaTime:F3} s");
        Console.WriteLine($"  功耗    = {watts:F2} W");

        // 性能对比
        Console.WriteLine();
        Console.WriteLine("=== 单次读取开销 ===");
        BenchOne("MSR 直读 (DeviceIoControl)", 200, () =>
        {
            ReadMsr(handle, MsrRaplPkgEnergyStatus, out _, out _);
            return true;
        });

        using var pdh = new MechCtrl.Hardware.CpuPowerSampler();
        BenchOne("PDH CpuPowerSampler.Sample()", 200, () => pdh.Sample());

        handle.Dispose();
        return 0;
    }

    private static void BenchOne<T>(string name, int iterations, Func<T> action)
    {
        action();
        var sw = new Stopwatch();
        var times = new double[iterations];
        var failures = 0;

        for (var i = 0; i < iterations; i++)
        {
            sw.Restart();
            try { action(); } catch { failures++; }
            sw.Stop();
            times[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        Console.WriteLine($"{name,-32} 平均 {times.Average(),7:F4} ms   中位 {times[iterations / 2],7:F4}   最大 {times[^1],7:F4}");
        if (failures > 0)
        {
            Console.WriteLine($"{name,-32} 失败 {failures}/{iterations} 次");
        }
    }

    private static bool ReadMsr(SafeFileHandle handle, uint msr, out uint low, out uint high)
    {
        low = 0;
        high = 0;
        var inBuf = BitConverter.GetBytes(msr);
        var outBuf = new byte[8];

        if (!DeviceIoControl(handle, IoctlReadMsr, inBuf, 4, outBuf, 8, out _, IntPtr.Zero))
        {
            return false;
        }

        low = BitConverter.ToUInt32(outBuf, 0);
        high = BitConverter.ToUInt32(outBuf, 4);
        return true;
    }
}
