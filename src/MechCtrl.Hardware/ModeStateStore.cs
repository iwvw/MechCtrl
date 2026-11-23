using System.Text.Json;

namespace MechCtrl.Hardware;

public sealed class ModeStateStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    public static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MechCtrl", "mode_state.json");

    public string ActivePresetKey { get; private set; } = PowerPresets.Balanced;

    public PowerPreset ActivePreset =>
        PowerPresets.Find(ActivePresetKey)
        ?? PowerPresets.Find(PowerPresets.Balanced)!;

    public static ModeStateStore Load()
    {
        var store = new ModeStateStore();

        try
        {
            if (!File.Exists(Path))
            {
                return store;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(Path));
            if (doc.RootElement.TryGetProperty("active_preset", out var key)
                && key.GetString() is string value
                && !string.IsNullOrWhiteSpace(value))
            {
                store.ActivePresetKey = value;
            }
        }
        catch
        {
        }

        return store;
    }

    public void SetActivePreset(string key)
    {
        if (string.Equals(ActivePresetKey, key, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        ActivePresetKey = key;
        Save();
    }

    private void Save()
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (dir is not null && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(Path, JsonSerializer.Serialize(
                new { active_preset = ActivePresetKey }, Options));
        }
        catch
        {
        }
    }
}
