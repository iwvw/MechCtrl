using System.Diagnostics;
using MechCtrl.Hardware;

internal static class Bench
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine("=== 数据源耗时基准 ===");
        Console.WriteLine();

        BenchOne("EC 单次读 (1 寄存器)", 50, () => ec.Read(EcRegisters.MainFanRpmHigh));

        var batchAddrs = new ushort[]
        {
            EcRegisters.ModeIndex, EcRegisters.FanBoostClamp,
            EcRegisters.StatusByte, EcRegisters.TriggerByte,
            EcRegisters.ApOemByte,
            EcRegisters.MainFanRpmHigh, EcRegisters.MainFanRpmLow,
            EcRegisters.SecondFanRpmHigh, EcRegisters.SecondFanRpmLow,
            EcRegisters.BatteryProtectionMode, EcRegisters.BatteryLimitUp,
            EcRegisters.BatteryLimitDown, EcRegisters.PlatformRealId,
            0x0706,
        };

        BenchOne("EC 批量读 (14 寄存器)", 50, () => ec.ReadMany(batchAddrs));

        var cpuUsage = new CpuUsageSampler();
        cpuUsage.Sample();
        BenchOne("CpuUsageSampler.Sample()", 50, () => cpuUsage.Sample());

        var cpuFreq = new CpuFrequencySampler();
        cpuFreq.Sample();
        BenchOne("CpuFrequencySampler.Sample()", 50, () => cpuFreq.Sample());

        BenchOne("SystemPowerInfo.Read()", 50, () => SystemPowerInfo.Read());

        BenchOne("ThermalInfo.Query() [WMI]", 10, () => ThermalInfo.Query());

        using var gpuSampler = new GpuSampler();
        var first = gpuSampler.Sample();
        Console.WriteLine($"GPU 采样方式: {(gpuSampler.UsingNvml ? "NVML (DLL 直连)" : "nvidia-smi (子进程)")}");
        if (first is not null)
        {
            Console.WriteLine($"  型号 {first.Name}  驱动 {first.DriverVersion}");
            Console.WriteLine($"  {first.TemperatureC}°C  {first.UtilizationPercent}%  {first.PowerWatts:F1}W / {first.PowerMaxWatts:F0}W");
        }

        BenchOne("GpuSampler.Sample()", 50, () => gpuSampler.Sample());

        BenchOne("GpuTelemetry.Query() [nvidia-smi]", 5, () => GpuTelemetry.Query());

        Console.WriteLine();
        Console.WriteLine("=== 模拟 LiveMonitor 单次全量采集 ===");
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            ec.ReadMany(batchAddrs);
            SystemPowerInfo.Read();
            cpuUsage.Sample();
            cpuFreq.Sample();
            gpuSampler.Sample();
        }
        sw.Stop();
        Console.WriteLine($"平均 {sw.Elapsed.TotalMilliseconds / 20:F2} ms/次  →  理论 {20 / sw.Elapsed.TotalSeconds:F0} Hz");

        return 0;
    }

    private static void BenchOne<T>(string name, int iterations, Func<T> action)
    {
        action();

        var times = new double[iterations];
        var sw = new Stopwatch();

        for (var i = 0; i < iterations; i++)
        {
            sw.Restart();
            action();
            sw.Stop();
            times[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        var avg = times.Average();
        var median = iterations % 2 == 0
            ? (times[iterations / 2 - 1] + times[iterations / 2]) / 2.0
            : times[iterations / 2];
        var p95Index = Math.Clamp((int)Math.Ceiling(iterations * 0.95) - 1, 0, iterations - 1);
        var p95 = times[p95Index];
        var max = times[^1];

        Console.WriteLine($"{name,-34} 平均 {avg,8:F3} ms   中位 {median,8:F3}    P95 {p95,8:F3}    最大 {max,8:F3}");
    }
}
