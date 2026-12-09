using Microsoft.UI.Xaml.Controls;

namespace MechCtrl.EcProbe.Services;

internal static class UiText
{
    public static void Set(TextBlock block, string text)
    {
        if (block.Text != text)
        {
            block.Text = text;
        }
    }
}
