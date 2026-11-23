using MechCtrl.Hardware;

internal static class EcDump
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用(需管理员)");
            return 1;
        }

        var regs = new (string Name, ushort Addr)[]
        {
            ("CLAMP   0x0751", 0x0751),
            ("MODE    0x07AB", 0x07AB),
            ("CUSTOM  0x0706", 0x0706),
            ("TRIGGER 0x0767", 0x0767),
            ("TURBO   0x045B", 0x045B),
            ("AP_OEM  0x0741", 0x0741),
            ("AC_REC  0x0726", 0x0726),
            ("CAMERA  0x0727", 0x0727),
            ("TCC     0x0786", 0x0786),
            ("PL1     0x0783", 0x0783),
            ("PL2     0x0784", 0x0784),
            ("PL4     0x0785", 0x0785),
            ("DB_CTRL 0x0743", EcRegisters.DbCtrl1),
            ("DB_FLAG 0x0745", EcRegisters.DbFlag1),
            ("DB_WATT 0x0746", EcRegisters.DbWatts1),
            ("DB_0x0742", 0x0742),
            ("DB_0x0744", 0x0744),
        };

        foreach (var (name, addr) in regs)
        {
            var v = ec.Read(addr);
            Console.WriteLine($"{name} = 0x{v:X2}  ({v})");
        }

        return 0;
    }
}
