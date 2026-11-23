using MechCtrl.EcProbe.Services;
using MechCtrl.Hardware;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MechCtrl.EcProbe.Pages;

public sealed partial class PerformancePage : Page
{
    private readonly HardwareSession _session = HardwareSession.Current;
    private static readonly SolidColorBrush InvalidBrush = new(Windows.UI.Color.FromArgb(255, 255, 92, 92));
    private bool _suppress;
    private bool _applyingPreset;
    private bool _dialogOpen;

    public PerformancePage()
    {
        InitializeComponent();

        ConfigureSliders();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void ConfigureSliders()
    {
        Pl1Slider.Minimum = 15;
        Pl1Slider.Maximum = 200;
        Pl1Slider.StepFrequency = 5;

        Pl2Slider.Minimum = 15;
        Pl2Slider.Maximum = 220;
        Pl2Slider.StepFrequency = 5;

        Pl4Slider.Minimum = 60;
        Pl4Slider.Maximum = 250;
        Pl4Slider.StepFrequency = 5;

        TccSlider.Minimum = 0;
        TccSlider.Maximum = 30;
        TccSlider.StepFrequency = 1;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _session.SnapshotUpdated += OnSnapshot;
        _session.ModeChanged += OnModeChanged;
        _session.TurboChanged += OnTurboChanged;

        InitPresets();
        Render(_session.Monitor.Current);

        var current = _session.QKey.CurrentMode;

        _ = Task.Run(() =>
        {
            var fanBoost = FanSwitchState();
            bool? turbo = null;
            string? turboText = null;
            string? fanBoostDetail = null;

            try
            {
                var state = _session.CpuFrequency.ReadState();
                turbo = state.TurboEnabled;
                turboText = $"当前 {state.CurrentMhz:F0} MHz · 硬件上限 {state.HardwareMaxMhz} MHz";
            }
            catch (Exception ex)
            {
                turboText = $"读取失败:{ex.Message}";
            }

            try
            {
                var clamp = _session.Ec.Read(EcRegisters.FanBoostClamp);
                var white = (clamp & 0xE0) == 0x10;
                fanBoostDetail = white
                    ? "自定义 · 白灯指示"
                    : $"{ModeVisual.Name(current)} · CLAMP 0x{clamp:X2}";
            }
            catch
            {
                fanBoostDetail = "--";
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsLoaded)
                {
                    return;
                }

                var prev = _suppress;
                _suppress = true;
                try
                {
                    if (turbo is bool turboValue)
                    {
                        TurboSwitch.IsOn = turboValue;
                    }

                    if (turboText is not null)
                    {
                        CpuFreqStatusText.Text = turboText;
                    }

                    FanBoostSwitch.IsOn = fanBoost;

                    if (fanBoostDetail is not null)
                    {
                        FanBoostDetailText.Text = fanBoostDetail;
                    }

                    ApplyPresetSelectionState();
                }
                catch (Exception ex)
                {
                    Log.Warn($"performance page init failed: {ex.Message}");
                }
                finally
                {
                    _suppress = prev;
                }
            });
        });

        RefreshGpuPower();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _session.SnapshotUpdated -= OnSnapshot;
        _session.ModeChanged -= OnModeChanged;
        _session.TurboChanged -= OnTurboChanged;
    }

    private void OnTurboChanged(bool enabled)
    {
        var prev = _suppress;
        _suppress = true;
        try
        {
            TurboSwitch.IsOn = enabled;
        }
        finally
        {
            _suppress = prev;
        }
    }

    private void OnSnapshot(LiveSnapshot snapshot) => Render(snapshot);

    private void OnModeChanged(PowerMode mode)
    {
        RefreshFanBoost();
        RefreshModeCard();

        if (mode == PowerMode.Custom && PresetBox.SelectedItem is PowerPreset preset)
        {
            var prev = _suppress;
            _suppress = true;
            try
            {
                Pl1Slider.Value = preset.Pl1;
                Pl2Slider.Value = preset.Pl2;
                Pl4Slider.Value = preset.Pl4;
                TccSlider.Value = preset.Tcc;
                RefreshSliders();
            }
            finally
            {
                _suppress = prev;
            }
        }
        else
        {
            _ = Task.Run(() =>
            {
                var limits = PowerLimitTriplet.Read(_session.Ec, mode);
                if (limits is null)
                {
                    return;
                }

                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!IsLoaded)
                    {
                        return;
                    }

                    var prev = _suppress;
                    _suppress = true;
                    try
                    {
                        Pl1Slider.Value = limits.Pl1;
                        Pl2Slider.Value = limits.Pl2;
                        Pl4Slider.Value = limits.Pl4;
                        TccSlider.Value = limits.Tcc;
                        RefreshSliders();
                    }
                    finally
                    {
                        _suppress = prev;
                    }
                });
            });
        }

        UpdateSliderEditability();
        Render(_session.Monitor.Current);
    }

    private void RefreshModeCard()
    {
        var mode = _session.QKey.CurrentMode;

        _ = Task.Run(() =>
        {
            string text;

            try
            {
                var clamp = _session.Ec.Read(EcRegisters.FanBoostClamp);
                var white = (clamp & 0xE0) == 0x10;
                text = white
                    ? "自定义 · 白灯指示"
                    : $"{ModeVisual.Name(mode)} · CLAMP 0x{clamp:X2}";
            }
            catch
            {
                text = "--";
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsLoaded)
                {
                    FanBoostDetailText.Text = text;
                }
            });
        });
    }

    private void Render(LiveSnapshot s)
    {
        if (!_suppress)
        {
            _suppress = true;
            try
            {
                FanBoostSwitch.IsOn = s.FanBoost;
            }
            finally
            {
                _suppress = false;
            }
        }
    }

    private void RefreshFanBoost()
    {
        _ = Task.Run(() =>
        {
            var on = FanSwitchState();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsLoaded)
                {
                    return;
                }

                var prev = _suppress;
                _suppress = true;
                try
                {
                    FanBoostSwitch.IsOn = on;
                }
                finally
                {
                    _suppress = prev;
                }
            });
        });
    }

    private void RefreshTurbo()
    {
        _ = Task.Run(() =>
        {
            bool? turbo = null;
            string text;

            try
            {
                var state = _session.CpuFrequency.ReadState();
                turbo = state.TurboEnabled;
                text = $"当前 {state.CurrentMhz:F0} MHz · 硬件上限 {state.HardwareMaxMhz} MHz";
            }
            catch (Exception ex)
            {
                text = $"读取失败：{ex.Message}";
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsLoaded)
                {
                    return;
                }

                if (turbo is bool value)
                {
                    var prev = _suppress;
                    _suppress = true;
                    try
                    {
                        TurboSwitch.IsOn = value;
                    }
                    finally
                    {
                        _suppress = prev;
                    }
                }

                CpuFreqStatusText.Text = text;
            });
        });
    }

    private void RefreshSliders()
    {
        var pl1 = (int)Pl1Slider.Value;
        var pl2 = (int)Pl2Slider.Value;
        var pl4 = (int)Pl4Slider.Value;

        Pl1Label.Text = $"{pl1} W";
        Pl2Label.Text = $"{pl2} W";
        Pl4Label.Text = $"{pl4} W";
        TccLabel.Text = $"{(int)TccSlider.Value} °";

        var valid = pl2 >= pl1 && pl4 >= pl2 + 20;

        if (valid)
        {
            Pl1Label.ClearValue(TextBlock.ForegroundProperty);
            Pl2Label.ClearValue(TextBlock.ForegroundProperty);
            Pl4Label.ClearValue(TextBlock.ForegroundProperty);
        }
        else
        {
            Pl1Label.Foreground = InvalidBrush;
            Pl2Label.Foreground = InvalidBrush;
            Pl4Label.Foreground = InvalidBrush;
        }
    }

    private void OnPowerSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (Pl1Label is null || Pl2Label is null || Pl4Label is null || TccLabel is null)
        {
            return;
        }

        RefreshSliders();
    }

    private async void OnFanBoostToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress || !_session.IsAvailable)
        {
            return;
        }

        var enable = FanBoostSwitch.IsOn;

        var ok = await Task.Run(() =>
        {
            try
            {
                _session.Ec.ModifyMask(EcRegisters.FanBoostClamp, EcMasks.FanBoostClampBit, enable);
                return ((_session.Ec.Read(EcRegisters.FanBoostClamp) & EcMasks.FanBoostClampBit) != 0) == enable;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "fan boost failed");
                return false;
            }
        });

        if (ok)
        {
            PresetResultText.Text = enable ? "✓ 已开启风扇强冷" : "✓ 已关闭风扇强冷";
        }
        else
        {
            var prev = _suppress;
            _suppress = true;
            try
            {
                FanBoostSwitch.IsOn = !enable;
            }
            finally
            {
                _suppress = prev;
            }
            PresetResultText.Text = "✗ 风扇强冷切换失败,已还原";
        }
    }

    private async void OnTurboToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress || !_session.IsAvailable)
        {
            return;
        }

        var enable = TurboSwitch.IsOn;

        var result = await Task.Run(() =>
        {
            try
            {
                _session.CpuFrequency.SetTurboBoost(enable);
                return _session.CpuFrequency.GetTurboBoost();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "turbo toggle failed");
                return null;
            }
        });

        if (result is bool applied)
        {
            var prev = _suppress;
            _suppress = true;
            try
            {
                TurboSwitch.IsOn = applied;
            }
            finally
            {
                _suppress = prev;
            }

            _session.NotifyTurboChanged(applied);
            App.EnsureOsd().PresentTurboBoost(applied);
            PresetResultText.Text = applied == enable
                ? (applied ? "✓ 睿频已开启" : "✓ 睿频已关闭")
                : "⚠ 睿频状态与预期不一致";
        }
        else
        {
            var prev = _suppress;
            _suppress = true;
            try
            {
                TurboSwitch.IsOn = !enable;
            }
            finally
            {
                _suppress = prev;
            }
            PresetResultText.Text = "✗ 睿频切换失败,已还原";
        }

        RefreshTurbo();
    }

    private async void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeletePresetButton is null || PresetBox.SelectedItem is not PowerPreset preset)
        {
            return;
        }

        DeletePresetButton.IsEnabled = !preset.IsBuiltin;

        var prev = _suppress;
        _suppress = true;
        try
        {
            Pl1Slider.Value = preset.Pl1;
            Pl2Slider.Value = preset.Pl2;
            Pl4Slider.Value = preset.Pl4;
            TccSlider.Value = preset.Tcc;
            RefreshSliders();
        }
        finally
        {
            _suppress = prev;
        }

        UpdateSliderEditability();

        if (_suppressPresetApply || !_session.IsAvailable || _applyingPreset)
        {
            return;
        }

        _applyingPreset = true;
        SavePresetButton.IsEnabled = false;
        PresetBox.IsEnabled = false;

        try
        {
            var result = await Task.Run(() => _session.Orchestrator.ApplyPreset(preset));

            App.Settings.LastPreset = preset.Key;
            App.SaveSettings();

            if (!IsLoaded)
            {
                return;
            }

            RefreshTurbo();
            RefreshFanBoost();

            _session.NotifyTurboChanged(_session.CpuFrequency.GetTurboBoost() == true);

            PresetResultText.Text = result.AnyFailure
                ? $"⚠ 已应用「{preset.Name}」：{result.Detail}"
                : $"✓ 已应用「{preset.Name}」：{result.Detail}";
        }
        catch (Exception ex)
        {
            Log.Error(ex, "apply preset failed");
            PresetResultText.Text = $"✗ 应用失败：{ex.Message}";
        }
        finally
        {
            SavePresetButton.IsEnabled = !preset.IsBuiltin;
            PresetBox.IsEnabled = true;
            _applyingPreset = false;
        }
    }

    private void ApplyPresetSelectionState()
    {
        if (DeletePresetButton is null || PresetBox.SelectedItem is not PowerPreset preset)
        {
            return;
        }

        DeletePresetButton.IsEnabled = !preset.IsBuiltin;
        UpdateSliderEditability();

        var prev = _suppress;
        _suppress = true;
        try
        {
            Pl1Slider.Value = preset.Pl1;
            Pl2Slider.Value = preset.Pl2;
            Pl4Slider.Value = preset.Pl4;
            TccSlider.Value = preset.Tcc;
            RefreshSliders();
        }
        finally
        {
            _suppress = prev;
        }
    }

    private void UpdateSliderEditability()
    {
        if (PresetBox.SelectedItem is not PowerPreset preset)
        {
            return;
        }

        var editable = !preset.IsBuiltin;

        Pl1Slider.IsEnabled = editable;
        Pl2Slider.IsEnabled = editable;
        Pl4Slider.IsEnabled = editable;
        TccSlider.IsEnabled = editable;

        if (SavePresetButton is not null)
        {
            SavePresetButton.IsEnabled = editable;
        }
    }

    private async void OnNewPresetClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            PlaceholderText = "新预设名称",
            Text = "我的预设",
        };

        var dialog = new ContentDialog
        {
            Title = "新增预设",
            Content = nameBox,
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };

        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary)
        {
            return;
        }

        var name = nameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            PresetResultText.Text = "✗ 名称不能为空";
            return;
        }

        try
        {
            var preset = new PowerPreset(
                Key: $"custom_{DateTime.Now:yyyyMMddHHmmss}",
                Name: name,
                Description: "用户自定义预设",
                Pl1: (byte)Pl1Slider.Value,
                Pl2: (byte)Pl2Slider.Value,
                Pl4: (byte)Pl4Slider.Value,
                Tcc: (byte)TccSlider.Value,
                GpuDbWatts: 25,
                GpuDbEnabled: true,
                GpuCoreOffsetMhz: 0,
                GpuMemoryOffsetMhz: 0,
                TurboBoost: TurboSwitch.IsOn,
                MaxProcessorPercent: 100,
                FanBoost: FanSwitchState(),
                IsBuiltin: false);

            preset.Validate();
            PowerPresets.AddOrUpdate(preset);
            ReloadPresets(preset.Key);

            PresetResultText.Text = $"✓ 已新增预设「{name}」（当前滑杆值）";
        }
        catch (Exception ex)
        {
            PresetResultText.Text = $"✗ 新增失败：{ex.Message}";
        }
    }

    private async void OnDeletePresetClick(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not PowerPreset preset)
        {
            return;
        }

        if (preset.IsBuiltin)
        {
            PresetResultText.Text = "✗ 内置预设不能删除";
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "删除预设",
            Content = $"确定删除「{preset.Name}」？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            PowerPresets.Remove(preset.Key);
            ReloadPresets(PowerPresets.Balanced);
            PresetResultText.Text = $"✓ 已删除「{preset.Name}」";
        }
        catch (Exception ex)
        {
            PresetResultText.Text = $"✗ 删除失败：{ex.Message}";
        }
    }

    private bool FanSwitchState()
    {
        try
        {
            var clamp = _session.Ec.Read(EcRegisters.FanBoostClamp);
            return (clamp & EcMasks.FanBoostClampBit) != 0;
        }
        catch
        {
            return false;
        }
    }

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogOpen)
        {
            return ContentDialogResult.None;
        }

        _dialogOpen = true;
        try
        {
            return await dialog.ShowAsync();
        }
        catch (InvalidOperationException)
        {
            return ContentDialogResult.None;
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void RefreshGpuPower()
    {
        _ = Task.Run(() =>
        {
            string? tooltip = null;

            try
            {
                var state = _session.GpuPower.Read();
                var nvOffsets = NvApi.ReadClockOffsets();

                var offsets = nvOffsets is null
                    ? "NVAPI 不可用"
                    : $"核心 {nvOffsets.CoreMhz:+#;-#;0} / 显存 {nvOffsets.MemoryMhz:+#;-#;0} MHz";

                tooltip = $"{state.Description} · TGP {GpuPowerController.CtgpFloorWatts}W · {offsets}";
            }
            catch
            {
            }

            if (tooltip is not null)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (IsLoaded)
                    {
                        ToolTipService.SetToolTip(PresetBox, tooltip);
                    }
                });
            }
        });
    }

    private void InitPresets() => ReloadPresets(_session.ModeState.ActivePresetKey);

    private bool _suppressPresetApply;

    private void ReloadPresets(string? selectKey)
    {
        _suppressPresetApply = true;

        try
        {
            PresetBox.Items.Clear();

            var all = PowerPresets.LoadAll();
            foreach (var preset in all)
            {
                PresetBox.Items.Add(preset);
            }

            PresetBox.DisplayMemberPath = "Name";

            var index = 0;
            if (!string.IsNullOrWhiteSpace(selectKey))
            {
                for (var i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].Key, selectKey, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }

            PresetBox.SelectedIndex = index;
        }
        finally
        {
            _suppressPresetApply = false;
        }

        ApplyPresetSelectionState();
    }

    private async void OnSavePresetClick(object sender, RoutedEventArgs e)
    {
        if (!_session.IsAvailable || PresetBox.SelectedItem is not PowerPreset preset)
        {
            return;
        }

        if (preset.IsBuiltin)
        {
            return;
        }

        var pl1 = (byte)Pl1Slider.Value;
        var pl2 = (byte)Pl2Slider.Value;
        var pl4 = (byte)Pl4Slider.Value;
        var tcc = (byte)TccSlider.Value;

        var updated = preset with { Pl1 = pl1, Pl2 = pl2, Pl4 = pl4, Tcc = tcc };

        SavePresetButton.IsEnabled = false;

        await Task.Run(() =>
        {
            try
            {
                updated.Validate();
                PowerPresets.AddOrUpdate(updated);

                var ok = _session.Orchestrator.WriteCustomSlot(pl1, pl2, pl4, tcc, out var error);

                DispatcherQueue.TryEnqueue(() =>
                {
                    ReloadPresets(updated.Key);

                    PresetResultText.Text = ok
                        ? $"✓ 已保存「{updated.Name}」：{pl1}/{pl2}/{pl4}W · TCC {tcc}°"
                        : $"⚠ 预设已保存，但写入 EC 失败：{error}";
                });
            }
            catch (Exception ex)
            {
                DispatcherQueue.TryEnqueue(() =>
                    PresetResultText.Text = $"✗ 保存失败：{ex.Message}");
            }
            finally
            {
                DispatcherQueue.TryEnqueue(() => SavePresetButton.IsEnabled = true);
            }
        });
    }
}
