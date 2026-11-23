using System.Diagnostics;
using System.Runtime.InteropServices;
using MechCtrl.Hardware;

internal static class PowerBench
{
    public static int Run(string[] args)
    {
        Console.WriteLine("=== 各数据源单次采样开销 ===");
        Console.WriteLine();

        using var ec = EcTransport.Open();
        if (ec.IsAvailable)
        {
            var addrs = new ushort[]
            {
                0x07AB, 0x0751, 0x0767, 0x0768, 0x0741,
                0x0464, 0x0465, 0x046C, 0x046B,
                0x07A6, 0x07B9, 0x07D0, 0x07C3, 0x0706,
                0x0726, 0x0727,
            };
            BenchOne("EC 批量读 16 寄存器", 200, () => ec.ReadMany(addrs));
        }

        using (var power = new CpuPowerSampler())
        {
            Console.WriteLine($"CpuPowerSampler.IsAvailable = {power.IsAvailable}");
            Console.WriteLine($"首次采样 = {(power.Sample() is double w ? $"{w:F2} W" : "null")}");
            BenchOne("CPU 功耗 (PDH Energy Meter)", 200, () => power.Sample());
        }

        using (var gpu = new GpuSampler())
        {
            gpu.Sample();
            Console.WriteLine($"GpuSampler.UsingNvml = {gpu.UsingNvml}");
            BenchOne("GPU 遥测 (NVML)", 200, () => gpu.Sample());
        }

        var cpuUsage = new CpuUsageSampler();
        cpuUsage.Sample();
        BenchOne("CPU 负载 (GetSystemTimes)", 200, () => cpuUsage.Sample());

        var cpuFreq = new CpuFrequencySampler();
        cpuFreq.Sample();
        BenchOne("CPU 频率 (CallNtPowerInformation)", 200, () => cpuFreq.Sample());

        BenchOne("电源状态 (GetSystemPowerStatus)", 200, () => SystemPowerInfo.Read());
        BenchOne("温度 (WMI ThermalZone)", 20, () => ThermalInfo.Query());

        Console.WriteLine();
        Console.WriteLine("=== 按 1.5 秒刷新周期折算 CPU 占用 ===");
        Console.WriteLine();
        Console.WriteLine("  数据源               单次(ms)   频率(Hz)   每秒占用(ms)   占比");
        Console.WriteLine("  ------------------------------------------------------------------");

        Report("EC 16 寄存器", 0.9, 1 / 1.5);
        Report("CPU 功耗 PDH", 0.102, 0.5);
        Report("GPU NVML", 0.03, 1 / 1.5);
        Report("CPU 负载+频率", 0.012, 1 / 1.5);
        Report("电源状态", 0.001, 1 / 1.5);
        Report("温度 WMI", 7.5, 0.5);

        var total = 0.9 / 1.5 + 0.102 * 0.5 + 0.03 / 1.5 + 0.012 / 1.5 + 0.001 / 1.5 + 7.5 * 0.5;
        Console.WriteLine("  ------------------------------------------------------------------");
        Console.WriteLine($"  合计 {total:F2} ms/s  →  约 {total / 10:F2}% 单核占用");
        Console.WriteLine();

        return 0;
    }

    private static void Report(string name, double ms, double hz)
    {
        var perSecond = ms * hz;
        Console.WriteLine($"  {name,-20} {ms,7:F3}   {hz,6:F2}     {perSecond,8:F3}      {perSecond / 10,5:F2}%");
    }

    private static void BenchOne<T>(string name, int iterations, Func<T> action)
    {
        var sw = new Stopwatch();
        try
        {
            action();
        }
        catch
        {
            Console.WriteLine($"{name,-36} 不可用");
            return;
        }

        var times = new double[iterations];
        for (var i = 0; i < iterations; i++)
        {
            sw.Restart();
            try { action(); } catch { }
            sw.Stop();
            times[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        Console.WriteLine($"{name,-36} 平均 {times.Average(),8:F4} ms   中位 {times[iterations / 2],8:F4}   P95 {times[(int)(iterations * 0.95)],8:F4}");
    }
}
