using MechCtrl.Hardware;

internal static class EcReset
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine("=== 复位前 ===");
        Dump(ec);

        ec.Write(EcRegisters.ApOemByte, 0x80);
        Thread.Sleep(100);
        ec.Write(EcRegisters.TriggerByte, 0x00);
        Thread.Sleep(100);
        ec.Write(0x0706, 0x40);
        Thread.Sleep(100);
        ec.Write(EcRegisters.AcRecovery, 0x00);
        Thread.Sleep(100);
        ec.Write(EcRegisters.CameraCutoff, 0x20);
        Thread.Sleep(100);
        ec.Write(0x045B, 0x00);
        Thread.Sleep(100);
        ec.Write(EcRegisters.ModeIndex, 0x00);
        Thread.Sleep(100);
        ec.Write(EcRegisters.FanBoostClamp, 0x00);
        Thread.Sleep(300);

        Console.WriteLine("");
        Console.WriteLine("=== 复位后 ===");
        Dump(ec);

        return 0;
    }

    private static void Dump(EcTransport ec)
    {
        Console.WriteLine($"  AP_OEM  = 0x{ec.Read(EcRegisters.ApOemByte):X2}");
        Console.WriteLine($"  CLAMP   = 0x{ec.Read(EcRegisters.FanBoostClamp):X2}");
        Console.WriteLine($"  MODE    = 0x{ec.Read(EcRegisters.ModeIndex):X2}");
        Console.WriteLine($"  CUSTOM  = 0x{ec.Read(0x0706):X2}");
        Console.WriteLine($"  TRIGGER = 0x{ec.Read(EcRegisters.TriggerByte):X2}");
        Console.WriteLine($"  TURBO   = 0x{ec.Read(0x045B):X2}");
        Console.WriteLine($"  AC_REC  = 0x{ec.Read(EcRegisters.AcRecovery):X2}");
        Console.WriteLine($"  CAMERA  = 0x{ec.Read(EcRegisters.CameraCutoff):X2}");
    }
}
