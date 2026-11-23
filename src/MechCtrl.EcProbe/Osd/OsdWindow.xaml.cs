using System.Runtime.InteropServices;
using MechCtrl.EcProbe.Services;
using MechCtrl.Hardware;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace MechCtrl.EcProbe.Osd;

public sealed partial class OsdWindow : Window
{
    private const int DesignWidth = 180;
    private const int DesignHeight = 44;
    private const int MarginBottomDip = 8;
    private const int ShowDurationMs = 170;
    private const int HideDurationMs = 130;
    private const int SlideOffsetDip = 10;
    private const int OsdDurationMs = 1700;

    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly DispatcherQueueTimer _hideTimer;
    private readonly DispatcherQueueTimer _topTimer;
    private readonly WindowSlider _slider;

    private RectInt32 _shownRect;
    private RectInt32 _hiddenRect;
    private bool _shown;
    private bool _hiding;
    private bool _backdropApplied;
    private volatile bool _animating;
    private bool AcceptTheme;

    public OsdWindow()
    {
        InitializeComponent();

        _hwnd = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(
            Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd));

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        _appWindow.SetPresenter(presenter);
        _appWindow.IsShownInSwitchers = false;

        WindowChrome.SetOverlay(_hwnd);
        WindowChrome.SetRoundCorner(_hwnd);
        WindowChrome.RemoveNonClientFrame(_hwnd);

        AcceptTheme = SystemTheme.IsDark;
        ApplyBrushes();

        _slider = new WindowSlider(_hwnd, DispatcherQueue);

        _hideTimer = DispatcherQueue.CreateTimer();
        _hideTimer.IsRepeating = false;
        _hideTimer.Tick += (_, _) => BeginHide();

        _topTimer = DispatcherQueue.CreateTimer();
        _topTimer.Interval = TimeSpan.FromMilliseconds(400);
        _topTimer.IsRepeating = true;
        _topTimer.Tick += (_, _) =>
        {
            if (!_shown || _hiding || _animating)
            {
                return;
            }

            if (WindowChrome.IsTopmost(_hwnd))
            {
                return;
            }

            WindowChrome.SetTopmost(_hwnd);
        };
    }

    private void TrySetBackdrop()
    {
        try
        {
            SystemBackdrop = BackdropFactory.Create(App.Settings.Backdrop);
        }
        catch (Exception ex)
        {
            Log.Warn($"osd backdrop failed: {ex.Message}");
            SystemBackdrop = null;
        }

        ApplyBrushes();

        Log.Info($"osd backdrop={App.Settings.Backdrop} system={(SystemBackdrop is null ? "none" : "yes")} dark={AcceptTheme}");
    }

    public void ApplyBackdrop(string style)
    {
        if (!_backdropApplied)
        {
            return;
        }

        TrySetBackdrop();
    }

    private void ApplySurfaceFill() => ApplyBrushes();

    public void PresentMode(PowerMode mode) =>
        Present(ModeVisual.Glyph(mode), $"{ModeVisual.Name(mode)}模式");

    public void PresentFanBoost(bool enabled) =>
        Present("\uE9CA", enabled ? "风扇强冷 开" : "风扇强冷 关");

    public void PresentTurboBoost(bool enabled) =>
        Present("\uE9D9", enabled ? "睿频 开" : "睿频 关");

    public void PresentTouchpad(bool enabled) =>
        Present("\uE7C9", enabled ? "触控板 开" : "触控板 关");

    public void PresentText(string glyph, string text) => Present(glyph, text);

    private void Present(string glyph, string text)
    {
        if (!App.Settings.ShowOsd)
        {
            return;
        }

        OsdIcon.Glyph = glyph;
        ValueText.Text = text;
        ValueText.Visibility = Visibility.Visible;

        RectInt32 target;
        try
        {
            target = ComputeRect();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "osd compute rect failed");
            return;
        }

        if (!_shown)
        {
            _shownRect = target;
            _hiddenRect = Offset(target, Scale(SlideOffsetDip));
            SlideTo(_hiddenRect);

            AcceptTheme = SystemTheme.IsDark;
            ApplyRequestedTheme();

            WindowChrome.ShowNoActivate(_hwnd);
            _shown = true;

            if (!_backdropApplied)
            {
                _backdropApplied = true;
                TrySetBackdrop();
            }

            _slider.Animate(_shownRect, ShowDurationMs,
                false, () => _animating = false);
            _animating = true;
        }
        else if (!_shownRect.Equals(target))
        {
            _shownRect = target;
            _hiddenRect = Offset(target, Scale(SlideOffsetDip));

            if (_hiding)
            {
                _hiding = false;
                SlideTo(_hiddenRect);
                _slider.Animate(_shownRect, ShowDurationMs,
                    false, () => _animating = false);
                _animating = true;
            }
            else
            {
                SlideTo(target);
                WindowChrome.SetTopmost(_hwnd);
            }
        }
        else
        {
            if (!_animating && !WindowChrome.IsTopmost(_hwnd))
            {
                WindowChrome.SetTopmost(_hwnd);
            }
        }

        _hiding = false;

        _hideTimer.Stop();
        _hideTimer.Interval = TimeSpan.FromMilliseconds(OsdDurationMs);
        _hideTimer.Start();
        _topTimer.Start();
    }

    private void BeginHide()
    {
        if (!_shown || _hiding)
        {
            return;
        }

        _hiding = true;
        _topTimer.Stop();

        _slider.Animate(_hiddenRect, HideDurationMs, true, () =>
        {
            if (!_hiding)
            {
                return;
            }

            _appWindow.Hide();
            _shown = false;
            _hiding = false;

            SlideTo(_shownRect);
        });
    }

    private void SlideTo(RectInt32 rect) => _appWindow.MoveAndResize(rect);

    private static RectInt32 Offset(RectInt32 rect, int dy) =>
        new(rect.X, rect.Y + dy, rect.Width, rect.Height);

    public void ApplyTheme()
    {
        AcceptTheme = SystemTheme.IsDark;
        ApplyRequestedTheme();
    }

    private void ApplyRequestedTheme()
    {
        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = AcceptTheme ? ElementTheme.Dark : ElementTheme.Light;
        }

        ApplyBrushes();
    }

    private void ApplyBrushes()
    {
        var dark = AcceptTheme;

        OsdBorder.BorderBrush = ThemeBrush("OsdStrokeBrush", dark);
        OsdBorder.Background = SystemBackdrop is not null
            ? new SolidColorBrush(Colors.Transparent)
            : ThemeBrush("OsdBackgroundBrush", dark);

        var foreground = ThemeBrush("OsdForegroundBrush", dark);
        OsdIcon.Foreground = foreground;
        ValueText.Foreground = foreground;
    }

    private static Brush ThemeBrush(string key, bool dark)
    {
        var brush = FindThemeBrush(Application.Current.Resources, key, dark);
        return brush ?? new SolidColorBrush(Colors.Transparent);
    }

    private static Brush? FindThemeBrush(ResourceDictionary dictionary, string key, bool dark)
    {
        foreach (var name in dark ? new[] { "Default", "Light" } : new[] { "Light", "Default" })
        {
            if (dictionary.ThemeDictionaries.TryGetValue(name, out var entry)
                && entry is ResourceDictionary theme
                && theme.TryGetValue(key, out var value)
                && value is Brush brush)
            {
                return brush;
            }
        }

        foreach (var merged in dictionary.MergedDictionaries)
        {
            var found = FindThemeBrush(merged, key, dark);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private RectInt32 ComputeRect()
    {
        var (width, height) = MeasureContent();
        return DpiLayout.ComputeBottomCenter(_appWindow, width, height, MarginBottomDip);
    }

    private (int Width, int Height) MeasureContent()
    {
        try
        {
            if (Content is FrameworkElement root)
            {
                root.Measure(new Windows.Foundation.Size(
                    double.PositiveInfinity, double.PositiveInfinity));

                double w = root.DesiredSize.Width;
                double h = root.DesiredSize.Height;

                if (w > 1 && h > 1)
                {
                    return ((int)Math.Ceiling(w) + 1, (int)Math.Ceiling(h) + 1);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"osd measure failed: {ex.Message}");
        }

        return (DesignWidth, DesignHeight);
    }

    private int Scale(int dip)
    {
        var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest);
        if (display is null)
        {
            return dip;
        }

        var monitor = Microsoft.UI.Win32Interop.GetMonitorFromDisplayId(display.DisplayId);
        if (monitor == IntPtr.Zero)
        {
            return dip;
        }

        var hr = GetDpiForMonitor(monitor, 0, out var dpiX, out _);
        return hr >= 0 && dpiX > 0 ? (int)Math.Round(dip * dpiX / 96.0) : dip;
    }

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    public void CloseOverlay()
    {
        _hideTimer.Stop();
        _topTimer.Stop();
        _slider.Dispose();
        _appWindow.Destroy();
    }
}
