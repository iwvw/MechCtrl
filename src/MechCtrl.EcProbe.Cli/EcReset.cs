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

        var steps = new (string Name, ushort Address, Action Apply)[]
        {
            ("AP_OEM_BYTE     清 APExist (0x0741 bit0)", EcRegisters.ApOemByte, () => ec.ModifyMask(EcRegisters.ApOemByte, 0x01, false)),
            ("TRIGGER_BYTE    清锁存位 (0x0767 bit5)", EcRegisters.TriggerByte, () => ec.ModifyMask(EcRegisters.TriggerByte, 0x20, false)),
            ("0x0706          清自定义使能 (bit0, 保留 bit6)", 0x0706, () => ec.ModifyMask(0x0706, 0x01, false)),
            ("AC_RECOVERY     清 Q-Key 白灯 (0x0726 bit7)", EcRegisters.AcRecovery, () => ec.ModifyMask(EcRegisters.AcRecovery, 0x80, false)),
            ("CAMERA_CUTOFF   清 Q-Key 白灯 (0x0727 bit6)", EcRegisters.CameraCutoff, () => ec.ModifyMask(EcRegisters.CameraCutoff, 0x40, false)),
            ("0x045B          清静音标志 (bit0)", 0x045B, () => ec.ModifyMask(0x045B, 0x01, false)),
            ("MODE_INDEX      清模式码 (保留 bit7:5 与 bit0)", EcRegisters.ModeIndex, () => ec.Modify(EcRegisters.ModeIndex, m => (byte)(m & 0xE1))),
            ("FAN_BOOST_CLAMP 清风扇强冷 (0x0751 bit6, 保留低 4 位色码)", EcRegisters.FanBoostClamp, () => ec.ModifyMask(EcRegisters.FanBoostClamp, EcMasks.FanBoostClampBit, false)),
        };

        Console.WriteLine();
        Console.WriteLine("将修改以下寄存器:");
        foreach (var step in steps)
        {
            Console.WriteLine($"  - {step.Name}");
        }

        if (!HasYes(args))
        {
            if (Console.IsInputRedirected)
            {
                Console.WriteLine("检测到非交互输入且未指定 --yes;危险写操作已取消(需显式 --yes)");
                return 1;
            }

            Console.Write("确认执行?(y/N) ");
            var answer = Console.ReadLine();
            if (!string.Equals(answer?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("已取消,未做任何修改");
                return 1;
            }
        }

        var done = 0;
        try
        {
            for (; done < steps.Length; done++)
            {
                var step = steps[done];
                var before = ec.Read(step.Address);
                step.Apply();
                var after = ec.Read(step.Address);
                Console.WriteLine($"  {step.Name}  0x{before:X2} → 0x{after:X2}");
                Thread.Sleep(100);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine($"写入失败: {ex.Message}");
            Console.WriteLine($"已完成 {done}/{steps.Length} 步;失败于第 {done + 1} 步:{steps[done].Name}");
            for (var i = done + 1; i < steps.Length; i++)
            {
                Console.WriteLine($"  未执行:{steps[i].Name}");
            }

            try
            {
                Console.WriteLine();
                Console.WriteLine("=== 复位后(部分)===");
                Dump(ec);
            }
            catch
            {
            }

            return 1;
        }

        Console.WriteLine("");
        Console.WriteLine("=== 复位后 ===");
        Dump(ec);

        return 0;
    }

    private static bool HasYes(string[] args) =>
        args.Any(a => a.Equals("--yes", StringComparison.OrdinalIgnoreCase) || a.Equals("-y", StringComparison.OrdinalIgnoreCase));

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
