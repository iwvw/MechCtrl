using MechCtrl.Hardware;

internal static class ModeCmd
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用（需管理员）");
            return 1;
        }

        var cpu = new CpuFrequencyController();
        var gpu = new GpuPowerController(ec);
        var qkey = new QKeyModeController(ec);
        var state = ModeStateStore.Load();
        var orchestrator = new ModeOrchestrator(ec, qkey, cpu, gpu, state);

        if (args.Length == 0 || args[0] == "show")
        {
            Show(ec, cpu, qkey, orchestrator);
            return 0;
        }

        if (args[0] == "cycle")
        {
            foreach (var mode in new[]
                     { PowerMode.Office, PowerMode.Balance, PowerMode.Turbo, PowerMode.Custom })
            {
                var result = orchestrator.ApplyMode(mode);
                Console.WriteLine($"--- {QKeyModeController.Name(mode)} ---");
                Console.WriteLine($"  {result.Detail}");
                Show(ec, cpu, qkey, orchestrator);
                Console.WriteLine();
            }

            return 0;
        }

        var target = args[0].ToLowerInvariant() switch
        {
            "1" or "office" => PowerMode.Office,
            "2" or "balance" => PowerMode.Balance,
            "3" or "turbo" => PowerMode.Turbo,
            "4" or "custom" => PowerMode.Custom,
            _ => (PowerMode?)null,
        };

        if (target is null)
        {
            Console.WriteLine("用法: mode [show|cycle|office|balance|turbo|custom]");
            return 1;
        }

        var applied = orchestrator.ApplyMode(target.Value);
        Console.WriteLine($"{QKeyModeController.Name(target.Value)}: ec={applied.EcOk} turbo={applied.TurboOk}");
        Console.WriteLine($"  {applied.Detail}");
        Show(ec, cpu, qkey, orchestrator);

        return 0;
    }

    private static void Show(
        EcTransport ec,
        CpuFrequencyController cpu,
        QKeyModeController qkey,
        ModeOrchestrator orchestrator)
    {
        var mode = ec.Read(EcRegisters.ModeIndex);
        var clamp = ec.Read(EcRegisters.FanBoostClamp);
        var custom = ec.Read(0x0706);

        var isCustom = (custom & 0x01) != 0;
        var isOffice = (clamp & 0xE0) == 0xA0;

        var activeMode = isCustom
            ? PowerMode.Custom
            : isOffice
                ? PowerMode.Office
                : (mode & 0x10) != 0 ? PowerMode.Turbo : PowerMode.Balance;

        var limits = PowerLimitTriplet.Read(ec, activeMode);
        var stored = qkey.ReadCustomParameters();
        var profile = orchestrator.ProfileOf(activeMode);

        Console.WriteLine($"MODE={mode:X2} CLAMP={clamp:X2} CUSTOM={custom:X2} " +
                          $"当前={QKeyModeController.Name(activeMode)} " +
                          $"强冷={((clamp & EcMasks.FanBoostClampBit) != 0 ? "开" : "关")}");
        Console.WriteLine($"生效表: PL1={limits?.Pl1} PL2={limits?.Pl2} PL4={limits?.Pl4} TCC={limits?.Tcc}°");
        Console.WriteLine($"Custom槽: PL1={stored.Pl1} PL2={stored.Pl2} PL4={stored.Pl4} TCC={stored.Tcc}°");
        Console.WriteLine($"睿频={cpu.GetTurboBoost()} 处理器上限={cpu.GetMaxProcessorState()}% " +
                          $"模式默认={profile.TurboBoost switch { true => "开", false => "关", null => "不改" }}");
        Console.WriteLine($"活动预设={orchestrator.ActivePreset.Key}（{orchestrator.ActivePreset.Name}）");
    }
}
