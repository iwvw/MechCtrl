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

    public bool ApiEnabled { get; set; } = true;

    public int ApiPort { get; set; } = 8637;

    public string ApiToken { get; set; } = string.Empty;

    public int MemorySaverAfterMinutes { get; set; } = 10;

    public bool AutoCheckUpdate { get; set; } = true;

    public bool UpdateCheckOnStartup { get; set; } = true;

    public bool UpdateAutoInstall { get; set; }

    public bool UpdateSuppressNotifications { get; set; }

    public int UpdateCheckIntervalHours { get; set; } = 24;

    public string UpdateLastCheckedUtc { get; set; } = string.Empty;

    public string UpdateSkippedVersion { get; set; } = string.Empty;

    public string GitHubAccelerator { get; set; } = string.Empty;
}

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static readonly JsonDocumentOptions SalvageOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static UiSettings Load()
    {
        string json;
        try
        {
            if (!File.Exists(AppPaths.SettingsFile))
            {
                return new UiSettings();
            }

            json = File.ReadAllText(AppPaths.SettingsFile);
        }
        catch (Exception ex)
        {
            Log.Warn($"settings read failed: {ex.Message}");
            return new UiSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<UiSettings>(json, Options) ?? new UiSettings();
        }
        catch (JsonException ex)
        {
            Log.Warn($"settings parse failed, attempting salvage: {ex.Message}");
            var salvaged = TrySalvage(json);
            if (salvaged is null)
            {
                AtomicFile.MoveAside(AppPaths.SettingsFile);
                return new UiSettings();
            }

            return salvaged;
        }
    }

    private static UiSettings? TrySalvage(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, SalvageOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var s = new UiSettings
            {
                Backdrop = ReadString(root, nameof(UiSettings.Backdrop), "Mica"),
                ShowTrayIcon = ReadBool(root, nameof(UiSettings.ShowTrayIcon), true),
                CloseToTray = ReadBool(root, nameof(UiSettings.CloseToTray), true),
                StartMinimized = ReadBool(root, nameof(UiSettings.StartMinimized), false),
                SeenIntro = ReadBool(root, nameof(UiSettings.SeenIntro), false),
                MiniPanelAutoHideMs = ReadInt(root, nameof(UiSettings.MiniPanelAutoHideMs), 4000),
                ShowOsd = ReadBool(root, nameof(UiSettings.ShowOsd), true),
                LastPage = ReadString(root, nameof(UiSettings.LastPage), "overview"),
                MiniShowTelemetry = ReadBool(root, nameof(UiSettings.MiniShowTelemetry), true),
                MiniShowBacklight = ReadBool(root, nameof(UiSettings.MiniShowBacklight), true),
                MiniShowFanBoost = ReadBool(root, nameof(UiSettings.MiniShowFanBoost), true),
                MiniShowTurbo = ReadBool(root, nameof(UiSettings.MiniShowTurbo), true),
                LastPreset = ReadString(root, nameof(UiSettings.LastPreset), PowerPresets.Balanced),
                BacklightConfigured = ReadBool(root, nameof(UiSettings.BacklightConfigured), false),
                BacklightEnabled = ReadBool(root, nameof(UiSettings.BacklightEnabled), true),
                BacklightLevel = ReadInt(root, nameof(UiSettings.BacklightLevel), 2),
                BacklightRed = ReadByte(root, nameof(UiSettings.BacklightRed), 255),
                BacklightGreen = ReadByte(root, nameof(UiSettings.BacklightGreen), 255),
                BacklightBlue = ReadByte(root, nameof(UiSettings.BacklightBlue), 255),
                ApiEnabled = ReadBool(root, nameof(UiSettings.ApiEnabled), true),
                ApiPort = ReadInt(root, nameof(UiSettings.ApiPort), 8637),
                ApiToken = ReadString(root, nameof(UiSettings.ApiToken), string.Empty),
                MemorySaverAfterMinutes = ReadInt(root, nameof(UiSettings.MemorySaverAfterMinutes), 10),
                AutoCheckUpdate = ReadBool(root, nameof(UiSettings.AutoCheckUpdate), true),
                UpdateCheckOnStartup = ReadBool(root, nameof(UiSettings.UpdateCheckOnStartup), true),
                UpdateAutoInstall = ReadBool(root, nameof(UiSettings.UpdateAutoInstall), false),
                UpdateSuppressNotifications = ReadBool(root, nameof(UiSettings.UpdateSuppressNotifications), false),
                UpdateCheckIntervalHours = ReadInt(root, nameof(UiSettings.UpdateCheckIntervalHours), 24),
                UpdateLastCheckedUtc = ReadString(root, nameof(UiSettings.UpdateLastCheckedUtc), string.Empty),
                UpdateSkippedVersion = ReadString(root, nameof(UiSettings.UpdateSkippedVersion), string.Empty),
                GitHubAccelerator = ReadString(root, nameof(UiSettings.GitHubAccelerator), string.Empty),
            };

            return s;
        }
    }

    private static string ReadString(JsonElement root, string name, string fallback) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String && e.GetString() is string v
            ? v
            : fallback;

    private static bool ReadBool(JsonElement root, string name, bool fallback) =>
        root.TryGetProperty(name, out var e) && e.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? e.GetBoolean()
            : fallback;

    private static int ReadInt(JsonElement root, string name, int fallback) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v)
            ? v
            : fallback;

    private static byte ReadByte(JsonElement root, string name, byte fallback) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetUInt32(out var v) && v <= byte.MaxValue
            ? (byte)v
            : fallback;

    private static readonly object SaveGate = new();
    private static System.Threading.Timer? _debounce;
    private static string? _pending;

    public static void Save(UiSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, Options);

        lock (SaveGate)
        {
            _pending = json;
            _debounce ??= new System.Threading.Timer(_ => Flush(), null,
                Timeout.Infinite, Timeout.Infinite);
            _debounce.Change(400, Timeout.Infinite);
        }
    }

    public static void FlushNow() => Flush();

    private static void Flush()
    {
        string? json;

        lock (SaveGate)
        {
            json = _pending;
            _pending = null;
        }

        if (json is null)
        {
            return;
        }

        try
        {
            AtomicFile.WriteAllText(AppPaths.SettingsFile, json);
        }
        catch (Exception ex)
        {
            Log.Warn($"settings save failed: {ex.Message}");
        }
    }
}
