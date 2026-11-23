using MechCtrl.EcProbe.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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

        UpdateAutoHideLabel();

        var identity = HardwareSession.Current.Identity;
        AboutText.Text = $"{identity.SystemProductName} · BIOS {identity.BiosVersion} · .NET 10 / WinUI 3";

        _suppress = false;

        _ = LoadStartupStateAsync();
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
}
