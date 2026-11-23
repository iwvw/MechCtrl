using MechCtrl.Hardware;

internal static class PollRate
{
    public static int Run(string[] args)
    {
        var interval = args.Length > 0 && int.TryParse(args[0], out var i) ? i : 200;
        var seconds = args.Length > 1 && int.TryParse(args[1], out var s) ? s : 20;

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine($"=== 轮询间隔 {interval}ms 测试 ===");
        Console.WriteLine($"持续 {seconds} 秒，请按 2-3 下");
        Console.WriteLine();

        var last = ec.Read(EcRegisters.FanBoostClamp);
        Console.WriteLine($"[基线] CLAMP=0x{last:X2}");
        Console.WriteLine();

        var deadline = DateTime.Now.AddSeconds(seconds);
        var changes = 0;

        while (DateTime.Now < deadline)
        {
            var cur = ec.Read(EcRegisters.FanBoostClamp);
            if (cur != last)
            {
                changes++;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] 0x{last:X2} → 0x{cur:X2}");
                last = cur;
            }

            Thread.Sleep(interval);
        }

        Console.WriteLine();
        Console.WriteLine($"=== {changes} 次变化 ===");
        return 0;
    }
}
