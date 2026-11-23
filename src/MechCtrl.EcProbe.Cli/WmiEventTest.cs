using MechCtrl.Hardware;

internal static class WmiEventTest
{
    public static int Run(string[] args)
    {
        var seconds = args.Length > 0 && int.TryParse(args[0], out var s) && s > 0 ? s : 25;

        Console.WriteLine("=== Q-Key 原生 COM 事件监听测试 ===");
        Console.WriteLine($"请按机身模式切换键，监听 {seconds} 秒...");
        Console.WriteLine();

        var count = 0;

        using var listener = new AcpiKeyListener();
        listener.KeyPressed += code =>
        {
            Interlocked.Increment(ref count);

            var name = code switch
            {
                AcpiKeyListener.QKeyModeSwitch => "QKEY_MODESWITCH",
                AcpiKeyListener.ScSwitchOc => "SC_SwitchOC",
                AcpiKeyListener.ScCustomMode => "SC_CustomMode",
                AcpiKeyListener.KeyboardBrightnessDown => "键盘亮度减",
                AcpiKeyListener.KeyboardBrightnessUp => "键盘亮度增",
                _ => "未知",
            };

            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] ULong = {code,4}  ({name})");
        };

        listener.Start();
        Thread.Sleep(2000);

        if (!listener.IsRunning)
        {
            Console.WriteLine("订阅失败。");
            return 1;
        }

        Console.WriteLine("订阅成功，等待事件...");
        Console.WriteLine();

        Thread.Sleep(seconds * 1000);

        listener.Stop();

        Console.WriteLine();
        Console.WriteLine($"=== {seconds} 秒内收到 {count} 个事件 ===");

        if (count == 0)
        {
            Console.WriteLine("没有捕获到事件。");
            Console.WriteLine("可能这期间没按键，或按键不走这个通道。");
        }

        return 0;
    }
}
