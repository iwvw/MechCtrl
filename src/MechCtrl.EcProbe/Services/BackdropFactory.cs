using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml.Media;

namespace MechCtrl.EcProbe.Services;

internal static class BackdropFactory
{
    public const string StyleMica = "Mica";
    public const string StyleAcrylic = "Acrylic";
    public const string StyleSolid = "Solid";

    public static bool IsSolid(string style) =>
        string.Equals(style, StyleSolid, StringComparison.OrdinalIgnoreCase);

    public static SystemBackdrop? Create(string style)
    {
        try
        {
            if (string.Equals(style, StyleMica, StringComparison.OrdinalIgnoreCase)
                && MicaController.IsSupported())
            {
                return new MicaBackdrop { Kind = MicaKind.Base };
            }

            if (string.Equals(style, StyleAcrylic, StringComparison.OrdinalIgnoreCase)
                && DesktopAcrylicController.IsSupported())
            {
                return new DesktopAcrylicBackdrop();
            }

            if (IsSolid(style))
            {
                return null;
            }

            if (MicaController.IsSupported())
            {
                return new MicaBackdrop { Kind = MicaKind.Base };
            }

            if (DesktopAcrylicController.IsSupported())
            {
                return new DesktopAcrylicBackdrop();
            }

            return null;
        }
        catch (Exception ex)
        {
            Log.Warn($"backdrop create failed style={style}: {ex.Message}");
            return null;
        }
    }
}
