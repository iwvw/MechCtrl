using MechCtrl.Hardware;

internal static class EcPollTest
{
    public static int Run(string[] args)
    {
        var seconds = args.Length > 0 && int.TryParse(args[0], out var s) && s > 0 ? s : 30;

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine("=== EC 寄存器轮询监听测试 ===");
        Console.WriteLine($"每 200ms 轮询一次，持续 {seconds} 秒");
        Console.WriteLine("请按机身模式切换键 4-5 次");
        Console.WriteLine();

        var watchRegs = new (string Name, ushort Addr)[]
        {
            ("MODE_INDEX", EcRegisters.ModeIndex),
            ("FAN_CLAMP", EcRegisters.FanBoostClamp),
            ("TRIGGER", EcRegisters.TriggerByte),
            ("STATUS", EcRegisters.StatusByte),
            ("CUSTOM_MODE", 0x0706),
            ("AC_RECOVERY", EcRegisters.AcRecovery),
            ("CAMERA", EcRegisters.CameraCutoff),
            ("TURBO_TRIG", 0x045B),
        };

        var baseline = new Dictionary<string, byte>();
        foreach (var (name, addr) in watchRegs)
        {
            if (!ec.TryRead(addr, out var v, out var err))
            {
                Console.WriteLine($"读取失败: {name} (0x{addr:X4}) err={err},退出");
                return 1;
            }

            baseline[name] = v;
        }

        Console.WriteLine("基线值:");
        foreach (var (name, addr) in watchRegs)
        {
            Console.WriteLine($"  {name,-12} (0x{addr:X4}) = 0x{baseline[name]:X2}");
        }

        Console.WriteLine();
        Console.WriteLine("开始监听...");
        Console.WriteLine();

        var changes = 0;
        var deadline = DateTime.Now.AddSeconds(seconds);

        while (DateTime.Now < deadline)
        {
            var current = new Dictionary<string, byte>();
            var failed = false;
            foreach (var (name, addr) in watchRegs)
            {
                if (!ec.TryRead(addr, out var v, out var err))
                {
                    Console.WriteLine($"读取失败: {name} (0x{addr:X4}) err={err},退出监听");
                    failed = true;
                    break;
                }

                current[name] = v;
            }

            if (failed)
            {
                break;
            }

            var diffs = new List<string>();
            foreach (var (name, _) in watchRegs)
            {
                if (current[name] != baseline[name])
                {
                    diffs.Add($"{name} 0x{baseline[name]:X2}→0x{current[name]:X2}");
                    baseline[name] = current[name];
                }
            }

            if (diffs.Count > 0)
            {
                changes++;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {string.Join("  ", diffs)}");
            }

            Thread.Sleep(200);
        }

        Console.WriteLine();
        Console.WriteLine($"=== {seconds} 秒内检测到 {changes} 次变化 ===");

        if (changes == 0)
        {
            Console.WriteLine("寄存器没有变化。");
        }

        return 0;
    }
}
