using MechCtrl.EcProbe.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MechCtrl.EcProbe.Pages;

public sealed partial class AboutPage : Page
{
    private bool _suppress;
    private bool _updateHooked;

    private static readonly (string Label, int Hours)[] UpdateIntervalOptions =
    {
        ("每次启动", 0),
        ("每 6 小时", 6),
        ("每天", 24),
        ("3 天", 72),
        ("7 天", 168),
    };

    public AboutPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _suppress = true;

        var settings = App.Settings;
        var identity = HardwareSession.Current.Identity;
        AboutText.Text = $"{identity.SystemProductName} · BIOS {identity.BiosVersion}";
        UpdateVersionText.Text = $"v{UpdateService.CurrentVersion()}";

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
    }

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
                UpdateStatusText.Text = "正在检查 GitHub Releases…";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateStage.Available when state.Info.HasUpdate:
                UpdateStatusText.Text = string.IsNullOrEmpty(state.ErrorMessage)
                    ? $"发现新版本 v{state.Info.LatestVersion}{checkedSuffix}"
                    : $"发现新版本 v{state.Info.LatestVersion}（{state.ErrorMessage}）";
                ApplyUpdateButton.Content = "立即更新";
                ApplyUpdateButton.IsEnabled = true;
                ApplyUpdateButton.Visibility = Visibility.Visible;
                break;

            case UpdateStage.Downloading when state.Info.HasUpdate:
                UpdateStatusText.Text = $"正在下载 v{state.Info.LatestVersion}… {state.Progress * 100:0}%";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateStage.ReadyToInstall when state.Info.HasUpdate:
                UpdateStatusText.Text = $"v{state.Info.LatestVersion} 已下载并校验完成，随时可重启安装。";
                ApplyUpdateButton.Content = "重启以更新";
                ApplyUpdateButton.IsEnabled = true;
                ApplyUpdateButton.Visibility = Visibility.Visible;
                break;

            case UpdateStage.Installing:
                UpdateStatusText.Text = "正在拉起更新并重启…";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateStage.Error:
                UpdateStatusText.Text = string.IsNullOrEmpty(state.ErrorMessage)
                    ? $"检查失败{checkedSuffix}"
                    : $"{state.ErrorMessage}{checkedSuffix}";
                ApplyUpdateButton.Visibility = Visibility.Collapsed;
                break;

            default:
                UpdateStatusText.Text = string.IsNullOrEmpty(lastChecked)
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
}
