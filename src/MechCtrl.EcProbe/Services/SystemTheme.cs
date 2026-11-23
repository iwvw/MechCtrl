using Windows.UI.ViewManagement;

namespace MechCtrl.EcProbe.Services;

internal static class SystemTheme
{
    private static readonly UISettings Settings = new();
    private static bool _started;
    private static volatile bool _isDark = Compute();

    public static bool IsDark => _isDark;

    public static event Action? Changed;

    public static void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        Settings.ColorValuesChanged += OnColorValuesChanged;
    }

    public static void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        Settings.ColorValuesChanged -= OnColorValuesChanged;
        Changed = null;
    }

    private static void OnColorValuesChanged(UISettings sender, object args)
    {
        var dark = Compute();
        if (dark == _isDark)
        {
            return;
        }

        _isDark = dark;
        App.Ui?.TryEnqueue(() => Changed?.Invoke());
    }

    private static bool Compute()
    {
        try
        {
            var background = Settings.GetColorValue(UIColorType.Background);
            return background.R + background.G + background.B < 384;
        }
        catch (Exception ex)
        {
            Log.Warn($"system theme probe failed: {ex.Message}");
            return false;
        }
    }
}
