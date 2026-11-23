using System.Diagnostics;
using System.Runtime.InteropServices;
using MechCtrl.Hardware;

internal static class PowerBench
{
    public static int Run(string[] args)
    {
        Console.WriteLine("=== 各数据源单次采样开销 ===");
        Console.WriteLine();

        var ecMs = double.NaN;
        using (var ec = EcTransport.Open())
        {
            if (ec.IsAvailable)
            {
                var addrs = new ushort[]
                {
                    0x07AB, 0x0751, 0x0767, 0x0768, 0x0741,
                    0x0464, 0x0465, 0x046C, 0x046B,
                    0x07A6, 0x07B9, 0x07D0, 0x07C3, 0x0706,
                    0x0726, 0x0727,
                };
                ecMs = BenchOne("EC 批量读 16 寄存器", 200, () => ec.ReadMany(addrs));
            }
        }

        var powerMs = double.NaN;
        using (var power = new CpuPowerSampler())
        {
            Console.WriteLine($"CpuPowerSampler.IsAvailable = {power.IsAvailable}");
            Console.WriteLine($"首次采样 = {(power.Sample() is double w ? $"{w:F2} W" : "null")}");
            powerMs = BenchOne("CPU 功耗 (PDH Energy Meter)", 200, () => power.Sample());
        }

        var gpuMs = double.NaN;
        using (var gpu = new GpuSampler())
        {
            gpu.Sample();
            Console.WriteLine($"GpuSampler.UsingNvml = {gpu.UsingNvml}");
            gpuMs = BenchOne("GPU 遥测 (NVML)", 200, () => gpu.Sample());
        }

        var cpuUsage = new CpuUsageSampler();
        cpuUsage.Sample();
        var cpuUsageMs = BenchOne("CPU 负载 (GetSystemTimes)", 200, () => cpuUsage.Sample());

        var cpuFreq = new CpuFrequencySampler();
        cpuFreq.Sample();
        var cpuFreqMs = BenchOne("CPU 频率 (CallNtPowerInformation)", 200, () => cpuFreq.Sample());

        var powerStatusMs = BenchOne("电源状态 (GetSystemPowerStatus)", 200, () => SystemPowerInfo.Read());
        var thermalMs = BenchOne("温度 (WMI ThermalZone)", 20, () => ThermalInfo.Query());

        Console.WriteLine();
        Console.WriteLine("=== 按 1.5 秒刷新周期折算 CPU 占用(单次耗时取本次实测中位数) ===");
        Console.WriteLine();
        Console.WriteLine("  数据源               单次(ms)   频率(Hz)   每秒占用(ms)   占比");
        Console.WriteLine("  ------------------------------------------------------------------");

        var total = 0.0;
        total += Report("EC 16 寄存器", ecMs, 1 / 1.5);
        total += Report("CPU 功耗 PDH", powerMs, 0.5);
        total += Report("GPU NVML", gpuMs, 1 / 1.5);
        total += Report("CPU 负载+频率", cpuUsageMs + cpuFreqMs, 1 / 1.5);
        total += Report("电源状态", powerStatusMs, 1 / 1.5);
        total += Report("温度 WMI", thermalMs, 0.5);

        Console.WriteLine("  ------------------------------------------------------------------");
        Console.WriteLine($"  合计 {total:F2} ms/s  →  约 {total / 10:F2}% 单核占用");
        Console.WriteLine();

        return 0;
    }

    private static double Report(string name, double ms, double hz)
    {
        if (double.IsNaN(ms))
        {
            Console.WriteLine($"  {name,-20}    不可用");
            return 0;
        }

        var perSecond = ms * hz;
        Console.WriteLine($"  {name,-20} {ms,7:F3}   {hz,6:F2}     {perSecond,8:F3}      {perSecond / 10,5:F2}%");
        return perSecond;
    }

    private static double BenchOne<T>(string name, int iterations, Func<T> action)
    {
        var sw = new Stopwatch();
        try
        {
            action();
        }
        catch
        {
            Console.WriteLine($"{name,-36} 不可用");
            return double.NaN;
        }

        var times = new List<double>(iterations);
        var failures = 0;

        for (var i = 0; i < iterations; i++)
        {
            sw.Restart();
            try
            {
                action();
            }
            catch
            {
                failures++;
                continue;
            }
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        if (times.Count == 0)
        {
            Console.WriteLine($"{name,-36} 全部失败 ({failures}/{iterations})");
            return double.NaN;
        }

        times.Sort();
        var n = times.Count;
        var avg = times.Average();
        var median = n % 2 == 0 ? (times[n / 2 - 1] + times[n / 2]) / 2.0 : times[n / 2];
        var p95Index = Math.Clamp((int)Math.Ceiling(n * 0.95) - 1, 0, n - 1);
        var p95 = times[p95Index];

        var rate = failures > 0 ? $"   成功 {n}/{iterations}" : "";
        Console.WriteLine($"{name,-36} 平均 {avg,8:F4} ms   中位 {median,8:F4}   P95 {p95,8:F4}{rate}");
        return median;
    }
}
