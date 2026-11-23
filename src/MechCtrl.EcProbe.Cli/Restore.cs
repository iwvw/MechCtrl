using MechCtrl.Hardware;

internal static class Restore
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine("=== 恢复初始状态 ===");
        Console.WriteLine();

        Show(ec, "恢复前");

        // 1. 清除 Q-Key 白色 LED 覆盖位
        Console.WriteLine("1. 清除 Q-Key 白色 LED (AC bit7 / CAM bit6)");
        var ac = ec.Read(EcRegisters.AcRecovery);
        var cam = ec.Read(EcRegisters.CameraCutoff);
        ec.Write(EcRegisters.AcRecovery, (byte)(ac & ~0x80));
        ec.Write(EcRegisters.CameraCutoff, (byte)(cam & ~0x40));
        Thread.Sleep(200);
        Console.WriteLine($"   AC 0x{ac:X2} → 0x{ec.Read(EcRegisters.AcRecovery):X2}   " +
                          $"CAM 0x{cam:X2} → 0x{ec.Read(EcRegisters.CameraCutoff):X2}");

        // 2. 关闭 Custom 模式
        Console.WriteLine("2. 关闭 Custom 模式");
        var cm = ec.Read(0x0706);
        ec.Write(0x0706, 0x40);
        Thread.Sleep(150);
        Console.WriteLine($"   CUSTOM 0x{cm:X2} → 0x{ec.Read(0x0706):X2}");

        // 3. 清空 Custom PL
        Console.WriteLine("3. 清空 Custom 功耗墙");
        ec.Write(EcRegisters.CustomPl4, 0);
        ec.Write(EcRegisters.CustomPl2, 0);
        ec.Write(EcRegisters.CustomPl1, 0);
        ec.Write(EcRegisters.CustomTcc, 0);
        Thread.Sleep(150);
        Console.WriteLine($"   PL1={ec.Read(EcRegisters.CustomPl1)} PL2={ec.Read(EcRegisters.CustomPl2)} " +
                          $"PL4={ec.Read(EcRegisters.CustomPl4)} TCC={ec.Read(EcRegisters.CustomTcc)}");

        // 4. 恢复 Balance 模式（初始值 MODE_INDEX=0x00, FAN_CLAMP=0x30）
        Console.WriteLine("4. 恢复 Balance 模式 (MODE_INDEX=0x00, FAN_CLAMP=0x30)");
        var curMode = ec.Read(EcRegisters.ModeIndex);
        ec.Write(EcRegisters.ModeIndex, (byte)((curMode & 0xE0) | (curMode & 0x01)));
        Thread.Sleep(100);

        var trig = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)((trig & 0x10) | 0x20));
        Thread.Sleep(100);

        var clamp = ec.Read(EcRegisters.FanBoostClamp);
        ec.Write(EcRegisters.FanBoostClamp, 0x30);
        Thread.Sleep(200);
        Console.WriteLine($"   MODE 0x{curMode:X2} → 0x{ec.Read(EcRegisters.ModeIndex):X2}   " +
                          $"CLAMP 0x{clamp:X2} → 0x{ec.Read(EcRegisters.FanBoostClamp):X2}");

        // 5. 清除 APExist（恢复 AP_OEM_BYTE = 0x80）
        Console.WriteLine("5. 清除 APExist 位 (AP_OEM_BYTE → 0x80)");
        var ap = ec.Read(EcRegisters.ApOemByte);
        ec.Write(EcRegisters.ApOemByte, (byte)(ap & ~0x01));
        Thread.Sleep(200);
        Console.WriteLine($"   AP 0x{ap:X2} → 0x{ec.Read(EcRegisters.ApOemByte):X2}");

        Console.WriteLine();
        Show(ec, "恢复后");
        Console.WriteLine();
        Console.WriteLine("现在试试按机身模式切换键，看是否恢复循环。");

        return 0;
    }

    private static void Show(EcTransport ec, string tag)
    {
        Console.WriteLine($"--- {tag} ---");
        Console.WriteLine($"AP_OEM_BYTE  = 0x{ec.Read(EcRegisters.ApOemByte):X2}");
        Console.WriteLine($"MODE_INDEX   = 0x{ec.Read(EcRegisters.ModeIndex):X2}");
        Console.WriteLine($"TRIGGER_BYTE = 0x{ec.Read(EcRegisters.TriggerByte):X2}");
        Console.WriteLine($"STATUS_BYTE  = 0x{ec.Read(EcRegisters.StatusByte):X2}");
        Console.WriteLine($"FAN_CLAMP    = 0x{ec.Read(EcRegisters.FanBoostClamp):X2}");
        Console.WriteLine($"CUSTOM_MODE  = 0x{ec.Read(0x0706):X2}");
        Console.WriteLine($"AC_RECOVERY  = 0x{ec.Read(EcRegisters.AcRecovery):X2}");
        Console.WriteLine($"CAMERA       = 0x{ec.Read(EcRegisters.CameraCutoff):X2}");
        Console.WriteLine();
    }
}
