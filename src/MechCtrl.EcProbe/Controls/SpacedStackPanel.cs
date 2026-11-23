using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace MechCtrl.EcProbe.Controls;

public sealed partial class SpacedStackPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty =
        DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(SpacedStackPanel),
            new PropertyMetadata(0.0, OnSpacingChanged));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private static void OnSpacingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpacedStackPanel panel)
        {
            panel.InvalidateMeasure();
        }
    }

    private static bool IsParticipating(UIElement child)
    {
        if (child.Visibility == Visibility.Collapsed)
        {
            return false;
        }

        var size = child.DesiredSize;
        return size.Height > 0.01 || size.Width > 0.01;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0;
        double height = 0;
        var visible = 0;

        foreach (UIElement child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            if (!IsParticipating(child))
            {
                continue;
            }

            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
            visible++;
        }

        if (visible > 1)
        {
            height += Spacing * (visible - 1);
        }

        var finalWidth = double.IsInfinity(availableSize.Width) ? width : availableSize.Width;
        return new Size(finalWidth, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        var first = true;

        foreach (UIElement child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            if (!IsParticipating(child))
            {
                child.Arrange(new Rect(0, y, finalSize.Width, 0));
                continue;
            }

            if (!first)
            {
                y += Spacing;
            }

            var childHeight = child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, finalSize.Width, childHeight));
            y += childHeight;
            first = false;
        }

        return new Size(finalSize.Width, y);
    }
}
