using MechCtrl.Hardware;

internal static class GpuProbe
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        var cmd = args.Length > 0 ? args[0] : "read";

        switch (cmd)
        {
            case "read":
                ReadAll(ec);
                break;

            case "scan":
                ScanGpuRegs(ec);
                break;

            case "db":
                DbTest(ec);
                break;

            default:
                Console.WriteLine($"未知子命令: {cmd}");
                Console.WriteLine("用法: gpu [read|scan|db]");
                return 2;
        }

        return 0;
    }

    private static void ReadAll(EcTransport ec)
    {
        var gpu = GpuTelemetry.Query();

        Console.WriteLine("=== GPU 遥测 ===");
        if (gpu is null)
        {
            Console.WriteLine("nvidia-smi 不可用");
        }
        else
        {
            Console.WriteLine($"型号      : {gpu.Name}");
            Console.WriteLine($"驱动      : {gpu.DriverVersion}");
            Console.WriteLine($"温度      : {gpu.TemperatureC}°C");
            Console.WriteLine($"利用率    : {gpu.UtilizationPercent}%");
            Console.WriteLine($"功耗      : {gpu.PowerWatts:N1} W");
            Console.WriteLine($"默认上限  : {gpu.PowerDefaultWatts:N1} W");
            Console.WriteLine($"最大上限  : {gpu.PowerMaxWatts:N1} W");
            Console.WriteLine($"显存      : {gpu.MemoryUsedMb} / {gpu.MemoryTotalMb} MB");
            Console.WriteLine($"核心/显存 : {gpu.CoreClockMhz} / {gpu.MemClockMhz} MHz");
        }

        Console.WriteLine();
        Console.WriteLine("=== GPU 功耗 EC 寄存器（open-revo WideCtgp 布局）===");
        foreach (var (name, addr) in new (string, ushort)[]
        {
            ("DB_CTRL1", 0x0743),
            ("TGP_OFFSET", 0x0744),
            ("DB_FLAG1", 0x0745),
            ("DB_WATTS1", 0x0746),
            ("DB_CTRL2", 0x07C4),
            ("DB_FLAG2", 0x07D4),
            ("DB_WATTS2", 0x07D5),
        })
        {
            Console.WriteLine($"{name,-12} (0x{addr:X4}) = 0x{ec.Read(addr):X2}  ({ec.Read(addr)})");
        }
    }

    private static void ScanGpuRegs(EcTransport ec)
    {
        Console.WriteLine("=== 0x0700-0x07FF 中值为 0x00-0x50 的寄存器（候选功耗值）===");
        Console.WriteLine("GPU 功耗通常 5-140W，DB 通常 5-25W");
        Console.WriteLine();

        for (var addr = 0x0700; addr < 0x0800; addr++)
        {
            var v = ec.Read((ushort)addr);
            if (v is >= 5 and <= 140)
            {
                Console.WriteLine($"0x{addr:X4} = {v,3}W");
            }
        }
    }

    private static void DbTest(EcTransport ec)
    {
        Console.WriteLine("=== Dynamic Boost 写入测试 ===");
        Console.WriteLine("WideCtgp 规则：");
        Console.WriteLine("  · DB_FLAG1 必须保持 0xFF（握手）");
        Console.WriteLine("  · DB_CTRL1 = 0x07 开 DB，0x05 关 DB");
        Console.WriteLine("  · DB_WATTS1 = DB 瓦数");
        Console.WriteLine();

        var origCtrl = ec.Read(0x0743);
        var origFlag = ec.Read(0x0745);
        var origWatts = ec.Read(0x0746);

        Console.WriteLine($"原始: CTRL=0x{origCtrl:X2}  FLAG=0x{origFlag:X2}  WATTS={origWatts}W");
        Console.WriteLine();

        Console.WriteLine("步骤 1: 建立 FLAG1 握手 (写 0xFF)");
        ec.Write(0x0745, 0xFF);
        Thread.Sleep(200);
        Console.WriteLine($"  FLAG1 -> 0x{ec.Read(0x0745):X2}");
        Console.WriteLine();

        Console.WriteLine("步骤 2: 写入 DB_WATTS1 = 15W");
        ec.Write(0x0746, 15);
        Thread.Sleep(200);
        Console.WriteLine($"  WATTS1 -> {ec.Read(0x0746)}W");
        Console.WriteLine();

        Console.WriteLine("步骤 3: 开启 DB (CTRL1 = 0x07)");
        ec.Write(0x0743, 0x07);
        Thread.Sleep(500);
        Console.WriteLine($"  CTRL1 -> 0x{ec.Read(0x0743):X2}");
        Console.WriteLine();

        Console.WriteLine("--- 回读全部 ---");
        Console.WriteLine($"CTRL=0x{ec.Read(0x0743):X2}  FLAG=0x{ec.Read(0x0745):X2}  WATTS={ec.Read(0x0746)}W");
        Console.WriteLine();

        var gpu = GpuTelemetry.Query();
        if (gpu is not null)
        {
            Console.WriteLine($"GPU 当前功耗: {gpu.PowerWatts:N1}W");
        }

        Console.WriteLine();
        Console.WriteLine("--- 恢复原值 ---");
        ec.Write(0x0743, origCtrl);
        ec.Write(0x0746, origWatts);
        ec.Write(0x0745, origFlag);
        Thread.Sleep(300);
        Console.WriteLine($"CTRL=0x{ec.Read(0x0743):X2}  FLAG=0x{ec.Read(0x0745):X2}  WATTS={ec.Read(0x0746)}W");
    }
}
