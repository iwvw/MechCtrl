using System.Text.Json;
using System.Text.Json.Serialization;

namespace MechCtrl.Hardware;

public sealed record PowerPreset(
    string Key,
    string Name,
    string Description,
    byte Pl1,
    byte Pl2,
    byte Pl4,
    byte Tcc,
    byte GpuDbWatts,
    bool GpuDbEnabled,
    int GpuCoreOffsetMhz,
    int GpuMemoryOffsetMhz,
    bool TurboBoost,
    int MaxProcessorPercent,
    bool FanBoost,
    bool IsBuiltin = false)
{
    [JsonIgnore]
    public string Summary =>
        $"PL1 {Pl1}W · PL2 {Pl2}W · PL4 {Pl4}W · TCC {Tcc}° · GPU DB {(GpuDbEnabled ? $"{GpuDbWatts}W" : "关")}";

    [JsonIgnore]
    public string GlobalSummary =>
        $"睿频{(TurboBoost ? "开" : "关")} · 处理器上限 {MaxProcessorPercent}% · 强冷{(FanBoost ? "开" : "关")}";

    public void Validate()
    {
        if (Pl2 < Pl1)
        {
            throw new InvalidOperationException($"PL2 ({Pl2}W) 必须 ≥ PL1 ({Pl1}W)");
        }

        if (Pl4 < Pl2 + 20)
        {
            throw new InvalidOperationException($"PL4 ({Pl4}W) 必须 ≥ PL2 + 20W = {Pl2 + 20}W");
        }

        if (Tcc > 30)
        {
            throw new InvalidOperationException($"TCC ({Tcc}°) 必须在 0-30 之间");
        }

        if (GpuDbEnabled && (GpuDbWatts < 5 || GpuDbWatts > 25))
        {
            throw new InvalidOperationException($"GPU DB ({GpuDbWatts}W) 必须在 5-25 之间");
        }

        if (MaxProcessorPercent is < 1 or > 100)
        {
            throw new InvalidOperationException($"处理器上限 ({MaxProcessorPercent}%) 必须在 1-100 之间");
        }
    }
}

public static class PowerPresets
{
    public const string Eco = "eco";
    public const string Balanced = "balanced";
    public const string FullPower = "full_power";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly object CacheGate = new();
    private static IReadOnlyList<PowerPreset>? CustomCache;
    private static IReadOnlyList<PowerPreset>? AllCache;

    public static IReadOnlyList<PowerPreset> Builtin { get; } = new[]
    {
        new PowerPreset(
            Eco,
            "极致省电",
            "最低功耗墙 + 关睿频 + 限处理器状态，续航优先",
            Pl1: 15, Pl2: 15, Pl4: 60, Tcc: 20,
            GpuDbWatts: 5, GpuDbEnabled: true,
            GpuCoreOffsetMhz: 0, GpuMemoryOffsetMhz: 0,
            TurboBoost: false, MaxProcessorPercent: 40, FanBoost: false,
            IsBuiltin: true),

        new PowerPreset(
            Balanced,
            "均衡电竞",
            "出厂平衡功耗墙，DB 满配",
            Pl1: 75, Pl2: 75, Pl4: 200, Tcc: 5,
            GpuDbWatts: 25, GpuDbEnabled: true,
            GpuCoreOffsetMhz: 0, GpuMemoryOffsetMhz: 0,
            TurboBoost: true, MaxProcessorPercent: 100, FanBoost: false,
            IsBuiltin: true),

        new PowerPreset(
            FullPower,
            "火力全开",
            "出厂狂暴功耗墙 + 强冷 + GPU 超频偏移",
            Pl1: 140, Pl2: 165, Pl4: 250, Tcc: 5,
            GpuDbWatts: 25, GpuDbEnabled: true,
            GpuCoreOffsetMhz: 100, GpuMemoryOffsetMhz: 200,
            TurboBoost: true, MaxProcessorPercent: 100, FanBoost: true,
            IsBuiltin: true),
    };

    public static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MechCtrl", "presets.json");

    public static IReadOnlyList<PowerPreset> LoadAll()
    {
        lock (CacheGate)
        {
            return AllCache ??= BuildAll();
        }
    }

    public static IReadOnlyList<PowerPreset> LoadCustom()
    {
        lock (CacheGate)
        {
            return CustomCache ??= LoadCustomCore();
        }
    }

    private static IReadOnlyList<PowerPreset> BuildAll()
    {
        var custom = CustomCache ??= LoadCustomCore();
        return Builtin.Concat(custom).ToList();
    }

    private static IReadOnlyList<PowerPreset> LoadCustomCore()
    {
        try
        {
            if (!File.Exists(StorePath))
            {
                return Array.Empty<PowerPreset>();
            }

            var json = File.ReadAllText(StorePath);
            var list = JsonSerializer.Deserialize<List<PowerPreset>>(json, JsonOptions);

            return list?.Where(p => !string.IsNullOrWhiteSpace(p.Key)).ToList()
                   ?? new List<PowerPreset>();
        }
        catch (JsonException)
        {
            AtomicFile.MoveAside(StorePath);
            return Array.Empty<PowerPreset>();
        }
        catch
        {
            return Array.Empty<PowerPreset>();
        }
    }

    public static void SaveCustom(IEnumerable<PowerPreset> presets)
    {
        var payload = presets
            .Where(p => !p.IsBuiltin)
            .Select(p => p with { IsBuiltin = false })
            .ToList();

        AtomicFile.WriteAllText(StorePath, JsonSerializer.Serialize(payload, JsonOptions));

        lock (CacheGate)
        {
            CustomCache = null;
            AllCache = null;
        }
    }

    public static PowerPreset? Find(string key) =>
        LoadAll().FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    public static bool AddOrUpdate(PowerPreset preset)
    {
        preset.Validate();

        if (preset.IsBuiltin || Builtin.Any(b =>
                string.Equals(b.Key, preset.Key, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"不能覆盖内置预设 {preset.Key}");
        }

        var custom = LoadCustom().ToList();
        var index = custom.FindIndex(p =>
            string.Equals(p.Key, preset.Key, StringComparison.OrdinalIgnoreCase));

        if (index >= 0)
        {
            custom[index] = preset;
        }
        else
        {
            custom.Add(preset);
        }

        SaveCustom(custom);
        return true;
    }

    public static bool Remove(string key)
    {
        if (Builtin.Any(b => string.Equals(b.Key, key, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var custom = LoadCustom().ToList();
        var removed = custom.RemoveAll(p =>
            string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) > 0;

        if (removed)
        {
            SaveCustom(custom);
        }

        return removed;
    }
}
