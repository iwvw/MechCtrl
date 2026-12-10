using MechCtrl.EcProbe.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using Windows.ApplicationModel.DataTransfer;

namespace MechCtrl.EcProbe.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _suppress;
    private bool _startupBusy;

    public SettingsPage()
    {
        InitializeComponent();

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _suppress = true;

        var settings = App.Settings;

        BackdropBox.SelectedIndex = settings.Backdrop switch
        {
            "Acrylic" => 1,
            "Solid" => 2,
            _ => 0,
        };

        CloseBox.SelectedIndex = settings.CloseToTray ? 0 : 1;
        TraySwitch.IsOn = settings.ShowTrayIcon;
        AutoHideSlider.Value = settings.MiniPanelAutoHideMs;
        MiniFanBoostSwitch.IsOn = settings.MiniShowFanBoost;
        MiniTurboSwitch.IsOn = settings.MiniShowTurbo;
        MiniBacklightSwitch.IsOn = settings.MiniShowBacklight;
        MiniTelemetrySwitch.IsOn = settings.MiniShowTelemetry;
        OsdSwitch.IsOn = settings.ShowOsd;
        StartMinSwitch.IsOn = settings.StartMinimized;
        ApiSwitch.IsOn = settings.ApiEnabled;
        ApiPortBox.Value = settings.ApiPort;
        ApiTokenBox.Text = settings.ApiToken;
        MemorySaverSlider.Value = settings.MemorySaverAfterMinutes;
        UpdateMemorySaverLabel();
        UpdateApiStatus();

        UpdateAutoHideLabel();

        var identity = HardwareSession.Current.Identity;
        AboutText.Text = $"{identity.SystemProductName} · BIOS {identity.BiosVersion} · .NET 10 / WinUI 3";

        BuildUpdateIntervalList();
        AutoCheckUpdateSwitch.IsOn = settings.AutoCheckUpdate;
        CheckOnStartupSwitch.IsOn = settings.UpdateCheckOnStartup;
        AutoInstallSwitch.IsOn = settings.UpdateAutoInstall;
        SuppressNotifySwitch.IsOn = settings.UpdateSuppressNotifications;
        AcceleratorBox.Text = settings.GitHubAccelerator;
        SyncUpdateOptionStates();

        _suppress = false;

        if (!_updateHooked && App.Updates is { } updates)
        {
            _updateHooked = true;
            updates.StateChanged += ApplyUpdateState;
        }

        if (App.Updates is { } coordinator)
        {
            ApplyUpdateState(coordinator.State);
        }

        _ = LoadStartupStateAsync();
    }

    private bool _updateHooked;

    private static readonly (string Label, int Hours)[] UpdateIntervalOptions =
    {
        ("每次启动", 0),
        ("每 6 小时", 6),
        ("每天", 24),
        ("3 天", 72),
        ("7 天", 168),
    };

    private void BuildUpdateIntervalList()
    {
        UpdateIntervalBox.Items.Clear();
        var current = App.Settings.UpdateCheckIntervalHours;
        var selected = 2;

        for (var i = 0; i < UpdateIntervalOptions.Length; i++)
        {
            var (label, hours) = UpdateIntervalOptions[i];
            UpdateIntervalBox.Items.Add(new ComboBoxItem { Content = label, Tag = hours });
            if (hours == current) selected = i;
        }

        UpdateIntervalBox.SelectedIndex = selected;
    }

    private void SyncUpdateOptionStates()
    {
        var on = AutoCheckUpdateSwitch.IsOn;
        CheckOnStartupSwitch.IsEnabled = on;
        AutoInstallSwitch.IsEnabled = on;
        SuppressNotifySwitch.IsEnabled = on;
        UpdateIntervalBox.IsEnabled = on;
    }

    private void OnAutoCheckUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress) return;
        App.Settings.AutoCheckUpdate = AutoCheckUpdateSwitch.IsOn;
        App.SaveSettings();
        SyncUpdateOptionStates();
        App.Updates?.Refresh();
    }

    private void OnUpdateOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_suppress) return;
        App.Settings.UpdateCheckOnStartup = CheckOnStartupSwitch.IsOn;
        App.Settings.UpdateAutoInstall = AutoInstallSwitch.IsOn;
        App.Settings.UpdateSuppressNotifications = SuppressNotifySwitch.IsOn;
        App.SaveSettings();
        SyncUpdateOptionStates();
        App.Updates?.Refresh();
    }

    private void OnUpdateIntervalChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || UpdateIntervalBox.SelectedItem is not ComboBoxItem { Tag: int hours }) return;
        App.Settings.UpdateCheckIntervalHours = hours;
        App.SaveSettings();
        App.Updates?.Refresh();
    }

    private void OnAcceleratorChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress) return;
        App.Settings.GitHubAccelerator = AcceleratorBox.Text.Trim();
        App.SaveSettings();
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        if (App.Updates is { } updates)
        {
            await updates.CheckAsync(manual: true);
        }
    }

    private async void OnApplyUpdateClick(object sender, RoutedEventArgs e)
    {
        if (App.Main is { } main)
        {
            await main.ShowUpdateDialogAsync();
        }
    }

    private void OnClearSkippedClick(object sender, RoutedEventArgs e)
    {
        App.Updates?.ClearSkip();
    }

    private void ApplyUpdateState(UpdateState state)
    {
        UpdateVersionText.Text = $"v{UpdateService.CurrentVersion()}";

        var lastChecked = FormatLastChecked(state.LastCheckedUtc);
        var checkedSuffix = string.IsNullOrEmpty(lastChecked) ? string.Empty : $" · 上次检查 {lastChecked}";

        var checking = state.Stage == UpdateStage.Checking;
        var downloading = state.Stage == UpdateStage.Downloading;
        var installing = state.Stage == UpdateStage.Installing;

        UpdateCheckingRing.IsActive = checking;
        UpdateCheckingRing.Visibility = checking ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdateButton.IsEnabled = !checking && !downloading && !installing;

        UpdateProgressBar.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        if (downloading) UpdateProgressBar.Value = Math.Clamp(state.Progress * 100, 0, 100);

        switch (state.Stage)
        {
            case UpdateStage.Checking:
                UpdateSummaryCard.Description = "正在检查 GitHub Releases…";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateStage.Available when state.Info.HasUpdate:
                UpdateSummaryCard.Description = string.IsNullOrEmpty(state.ErrorMessage)
                    ? $"发现新版本 v{state.Info.LatestVersion}{checkedSuffix}"
                    : $"发现新版本 v{state.Info.LatestVersion}（{state.ErrorMessage}）";
                ApplyUpdateButton.Content = "立即更新";
                ApplyUpdateButton.IsEnabled = true;
                ApplyUpdateButton.Visibility = Visibility.Visible;
                break;

            case UpdateStage.Downloading when state.Info.HasUpdate:
                UpdateSummaryCard.Description = $"正在下载 v{state.Info.LatestVersion}… {state.Progress * 100:0}%";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateStage.ReadyToInstall when state.Info.HasUpdate:
                UpdateSummaryCard.Description = $"v{state.Info.LatestVersion} 已下载并校验完成，随时可重启安装。";
                ApplyUpdateButton.Content = "重启以更新";
                ApplyUpdateButton.IsEnabled = true;
                ApplyUpdateButton.Visibility = Visibility.Visible;
                break;

            case UpdateStage.Installing:
                UpdateSummaryCard.Description = "正在拉起更新并重启…";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateStage.Error:
                UpdateSummaryCard.Description = string.IsNullOrEmpty(state.ErrorMessage)
                    ? $"检查失败{checkedSuffix}"
                    : $"{state.ErrorMessage}{checkedSuffix}";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            default:
                UpdateSummaryCard.Description = string.IsNullOrEmpty(lastChecked)
                    ? "已是最新版本"
                    : $"已是最新版本 · 上次检查 {lastChecked}";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;
        }

        var skipped = App.Settings.UpdateSkippedVersion;
        if (!string.IsNullOrWhiteSpace(skipped))
        {
            SkippedVersionText.Text = $"v{skipped}";
            SkippedVersionCard.Visibility = Visibility.Visible;
        }
        else
        {
            SkippedVersionCard.Visibility = Visibility.Collapsed;
        }
    }

    private static string FormatLastChecked(string rawUtc)
    {
        if (string.IsNullOrWhiteSpace(rawUtc)) return string.Empty;
        if (!DateTimeOffset.TryParse(rawUtc, null,
            System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
        {
            return string.Empty;
        }

        var local = parsed.ToLocalTime();
        return local.Date == DateTimeOffset.Now.Date
            ? local.ToString("HH:mm")
            : local.ToString("MM-dd HH:mm");
    }

    private async Task LoadStartupStateAsync()
    {
        _startupBusy = true;
        StartupSwitch.IsEnabled = false;

        try
        {
            var enabled = await Task.Run(() => App.Startup.IsEnabled());
            StartupSwitch.IsOn = enabled;
        }
        finally
        {
            StartupSwitch.IsEnabled = true;
            _startupBusy = false;
        }
    }

    private async void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress || _startupBusy)
        {
            return;
        }

        var enabled = StartupSwitch.IsOn;
        _startupBusy = true;
        StartupSwitch.IsEnabled = false;

        try
        {
            var ok = await Task.Run(() => App.Startup.SetEnabled(enabled));
            StartupInfo.IsOpen = !ok;

            if (!ok)
            {
                _suppress = true;
                StartupSwitch.IsOn = !enabled;
                _suppress = false;
            }
        }
        finally
        {
            StartupSwitch.IsEnabled = true;
            _startupBusy = false;
        }
    }

    private void UpdateAutoHideLabel()
    {
        var ms = (int)AutoHideSlider.Value;
        AutoHideLabel.Text = ms <= 0 ? "不收起" : $"{ms / 1000.0:F0} 秒";
    }

    private void OnBackdropChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || BackdropBox.SelectedItem is not ComboBoxItem { Tag: string style })
        {
            return;
        }

        App.ApplyBackdrop(style);
    }

    private void OnCloseChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.CloseToTray = CloseBox.SelectedIndex == 0;
        App.SaveSettings();
    }

    private void OnTrayToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.ShowTrayIcon = TraySwitch.IsOn;
        App.SaveSettings();
        App.Main?.UpdateTray();
    }

    private void OnOsdToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.ShowOsd = OsdSwitch.IsOn;
        App.SaveSettings();
    }

    private void OnStartMinToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.StartMinimized = StartMinSwitch.IsOn;
        App.SaveSettings();
    }

    private void OnAutoHideChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (AutoHideLabel is null)
        {
            return;
        }

        UpdateAutoHideLabel();

        if (_suppress)
        {
            return;
        }

        App.Settings.MiniPanelAutoHideMs = (int)AutoHideSlider.Value;
        App.SaveSettings();
        App.Main?.ApplyAutoHideSetting();
    }

    private void OnMiniFanBoostToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.MiniShowFanBoost = MiniFanBoostSwitch.IsOn;
        App.SaveSettings();
        App.Main?.RefreshFlyoutContent();
    }

    private void OnMiniTurboToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.MiniShowTurbo = MiniTurboSwitch.IsOn;
        App.SaveSettings();
        App.Main?.RefreshFlyoutContent();
    }

    private void OnMiniBacklightToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.MiniShowBacklight = MiniBacklightSwitch.IsOn;
        App.SaveSettings();
        App.Main?.RefreshFlyoutContent();
    }

    private void OnMiniTelemetryToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.MiniShowTelemetry = MiniTelemetrySwitch.IsOn;
        App.SaveSettings();
        App.Main?.RefreshFlyoutContent();
    }

    private void UpdateMemorySaverLabel()
    {
        var minutes = (int)MemorySaverSlider.Value;
        MemorySaverLabel.Text = minutes <= 0 ? "不回收" : $"{minutes} 分钟";
    }

    private void OnMemorySaverChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (MemorySaverLabel is null)
        {
            return;
        }

        UpdateMemorySaverLabel();

        if (_suppress)
        {
            return;
        }

        App.Settings.MemorySaverAfterMinutes = (int)MemorySaverSlider.Value;
        App.SaveSettings();
        App.Main?.ApplyMemorySaverSetting();
    }

    private void UpdateApiStatus()    {
        var port = App.Settings.ApiPort is > 0 and < 65536 ? App.Settings.ApiPort : 8637;

        ApiStatusText.Text = App.Api?.IsRunning == true
            ? $"运行中 · http://127.0.0.1:{port}/"
            : App.Settings.ApiEnabled
                ? "未运行（端口可能被占用）"
                : "已关闭";
    }

    private void OnApiToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        App.Settings.ApiEnabled = ApiSwitch.IsOn;
        App.SaveSettings();
        App.RestartApi();
        UpdateApiStatus();
    }

    private void OnApiPortApply(object sender, RoutedEventArgs e)
    {
        var port = (int)ApiPortBox.Value;
        if (port is < 1 or > 65535)
        {
            ApiPortBox.Value = App.Settings.ApiPort;
            return;
        }

        App.Settings.ApiPort = port;
        App.SaveSettings();
        App.RestartApi();
        UpdateApiStatus();
    }

    private void OnApiCopyToken(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(App.Settings.ApiToken);
            Clipboard.SetContent(package);
        }
        catch
        {
        }
    }

    private void OnApiRegenerateToken(object sender, RoutedEventArgs e)
    {
        ApiTokenBox.Text = App.RegenerateApiToken();
        UpdateApiStatus();
    }

    private void OnApiOpenDashboard(object sender, RoutedEventArgs e)
    {
        var port = App.Settings.ApiPort is > 0 and < 65536 ? App.Settings.ApiPort : 8637;

        try
        {
            Process.Start(new ProcessStartInfo($"http://127.0.0.1:{port}/") { UseShellExecute = true });
        }
        catch
        {
        }
    }
}
