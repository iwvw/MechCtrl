using MechCtrl.EcProbe.Services;
using MechCtrl.Hardware;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MechCtrl.EcProbe.Pages;

public sealed partial class PeripheralsPage : Page
{
    private readonly HardwareSession _session = HardwareSession.Current;
    private bool _suppress;
    private int _backlightLevel = 3;
    private byte _r = 255;
    private byte _g = 255;
    private byte _b = 255;

    public PeripheralsPage()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _session.TouchpadChanged += OnTouchpadChanged;

        _ = Task.Run(() =>
        {
            var blEnabled = false;
            var blLevel = 0;
            byte blR = 0, blG = 0, blB = 0;
            string? blRaw = null;
            bool? tpOn = null;
            string? tpText = null;
            string? batteryText = null;

            try
            {
                var state = _session.Backlight.Read();
                blEnabled = state.Enabled;
                blLevel = state.Level;
                var (r, g, b) = state.ToRgb255();
                blR = r;
                blG = g;
                blB = b;
                blRaw = $"BL 0x{state.Raw:X2} · RGB {state.Red}/{state.Green}/{state.Blue}";
            }
            catch (Exception ex)
            {
                Log.Warn($"peripherals backlight init failed: {ex.Message}");
            }

            try
            {
                var touchpad = _session.Touchpad.Read();
                tpOn = touchpad.IsEnabled;
                tpText = touchpad.Description;
            }
            catch (Exception ex)
            {
                Log.Warn($"peripherals touchpad init failed: {ex.Message}");
            }

            try
            {
                batteryText = FormatBattery(_session.Battery.Read());
            }
            catch (Exception ex)
            {
                Log.Warn($"peripherals battery init failed: {ex.Message}");
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                _suppress = true;
                try
                {
                    if (blRaw is not null)
                    {
                        _backlightLevel = blEnabled ? blLevel : 0;

                        if (blEnabled)
                        {
                            _r = blR;
                            _g = blG;
                            _b = blB;
                        }

                        BacklightRawText.Text = blRaw;
                    }

                    if (tpOn is bool on)
                    {
                        TouchpadSwitch.IsOn = on;
                    }

                    if (tpText is not null)
                    {
                        TouchpadStatusText.Text = tpText;
                    }

                    if (batteryText is not null)
                    {
                        BatteryStatusText.Text = batteryText;
                    }

                    UpdateBacklightLevelButtons();
                }
                finally
                {
                    _suppress = false;
                }
            });
        });
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _session.TouchpadChanged -= OnTouchpadChanged;
    }

    private void OnTouchpadChanged(bool enabled)
    {
        _ = Task.Run(() =>
        {
            string? text = null;

            try
            {
                text = _session.Touchpad.Read().Description;
            }
            catch (Exception ex)
            {
                Log.Warn($"touchpad read failed: {ex.Message}");
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                _suppress = true;
                TouchpadSwitch.IsOn = enabled;
                if (text is not null)
                {
                    TouchpadStatusText.Text = text;
                }
                _suppress = false;
            });
        });
    }

    private void RefreshBattery(string? prefix = null)
    {
        _ = Task.Run(() =>
        {
            string? text = null;

            try
            {
                text = FormatBattery(_session.Battery.Read());
            }
            catch (Exception ex)
            {
                Log.Error(ex, "battery read failed");
            }

            if (text is not null)
            {
                if (prefix is not null)
                {
                    text = $"{prefix}\n{text}";
                }

                DispatcherQueue.TryEnqueue(() => BatteryStatusText.Text = text);
            }
        });
    }

    private static string FormatBattery(BatteryLimitState battery) =>
        $"上限 {battery.LimitUp}% · 下限 {battery.LimitDown}% · 模式 {battery.ModeDescription}  " +
        $"电量 {(battery.ChargePercent >= 0 ? $"{battery.ChargePercent}%" : "未知")} {(battery.Charging ? "充电中" : "未充电")} " +
        $"{(battery.LimitEnforced ? "· 阈值已生效" : "")}";

    private void UpdateBacklightLevelButtons()
    {
        BacklightLevel0.IsChecked = _backlightLevel == 0;
        BacklightLevel1.IsChecked = _backlightLevel == 1;
        BacklightLevel2.IsChecked = _backlightLevel == 2;
        BacklightLevel3.IsChecked = _backlightLevel == 3;
        BacklightLevel4.IsChecked = _backlightLevel == 4;
    }

    private async void OnBacklightLevelClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.Controls.Primitives.ButtonBase { Tag: string tag } || !int.TryParse(tag, out var level))
        {
            return;
        }

        level = Math.Clamp(level, 0, 4);
        _backlightLevel = level;
        UpdateBacklightLevelButtons();

        await ApplyBacklightAsync(level > 0, level, _r, _g, _b);
    }

    private async void OnBacklightColorClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var parts = tag.Split(',');
        if (parts.Length != 3 ||
            !byte.TryParse(parts[0], out var r) ||
            !byte.TryParse(parts[1], out var g) ||
            !byte.TryParse(parts[2], out var b))
        {
            return;
        }

        _r = r;
        _g = g;
        _b = b;

        if (_backlightLevel <= 0)
        {
            _backlightLevel = 1;
            UpdateBacklightLevelButtons();
        }

        await ApplyBacklightAsync(true, _backlightLevel, _r, _g, _b);
    }

    private async Task ApplyBacklightAsync(bool enabled, int level, byte r, byte g, byte b)
    {
        if (!_session.IsAvailable)
        {
            return;
        }

        await Task.Run(() =>
        {
            try
            {
                _session.Backlight.Apply(enabled, level, r, g, b);
                var state = _session.Backlight.Read();

                DispatcherQueue.TryEnqueue(() =>
                {
                    var s = App.Settings;
                    s.BacklightConfigured = true;
                    s.BacklightLevel = level;
                    s.BacklightEnabled = level > 0;
                    s.BacklightRed = r;
                    s.BacklightGreen = g;
                    s.BacklightBlue = b;
                    App.SaveSettings();

                    BacklightRawText.Text =
                        $"BL 0x{state.Raw:X2} · RGB {state.Red}/{state.Green}/{state.Blue}";
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "backlight apply failed");
            }
        });
    }

    private async void OnTouchpadToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress || !_session.IsAvailable)
        {
            return;
        }

        var enable = TouchpadSwitch.IsOn;

        var (ok, enabled, description) = await Task.Run(() =>
        {
            try
            {
                _session.Touchpad.SetEnabled(enable);
                var state = _session.Touchpad.Read();
                return (true, state.IsEnabled, state.Description);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "touchpad toggle failed");
                return (false, enable, string.Empty);
            }
        });

        _suppress = true;
        TouchpadSwitch.IsOn = ok ? enabled : !enable;
        _suppress = false;

        if (ok)
        {
            _session.NotifyTouchpadChanged(enabled);
            App.EnsureOsd().PresentTouchpad(enabled);
        }

        TouchpadStatusText.Text = ok ? description : "切换失败,已还原";
    }

    private async void OnBatteryLimitClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !byte.TryParse(tag, out var limit))
        {
            return;
        }

        var label = limit >= 95 ? "满充 100%" : $"{limit}%";

        var dialog = new ContentDialog
        {
            Title = "更改充电上限",
            Content = $"将充电上限设为「{label}」?这会直接影响电池充电策略。",
            PrimaryButtonText = "确定",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await Task.Run(() =>
        {
            try
            {
                if (limit >= 95)
                {
                    _session.Battery.RestoreFullCharge();
                }
                else
                {
                    _session.Battery.SetLimit(limit);
                }

                DispatcherQueue.TryEnqueue(() => RefreshBattery($"✓ 已设置充电上限 {label}"));
            }
            catch (Exception ex)
            {
                Log.Error(ex, "battery limit failed");
                DispatcherQueue.TryEnqueue(() => BatteryStatusText.Text = "✗ 设置充电上限失败");
            }
        });
    }
}
