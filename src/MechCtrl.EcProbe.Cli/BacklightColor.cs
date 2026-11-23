using MechCtrl.Hardware;

internal static class BacklightColor
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        var cmd = args.Length > 0 ? args[0] : "cycle";

        if (cmd == "set")
        {
            if (args.Length < 4 ||
                !byte.TryParse(args[1], out var r) ||
                !byte.TryParse(args[2], out var g) ||
                !byte.TryParse(args[3], out var b))
            {
                PrintUsage();
                return 2;
            }

            RunGuarded(ec, () => SetColor(ec, r, g, b));
            return 0;
        }

        if (cmd == "cycle")
        {
            RunGuarded(ec, () => CycleColors(ec));
            return 0;
        }

        if (cmd == "brightness")
        {
            RunGuarded(ec, () => CycleBrightness(ec));
            return 0;
        }

        if (cmd == "off-test")
        {
            RunGuarded(ec, () => SetOff(ec));
            return 0;
        }

        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("命令:");
        Console.WriteLine("  cycle                    循环 6 种颜色");
        Console.WriteLine("  set <r> <g> <b>          设置颜色 (0-255)");
        Console.WriteLine("  brightness               循环 4 档亮度");
        Console.WriteLine("  off-test                 关闭背光 5 秒后自动重开");
    }

    private static readonly ushort[] TrackedRegisters = { 0x078C, 0x0767, 0x0769, 0x076A, 0x076B };

    private static void RunGuarded(EcTransport ec, Action action)
    {
        var backup = new Dictionary<ushort, byte>();
        foreach (var addr in TrackedRegisters)
        {
            backup[addr] = ec.Read(addr);
        }

        using var guard = new EcRestoreGuard(ec, backup);
        action();
    }

    /// <summary>
    /// 按 open-revo apply_single_zone_ec 的完整协议写入。
    /// </summary>
    public static void Apply(EcTransport ec, bool enabled, byte brightnessLevel, byte r, byte g, byte b)
    {
        var curBl = ec.Read(EcRegisters.BacklightWhite);

        byte newBl;
        if (enabled && brightnessLevel > 0)
        {
            newBl = (byte)(curBl & ~0x02);   // bit1 清零 = 启用供电
            newBl = (byte)(newBl & 0x0F);    // 清高 4 位
            var highNibble = brightnessLevel switch
            {
                1 => (byte)0x30,
                2 => (byte)0x50,
                3 => (byte)0x70,
                _ => (byte)0x90,
            };
            newBl |= highNibble;
        }
        else
        {
            newBl = (byte)((curBl & 0x0D) | 0x12);
        }

        ec.Write(EcRegisters.BacklightWhite, newBl);
        Thread.Sleep(60);

        // 锁存 1
        var trig = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)(trig | 0x20));
        Thread.Sleep(60);

        // RGB 三通道（0..50 刻度）
        if (!enabled || brightnessLevel == 0)
        {
            ec.Write(0x0769, 0);
            ec.Write(0x076A, 0);
            ec.Write(0x076B, 0);
        }
        else
        {
            ec.Write(0x0769, ScaleTo50(r));
            ec.Write(0x076A, ScaleTo50(g));
            ec.Write(0x076B, ScaleTo50(b));
        }

        Thread.Sleep(60);

        // 锁存 2（清彩虹位 + 置更新位）
        var trig2 = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)((trig2 & ~0x80) | 0x20));
        Thread.Sleep(400);
    }

    private static byte ScaleTo50(byte value)
    {
        if (value == 0)
        {
            return 0;
        }

        return (byte)Math.Clamp(value * 50 / 255, 1, 50);
    }

    private static void SetColor(EcTransport ec, byte r, byte g, byte b)
    {
        Console.WriteLine($"设置颜色 RGB({r},{g},{b}) → 缩放后 ({ScaleTo50(r)},{ScaleTo50(g)},{ScaleTo50(b)})");
        Apply(ec, true, 3, r, g, b);
        Console.WriteLine($"回读 BL=0x{ec.Read(EcRegisters.BacklightWhite):X2}  " +
                          $"RGB=({ec.Read(0x0769)},{ec.Read(0x076A)},{ec.Read(0x076B)})");
    }

    private static void CycleColors(EcTransport ec)
    {
        var colors = new (string Name, byte R, byte G, byte B)[]
        {
            ("红色", 255, 0, 0),
            ("绿色", 0, 255, 0),
            ("蓝色", 0, 0, 255),
            ("黄色", 255, 255, 0),
            ("青色", 0, 255, 255),
            ("白色", 255, 255, 255),
        };

        Console.WriteLine("=== 颜色循环测试 ===");
        Console.WriteLine("每色停留 6 秒，亮度档位固定 3");
        Console.WriteLine();

        foreach (var (name, r, g, b) in colors)
        {
            Console.WriteLine($"--- {name}  RGB({r},{g},{b}) ---");
            Apply(ec, true, 3, r, g, b);

            Console.WriteLine($"    写入 RGB 缩放值 ({ScaleTo50(r)},{ScaleTo50(g)},{ScaleTo50(b)})  " +
                              $"回读 ({ec.Read(0x0769)},{ec.Read(0x076A)},{ec.Read(0x076B)})");

            for (var t = 6; t > 0; t--)
            {
                Console.Write($"\r    保持 {t} 秒   ");
                Thread.Sleep(1000);
            }

            Console.WriteLine();
        }

        Console.WriteLine();
        Console.WriteLine("恢复白色");
        Apply(ec, true, 3, 255, 255, 255);
    }

    private static void CycleBrightness(EcTransport ec)
    {
        Console.WriteLine("=== 亮度循环测试 ===");
        Console.WriteLine();

        for (byte level = 1; level <= 4; level++)
        {
            Console.WriteLine($"--- 档位 {level} ---");
            Apply(ec, true, level, 255, 255, 255);
            Console.WriteLine($"    BL=0x{ec.Read(EcRegisters.BacklightWhite):X2}");

            for (var t = 5; t > 0; t--)
            {
                Console.Write($"\r    保持 {t} 秒   ");
                Thread.Sleep(1000);
            }

            Console.WriteLine();
        }
    }

    private static void SetOff(EcTransport ec)
    {
        Console.WriteLine("关闭背光测试");
        Apply(ec, false, 0, 0, 0, 0);
        Console.WriteLine($"回读 BL=0x{ec.Read(EcRegisters.BacklightWhite):X2}");
        Console.WriteLine();
        Console.WriteLine("5 秒后重新开启...");
        Thread.Sleep(5000);
        Apply(ec, true, 3, 255, 255, 255);
        Console.WriteLine($"已开启 BL=0x{ec.Read(EcRegisters.BacklightWhite):X2}");
    }
}

internal sealed class EcRestoreGuard : IDisposable
{
    private readonly EcTransport _ec;
    private readonly IReadOnlyDictionary<ushort, byte> _backup;
    private readonly ConsoleCancelEventHandler _handler;
    private int _restored;

    public EcRestoreGuard(EcTransport ec, IReadOnlyDictionary<ushort, byte> backup)
    {
        _ec = ec;
        _backup = backup;
        _handler = OnCancel;
        Console.CancelKeyPress += _handler;
    }

    public void RestoreOnce()
    {
        if (Interlocked.Exchange(ref _restored, 1) != 0)
        {
            return;
        }

        foreach (var (addr, value) in _backup)
        {
            try
            {
                _ec.Write(addr, value);
            }
            catch
            {
            }
        }
    }

    private void OnCancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        Console.WriteLine();
        Console.WriteLine("收到 Ctrl+C，正在恢复寄存器...");
        RestoreOnce();
        Environment.Exit(1);
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= _handler;
    }
}
