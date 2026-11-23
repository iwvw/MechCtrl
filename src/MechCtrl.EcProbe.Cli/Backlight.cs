using MechCtrl.Hardware;

internal static class Backlight
{
    private static readonly (string Name, ushort Addr, byte[] Levels)[] Candidates =
    {
        ("BACKLIGHT_WHITE (0x078C)", 0x078C, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x078D", 0x078D, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x078F", 0x078F, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x0748", 0x0748, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x0749", 0x0749, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x074A", 0x074A, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x074B", 0x074B, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x07A0", 0x07A0, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x07A1", 0x07A1, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x07A2", 0x07A2, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
        ("0x07A3", 0x07A3, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }),
    };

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
                ReadBacklight(ec);
                break;

            case "try":
                TryLevels(ec);
                break;

            case "sweep":
                SweepAll(ec);
                break;

            case "restore":
                Restore(ec);
                break;

            default:
                Console.WriteLine("命令: read | try | sweep | restore");
                return 2;
        }

        return 0;
    }

    private static void ReadBacklight(EcTransport ec)
    {
        Console.WriteLine("=== 键盘背光相关寄存器 ===");
        Console.WriteLine($"BACKLIGHT_WHITE (0x078C) = 0x{ec.Read(0x078C):X2}");
        Console.WriteLine($"MODE_INDEX      (0x07AB) = 0x{ec.Read(0x07AB):X2}");
        Console.WriteLine($"0x078D                   = 0x{ec.Read(0x078D):X2}");
        Console.WriteLine($"0x078F                   = 0x{ec.Read(0x078F):X2}");
        Console.WriteLine($"0x0748                   = 0x{ec.Read(0x0748):X2}");
        Console.WriteLine($"RGB_R/G/B (0x0769-6B)    = 0x{ec.Read(0x0769):X2} / 0x{ec.Read(0x076A):X2} / 0x{ec.Read(0x076B):X2}");

        var backup = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            "ec_backlight_backup.txt");
        var lines = new List<string>();
        foreach (var (name, addr, _) in Candidates)
        {
            lines.Add($"{addr:X4}={ec.Read(addr):X2}");
        }

        File.WriteAllLines(backup, lines);
        Console.WriteLine();
        Console.WriteLine($"已备份 {lines.Count} 个寄存器到 {backup}");
    }

    private static void TryLevels(EcTransport ec)
    {
        Console.WriteLine("=== 键盘背光逐档测试 ===");
        Console.WriteLine("每个候选寄存器依次写入 0→1→2→3→4，每次写入后锁存 TRIGGER_BYTE |= 0x20，停留 1.5 秒。");
        Console.WriteLine("请盯着键盘背光，记录哪个寄存器、哪个档位让灯亮/变亮。");
        Console.WriteLine();

        using var guard = new EcRestoreGuard(ec, Snapshot(ec));

        foreach (var (name, addr, levels) in Candidates)
        {
            var orig = ec.Read(addr);
            Console.WriteLine($"--- {name}  原始=0x{orig:X2} ---");

            foreach (var level in levels)
            {
                ec.Write(addr, level);
                Latch(ec);
                Thread.Sleep(1500);
                Console.Write($"  写入 0x{level:X2} (回读 0x{ec.Read(addr):X2})  ");
                Console.WriteLine();
            }

            ec.Write(addr, orig);
            Latch(ec);
            Thread.Sleep(300);
            Console.WriteLine($"  已恢复 0x{orig:X2}");
            Console.WriteLine();
        }

        Console.WriteLine("测试完成。哪个寄存器有效？");
    }

    private static void SweepAll(EcTransport ec)
    {
        Console.WriteLine("=== 单寄存器粗扫 ===");
        Console.WriteLine("对每个候选写入 0x02，锁存后停留 2 秒，观察背光是否点亮。");
        Console.WriteLine();

        using var guard = new EcRestoreGuard(ec, Snapshot(ec));

        foreach (var (name, addr, _) in Candidates)
        {
            var orig = ec.Read(addr);
            Console.WriteLine($">>> {name}  原始=0x{orig:X2}  写入 0x02，观察 2 秒...");

            ec.Write(addr, 0x02);
            Latch(ec);
            Thread.Sleep(2000);

            ec.Write(addr, orig);
            Latch(ec);
            Thread.Sleep(400);
            Console.WriteLine($"    已恢复 0x{ec.Read(addr):X2}");
            Console.WriteLine();
        }
    }

    private static Dictionary<ushort, byte> Snapshot(EcTransport ec)
    {
        var dict = new Dictionary<ushort, byte>();
        foreach (var (_, addr, _) in Candidates)
        {
            dict[addr] = ec.Read(addr);
        }

        return dict;
    }

    private static void Latch(EcTransport ec)
    {
        var trig = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)((trig & ~0x80) | 0x20));
    }

    private static void Restore(EcTransport ec)
    {
        var backup = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            "ec_backlight_backup.txt");

        if (!File.Exists(backup))
        {
            Console.WriteLine("无备份文件");
            return;
        }

        foreach (var line in File.ReadAllLines(backup))
        {
            var parts = line.Split('=');
            if (parts.Length != 2)
            {
                continue;
            }

            var addr = Convert.ToUInt16(parts[0], 16);
            var value = Convert.ToByte(parts[1], 16);
            ec.Write(addr, value);
            Console.WriteLine($"0x{addr:X4} 恢复为 0x{value:X2}");
        }
    }
}
