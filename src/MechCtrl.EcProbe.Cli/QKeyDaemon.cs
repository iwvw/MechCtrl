using MechCtrl.Hardware;

internal static class QKeyDaemon
{
    public static int Run(string[] args)
    {
        var stream = Console.OpenStandardOutput();
        var stdout = new StreamWriter(stream, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
        Console.SetOut(stdout);

        var logPath = args.Length > 0 ? args[0] : null;
        StreamWriter? file = null;
        if (logPath is not null)
        {
            file = new StreamWriter(logPath, false, System.Text.Encoding.UTF8) { AutoFlush = true };
        }

        void Log(string line)
        {
            Console.WriteLine(line);
            file?.WriteLine(line);
        }

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Log("EC 不可用，需管理员权限");
            return 1;
        }

        Log("╔══════════════════════════════════════════════════════════════════╗");
        Log("║  Q-Key 四档循环（WMI 事件驱动，对齐 open-revo）                  ║");
        Log("╚══════════════════════════════════════════════════════════════════╝");
        Log("");
        Log("按键通道: WMI AcpiTest_EventULong (ULong=176 QKEY_MODESWITCH)");
        Log("循环: 办公(绿) → 平衡(蓝) → 狂暴(玫红) → 自定义(白) → 办公");
        Log("");

        using var controller = new QKeyModeController(ec);

        controller.Diagnostic += msg => Log($"[{DateTime.Now:HH:mm:ss.fff}]    {msg}");
        controller.KeyPressed += mode => Log($"[{DateTime.Now:HH:mm:ss.fff}] ★ {QKeyModeController.Name(mode)}  (灯={QKeyModeController.ColorOf(mode)})");
        controller.ModeChanged += mode => Log($"[{DateTime.Now:HH:mm:ss.fff}] ✓ EC 已写入: {QKeyModeController.Name(mode)}");

        controller.Start();

        Log("");
        Log($"起始模式: {QKeyModeController.Name(controller.CurrentMode)}");
        Log($"WMI 可用: {controller.WmiAvailable}");
        Log(new string('─', 68));
        Log("");

        var quit = false;
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            quit = true;
        };

        while (!quit)
        {
            Thread.Sleep(200);
        }

        controller.Stop();
        Log("已退出");

        file?.Flush();
        file?.Dispose();
        stdout.Flush();
        return 0;
    }
}
