namespace MechCtrl.Hardware;

public sealed record ModeProfile(
    PowerMode Mode,
    string Name,
    bool? TurboBoost,
    int? MaxProcessorPercent,
    bool? FanBoost,
    string Description)
{
    public string Detail =>
        $"睿频{(TurboBoost switch { true => "开", false => "关", null => "不改" })} · " +
        $"处理器{(MaxProcessorPercent is int p ? $"{p}%" : "不改")} · " +
        $"强冷{(FanBoost switch { true => "开", false => "关", null => "不改" })}";
}

public static class ModeProfiles
{
    public static ModeProfile For(PowerMode mode, PowerPreset? activePreset = null) => mode switch
    {
        PowerMode.Office => new ModeProfile(
            mode, "办公",
            TurboBoost: false,
            MaxProcessorPercent: 100,
            FanBoost: false,
            Description: "低功耗静音，关闭睿频压制发热"),

        PowerMode.Balance => new ModeProfile(
            mode, "平衡",
            TurboBoost: true,
            MaxProcessorPercent: 100,
            FanBoost: false,
            Description: "性能与噪音平衡，睿频开启"),

        PowerMode.Turbo => new ModeProfile(
            mode, "狂暴",
            TurboBoost: true,
            MaxProcessorPercent: 100,
            FanBoost: false,
            Description: "满血性能，睿频开启"),

        _ => FromPreset(activePreset ?? PowerPresets.Builtin.First(
            p => p.Key == PowerPresets.Balanced)),
    };

    public static ModeProfile FromPreset(PowerPreset preset) => new(
        PowerMode.Custom,
        preset.Name,
        TurboBoost: preset.TurboBoost,
        MaxProcessorPercent: preset.MaxProcessorPercent,
        FanBoost: preset.FanBoost,
        Description: preset.Description);
}
