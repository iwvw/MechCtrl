using MechCtrl.Hardware;

internal static class QKeyCycle
{
    public static int Run(string[] args)
    {
        var seconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 60;

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine("=== Q-Key 四档循环接管 ===");
        Console.WriteLine();
        Console.WriteLine("按机身键循环：办公 → 平衡 → 狂暴 → 自定义 → 办公");
        Console.WriteLine("说明：按第 4 下时 EC 会先切回办公（灯变绿），");
        Console.WriteLine("      约 1.8 秒后软件补切自定义（灯变白）。");
        Console.WriteLine();
        Console.WriteLine($"监听 {seconds} 秒");
        Console.WriteLine();

        using var controller = new QKeyModeController(ec);

        var origAp = ec.Read(EcRegisters.ApOemByte);
        var origCustom = ec.Read(0x0706);
        var origTurboTrigger = ec.Read(0x045B);
        var origRamp = ec.Read(EcRegisters.FanRampRate);
        var origIsolated = ec.Read(EcRegisters.FanIsolated);
        var origBacklight = ec.Read(EcRegisters.BacklightWhite);

        Console.WriteLine($"起始模式: {controller.CurrentMode}  " +
                          $"(CLAMP 0x{ec.Read(EcRegisters.FanBoostClamp):X2})");
        Console.WriteLine();

        controller.KeyPressed += mode =>
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] → 模式: {mode}");
        };

        controller.Start();
        Console.WriteLine("监听中...");
        Console.WriteLine();

        var deadline = DateTime.Now.AddSeconds(seconds);
        var lastPrint = DateTime.MinValue;

        while (DateTime.Now < deadline)
        {
            if ((DateTime.Now - lastPrint).TotalSeconds >= 5)
            {
                lastPrint = DateTime.Now;
                Console.WriteLine($"    [状态] UI={controller.CurrentMode}  " +
                                  $"EC_CLAMP=0x{ec.Read(EcRegisters.FanBoostClamp):X2}  " +
                                  $"CUSTOM=0x{ec.Read(0x0706):X2}");
            }

            Thread.Sleep(300);
        }

        controller.Stop();

        Console.WriteLine();
        Console.WriteLine("=== 恢复原始状态 ===");
        try
        {
            controller.SetMode(PowerMode.Balance);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"恢复失败: {ex.Message}");
        }

        ec.Write(0x0706, origCustom);
        ec.Write(0x045B, origTurboTrigger);
        ec.Write(EcRegisters.FanRampRate, origRamp);
        ec.Write(EcRegisters.FanIsolated, origIsolated);
        ec.Write(EcRegisters.BacklightWhite, origBacklight);
        Thread.Sleep(120);
        ec.Write(EcRegisters.ApOemByte, origAp);

        Thread.Sleep(500);
        Console.WriteLine($"CLAMP=0x{ec.Read(EcRegisters.FanBoostClamp):X2} " +
                          $"MODE=0x{ec.Read(EcRegisters.ModeIndex):X2} " +
                          $"CUSTOM=0x{ec.Read(0x0706):X2} " +
                          $"AC=0x{ec.Read(EcRegisters.AcRecovery):X2} " +
                          $"CAM=0x{ec.Read(EcRegisters.CameraCutoff):X2} " +
                          $"APExist={(ec.Read(EcRegisters.ApOemByte) & 0x01)}");

        return 0;
    }
}

