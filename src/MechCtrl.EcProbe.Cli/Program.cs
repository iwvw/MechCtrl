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
            var h = (IntPtr)long.Parse(args[1]);
            Console.WriteLine(WinState.Describe(h));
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

        return Probe.Run(args);
    }
}

























