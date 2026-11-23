namespace MechCtrl.Hardware;

public sealed record ModeApplyResult(
    PowerMode Mode,
    bool EcOk,
    bool TurboOk,
    string Detail);

public sealed record ModeSnapshot(
    PowerMode Mode,
    bool? TurboBoost,
    bool? FanBoost,
    int? MaxProcessorPercent,
    byte Pl1,
    byte Pl2,
    byte Pl4,
    byte Tcc)
{
    public string Detail =>
        $"PL {Pl1}/{Pl2}/{Pl4}W · TCC {Tcc}° · " +
        $"睿频{(TurboBoost switch { true => "开", false => "关", null => "未知" })} · " +
        $"强冷{(FanBoost switch { true => "开", false => "关", null => "未知" })}";
}

public sealed record PresetApplyResult(
    string PresetKey,
    bool CpuOk,
    bool GpuDbOk,
    bool GpuOffsetOk,
    bool TurboOk,
    string Detail)
{
    public bool AnyFailure => !CpuOk || !GpuDbOk || !GpuOffsetOk || !TurboOk;
}

public sealed class ModeOrchestrator
{
    private readonly EcTransport _ec;
    private readonly QKeyModeController _qkey;
    private readonly CpuFrequencyController _cpu;
    private readonly GpuPowerController _gpu;
    private readonly ModeStateStore _state;

    public ModeOrchestrator(
        EcTransport ec,
        QKeyModeController qkey,
        CpuFrequencyController cpu,
        GpuPowerController gpu,
        ModeStateStore state)
    {
        _ec = ec;
        _qkey = qkey;
        _cpu = cpu;
        _gpu = gpu;
        _state = state;

        _qkey.ModeApplier = ApplyModeFromKey;
    }

    private bool ApplyModeFromKey(PowerMode mode)
    {
        try
        {
            var result = ApplyMode(mode);
            return result.EcOk && result.TurboOk;
        }
        catch (Exception ex)
        {
            Log(new List<string> { $"按键应用模式失败: {ex.Message}" });
            return false;
        }
    }

    public PowerPreset ActivePreset => _state.ActivePreset;

    public void SelectPreset(string key)
    {
        if (PowerPresets.Find(key) is null)
        {
            return;
        }

        _state.SetActivePreset(key);
    }

    public ModeProfile ProfileOf(PowerMode mode) =>
        ModeProfiles.For(mode, _state.ActivePreset);

    public bool IsTurboOverridden(PowerMode mode)
    {
        var expected = ProfileOf(mode).TurboBoost;
        var actual = _cpu.GetTurboBoost();

        return expected is not null && actual is not null && actual != expected;
    }

    public ModeSnapshot ReadSnapshot(PowerMode mode)
    {
        var pl1 = _ec.Read(EcRegisters.CustomPl1);
        var pl2 = _ec.Read(EcRegisters.CustomPl2);
        var pl4 = _ec.Read(EcRegisters.CustomPl4);
        var tcc = (byte)(_ec.Read(EcRegisters.CustomTcc) & 0x7F);

        bool? turbo = null;
        try
        {
            turbo = _cpu.GetTurboBoost();
        }
        catch
        {
        }

        bool? fanBoost = null;
        try
        {
            fanBoost = (_ec.Read(EcRegisters.FanBoostClamp) & EcMasks.FanBoostClampBit) != 0;
        }
        catch
        {
        }

        int? processor = null;
        try
        {
            processor = _cpu.GetMaxProcessorState();
        }
        catch
        {
        }

        return new ModeSnapshot(mode, turbo, fanBoost, processor, pl1, pl2, pl4, tcc);
    }

    public ModeApplyResult ApplyMode(PowerMode mode)
    {
        if (mode == PowerMode.Custom)
        {
            return ApplyCustomMode();
        }

        var notes = new List<string>();
        var ecOk = true;

        try
        {
            _qkey.SetMode(mode);
        }
        catch (Exception ex)
        {
            ecOk = false;
            notes.Add($"EC 失败: {ex.Message}");
        }

        var profile = ProfileOf(mode);
        var turboOk = ApplyProfile(profile, notes);

        return new ModeApplyResult(mode, ecOk, turboOk, string.Join(" · ", notes));
    }

    private ModeApplyResult ApplyCustomMode()
    {
        var preset = _state.ActivePreset;
        var notes = new List<string>();
        var ecOk = true;

        try
        {
            _qkey.SetMode(PowerMode.Custom, preset.Pl1, preset.Pl2, preset.Pl4, preset.Tcc);
        }
        catch (Exception ex)
        {
            ecOk = false;
            notes.Add($"EC 失败: {ex.Message}");
        }

        ApplyGpuPower(preset, notes);
        ApplyGpuOffsets(preset, notes);

        var turboOk = ApplyProfile(ModeProfiles.FromPreset(preset), notes);

        notes.Insert(0, $"PL {preset.Pl1}/{preset.Pl2}/{preset.Pl4}W · TCC {preset.Tcc}°");

        return new ModeApplyResult(PowerMode.Custom, ecOk, turboOk, string.Join(" · ", notes));
    }

    public PresetApplyResult ApplyPreset(PowerPreset preset)
    {
        preset.Validate();

        _state.SetActivePreset(preset.Key);

        var notes = new List<string>();

        var cpuOk = WriteCustomSlot(preset, notes);
        var gpuOk = ApplyGpuPower(preset, notes);
        var offsetOk = ApplyGpuOffsets(preset, notes);
        var turboOk = ApplyProfile(ModeProfiles.FromPreset(preset), notes);

        return new PresetApplyResult(
            preset.Key, cpuOk, gpuOk, offsetOk, turboOk, string.Join(" · ", notes));
    }

    public bool WriteCustomSlot(byte pl1, byte pl2, byte pl4, byte tcc, out string error)
    {
        try
        {
            _qkey.WriteCustomParameters(pl1, pl2, pl4, tcc);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public void RestoreModeDefaults(PowerMode mode)
    {
        var profile = ProfileOf(mode);
        var notes = new List<string>();

        ApplyProfile(profile, notes);
        Log(notes);
    }

    private static void Log(List<string> notes)
    {
    }

    private bool WriteCustomSlot(PowerPreset preset, List<string> notes)
    {
        try
        {
            _qkey.WriteCustomParameters(preset.Pl1, preset.Pl2, preset.Pl4, preset.Tcc);
            notes.Add($"PL {preset.Pl1}/{preset.Pl2}/{preset.Pl4}W · TCC {preset.Tcc}°");
            return true;
        }
        catch (Exception ex)
        {
            notes.Add($"CPU 失败: {ex.Message}");
            return false;
        }
    }

    private bool ApplyProfile(ModeProfile profile, List<string> notes)
    {
        try
        {
            if (profile.TurboBoost is bool turbo)
            {
                _cpu.SetTurboBoost(turbo);
            }

            if (profile.MaxProcessorPercent is int percent)
            {
                _cpu.SetMaxProcessorState(percent);
            }

            var fanOk = true;
            if (profile.FanBoost is bool fan)
            {
                _ec.ModifyMask(EcRegisters.FanBoostClamp, EcMasks.FanBoostClampBit, fan);

                var applied = (_ec.Read(EcRegisters.FanBoostClamp) & EcMasks.FanBoostClampBit) != 0;
                if (applied != fan)
                {
                    fanOk = false;
                    notes.Add($"强冷未生效(期望 {(fan ? "开" : "关")})");
                }
            }

            notes.Add(profile.Detail);

            var actualTurbo = _cpu.GetTurboBoost();
            bool turboOk;
            if (profile.TurboBoost is null)
            {
                turboOk = true;
            }
            else if (actualTurbo is null)
            {
                turboOk = false;
                notes.Add("睿频状态未验证(读取失败)");
            }
            else
            {
                turboOk = actualTurbo.Value == profile.TurboBoost.Value;
            }

            return turboOk && fanOk;
        }
        catch (Exception ex)
        {
            notes.Add($"全局设置失败: {ex.Message}");
            return false;
        }
    }

    private bool ApplyGpuPower(PowerPreset preset, List<string> notes)
    {
        try
        {
            var state = preset.GpuDbEnabled
                ? _gpu.Apply(preset.GpuDbWatts, true)
                : _gpu.Disable();

            notes.Add(state.Description);
            return state.HandshakeOk;
        }
        catch (Exception ex)
        {
            notes.Add($"GPU 失败: {ex.Message}");
            return false;
        }
    }

    private bool ApplyGpuOffsets(PowerPreset preset, List<string> notes)
    {
        if (!NvApi.SupportsClockOffsets)
        {
            notes.Add("GPU 超频不适用");
            return true;
        }

        if (preset.GpuCoreOffsetMhz == 0 && preset.GpuMemoryOffsetMhz == 0)
        {
            return NvApi.ResetClockOffsets();
        }

        var ok = NvApi.SetClockOffsets(preset.GpuCoreOffsetMhz, preset.GpuMemoryOffsetMhz);
        notes.Add(ok
            ? $"GPU 核心 {preset.GpuCoreOffsetMhz:+#;-#;0} / 显存 {preset.GpuMemoryOffsetMhz:+#;-#;0} MHz"
            : "GPU 超频失败");

        return ok;
    }
}
