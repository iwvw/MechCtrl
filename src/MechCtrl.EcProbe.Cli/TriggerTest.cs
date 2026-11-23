using MechCtrl.Hardware;

internal static class TriggerTest
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine("=== TRIGGER_BYTE 对按键的影响测试 ===");
        Console.WriteLine();

        var orig = ec.Read(EcRegisters.TriggerByte);
        Console.WriteLine($"当前 TRIGGER_BYTE = 0x{orig:X2}");
        Console.WriteLine();

        // 阶段 1：保持 TRIGGER = 0x00，测试按键
        Console.WriteLine("──── 阶段 1: TRIGGER_BYTE = 0x00（干净状态）────");
        ec.Write(EcRegisters.TriggerByte, 0x00);
        Thread.Sleep(300);
        Console.WriteLine($"  已设置 0x{ec.Read(EcRegisters.TriggerByte):X2}");
        Console.WriteLine("  请按 2-3 下机身键，观察是否正常（15 秒）");
        WatchKeypresses(ec, 15);

        // 阶段 2：写 TRIGGER = 0x20 后测试
        Console.WriteLine();
        Console.WriteLine("──── 阶段 2: TRIGGER_BYTE = 0x20（模拟我的写入）────");
        ec.Write(EcRegisters.TriggerByte, 0x20);
        Thread.Sleep(300);
        Console.WriteLine($"  已设置 0x{ec.Read(EcRegisters.TriggerByte):X2}");
        Console.WriteLine("  请再按 2-3 下机身键，观察是否卡住（15 秒）");
        WatchKeypresses(ec, 15);

        // 恢复
        Console.WriteLine();
        ec.Write(EcRegisters.TriggerByte, 0x00);
        Thread.Sleep(200);
        Console.WriteLine($"已恢复 TRIGGER_BYTE = 0x{ec.Read(EcRegisters.TriggerByte):X2}");

        return 0;
    }

    private static void WatchKeypresses(EcTransport ec, int seconds)
    {
        var last = ec.Read(EcRegisters.FanBoostClamp);
        var deadline = DateTime.Now.AddSeconds(seconds);
        var changes = 0;

        while (DateTime.Now < deadline)
        {
            var cur = ec.Read(EcRegisters.FanBoostClamp);
            if (cur != last)
            {
                changes++;
                Console.WriteLine($"    [{DateTime.Now:HH:mm:ss.fff}] CLAMP 0x{last:X2} → 0x{cur:X2}");
                last = cur;
            }

            Thread.Sleep(150);
        }

        Console.WriteLine($"    → {seconds} 秒内 {changes} 次变化");
    }
}
