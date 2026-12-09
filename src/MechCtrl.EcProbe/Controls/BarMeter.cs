using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MechCtrl.EcProbe.Controls;

public sealed partial class BarMeter : Grid
{
    private readonly Border _track;
    private readonly Border _fill;
    private readonly ColumnDefinition _fillColumn;
    private readonly ColumnDefinition _restColumn;
    private double _lastRatio = -1;

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(BarMeter),
            new PropertyMetadata(0.0, OnChanged));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(BarMeter),
            new PropertyMetadata(0.0, OnChanged));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(BarMeter),
            new PropertyMetadata(100.0, OnChanged));

    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(BarMeter),
            new PropertyMetadata(null, OnFillChanged));

    private static readonly Brush DefaultFill =
        new SolidColorBrush(Color.FromArgb(255, 76, 194, 255));

    public static readonly DependencyProperty TrackFillProperty =
        DependencyProperty.Register(nameof(TrackFill), typeof(Brush), typeof(BarMeter),
            new PropertyMetadata(null, OnTrackFillChanged));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set
        {
            if (value.Equals(GetValue(ValueProperty)))
            {
                return;
            }

            SetValue(ValueProperty, value);
        }
    }

    public BarMeter()
    {
        Height = 3;
        HorizontalAlignment = HorizontalAlignment.Stretch;

        _fillColumn = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
        _restColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        ColumnDefinitions.Add(_fillColumn);
        ColumnDefinitions.Add(_restColumn);

        _track = new Border
        {
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        SetColumn(_track, 0);
        SetColumnSpan(_track, 2);

        _fill = new Border
        {
            CornerRadius = new CornerRadius(2),
            Background = DefaultFill,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        SetColumn(_fill, 0);

        Children.Add(_track);
        Children.Add(_fill);

        UpdateTrackBrush();

        Loaded += (_, _) => UpdateTrackBrush();
        ActualThemeChanged += (_, _) => UpdateTrackBrush();
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set
        {
            if (ReferenceEquals(value, GetValue(FillProperty)))
            {
                return;
            }

            SetValue(FillProperty, value);
        }
    }

    public Brush? TrackFill
    {
        get => (Brush?)GetValue(TrackFillProperty);
        set => SetValue(TrackFillProperty, value);
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BarMeter meter)
        {
            meter.Update();
        }
    }

    private static void OnFillChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BarMeter meter)
        {
            meter._fill.Background = e.NewValue as Brush ?? DefaultFill;
        }
    }

    private static void OnTrackFillChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BarMeter meter)
        {
            meter.UpdateTrackBrush();
        }
    }

    private void UpdateTrackBrush()
    {
        if (TrackFill is not null)
        {
            _track.Background = TrackFill;
            return;
        }

        try
        {
            if (Application.Current?.Resources.TryGetValue("GaugeTrackBrush", out var res) == true
                && res is Brush brush)
            {
                _track.Background = brush;
                return;
            }
        }
        catch
        {
        }

        var isDark = ActualTheme == ElementTheme.Dark;
        _track.Background = isDark
            ? new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF))
            : new SolidColorBrush(Color.FromArgb(0x2E, 0x00, 0x00, 0x00));
    }

    private void Update()
    {
        var span = Maximum - Minimum;
        var ratio = span <= 0 ? 0 : Math.Clamp((Value - Minimum) / span, 0, 1);

        if (Math.Abs(ratio - _lastRatio) < 0.004)
        {
            return;
        }

        _lastRatio = ratio;
        _fillColumn.Width = new GridLength(ratio, GridUnitType.Star);
        _restColumn.Width = new GridLength(1 - ratio, GridUnitType.Star);
    }
}
