using Windows.UI.ViewManagement;

namespace MechCtrl.EcProbe.Services;

internal static class SystemTheme
{
    private static readonly UISettings Settings = new();
    private static bool _started;

    public static bool IsDark { get; private set; } = Compute();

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

    private static void OnColorValuesChanged(UISettings sender, object args)
    {
        var dark = Compute();
        if (dark == IsDark)
        {
            return;
        }

        IsDark = dark;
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
