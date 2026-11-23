using MechCtrl.Hardware;

internal static class QKeyLed
{
    private const ushort AddrAcRecovery = 0x0726;
    private const ushort AddrCameraCutoff = 0x0727;
    private const ushort AddrCustomMode = 0x0706;
    private const byte MaskWhiteLow = 0x80;
    private const byte MaskWhiteHigh = 0x40;

    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        var cmd = args.Length > 0 ? args[0] : "read";

        switch (cmd)
        {
            case "read":
                Read(ec);
                break;
            case "white":
                SetWhite(ec, true);
                break;
            case "clear":
                SetWhite(ec, false);
                break;
            case "test":
                Test(ec);
                break;
            default:
                Console.WriteLine("命令: read | white | clear | test");
                return 2;
        }

        return 0;
    }

    private static void Read(EcTransport ec)
    {
        var ac = ec.Read(AddrAcRecovery);
        var cam = ec.Read(AddrCameraCutoff);

        Console.WriteLine("=== Q-Key LED 状态 ===");
        Console.WriteLine($"AC_RECOVERY   (0x0726) = 0x{ac:X2}   bit7 QKEY_WHITE = {(ac & MaskWhiteLow) != 0}");
        Console.WriteLine($"CAMERA_CUTOFF (0x0727) = 0x{cam:X2}   bit6 QKEY_WHITE = {(cam & MaskWhiteHigh) != 0}");
        Console.WriteLine();
        Console.WriteLine($"白色 LED 状态:{((ac & MaskWhiteLow) != 0 && (cam & MaskWhiteHigh) != 0 ? "已点亮" : "未点亮")}");
    }

    private static void SetWhite(EcTransport ec, bool enable)
    {
        var acBefore = ec.Read(AddrAcRecovery);
        var camBefore = ec.Read(AddrCameraCutoff);
        var custom = ec.Read(AddrCustomMode);

        Console.WriteLine($"前置: AC=0x{acBefore:X2} CAM=0x{camBefore:X2} CUSTOM=0x{custom:X2}");

        if (custom != 0x41)
        {
            Console.WriteLine("提示: 白灯须在 CUSTOM_MODE(0x0706)=65 开启后置位才生效;当前未处于自定义模式，本命令仅在已处于自定义模式时可靠。");
        }

        WriteWhite(ec, enable);

        var trig = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)(trig | 0x20));
        Thread.Sleep(300);

        WriteWhite(ec, enable);
        Thread.Sleep(300);

        var acAfter = ec.Read(AddrAcRecovery);
        var camAfter = ec.Read(AddrCameraCutoff);

        Console.WriteLine($"写入: AC=0x{acAfter:X2} CAM=0x{camAfter:X2}");

        if (acAfter != (enable ? acBefore | MaskWhiteLow : acBefore & ~MaskWhiteLow))
        {
            Console.WriteLine("⚠ AC_RECOVERY 未保持,EC 可能回滚");
        }

        if (camAfter != (enable ? camBefore | MaskWhiteHigh : camBefore & ~MaskWhiteHigh))
        {
            Console.WriteLine("⚠ CAMERA_CUTOFF 未保持,EC 可能回滚");
        }

        Console.WriteLine();
        Console.WriteLine("观察机身模式键(Q-Key)的指示灯颜色");
    }

    private static void WriteWhite(EcTransport ec, bool enable)
    {
        var ac = ec.Read(AddrAcRecovery);
        var cam = ec.Read(AddrCameraCutoff);
        ec.Write(AddrAcRecovery, enable ? (byte)(ac | MaskWhiteLow) : (byte)(ac & ~MaskWhiteLow));
        ec.Write(AddrCameraCutoff, enable ? (byte)(cam | MaskWhiteHigh) : (byte)(cam & ~MaskWhiteHigh));
    }

    private static void Test(EcTransport ec)
    {
        Console.WriteLine("=== Q-Key 白色 LED 测试 ===");
        Console.WriteLine("模拟 open-revo Custom 模式的完整流程");
        Console.WriteLine();

        var origAc = ec.Read(AddrAcRecovery);
        var origCam = ec.Read(AddrCameraCutoff);
        var origAp = ec.Read(EcRegisters.ApOemByte);
        var origMode = ec.Read(EcRegisters.ModeIndex);
        var origClamp = ec.Read(EcRegisters.FanBoostClamp);
        var origCustom = ec.Read(AddrCustomMode);

        Console.WriteLine($"原始: AP=0x{origAp:X2} AC=0x{origAc:X2} CAM=0x{origCam:X2} MODE=0x{origMode:X2} CLAMP=0x{origClamp:X2} CUSTOM=0x{origCustom:X2}");
        Console.WriteLine();

        Console.WriteLine("--- 步骤 1: 置 APExist ---");
        ec.Write(EcRegisters.ApOemByte, (byte)(ec.Read(EcRegisters.ApOemByte) | 0x01));
        Thread.Sleep(200);
        Console.WriteLine($"  AP_OEM=0x{ec.Read(EcRegisters.ApOemByte):X2}");
        Console.WriteLine();

        Console.WriteLine("--- 步骤 2: 开启 Custom 模式 ---");
        ec.Write(AddrCustomMode, 65);
        Thread.Sleep(200);
        var curMode = ec.Read(EcRegisters.ModeIndex);
        ec.Write(EcRegisters.ModeIndex, (byte)((curMode & 0xE0) | 0x10 | (curMode & 0x01)));
        Thread.Sleep(200);
        Console.WriteLine($"  CUSTOM=0x{ec.Read(AddrCustomMode):X2} MODE=0x{ec.Read(EcRegisters.ModeIndex):X2}");
        Console.WriteLine();

        Console.WriteLine("--- 步骤 3: 置位白色 LED(必须在 Custom 开启之后)---");
        WriteWhite(ec, true);
        Thread.Sleep(400);
        Console.WriteLine($"  AC=0x{ec.Read(AddrAcRecovery):X2} CAM=0x{ec.Read(AddrCameraCutoff):X2}");
        Console.WriteLine("  → 观察 Q-Key 是否变白(3 秒)");
        Thread.Sleep(3000);
        Console.WriteLine();

        Console.WriteLine("--- 步骤 4: 锁存 ---");
        var trig = ec.Read(EcRegisters.TriggerByte);
        ec.Write(EcRegisters.TriggerByte, (byte)((trig & 0x10) | 0x20));
        Thread.Sleep(600);
        Console.WriteLine($"  TRIG=0x{ec.Read(EcRegisters.TriggerByte):X2}");
        Console.WriteLine();

        Console.WriteLine("--- 步骤 5: 锁存后重新确认白色 LED(关键)---");
        WriteWhite(ec, true);
        Thread.Sleep(400);
        Console.WriteLine($"  AC=0x{ec.Read(AddrAcRecovery):X2} CAM=0x{ec.Read(AddrCameraCutoff):X2}");
        Console.WriteLine("  → 观察 Q-Key 颜色(8 秒)");

        for (var i = 8; i > 0; i--)
        {
            Console.Write($"\r    保持 {i} 秒   ");
            Thread.Sleep(1000);
        }

        Console.WriteLine();
        Console.WriteLine();
        Console.WriteLine("--- 恢复 ---");
        ec.Write(AddrAcRecovery, origAc);
        ec.Write(AddrCameraCutoff, origCam);
        ec.Write(AddrCustomMode, origCustom);
        ec.Write(EcRegisters.ApOemByte, origAp);
        Thread.Sleep(100);
        ec.Write(EcRegisters.ModeIndex, origMode);
        ec.Write(EcRegisters.FanBoostClamp, origClamp);
        Thread.Sleep(200);

        Console.WriteLine($"AP=0x{ec.Read(EcRegisters.ApOemByte):X2} AC=0x{ec.Read(AddrAcRecovery):X2} CAM=0x{ec.Read(AddrCameraCutoff):X2} " +
                          $"MODE=0x{ec.Read(EcRegisters.ModeIndex):X2} CUSTOM=0x{ec.Read(AddrCustomMode):X2}");
    }
}
