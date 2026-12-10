using MechCtrl.EcProbe.Services;
using MechCtrl.Hardware;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
namespace MechCtrl.EcProbe.Flyout;

public sealed partial class FlyoutPanel : UserControl
{
    private readonly HardwareSession _session = HardwareSession.Current;
    private bool _suppress;
    private int _backlightLevel = 3;
    private bool _isApplyingBacklight;
    private byte _r = 255;
    private byte _g = 255;
    private byte _b = 255;
    private bool _windowSettled = true;
    private bool _turboEnabled;
    private bool _turboBusy;
    private bool _touchpadEnabled = true;
    private bool _touchpadBusy;
    private bool _presetsLoaded;
    private bool _active;

    private const double DragThresholdDip = 8;
    private bool _dragArmed;
    private bool _dragActive;
    private uint? _dragPointerId;
    private Windows.Foundation.Point _pressPoint;

    public event Action? CollapseRequested;
    public event Action? OpenRequested;
    public event Action? UpdateRequested;

    public event Action<double>? LayoutHeightChanged;

    public event Action? DragGestureStarted;
    public event Action? DragGestureMoved;
    public event Action? DragGestureEnded;

    public FlyoutPanel()
    {
        InitializeComponent();

        _session.SnapshotUpdated += OnSnapshot;
        _session.ModeChanged += OnModeChanged;
        _session.TurboChanged += OnTurboChanged;
        _session.TouchpadChanged += OnTouchpadChanged;

        Loaded += OnLoaded;
        RootGrid.SizeChanged += (_, _) => ReportContentHeight();
        ContentStack.SizeChanged += (_, _) => ReportContentHeight();
        FooterStack.SizeChanged += (_, _) => ReportContentHeight();

        RootGrid.AddHandler(PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler(OnRootPointerPressed), true);
        RootGrid.AddHandler(PointerMovedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler(OnRootPointerMoved), true);
        RootGrid.AddHandler(PointerReleasedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler(OnRootPointerReleased), true);
        RootGrid.AddHandler(PointerCanceledEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler(OnRootPointerCanceled), true);
    }

    public bool IsBusy => false;

    private void OnRootPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_dragArmed || _dragActive)
        {
            return;
        }

        if (IsInsideSlider(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (!e.GetCurrentPoint(RootGrid).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragArmed = true;
        _dragPointerId = e.Pointer.PointerId;
        _pressPoint = e.GetCurrentPoint(RootGrid).Position;
    }

    private static bool IsInsideSlider(DependencyObject? source)
    {
        for (var depth = 0; depth < 12 && source is not null; depth++)
        {
            if (source is Slider)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void OnRootPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _dragPointerId)
        {
            return;
        }

        if (_dragActive)
        {
            DragGestureMoved?.Invoke();
            return;
        }

        if (!_dragArmed)
        {
            return;
        }

        var position = e.GetCurrentPoint(RootGrid).Position;
        var dx = position.X - _pressPoint.X;
        var dy = position.Y - _pressPoint.Y;

        if (Math.Abs(dx) <= DragThresholdDip && Math.Abs(dy) <= DragThresholdDip)
        {
            return;
        }

        _dragArmed = false;
        _dragActive = true;
        RootGrid.CapturePointer(e.Pointer);
        DragGestureStarted?.Invoke();
        DragGestureMoved?.Invoke();
    }

    private void OnRootPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _dragPointerId)
        {
            return;
        }

        if (_dragActive)
        {
            _dragActive = false;
            _dragArmed = false;
            _dragPointerId = null;
            RootGrid.ReleasePointerCapture(e.Pointer);
            DragGestureEnded?.Invoke();
        }
        else
        {
            _dragArmed = false;
            _dragPointerId = null;
        }
    }

    private void OnRootPointerCanceled(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _dragPointerId)
        {
            return;
        }

        var wasActive = _dragActive;
        _dragActive = false;
        _dragArmed = false;
        _dragPointerId = null;

        if (wasActive)
        {
            DragGestureEnded?.Invoke();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplySettings();
        RefreshState();
        ReportContentHeight();
    }

    public void SetWindowSettled(bool settled) => _windowSettled = settled;

    public void SetActive(bool active) => _active = active;

    public void ApplySettings()
    {
        var settings = App.Settings;

        FanBoostButton.Visibility = settings.MiniShowFanBoost ? Visibility.Visible : Visibility.Collapsed;
        TurboBoostButton.Visibility = settings.MiniShowTurbo ? Visibility.Visible : Visibility.Collapsed;
        TelemetryCard.Visibility = settings.MiniShowTelemetry ? Visibility.Visible : Visibility.Collapsed;
        BacklightCard.Visibility = settings.MiniShowBacklight ? Visibility.Visible : Visibility.Collapsed;

        InvalidateHeight();
    }

    public void SetCardBackground(bool solid) =>
        SolidBackdrop.Visibility = solid ? Visibility.Visible : Visibility.Collapsed;

    public double MeasureContent()
    {
        ContentScroll.UpdateLayout();

        var list = ContentStack.DesiredSize.Height;
        if (list <= 0)
        {
            list = ContentStack.ActualHeight;
        }

        var footer = FooterStack.DesiredSize.Height;
        if (footer <= 0)
        {
            footer = FooterStack.ActualHeight;
        }

        if (list > 0)
        {
            return RootGrid.Padding.Top + list + RootGrid.RowSpacing
                   + footer + RootGrid.Padding.Bottom;
        }

        var height = RootGrid.DesiredSize.Height;
        if (height <= 0)
        {
            height = RootGrid.ActualHeight;
        }

        return height;
    }

    private bool _reportingHeight;
    private double _lastReportedHeight = -1;

    private void ReportContentHeight()
    {
        if (!RootGrid.IsLoaded || _reportingHeight)
        {
            return;
        }

        _reportingHeight = true;

        try
        {
            var list = ContentStack.DesiredSize.Height;
            if (list <= 0)
            {
                list = ContentStack.ActualHeight;
            }

            var footer = FooterStack.DesiredSize.Height;
            if (footer <= 0)
            {
                footer = FooterStack.ActualHeight;
            }

            var height = RootGrid.Padding.Top + list + RootGrid.RowSpacing
                         + footer + RootGrid.Padding.Bottom;

            if (list <= 0)
            {
                height = RootGrid.DesiredSize.Height;
                if (height <= 0)
                {
                    return;
                }
            }

            if (Math.Abs(height - _lastReportedHeight) < 0.5)
            {
                return;
            }

            _lastReportedHeight = height;
            LayoutHeightChanged?.Invoke(height);
        }
        finally
        {
            _reportingHeight = false;
        }
    }

    public void InvalidateHeight()
    {
        if (!RootGrid.IsLoaded)
        {
            return;
        }

        RootGrid.UpdateLayout();
        ReportContentHeight();
    }

    private static readonly SolidColorBrush ReadyBannerBrush =
        new(Windows.UI.Color.FromArgb(0xFF, 0x10, 0x7C, 0x10));

    private static readonly SolidColorBrush ReadyBannerForeground =
        new(Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));

    private void SetBannerAccentTheme()
    {
        UpdateBannerSurface.ClearValue(Panel.BackgroundProperty);
        UpdateBannerDot.ClearValue(Microsoft.UI.Xaml.Shapes.Shape.FillProperty);
        UpdateBannerText.ClearValue(TextBlock.ForegroundProperty);
        UpdateBannerChevron.ClearValue(IconElement.ForegroundProperty);
    }

    private void SetBannerReadyTheme()
    {
        UpdateBannerSurface.Background = ReadyBannerBrush;
        UpdateBannerDot.Fill = ReadyBannerForeground;
        UpdateBannerText.Foreground = ReadyBannerForeground;
        UpdateBannerChevron.Foreground = ReadyBannerForeground;
    }

    public void ApplyUpdateState(UpdateState state)
    {
        switch (state.Stage)
        {
            case UpdateStage.Available when state.Info.HasUpdate:
                SetBannerAccentTheme();
                UpdateBannerText.Text = $"发现新版本 v{state.Info.LatestVersion} · 点击更新";
                UpdateBanner.Visibility = Visibility.Visible;
                break;

            case UpdateStage.Downloading when state.Info.HasUpdate:
                SetBannerAccentTheme();
                UpdateBannerText.Text = $"正在下载 v{state.Info.LatestVersion} ({state.Progress * 100:0}%)";
                UpdateBanner.Visibility = Visibility.Visible;
                break;

            case UpdateStage.ReadyToInstall when state.Info.HasUpdate:
                SetBannerReadyTheme();
                UpdateBannerText.Text = $"v{state.Info.LatestVersion} 已就绪 · 点击重启更新";
                UpdateBanner.Visibility = Visibility.Visible;
                break;

            default:
                UpdateBanner.Visibility = Visibility.Collapsed;
                break;
        }

        InvalidateHeight();
    }

    private void OnUpdateBannerClick(object sender, RoutedEventArgs e)
    {
        UpdateRequested?.Invoke();
    }

    public void RefreshState()
    {
        UpdateModeButtons(_session.QKey.CurrentMode);
        Render(_session.Monitor.Current);
        ReadBacklight();
        ReadTurbo();
        ReadTouchpad();
    }

    public void ResetInteractionState()
    {
    }

    public void ReloadPresets()
    {
        _presetsLoaded = false;
        EnsurePresetsLoaded();
    }

    private void OnSnapshot(LiveSnapshot snapshot) => Render(snapshot);

    private void OnModeChanged(PowerMode mode)
    {
        UpdateModeButtons(mode);
        Render(_session.Monitor.Current);
    }

    private void UpdateModeButtons(PowerMode mode)
    {
        _suppress = true;

        OfficeButton.IsChecked = mode == PowerMode.Office;
        BalanceButton.IsChecked = mode == PowerMode.Balance;
        TurboButton.IsChecked = mode == PowerMode.Turbo;
        CustomButton.IsChecked = mode == PowerMode.Custom;

        EnsurePresetsLoaded();
        SelectActivePreset();

        PresetButton.IsEnabled = _session.IsAvailable;
        ModeHintText.Text = ModeVisual.Name(mode);

        _suppress = false;
    }

    private void EnsurePresetsLoaded()
    {
        if (_presetsLoaded)
        {
            SelectActivePreset();
            return;
        }

        try
        {
            PresetMenu.Items.Clear();

            foreach (var preset in PowerPresets.LoadAll())
            {
                var item = new MenuFlyoutItem
                {
                    Text = preset.Name,
                    Tag = preset,
                    FontSize = 12,
                };

                item.Click += OnPresetMenuItemClick;
                PresetMenu.Items.Add(item);
            }

            _presetsLoaded = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"flyout preset load failed: {ex.Message}");
        }

        SelectActivePreset();
    }

    private void SelectActivePreset()
    {
        var key = _session.ModeState.ActivePresetKey;

        foreach (var obj in PresetMenu.Items)
        {
            if (obj is not MenuFlyoutItem item || item.Tag is not PowerPreset preset)
            {
                continue;
            }

            var isActive = string.Equals(preset.Key, key, StringComparison.OrdinalIgnoreCase);
            item.Icon = isActive
                ? new FontIcon { Glyph = "\uE73E", FontSize = 11 }
                : null;
        }
    }

    private void OnPresetMenuItemClick(object sender, RoutedEventArgs e)
    {
        if (!_session.IsAvailable || sender is not MenuFlyoutItem { Tag: PowerPreset preset })
        {
            return;
        }

        _session.Orchestrator.SelectPreset(preset.Key);
        SelectActivePreset();

        if (_session.QKey.CurrentMode == PowerMode.Custom)
        {
            App.Main?.ApplyMode(PowerMode.Custom);
        }

        Log.Info($"flyout select preset {preset.Key} (custom mode={_session.QKey.CurrentMode == PowerMode.Custom})");
    }

    private void Render(LiveSnapshot s)
    {
        if (!_active)
        {
            return;
        }

        UiText.Set(CpuTempText, s.CpuCelsius is double cpuTemp ? $"{cpuTemp:F0}°" : "--°");
        CpuTempBar.Value = s.CpuCelsius ?? 30;
        CpuTempBar.Fill = GaugeVisual.Brush(GaugeVisual.ForCpuTemperature(s.CpuCelsius ?? 0));

        if (s.Gpu is { } gpu)
        {
            UiText.Set(GpuTempText, $"{gpu.TemperatureC}°");
            GpuTempBar.Value = gpu.TemperatureC;
            GpuTempBar.Fill = GaugeVisual.Brush(GaugeVisual.ForGpuTemperature(gpu.TemperatureC));
        }
        else
        {
            UiText.Set(GpuTempText, "--°");
            GpuTempBar.Value = 30;
        }

        UiText.Set(CpuFanText, s.CpuFanRpm > 0 ? $"{s.CpuFanRpm}" : "--");
        CpuFanBar.Value = s.CpuFanRpm;
        CpuFanBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad(s.CpuFanRpm / 6000.0));

        UiText.Set(GpuFanText, s.GpuFanRpm > 0 ? $"{s.GpuFanRpm}" : "--");
        GpuFanBar.Value = s.GpuFanRpm;
        GpuFanBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad(s.GpuFanRpm / 6000.0));

        UiText.Set(CpuPowerText, s.CpuPowerWatts is double w ? $"{w:F0} W" : "-- W");
        CpuPowerBar.Value = s.CpuPowerWatts ?? 0;
        CpuPowerBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad((s.CpuPowerWatts ?? 0) / 120.0));

        UiText.Set(GpuPowerText, s.Gpu is { } g ? $"{g.PowerWatts:F0} W" : "-- W");
        GpuPowerBar.Value = s.Gpu?.PowerWatts ?? 0;
        GpuPowerBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad((s.Gpu?.PowerWatts ?? 0) / 140.0));
        _suppress = true;
        FanBoostButton.IsChecked = s.FanBoost;
        _suppress = false;
    }

    private void ReadBacklight()
    {
        _ = Task.Run(() =>
        {
            bool enabled;
            int level;
            byte r = 0, g = 0, b = 0;

            try
            {
                var state = _session.Backlight.Read();
                enabled = state.Enabled;
                level = state.Level;
                var (rr, gg, bb) = state.ToRgb255();
                r = rr;
                g = gg;
                b = bb;
            }
            catch (Exception ex)
            {
                Log.Warn($"flyout backlight read failed: {ex.Message}");
                return;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                _suppress = true;
                _backlightLevel = enabled ? level : 0;
                BacklightSlider.Value = _backlightLevel;

                if (enabled)
                {
                    _r = r;
                    _g = g;
                    _b = b;
                }

                BacklightHintText.Text = enabled ? $"档位 {level}" : "已关闭";
                _suppress = false;
            });
        });
    }

    private void ReadTurbo()
    {
        if (_turboBusy)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                var enabled = _session.CpuFrequency.GetTurboBoost();

                DispatcherQueue.TryEnqueue(() =>
                {
                    _turboEnabled = enabled == true;
                    ApplyTurboState();
                });
            }
            catch (Exception ex)
            {
                Log.Warn($"flyout turbo read failed: {ex.Message}");
            }
        });
    }

    private void ApplyTurboState()
    {
        _suppress = true;
        TurboBoostButton.IsChecked = _turboEnabled;
        _suppress = false;
    }

    private void OnTurboChanged(bool enabled)
    {
        _turboEnabled = enabled;
        ApplyTurboState();
    }

    private void ReadTouchpad()
    {
        if (_touchpadBusy)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                var enabled = _session.Touchpad.Read().IsEnabled;

                DispatcherQueue.TryEnqueue(() =>
                {
                    _touchpadEnabled = enabled;
                    ApplyTouchpadState();
                });
            }
            catch (Exception ex)
            {
                Log.Warn($"flyout touchpad read failed: {ex.Message}");
            }
        });
    }

    private void ApplyTouchpadState()
    {
        _suppress = true;
        TouchpadButton.IsChecked = _touchpadEnabled;
        _suppress = false;
    }

    private void OnTouchpadChanged(bool enabled)
    {
        _touchpadEnabled = enabled;
        ApplyTouchpadState();
    }

    private async void OnTouchpadClick(object sender, RoutedEventArgs e)
    {
        if (_touchpadBusy)
        {
            return;
        }

        var enable = TouchpadButton.IsChecked == true;
        _touchpadBusy = true;

        await Task.Run(() =>
        {
            try
            {
                _session.Touchpad.SetEnabled(enable);

                var actual = _session.Touchpad.Read().IsEnabled;

                DispatcherQueue.TryEnqueue(() =>
                {
                    _touchpadBusy = false;
                    _touchpadEnabled = actual;
                    ApplyTouchpadState();
                    _session.NotifyTouchpadChanged(actual);
                    App.EnsureOsd().PresentTouchpad(actual);
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "flyout touchpad toggle failed");

                DispatcherQueue.TryEnqueue(() =>
                {
                    _touchpadBusy = false;
                    _touchpadEnabled = !enable;
                    ApplyTouchpadState();
                    App.EnsureOsd().PresentText("\uE783", "触控板切换失败");
                });
            }
        });
    }

    private async void OnTurboBoostClick(object sender, RoutedEventArgs e)
    {
        if (_turboBusy)
        {
            return;
        }

        var enable = TurboBoostButton.IsChecked == true;
        _turboBusy = true;

        await Task.Run(() =>
        {
            try
            {
                _session.CpuFrequency.SetTurboBoost(enable);

                var actual = _session.CpuFrequency.GetTurboBoost() ?? enable;

                DispatcherQueue.TryEnqueue(() =>
                {
                    _turboBusy = false;
                    _turboEnabled = actual;
                    ApplyTurboState();
                    _session.NotifyTurboChanged(actual);
                    App.EnsureOsd().PresentTurboBoost(actual);
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "flyout turbo toggle failed");

                DispatcherQueue.TryEnqueue(() =>
                {
                    _turboBusy = false;
                    _turboEnabled = !enable;
                    ApplyTurboState();
                    App.EnsureOsd().PresentText("\uE783", "睿频切换失败");
                });
            }
        });
    }

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (_suppress || sender is not ToggleButton { Tag: string tag } || !byte.TryParse(tag, out var value))
        {
            return;
        }

        var mode = value switch
        {
            1 => PowerMode.Office,
            2 => PowerMode.Balance,
            3 => PowerMode.Turbo,
            _ => PowerMode.Custom,
        };

        App.Main?.ApplyMode(mode);
    }

    private void OnFanBoostClick(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Main?.ToggleFanBoost();
    }

    private async void OnBacklightSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppress || _isApplyingBacklight || !_session.IsAvailable)
        {
            return;
        }

        var level = (int)Math.Round(BacklightSlider.Value);
        level = Math.Clamp(level, 0, 4);

        _backlightLevel = level;

        _isApplyingBacklight = true;
        try
        {
            await Task.Run(() =>
            {
                try
                {
                    _session.Backlight.Apply(level > 0, level, _r, _g, _b);
                    SaveBacklightSettings(level, _r, _g, _b);
                    DispatcherQueue.TryEnqueue(ReadBacklight);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "flyout backlight level failed");
                }
            });
        }
        finally
        {
            _isApplyingBacklight = false;
        }
    }

    private async void OnColorClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var parts = tag.Split(',');
        if (parts.Length != 3)
        {
            return;
        }

        _r = byte.Parse(parts[0]);
        _g = byte.Parse(parts[1]);
        _b = byte.Parse(parts[2]);

        if (_backlightLevel <= 0)
        {
            _backlightLevel = 1;
        }

        if (!_session.IsAvailable)
        {
            return;
        }

        await Task.Run(() =>
        {
            try
            {
                _session.Backlight.Apply(true, _backlightLevel, _r, _g, _b);
                SaveBacklightSettings(_backlightLevel, _r, _g, _b);
                DispatcherQueue.TryEnqueue(ReadBacklight);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "flyout backlight color failed");
            }
        });
    }

    private static void SaveBacklightSettings(int level, byte r, byte g, byte b)
    {
        try
        {
            var s = App.Settings;
            s.BacklightConfigured = true;
            s.BacklightLevel = level;
            s.BacklightEnabled = level > 0;
            s.BacklightRed = r;
            s.BacklightGreen = g;
            s.BacklightBlue = b;
            App.SaveSettings();
        }
        catch
        {
        }
    }

    private void OnOpenClick(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();

    private void OnCollapseClick(object sender, RoutedEventArgs e) => CollapseRequested?.Invoke();

    public void Detach()
    {
        _session.SnapshotUpdated -= OnSnapshot;
        _session.ModeChanged -= OnModeChanged;
        _session.TurboChanged -= OnTurboChanged;
        _session.TouchpadChanged -= OnTouchpadChanged;
    }
}
