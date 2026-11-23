using System.Text.Json;
using System.Text.Json.Serialization;
using MechCtrl.Hardware;

namespace MechCtrl.EcProbe.Services;

public enum BackdropStyle
{
    Mica,
    Acrylic,
    Solid,
}

public sealed class UiSettings
{
    public string Backdrop { get; set; } = "Mica";

    public bool ShowTrayIcon { get; set; } = true;

    public bool CloseToTray { get; set; } = true;

    public bool StartMinimized { get; set; }

    public bool SeenIntro { get; set; }

    public int MiniPanelAutoHideMs { get; set; } = 4000;

    public bool ShowOsd { get; set; } = true;

    public string LastPage { get; set; } = "overview";

    public bool MiniShowTelemetry { get; set; } = true;

    public bool MiniShowBacklight { get; set; } = true;

    public bool MiniShowFanBoost { get; set; } = true;

    public bool MiniShowTurbo { get; set; } = true;

    public string LastPreset { get; set; } = PowerPresets.Balanced;

    public bool BacklightConfigured { get; set; }

    public bool BacklightEnabled { get; set; } = true;

    public int BacklightLevel { get; set; } = 2;

    public byte BacklightRed { get; set; } = 255;

    public byte BacklightGreen { get; set; } = 255;

    public byte BacklightBlue { get; set; } = 255;
}

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static UiSettings Load()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsFile))
            {
                return new UiSettings();
            }

            var json = File.ReadAllText(AppPaths.SettingsFile);
            return JsonSerializer.Deserialize<UiSettings>(json, Options) ?? new UiSettings();
        }
        catch (Exception ex)
        {
            Log.Warn($"settings load failed: {ex.Message}");
            return new UiSettings();
        }
    }

    private static readonly object SaveGate = new();
    private static System.Threading.Timer? _debounce;
    private static UiSettings? _pending;

    public static void Save(UiSettings settings)
    {
        lock (SaveGate)
        {
            _pending = settings;
            _debounce ??= new System.Threading.Timer(_ => Flush(), null,
                Timeout.Infinite, Timeout.Infinite);
            _debounce.Change(400, Timeout.Infinite);
        }
    }

    public static void FlushNow() => Flush();

    private static void Flush()
    {
        UiSettings? settings;

        lock (SaveGate)
        {
            settings = _pending;
            _pending = null;
        }

        if (settings is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception ex)
        {
            Log.Warn($"settings save failed: {ex.Message}");
        }
    }
}
