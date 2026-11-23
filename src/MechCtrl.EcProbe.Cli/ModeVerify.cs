using MechCtrl.Hardware;

internal static class ModeVerify
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        using var controller = new QKeyModeController(ec);

        var origClamp = ec.Read(EcRegisters.FanBoostClamp);
        var origCustom = ec.Read(0x0706);
        var origAc = ec.Read(EcRegisters.AcRecovery);
        var origCam = ec.Read(EcRegisters.CameraCutoff);
        var origMode = ec.Read(EcRegisters.ModeIndex);
        var origTurboTrigger = ec.Read(0x045B);
        var origRamp = ec.Read(EcRegisters.FanRampRate);
        var origIsolated = ec.Read(EcRegisters.FanIsolated);
        var origBacklight = ec.Read(EcRegisters.BacklightWhite);
        var origAp = ec.Read(EcRegisters.ApOemByte);

        Console.WriteLine("=== 修正后模式切换验证 ===");
        Console.WriteLine();
        Console.WriteLine("依次切换 办公 → 平衡 → 狂暴 → 自定义，每个 7 秒");
        Console.WriteLine("请确认灯色：办公=绿  平衡=蓝  狂暴=玫红  自定义=白");
        Console.WriteLine();

        var targets = new[]
        {
            (PowerMode.Office, "绿", (byte)0xA0),
            (PowerMode.Balance, "蓝", (byte)0x00),
            (PowerMode.Turbo, "玫红", (byte)0x10),
            (PowerMode.Custom, "白", (byte)0x10),
        };

        foreach (var (mode, expectedColor, expectedClamp) in targets)
        {
            Console.WriteLine($"──────── {mode}  期望灯色: {expectedColor}  期望 CLAMP=0x{expectedClamp:X2} ────────");

            try
            {
                controller.SetMode(mode);
                Thread.Sleep(600);

                var clamp = ec.Read(EcRegisters.FanBoostClamp);
                var custom = ec.Read(0x0706);
                var ac = ec.Read(EcRegisters.AcRecovery);
                var cam = ec.Read(EcRegisters.CameraCutoff);

                Console.WriteLine($"   实际 CLAMP=0x{clamp:X2}  CUSTOM=0x{custom:X2}  " +
                                  $"白灯位=({(ac & 0x80) != 0}/{(cam & 0x40) != 0})");

                var match = (clamp & 0xBF) == (expectedClamp & 0xBF)
                    ? "✓"
                    : $"✗ 期望 0x{expectedClamp:X2}";
                Console.WriteLine($"   CLAMP 校验: {match}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"   失败: {ex.Message}");
            }

            for (var t = 7; t > 0; t--)
            {
                Console.Write($"\r   >>> 保持 {t} 秒，请看灯色   ");
                Thread.Sleep(1000);
            }

            Console.WriteLine();
            Console.WriteLine();
        }

        Console.WriteLine("──────── 恢复原始状态 ────────");
        ec.Write(0x0706, origCustom);
        ec.Write(EcRegisters.AcRecovery, origAc);
        ec.Write(EcRegisters.CameraCutoff, origCam);
        ec.Write(EcRegisters.ModeIndex, origMode);
        ec.Write(EcRegisters.FanBoostClamp, origClamp);
        ec.Write(0x045B, origTurboTrigger);
        ec.Write(EcRegisters.FanRampRate, origRamp);
        ec.Write(EcRegisters.FanIsolated, origIsolated);
        ec.Write(EcRegisters.BacklightWhite, origBacklight);
        Thread.Sleep(120);
        ec.Write(EcRegisters.ApOemByte, origAp);
        Thread.Sleep(300);

        Console.WriteLine($"CLAMP=0x{ec.Read(EcRegisters.FanBoostClamp):X2} " +
                          $"CUSTOM=0x{ec.Read(0x0706):X2} " +
                          $"MODE=0x{ec.Read(EcRegisters.ModeIndex):X2} " +
                          $"APExist={(ec.Read(EcRegisters.ApOemByte) & 0x01)}");

        return 0;
    }
}
