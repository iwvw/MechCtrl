using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MechCtrl.Hardware;

/// <summary>
/// CPU 频率限制（Windows PPM Processor Power Management）。
///
/// 三条独立通道，可组合使用：
///   1. PerfBoostMode (PROCTHROTTLEMAX 之外的睿频开关)
///      0 = Disabled（关睿频）  1 = Enabled  2 = Aggressive ...
///   2. PROCTHROTTLEMAX（最大处理器状态百分比 1-100）
///   3. 自定义频率上限（通过 powercfg 写入 AC/DC 值）
///
/// 实现走 powercfg + 注册表双通道，无需内核驱动。
/// </summary>
public sealed class CpuFrequencyController
{
    private const string ProcessorSubGroup = "54533251-82be-4824-96c1-47b60b740d00";
    private const string PerfBoostModeGuid = "be337238-0d82-4146-a960-4f3749d470c7";
    private const string ProcthrottleMaxGuid = "bc5038f7-23e0-4960-96da-33abaf5935ec";

    private static string RunPowerCfg(params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "powercfg",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = System.Diagnostics.Process.Start(psi);
        if (proc is null)
        {
            return string.Empty;
        }

        var output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(3000);
        return output;
    }

    /// <summary>读取当前激活的电源方案 GUID</summary>
    public static string? GetActiveSchemeGuid()
    {
        var output = RunPowerCfg("/getactivescheme");
        var match = System.Text.RegularExpressions.Regex.Match(
            output, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");

        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// 睿频开关。enabled=false 会关闭 Turbo Boost，显著降低发热。
    /// </summary>
    public bool SetTurboBoost(bool enabled, bool applyDc = true)
    {
        var value = enabled ? "1" : "0";

        RunPowerCfg("/setacvalueindex", "scheme_current", ProcessorSubGroup, PerfBoostModeGuid, value);

        if (applyDc)
        {
            RunPowerCfg("/setdcvalueindex", "scheme_current", ProcessorSubGroup, PerfBoostModeGuid, value);
        }

        RunPowerCfg("/setactive", "scheme_current");
        return GetTurboBoost() == enabled;
    }

    public bool? GetTurboBoost()
    {
        var value = ReadSettingIndex(PerfBoostModeGuid);
        return value is null ? null : value != 0;
    }

    /// <summary>
    /// 睿频模式档位。
    ///
    /// 实测（i7-13700HX 满载）：
    ///   禁用(0)     1995 MHz   ← 唯一有实质区别的档位
    ///   启用(1)     3845 MHz
    ///   高性能(2)   3782 MHz
    ///   高效率(3)   3756 MHz
    ///   高性能高效率(4) 3733 MHz
    ///   积极(5)     3721 MHz
    ///
    /// 结论：只有"禁用"能真正压住睿频，其余档位差异在 3% 以内。
    /// 因此 UI 用档位选择而非百分比滑块。
    /// </summary>
    public enum PerfBoostMode
    {
        Disabled = 0,
        Enabled = 1,
        Aggressive = 2,
        Efficient = 3,
        AggressiveEfficient = 4,
        AggressiveAtGuaranteed = 5,
    }

    public static string DescribeMode(int value) => value switch
    {
        0 => "禁用（锁基频）",
        1 => "启用（默认）",
        2 => "高性能",
        3 => "高效率",
        4 => "高性能·高效率",
        5 => "积极且有保障",
        _ => $"未知({value})",
    };

    /// <summary>设置睿频模式档位</summary>
    public bool SetPerfBoostMode(int mode, bool applyDc = true)
    {
        var clamped = Math.Clamp(mode, 0, 5);
        var value = clamped.ToString();

        RunPowerCfg("/setacvalueindex", "scheme_current", ProcessorSubGroup, PerfBoostModeGuid, value);

        if (applyDc)
        {
            RunPowerCfg("/setdcvalueindex", "scheme_current", ProcessorSubGroup, PerfBoostModeGuid, value);
        }

        RunPowerCfg("/setactive", "scheme_current");
        return GetPerfBoostMode() == clamped;
    }

    /// <summary>读取睿频模式原始档位值</summary>
    public int? GetPerfBoostMode() => ReadSettingIndex(PerfBoostModeGuid);

    /// <summary>
    /// 最大处理器状态百分比。
    /// 注意：实测本机该值对睿频几乎无效（50% 仍能跑到 3300+ MHz），
    /// 仅作为辅助手段保留。
    /// </summary>
    public bool SetMaxProcessorState(int percent, bool applyDc = true)
    {
        var clamped = Math.Clamp(percent, 1, 100);
        var value = clamped.ToString();

        RunPowerCfg("/setacvalueindex", "scheme_current", ProcessorSubGroup, ProcthrottleMaxGuid, value);

        if (applyDc)
        {
            RunPowerCfg("/setdcvalueindex", "scheme_current", ProcessorSubGroup, ProcthrottleMaxGuid, value);
        }

        RunPowerCfg("/setactive", "scheme_current");
        return GetMaxProcessorState() == clamped;
    }

    public int? GetMaxProcessorState()
    {
        var value = ReadSettingIndex(ProcthrottleMaxGuid);
        return value is null ? null : value;
    }

    private static string? ReadActiveSchemeGuid()
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");

        if (key?.GetValue("ActivePowerScheme") is string guid && guid.Length > 0)
        {
            return guid;
        }

        return GetActiveSchemeGuid();
    }

    private static int? ReadSettingIndex(string settingGuid)
    {
        try
        {
            var scheme = ReadActiveSchemeGuid();
            if (scheme is null)
            {
                return null;
            }

            using var key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\{scheme}\{ProcessorSubGroup}\{settingGuid}");

            if (key is null)
            {
                return null;
            }

            if (key.GetValue("ACSettingIndex") is int ac)
            {
                return ac;
            }

            return key.GetValue("ACSettingIndex") is string text && int.TryParse(text, out var parsed)
                ? parsed
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 从 powercfg /query 输出中提取「当前交流电源设置索引」的值。
    /// 注意：输出里还有「最小/最大可能的设置」等多行十六进制值，
    /// 必须精确锚定到 AC 索引行，否则会读到 0。
    /// </summary>
    private static int? ParseAcValue(string output)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            output, @"当前交流电源设置索引[:：]\s*0x0*([0-9a-fA-F]+)");

        if (!match.Success)
        {
            // 英文系统回退
            match = System.Text.RegularExpressions.Regex.Match(
                output, @"Current AC Power Setting Index[:：]\s*0x0*([0-9a-fA-F]+)");
        }

        return match.Success
            ? Convert.ToInt32(match.Groups[1].Value, 16)
            : null;
    }

    private static int? ParseDcValue(string output)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            output, @"当前直流电源设置索引[:：]\s*0x0*([0-9a-fA-F]+)");

        if (!match.Success)
        {
            match = System.Text.RegularExpressions.Regex.Match(
                output, @"Current DC Power Setting Index[:：]\s*0x0*([0-9a-fA-F]+)");
        }

        return match.Success
            ? Convert.ToInt32(match.Groups[1].Value, 16)
            : null;
    }

    /// <summary>
    /// 恢复 Windows 默认电源方案（平衡）。
    /// </summary>
    public bool RestoreDefaultScheme()
    {
        // 381b4222 = 平衡
        RunPowerCfg("/setactive", "381b4222-f694-41f0-9685-ff5bb260df2e");
        return GetActiveSchemeGuid() == "381b4222-f694-41f0-9685-ff5bb260df2e";
    }

    /// <summary>
    /// 读取 CPU 硬件最大频率（MHz），来自注册表 ~MHz。
    /// </summary>
    public static int GetMaxMhz()
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");

        return key?.GetValue("~MHz") is int mhz ? mhz : 0;
    }

    /// <summary>
    /// 读取当前实时频率（MHz，全核平均）。
    /// </summary>
    public static double GetCurrentMhz()
    {
        var sampler = new CpuFrequencySampler();
        var (current, _) = sampler.Sample();
        return current;
    }

    /// <summary>
    /// 返回当前完整的频率状态。
    /// </summary>
    public CpuFrequencyState ReadState()
    {
        return new CpuFrequencyState(
            ActiveSchemeGuid: ReadActiveSchemeGuid(),
            TurboEnabled: GetTurboBoost(),
            PerfBoostMode: GetPerfBoostMode(),
            MaxProcessorPercent: GetMaxProcessorState(),
            HardwareMaxMhz: GetMaxMhz(),
            CurrentMhz: GetCurrentMhz());
    }
}

public sealed record CpuFrequencyState(
    string? ActiveSchemeGuid,
    bool? TurboEnabled,
    int? PerfBoostMode,
    int? MaxProcessorPercent,
    int HardwareMaxMhz,
    double CurrentMhz)
{
    /// <summary>按最大状态百分比折算的理论频率上限</summary>
    public int EffectiveMaxMhz =>
        MaxProcessorPercent is int pct ? HardwareMaxMhz * pct / 100 : HardwareMaxMhz;

    public string ModeDescription => PerfBoostMode switch
    {
        0 => "禁用",
        1 => "启用",
        2 => "高性能",
        3 => "高效率",
        4 => "高性能·高效",
        5 => "积极",
        _ => "未知",
    };
}
