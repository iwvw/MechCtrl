using MechCtrl.Hardware;

internal static class Entry
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args.Length > 0 && args[0] == "watchlive")
        {
            return WatchLive.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "qdaemon")
        {
            return QKeyDaemon.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "ecdump")
        {
            return EcDump.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "ecreset")
        {
            return EcReset.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "feat")
        {
            return Features.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "winstatetest")
        {
            if (args.Length < 2 || !long.TryParse(args[1], out var hwnd))
            {
                Console.WriteLine("用法: winstatetest <窗口句柄十进制>");
                return 2;
            }

            Console.WriteLine(WinState.Describe((IntPtr)hwnd));
            return 0;
        }

        if (args.Length > 0 && args[0] == "threadbench")
        {
            return ThreadBench.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "msrtest")
        {
            return MsrTest.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "powerbench")
        {
            return PowerBench.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "pollrate")
        {
            return PollRate.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "trigtest")
        {
            return TriggerTest.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "modeverify")
        {
            return ModeVerify.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "colormap")
        {
            return ColorMap.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "qcycle")
        {
            return QKeyCycle.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "ecpoll")
        {
            return EcPollTest.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "wmiscan")
        {
            return WmiScanAll.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "wmievent")
        {
            return WmiEventTest.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "mode")
        {
            return ModeCmd.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "preset")
        {
            return PresetCmd.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "restore")
        {
            return Restore.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "qkey")
        {
            return QKeyLed.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "blc")
        {
            return BacklightColor.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "blp")
        {
            return BacklightProtocol.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "bench")
        {
            return Bench.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "gpu")
        {
            return GpuProbe.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "bllab")
        {
            return BacklightLab.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "blid")
        {
            return BacklightIdentify.Run(args.Skip(1).ToArray());
        }

        if (args.Length > 0 && args[0] == "backlight")
        {
            return Backlight.Run(args.Skip(1).ToArray());
        }

        if (args.Length == 0 || args[0] is "all" or "probe" or "battery")
        {
            return Probe.Run(args);
        }

        Console.WriteLine($"未知命令: {args[0]}");
        Console.WriteLine();
        Console.WriteLine(Usage);
        return 2;
    }

    private const string Usage = """
        MechCtrl EC 探针 CLI

        winstatetest <hwnd>      查看窗口状态(十进制句柄)
        ecdump                   转储关键 EC 寄存器
        ecreset                  重置 EC
        feat <子命令>            功能读写(read/cpu/fan/battery/touchpad)
        preset <子命令>          预设管理(list/show/add/update/remove/export/import/apply/gpu/custom/path)
        mode                     功耗模式切换
        restore                  恢复默认
        gpu [read|scan|db]       GPU 遥测与 Dynamic Boost
        qkey                     写入 Q-Key LED
        qcycle                   循环 Q-Key
        qdaemon                  Q-Key 守护进程
        blc / blp / bllab / blid / backlight
                                 背光 / 灯控相关
        ecpoll [秒]              EC 寄存器轮询
        pollrate [ms] [秒]       轮询间隔测试
        wmievent [秒]            ACPI 事件监听
        wmiscan                  枚举 WMI
        watchlive               实时监视
        threadbench / powerbench / msrtest / trigtest / modeverify / colormap / bench
                                 基准与验证工具
        all | probe | battery    全量探针 / 电池探针

        未指定命令时默认执行全量探针。
        """;
}

























