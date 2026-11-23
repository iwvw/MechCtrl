using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

internal static class LhmOptimize
{
    public static int Run(string[] args)
    {
        Console.WriteLine("=== LHM 优化测试 ===");
        Console.WriteLine();

        TestMode("CPU + GPU(当前配置)", true, true);
        TestMode("仅 CPU", true, false);
        TestMode("仅 GPU", false, true);

        Console.WriteLine();
        Console.WriteLine("=== 关键指标:单次 CPU Update ===");
        Console.WriteLine();

        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = false,
            IsMemoryEnabled = false,
            IsMotherboardEnabled = false,
            IsStorageEnabled = false,
            IsNetworkEnabled = false,
            IsControllerEnabled = false,
        };

        try
        {
            computer.Open();
            var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
            if (cpu is null)
            {
                Console.WriteLine("未检测到 CPU 硬件");
                return 1;
            }

            Console.WriteLine($"CPU 传感器数: {cpu.Sensors.Length}");
            foreach (var g in cpu.Sensors.GroupBy(s => s.SensorType).OrderByDescending(x => x.Count()))
            {
                Console.WriteLine($"  {g.Key,-14} {g.Count(),3}");
            }

            Console.WriteLine();
            cpu.Update();

            var sw = new Stopwatch();
            var samples = new List<double>();

            for (var i = 0; i < 5; i++)
            {
                sw.Restart();
                cpu.Update();
                sw.Stop();
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }

            Console.WriteLine($"连续 5 次: {string.Join(", ", samples.Select(s => $"{s:F1}"))} ms");
            Console.WriteLine($"平均: {samples.Average():F1} ms");
            Console.WriteLine();
            Console.WriteLine($"→ 10 秒刷新时,每秒平均占用 = {samples.Average() / 10:F2} ms");
            Console.WriteLine($"→ 折合单核占比 = {samples.Average() / 100:F2}%");
            Console.WriteLine();
            Console.WriteLine($"→ 60 秒刷新时,每秒平均占用 = {samples.Average() / 60:F2} ms");
            Console.WriteLine($"→ 折合单核占比 = {samples.Average() / 600:F3}%");

            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"运行失败: {ex.Message}");
            return 1;
        }
        finally
        {
            computer.Close();
        }
    }

    private static void TestMode(string name, bool cpuEnabled, bool gpuEnabled)
    {
        var computer = new Computer
        {
            IsCpuEnabled = cpuEnabled,
            IsGpuEnabled = gpuEnabled,
            IsMemoryEnabled = false,
            IsMotherboardEnabled = false,
            IsStorageEnabled = false,
            IsNetworkEnabled = false,
            IsControllerEnabled = false,
        };

        try
        {
            computer.Open();
        }
        catch
        {
            Console.WriteLine($"{name,-28} 打开失败");
            return;
        }

        try
        {
            var sw = new Stopwatch();
            var times = new List<double>();

            foreach (var hw in computer.Hardware)
            {
                hw.Update();
                sw.Restart();
                hw.Update();
                sw.Stop();
                times.Add(sw.Elapsed.TotalMilliseconds);
            }

            var total = times.Sum();
            Console.WriteLine($"{name,-28} {computer.Hardware.Count} 设备  总 {total,6:F1} ms  " +
                              $"({string.Join(" + ", times.Select(t => $"{t:F0}"))})");
        }
        finally
        {
            computer.Close();
        }
    }
}