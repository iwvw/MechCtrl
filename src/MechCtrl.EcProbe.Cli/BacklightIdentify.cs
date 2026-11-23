using MechCtrl.Hardware;

internal static class BacklightIdentify
{
    private static readonly (string Name, ushort Addr)[] Candidates =
    {
        ("BACKLIGHT_WHITE", 0x078C),
        ("0x078D", 0x078D),
        ("0x078F", 0x078F),
        ("0x0748", 0x0748),
        ("0x0749", 0x0749),
        ("0x074A", 0x074A),
        ("0x074B", 0x074B),
        ("0x07A0", 0x07A0),
        ("0x07A1", 0x07A1),
        ("0x07A2", 0x07A2),
        ("0x07A3", 0x07A3),
    };

    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        var index = 0;
        if (args.Length > 0 && !int.TryParse(args[0], out index))
        {
            Console.WriteLine($"用法: blid <索引 0..{Candidates.Length - 1}>");
            return 2;
        }

        if (index < 0 || index >= Candidates.Length)
        {
            Console.WriteLine($"索引范围 0..{Candidates.Length - 1}");
            return 2;
        }

        var (name, addr) = Candidates[index];
        var orig = ec.Read(addr);

        Console.WriteLine($"候选 #{index}: {name} (0x{addr:X4})");
        Console.WriteLine($"当前值 = 0x{orig:X2}");
        Console.WriteLine();

        var target = orig == 0x00 ? (byte)0x02 : (byte)0x00;
        Console.WriteLine($"即将写入 0x{target:X2}，保持 4 秒。请观察键盘背光。");
        ec.Write(addr, target);
        Thread.Sleep(4000);

        ec.Write(addr, orig);
        Thread.Sleep(300);

        Console.WriteLine($"已恢复 0x{ec.Read(addr):X2}");
        Console.WriteLine();
        Console.WriteLine($"问题：写入 0x{target:X2} 期间，键盘背光{(target == 0 ? "熄灭" : "亮起")}了吗？");

        return 0;
    }
}
