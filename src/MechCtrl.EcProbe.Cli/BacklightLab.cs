using MechCtrl.Hardware;

internal static class BacklightLab
{
    private static readonly (string Name, ushort Addr, string Note)[] Candidates =
    {
        ("BACKLIGHT_WHITE", 0x078C, "open-revo 声明的白色背光亮度"),
        ("0x078D", 0x078D, "BACKLIGHT_WHITE + 1"),
        ("0x078E", 0x078E, "SUPPORT_BYTE6（勿长期改动）"),
        ("0x078F", 0x078F, "SUPPORT_BYTE6 + 1"),
        ("0x0748", 0x0748, "当前值 0x80"),
        ("0x0749", 0x0749, "0x0748 + 1"),
        ("0x074A", 0x074A, "0x0748 + 2"),
        ("0x074B", 0x074B, "0x0748 + 3"),
        ("0x07A0", 0x07A0, "高区段"),
        ("0x07A1", 0x07A1, "高区段"),
        ("0x07A2", 0x07A2, "高区段"),
        ("0x07A3", 0x07A3, "高区段"),
        ("0x0769", 0x0769, "RGB_RED"),
        ("0x076A", 0x076A, "RGB_GREEN（当前 0x32）"),
        ("0x076B", 0x076B, "RGB_BLUE（当前 0x32）"),
        ("0x0782", 0x0782, "当前 0x18"),
        ("0x0760", 0x0760, "当前 0x0B"),
        ("0x07C4", 0x07C4, "当前 0x28"),
        ("0x07C8", 0x07C8, "当前 0x20"),
        ("0x07CA", 0x07CA, "当前 0x81"),
    };

    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用，需管理员权限");
            return 1;
        }

        Console.WriteLine("╔══════════════════════════════════════════════════════════╗");
        Console.WriteLine("║        键盘背光寄存器人工标定实验                        ║");
        Console.WriteLine("╚══════════════════════════════════════════════════════════╝");
        Console.WriteLine();
        Console.WriteLine("规则：");
        Console.WriteLine("  · 每个候选寄存器会先读出原值，写入测试值，保持 5 秒，然后恢复");
        Console.WriteLine("  · 你只需观察键盘背光（开关 / 亮度 / 颜色）");
        Console.WriteLine("  · 看到变化就输入 y，没变化直接回车");
        Console.WriteLine("  · 输入 q 可随时退出（所有寄存器会自动恢复）");
        Console.WriteLine();

        var backup = Backup(ec);
        using var guard = new EcRestoreGuard(ec, backup);
        Console.WriteLine($"已备份 {backup.Count} 个寄存器原值");
        Console.WriteLine("  (按 Ctrl+C 中断会自动恢复备份)");
        Console.WriteLine();
        Console.WriteLine("准备就绪，按回车开始...");
        Console.ReadLine();

        var hits = new List<string>();

        for (var i = 0; i < Candidates.Length; i++)
        {
            var (name, addr, note) = Candidates[i];
            var orig = ec.Read(addr);

            // 测试值选择：0 与非 0 各试一次
            var testValues = orig == 0x00
                ? new byte[] { 0x02, 0x01 }
                : new byte[] { 0x00, (byte)(orig ^ 0xFF) };

            Console.WriteLine($"─────────────────────────────────────────────────────────");
            Console.WriteLine($"[{i + 1}/{Candidates.Length}] {name}  (0x{addr:X4})   {note}");
            Console.WriteLine($"       原值 = 0x{orig:X2} ({orig})");

            var observed = false;
            foreach (var test in testValues)
            {
                Console.WriteLine($"       写入 0x{test:X2} ... 保持 5 秒，请看键盘");
                ec.Write(addr, test);
                Thread.Sleep(5000);

                var readback = ec.Read(addr);
                ec.Write(addr, orig);
                Thread.Sleep(600);

                Console.WriteLine($"       已恢复（回读 0x{ec.Read(addr):X2}）");
                Console.Write($"       写入 0x{test:X2} 期间背光有变化吗？(y/N/q) ");
                var answer = Console.ReadLine()?.Trim().ToLowerInvariant();

                if (answer == "q")
                {
                    Console.WriteLine();
                    Console.WriteLine("已中断，正在恢复所有寄存器...");
                    Restore(ec, backup);
                    PrintSummary(hits);
                    return 0;
                }

                if (answer == "y")
                {
                    observed = true;
                    hits.Add($"{name} (0x{addr:X4}): 原值 0x{orig:X2} → 写入 0x{test:X2} 有反应");
                    Console.WriteLine("       ✓ 已记录");
                    break;
                }
            }

            if (!observed)
            {
                Console.WriteLine("       ✗ 无反应");
            }

            Console.WriteLine();
        }

        Restore(ec, backup);
        PrintSummary(hits);
        return 0;
    }

    private static Dictionary<ushort, byte> Backup(EcTransport ec)
    {
        var dict = new Dictionary<ushort, byte>();
        foreach (var (_, addr, _) in Candidates)
        {
            dict[addr] = ec.Read(addr);
        }

        return dict;
    }

    private static void Restore(EcTransport ec, Dictionary<ushort, byte> backup)
    {
        foreach (var (addr, value) in backup)
        {
            ec.Write(addr, value);
        }

        Console.WriteLine($"已恢复全部 {backup.Count} 个寄存器");
    }

    private static void PrintSummary(List<string> hits)
    {
        Console.WriteLine();
        Console.WriteLine("╔══════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  实验结果                                                ║");
        Console.WriteLine("╚══════════════════════════════════════════════════════════╝");

        if (hits.Count == 0)
        {
            Console.WriteLine("没有任何寄存器产生可见变化。");
            Console.WriteLine();
            Console.WriteLine("可能原因：");
            Console.WriteLine("  1. 背光由 EC 内部状态机管理，不接受直接 RAM 写入");
            Console.WriteLine("  2. 需要先触发某个使能位（如 TRIGGER_BYTE）才生效");
            Console.WriteLine("  3. 背光走独立的 HID/ACPI 通道，与 EC RAM 无关");
            Console.WriteLine("  4. 该机型键盘为单色背光，仅 Fn 快捷键控制");
        }
        else
        {
            Console.WriteLine("有效寄存器：");
            foreach (var hit in hits)
            {
                Console.WriteLine($"  · {hit}");
            }
        }

        Console.WriteLine();
        Console.WriteLine("按回车退出...");
        Console.ReadLine();
    }
}
