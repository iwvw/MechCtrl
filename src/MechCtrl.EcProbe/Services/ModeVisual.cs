using MechCtrl.Hardware;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MechCtrl.EcProbe.Services;

internal static class ModeVisual
{
    public static string Name(PowerMode mode) => mode switch
    {
        PowerMode.Office => "办公",
        PowerMode.Balance => "平衡",
        PowerMode.Turbo => "狂暴",
        PowerMode.Custom => "自定义",
        _ => "未知",
    };

    public static string Description(PowerMode mode) => mode switch
    {
        PowerMode.Office => "低功耗静音，适合办公",
        PowerMode.Balance => "性能与噪音平衡",
        PowerMode.Turbo => "满血性能，风扇激进",
        PowerMode.Custom => "自定义功耗墙",
        _ => string.Empty,
    };

    public static string Glyph(PowerMode mode) => mode switch
    {
        PowerMode.Office => "\uE9D9",
        PowerMode.Balance => "\uE9D2",
        PowerMode.Turbo => "\uE945",
        PowerMode.Custom => "\uE713",
        _ => "\uE9D9",
    };

    public static Color ForMode(PowerMode mode) => mode switch
    {
        PowerMode.Office => Windows.UI.Color.FromArgb(255, 61, 220, 132),
        PowerMode.Balance => Windows.UI.Color.FromArgb(255, 76, 194, 255),
        PowerMode.Turbo => Windows.UI.Color.FromArgb(255, 255, 92, 138),
        PowerMode.Custom => App.IsDark
            ? Windows.UI.Color.FromArgb(255, 242, 242, 242)
            : Windows.UI.Color.FromArgb(255, 58, 58, 58),
        _ => Microsoft.UI.Colors.Gray,
    };

    private static readonly SolidColorBrush?[] BrushCache = new SolidColorBrush?[8];
    private static readonly object BrushLock = new();

    static ModeVisual()
    {
        SystemTheme.Changed += ClearBrushCache;
    }

    private static void ClearBrushCache()
    {
        lock (BrushLock)
        {
            Array.Clear(BrushCache);
        }
    }

    public static SolidColorBrush Brush(PowerMode mode)
    {
        var index = (int)mode;
        if ((uint)index < BrushCache.Length)
        {
            lock (BrushLock)
            {
                return BrushCache[index] ??= new SolidColorBrush(ForMode(mode));
            }
        }

        return new SolidColorBrush(ForMode(mode));
    }

    public static readonly PowerMode[] All =
    {
        PowerMode.Office,
        PowerMode.Balance,
        PowerMode.Turbo,
        PowerMode.Custom,
    };
}

internal static class GaugeVisual
{
    private static readonly Color Good = Color.FromArgb(255, 61, 220, 132);
    private static readonly Color Warn = Color.FromArgb(255, 255, 176, 32);
    private static readonly Color Hot = Color.FromArgb(255, 255, 92, 92);

    public static Color ForTemperature(double celsius, double warnAt = 75, double hotAt = 90) =>
        celsius >= hotAt ? Hot : celsius >= warnAt ? Warn : Good;

    public static Color ForCpuTemperature(double celsius) =>
        celsius >= 95 ? Hot : celsius >= 80 ? Warn : Good;

    public static Color ForGpuTemperature(double celsius) =>
        celsius >= 88 ? Hot : celsius >= 75 ? Warn : Good;

    public static Color ForLoad(double ratio) =>
        ratio >= 0.85 ? Hot : ratio >= 0.6 ? Warn : Good;

    private static readonly object BrushLock = new();
    private static SolidColorBrush? _goodBrush;
    private static SolidColorBrush? _warnBrush;
    private static SolidColorBrush? _hotBrush;

    public static SolidColorBrush Brush(Color color)
    {
        lock (BrushLock)
        {
            if (color == Hot)
            {
                return _hotBrush ??= new SolidColorBrush(Hot);
            }

            if (color == Warn)
            {
                return _warnBrush ??= new SolidColorBrush(Warn);
            }

            if (color == Good)
            {
                return _goodBrush ??= new SolidColorBrush(Good);
            }
        }

        return new SolidColorBrush(color);
    }
}
