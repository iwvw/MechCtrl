using MechCtrl.Hardware;

internal static class ColorMap
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        var orig = ec.Read(EcRegisters.FanBoostClamp);

        Console.WriteLine("=== Q-Key 色码 → 颜色 标定 ===");
        Console.WriteLine();
        Console.WriteLine($"原始 CLAMP = 0x{orig:X2}");
        Console.WriteLine("依次设置三个色码，每个停留 8 秒");
        Console.WriteLine("请记录每个色码对应的实际灯色");
        Console.WriteLine();

        var codes = new (byte Code, string Guess)[] 
        {
            (0xA0, "推测: 办公/绿"),
            (0x30, "推测: 平衡/蓝"),
            (0x20, "推测: 狂暴/红"),
        };

        foreach (var (code, guess) in codes)
        {
            Console.WriteLine($"──────── 设置 CLAMP = 0x{code:X2}  ({guess}) ────────");

            var boostBit = (byte)(ec.Read(EcRegisters.FanBoostClamp) & EcMasks.FanBoostClampBit);
            ec.Write(EcRegisters.FanBoostClamp, (byte)((code & ~EcMasks.FanBoostClampBit) | boostBit));
            Thread.Sleep(500);

            Console.WriteLine($"   回读 = 0x{ec.Read(EcRegisters.FanBoostClamp):X2}");

            for (var t = 8; t > 0; t--)
            {
                Console.Write($"\r   >>> 保持 {t} 秒，请看灯色   ");
                Thread.Sleep(1000);
            }

            Console.WriteLine();
            Console.WriteLine();
        }

        Console.WriteLine("──────── 恢复原始值 ────────");
        ec.Write(EcRegisters.FanBoostClamp, orig);
        Thread.Sleep(300);
        Console.WriteLine($"CLAMP = 0x{ec.Read(EcRegisters.FanBoostClamp):X2}");

        return 0;
    }
}
