using MechCtrl.Hardware;

internal static class WatchLive
{
    public static int Run(string[] args)
    {
        var seconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 30;

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用");
            return 1;
        }

        Console.WriteLine("=== 实时值显示(每 200ms 刷新)===");
        Console.WriteLine($"持续 {seconds} 秒。请按键,我会立即显示变化。");
        Console.WriteLine();

        var deadline = DateTime.Now.AddSeconds(seconds);
        var lastClamp = ec.Read(EcRegisters.FanBoostClamp);
        var lastMode = ec.Read(EcRegisters.ModeIndex);
        var lastAp = ec.Read(EcRegisters.ApOemByte);
        var changeCount = 0;

        // 先打印一次基线
        Console.WriteLine($"[基线] CLAMP=0x{lastClamp:X2} MODE=0x{lastMode:X2} APExist={(lastAp & 0x01)}");
        if ((lastAp & 0x01) != 0)
        {
            Console.WriteLine("提示: APExist 已置位,按键事件走 WMI(事件码 176),EC 色码不会变化。");
            Console.WriteLine("      请用 wmievent 观察,而非色码。");
        }
        Console.WriteLine();

        while (DateTime.Now < deadline)
        {
            var clamp = ec.Read(EcRegisters.FanBoostClamp);
            var mode = ec.Read(EcRegisters.ModeIndex);
            var ap = ec.Read(EcRegisters.ApOemByte);

            if (clamp != lastClamp || mode != lastMode || ap != lastAp)
            {
                changeCount++;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] CLAMP 0x{lastClamp:X2}→0x{clamp:X2}   " +
                                  $"MODE 0x{lastMode:X2}→0x{mode:X2}   " +
                                  $"APExist {(lastAp & 0x01)}→{(ap & 0x01)}");

                if ((ap & 0x01) != 0 && (lastAp & 0x01) == 0)
                {
                    Console.WriteLine("      APExist 已置位:按键事件走 WMI(事件码 176),请用 wmievent 观察,而非色码。");
                }

                lastClamp = clamp;
                lastMode = mode;
                lastAp = ap;
            }

            Thread.Sleep(200);
        }

        Console.WriteLine();
        Console.WriteLine($"=== {changeCount} 次变化 ===");

        if (changeCount == 0)
        {
            Console.WriteLine();

            if ((lastAp & 0x01) != 0)
            {
                Console.WriteLine("APExist=1:按键事件走 WMI(事件码 176),EC 色码不变属预期行为。");
                Console.WriteLine("请用 wmievent 观察,而非色码。");
                return 0;
            }

            Console.WriteLine("完全没有变化。请确认:");
            Console.WriteLine("  1. 按的是电源键旁边的那个独立按钮");
            Console.WriteLine("  2. 按键后键盘上方的灯确实变色了");
            Console.WriteLine("  3. 期间没有其他程序在跑");
        }

        return 0;
    }
}
