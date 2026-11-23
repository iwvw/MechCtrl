using System.Diagnostics;
using MechCtrl.Hardware;

internal static class ThreadBench
{
    public static int Run(string[] args)
    {
        Console.WriteLine("=== 单线程隔离测试（各跑 15 秒）===");
        Console.WriteLine();

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        var addrs = new ushort[]
        {
            0x07AB, 0x0751, 0x0767, 0x0768, 0x0741,
            0x0464, 0x0465, 0x046C, 0x046B,
            0x07A6, 0x07B9, 0x07D0, 0x07C3, 0x0706,
            0x0726, 0x0727,
        };

        // 1. EC 轮询
        Test("EC 轮询 1.5s", 15, 1500, () => ec.ReadMany(addrs));

        // 2. PDH 功耗
        using (var pdh = new CpuPowerSampler())
        {
            pdh.Sample();
            Test("PDH 功耗 2s", 15, 2000, () => pdh.Sample());
        }

        // 3. NVML
        using (var gpu = new GpuSampler())
        {
            gpu.Sample();
            Test("NVML GPU 1.5s", 15, 1500, () => gpu.Sample());
        }

        // 5. 空转基准
        Test("空转（wait 循环）", 15, 1500, () => true);

        return 0;
    }

    private static void Test(string name, int seconds, int intervalMs, Func<object?> action)
    {
        var proc = Process.GetCurrentProcess();
        var cpuStart = proc.TotalProcessorTime.TotalMilliseconds;
        var sw = Stopwatch.StartNew();
        var count = 0;
        var failures = 0;

        while (sw.Elapsed.TotalSeconds < seconds)
        {
            try { action(); } catch { failures++; }
            count++;
            Thread.Sleep(intervalMs);
        }

        sw.Stop();
        proc.Refresh();
        var cpuMs = proc.TotalProcessorTime.TotalMilliseconds - cpuStart;
        var pct = cpuMs / sw.Elapsed.TotalMilliseconds * 100;

        Console.WriteLine($"{name,-24} 采样 {count,3} 次   CPU {cpuMs,7:N0} ms = {pct,5:F2}%   单次 {cpuMs / Math.Max(count, 1),7:F3} ms");
        if (failures > 0)
        {
            Console.WriteLine($"{name,-24} 失败 {failures} 次");
        }
    }
}

