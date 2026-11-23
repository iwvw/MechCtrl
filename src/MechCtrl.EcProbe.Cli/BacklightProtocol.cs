using MechCtrl.Hardware;

internal static class BacklightProtocol
{
    private const ushort AddrCustomMode = 0x0706;

    private static readonly ushort[] BackupRegisters =
    {
        0x078C, 0x0767, 0x0769, 0x076A, 0x076B,
        0x078D, 0x078F, 0x0748, 0x0749, 0x074A, 0x074B,
        0x07A0, 0x07A1, 0x07A2, 0x07A3,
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
                ReadState(ec);
                break;

            case "latch":
                LatchTest(ec);
                break;

            case "single":
                SingleZoneTest(ec);
                break;

            case "mono":
                MonochromeTest(ec);
                break;

            case "probe":
                ProbeAll(ec);
                break;

            case "restore":
                Restore(ec);
                break;

            default:
                Console.WriteLine("命令: read | latch | single | mono | probe | restore");
                return 2;
        }

        return 0;
    }

    private static void ReadState(EcTransport ec)
    {
        Console.WriteLine("=== 键盘背光协议状态 ===");
        Console.WriteLine();

        var bl = ec.Read(EcRegisters.BacklightWhite);
        var trig = ec.Read(EcRegisters.TriggerByte);
        var rgbCtrl = ec.Read(0x07C5);
        var sup2 = ec.Read(EcRegisters.SupportByte2);

        Console.WriteLine($"BACKLIGHT_WHITE (0x078C) = 0x{bl:X2}  ({bl:D3} = 0b{Convert.ToString(bl, 2).PadLeft(8, '0')})");
        Console.WriteLine($"  bit0 单色模式使能 = {(bl & 0x01) != 0}");
        Console.WriteLine($"  bit1 供电禁用     = {(bl & 0x02) != 0}");
        Console.WriteLine($"  bit4 锁存提交标志 = {(bl & 0x10) != 0}  (EC 自动清除)");
        Console.WriteLine($"  bit7:4 亮度档位   = 0x{bl >> 4:X1}  (回读 0x2/0x4/0x6/0x8 = 1~4 档;写入值 0x3/0x5/0x7/0x9)");
        Console.WriteLine($"  低4位             = 0x{bl & 0x0F:X1}");
        Console.WriteLine();

        Console.WriteLine($"TRIGGER_BYTE (0x0767)    = 0x{trig:X2}");
        Console.WriteLine($"  bit5 (0x20) RGB_KB 锁存 = {(trig & 0x20) != 0}");
        Console.WriteLine($"  bit7 (0x80) 彩虹模式    = {(trig & 0x80) != 0}");
        Console.WriteLine($"  bit0 (0x01) WinLock     = {(trig & 0x01) != 0}");
        Console.WriteLine($"  bit2 (0x04) FanBoost    = {(trig & 0x04) != 0}");
        Console.WriteLine();

        Console.WriteLine($"RGB_RED   (0x0769) = {ec.Read(0x0769)}");
        Console.WriteLine($"RGB_GREEN (0x076A) = {ec.Read(0x076A)}");
        Console.WriteLine($"RGB_BLUE  (0x076B) = {ec.Read(0x076B)}");
        Console.WriteLine($"RGB_CONTROL (0x07C5) = 0x{rgbCtrl:X2}");
        Console.WriteLine($"SUPPORT2  (0x0766) = 0x{sup2:X2}   RGB键盘bit2={(sup2 & 0x04) != 0}");
    }

    private static void LatchTest(EcTransport ec)
    {
        Console.WriteLine("=== 锁存测试：只改 TRIGGER_BYTE |= 0x20 ===");
        Console.WriteLine("如果当前灯是灭的，写入锁存后可能点亮；如果是亮的，可能刷新。");
        Console.WriteLine();

        SaveBackup(ec);

        var before = ec.Read(EcRegisters.TriggerByte);
        Console.WriteLine($"TRIGGER_BYTE 前 = 0x{before:X2}");

        ec.Write(EcRegisters.TriggerByte, (byte)(before | 0x20));
        Thread.Sleep(300);

        var after = ec.Read(EcRegisters.TriggerByte);
        Console.WriteLine($"TRIGGER_BYTE 后 = 0x{after:X2}  (EC 自动清零说明是锁存器)");
        Console.WriteLine();
        Console.WriteLine("观察键盘：有变化吗？");
    }

    private static void SingleZoneTest(EcTransport ec)
    {
        Console.WriteLine("=== 单区 RGB 键盘完整协议测试 ===");
        Console.WriteLine("按 open-revo 的 apply_single_zone_ec 实现：");
        Console.WriteLine("  1. 写 BACKLIGHT_WHITE（清 bit1 供电禁用 + 设置亮度高 4 位）");
        Console.WriteLine("  2. 写 TRIGGER_BYTE |= 0x20 锁存");
        Console.WriteLine("  3. 写 RGB_R/G/B（0..50 刻度）");
        Console.WriteLine("  4. 再写 TRIGGER_BYTE 提交");
        Console.WriteLine();

        SaveBackup(ec);

        var origBl = ec.Read(EcRegisters.BacklightWhite);
        var origTrig = ec.Read(EcRegisters.TriggerByte);
        var origR = ec.Read(0x0769);
        var origG = ec.Read(0x076A);
        var origB = ec.Read(0x076B);

        Console.WriteLine($"原始: BL=0x{origBl:X2} TRIG=0x{origTrig:X2} RGB=({origR},{origG},{origB})");
        Console.WriteLine();

        for (var level = 1; level <= 4; level++)
        {
            Console.WriteLine($"--- 亮度档位 {level} ---");

            var highNibble = level switch
            {
                1 => (byte)0x30,
                2 => (byte)0x50,
                3 => (byte)0x70,
                _ => (byte)0x90,
            };

            var newBl = (byte)((origBl & 0x0F) | highNibble);
            newBl = (byte)(newBl & ~0x02);
            newBl = (byte)(newBl & ~0x01);

            ec.Write(EcRegisters.BacklightWhite, newBl);
            Thread.Sleep(80);

            var trig = ec.Read(EcRegisters.TriggerByte);
            ec.Write(EcRegisters.TriggerByte, (byte)(trig | 0x20));
            Thread.Sleep(80);

            ec.Write(0x0769, 50);
            ec.Write(0x076A, 40);
            ec.Write(0x076B, 40);
            Thread.Sleep(80);

            var trig2 = ec.Read(EcRegisters.TriggerByte);
            ec.Write(EcRegisters.TriggerByte, (byte)((trig2 & ~0x80) | 0x20));
            Thread.Sleep(500);

            Console.WriteLine($"  写入 BL=0x{newBl:X2}  回读 0x{ec.Read(EcRegisters.BacklightWhite):X2}   " +
                              $"RGB=({ec.Read(0x0769)},{ec.Read(0x076A)},{ec.Read(0x076B)})");

            for (var t = 8; t > 0; t--)
            {
                Console.Write($"\r  >>> 档位 {level}/4 保持中... {t} 秒   ");
                Thread.Sleep(1000);
            }

            Console.WriteLine();
        }

        // 恢复
        ec.Write(EcRegisters.BacklightWhite, origBl);
        ec.Write(0x0769, origR);
        ec.Write(0x076A, origG);
        ec.Write(0x076B, origB);
        Thread.Sleep(100);
        ec.Write(EcRegisters.TriggerByte, (byte)(ec.Read(EcRegisters.TriggerByte) | 0x20));

        Console.WriteLine();
        Console.WriteLine($"已恢复: BL=0x{ec.Read(EcRegisters.BacklightWhite):X2} RGB=({ec.Read(0x0769)},{ec.Read(0x076A)},{ec.Read(0x076B)})");
    }

    private static void MonochromeTest(EcTransport ec)
    {
        Console.WriteLine("=== 单色白光协议测试（apply_monochrome_white_ec）===");
        Console.WriteLine();

        SaveBackup(ec);

        var origBl = ec.Read(EcRegisters.BacklightWhite);
        Console.WriteLine($"原始 BACKLIGHT_WHITE = 0x{origBl:X2}");
        Console.WriteLine();

        // 开灯：level 2 = 0x40 亮度
        var target = (byte)((origBl & ~0x02 & 0x0F) | 0x40 | 0x01);
        Console.WriteLine($"写入 0x{target:X2}（单色模式 bit0=1, 亮度 0x40）");
        ec.Write(EcRegisters.BacklightWhite, target);
        Thread.Sleep(50);

        var trig = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)(trig | 0x20));
        Thread.Sleep(1000);

        Console.WriteLine($"回读 = 0x{ec.Read(EcRegisters.BacklightWhite):X2}");
        Console.WriteLine("→ 键盘亮了吗？");
        Console.WriteLine();
        Console.WriteLine("5 秒后恢复原值...");
        Thread.Sleep(5000);

        ec.Write(EcRegisters.BacklightWhite, origBl);
        Thread.Sleep(50);
        ec.Write(EcRegisters.TriggerByte, (byte)(ec.Read(EcRegisters.TriggerByte) | 0x20));
        Console.WriteLine($"已恢复 0x{ec.Read(EcRegisters.BacklightWhite):X2}");
    }

    private static void ProbeAll(EcTransport ec)
    {
        Console.WriteLine("=== 全部灯效相关寄存器 ===");
        Console.WriteLine();

        var regs = new (string Name, ushort Addr)[]
        {
            ("BACKLIGHT_WHITE", 0x078C),
            ("TRIGGER_BYTE", 0x0767),
            ("STATUS_BYTE", 0x0768),
            ("RGB_RED", 0x0769),
            ("RGB_GREEN", 0x076A),
            ("RGB_BLUE", 0x076B),
            ("RGB_CONTROL", 0x07C5),
            ("SUPPORT1", 0x0765),
            ("SUPPORT2", 0x0766),
            ("SUPPORT6", 0x078E),
            ("MODE_INDEX", 0x07AB),
            ("LIGHTBAR_CTRL", 0x0748),
            ("REDBAR", 0x0749),
            ("GREENBAR", 0x074A),
            ("BLUEBAR", 0x074B),
            ("AP_OEM_BYTE", 0x0741),
            ("CUSTOM_MODE", 0x0706),
        };

        foreach (var (name, addr) in regs)
        {
            var v = ec.Read(addr);
            Console.WriteLine($"{name,-16} 0x{addr:X4} = 0x{v:X2}  ({v,3})");
        }

        Console.WriteLine();
        Console.WriteLine("=== 扫描 0x0700-0x0800 中的非零值 ===");
        for (var addr = 0x0700; addr < 0x0800; addr++)
        {
            var v = ec.Read((ushort)addr);
            if (v != 0)
            {
                Console.WriteLine($"  0x{addr:X4} = 0x{v:X2}  ({v,3})");
            }
        }
    }

    private static string BackupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        "ec_lighting_backup.txt");

    private static void SaveBackup(EcTransport ec)
    {
        var lines = new List<string>();
        foreach (var addr in BackupRegisters)
        {
            lines.Add($"{addr:X4}={ec.Read(addr):X2}");
        }

        File.WriteAllLines(BackupPath, lines);
        Console.WriteLine($"已快照 {lines.Count} 个寄存器到 {BackupPath}");
        Console.WriteLine();
    }

    private static void Restore(EcTransport ec)
    {
        var backup = BackupPath;

        if (!File.Exists(backup))
        {
            Console.WriteLine("无备份");
            return;
        }

        foreach (var line in File.ReadAllLines(backup))
        {
            var p = line.Split('=');
            if (p.Length != 2)
            {
                continue;
            }

            var addr = Convert.ToUInt16(p[0], 16);
            var val = Convert.ToByte(p[1], 16);
            ec.Write(addr, val);
            Console.WriteLine($"0x{addr:X4} ← 0x{val:X2}");
        }

        Thread.Sleep(80);
        var trig = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)((trig & ~0x80) | 0x20));
        Console.WriteLine("已锁存 TRIGGER_BYTE |= 0x20");
    }
}
