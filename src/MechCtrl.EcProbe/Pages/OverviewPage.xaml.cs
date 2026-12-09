using MechCtrl.EcProbe.Services;
using MechCtrl.Hardware;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace MechCtrl.EcProbe.Pages;

public sealed partial class OverviewPage : Page
{
    private readonly HardwareSession _session = HardwareSession.Current;

    public OverviewPage()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _session.SnapshotUpdated += OnSnapshot;
        _session.ModeChanged += OnModeChanged;

        CpuNameText.Text = _session.CpuName;

        var latest = _session.Monitor.Current;
        Render(latest);

        if (!_session.IsAvailable)
        {
            CpuNameText.Text = "未检测到可用的 EC 通道(机型可能不受支持,或 EC 驱动未就绪)";
        }

        _ = DispatcherQueue.TryEnqueue(async () => await ShowIntroIfNeeded());
    }

    private async Task ShowIntroIfNeeded()
    {
        if (App.Settings.SeenIntro)
        {
            return;
        }

        try
        {
            var dialog = new ContentDialog
            {
                Title = "欢迎使用 MechCtrl",
                Content = "这是面向机械革命笔记本的硬件控制中心。\n\n" +
                          "· 顶部可切换 办公 / 平衡 / 狂暴 / 自定义 性能模式\n" +
                          "· 全局快捷键:Ctrl+Alt+1/2/3 切模式,Ctrl+Alt+F 风扇强冷,Ctrl+Alt+K 键盘灯\n" +
                          "· 关闭窗口会隐藏到系统托盘,可在设置中改为直接退出",
                PrimaryButtonText = "知道了",
                XamlRoot = XamlRoot,
            };

            await dialog.ShowAsync();
        }
        catch
        {
        }

        App.Settings.SeenIntro = true;
        App.SaveSettings();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _session.SnapshotUpdated -= OnSnapshot;
        _session.ModeChanged -= OnModeChanged;
    }

    private void OnSnapshot(LiveSnapshot snapshot) => Render(snapshot);

    private void OnModeChanged(PowerMode mode) => RenderModeChip(mode);

    private void RenderModeChip(PowerMode mode)
    {
        ModeChipText.Text = $"{ModeVisual.Name(mode)}模式";
        ModeChipIcon.Glyph = ModeVisual.Glyph(mode);
        ModeChipIcon.Foreground = ModeVisual.Brush(mode);
    }

    private void Render(LiveSnapshot s)
    {
        RenderModeChip(_session.QKey.CurrentMode);
        UiText.Set(FanBoostChipText, s.FanBoost ? "风扇强冷 开" : "风扇强冷 关");

        UiText.Set(CpuFanValue, s.CpuFanRpm > 0 ? s.CpuFanRpm.ToString() : "--");
        CpuFanBar.Value = s.CpuFanRpm;
        CpuFanBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad(s.CpuFanRpm / 6000.0));

        UiText.Set(GpuFanValue, s.GpuFanRpm > 0 ? s.GpuFanRpm.ToString() : "--");
        GpuFanBar.Value = s.GpuFanRpm;
        GpuFanBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad(s.GpuFanRpm / 6000.0));

        if (s.CpuCelsius is double cpuTemp)
        {
            UiText.Set(CpuTempValue, cpuTemp.ToString("F1"));
            CpuTempBar.Value = cpuTemp;
            CpuTempBar.Fill = GaugeVisual.Brush(GaugeVisual.ForCpuTemperature(cpuTemp));
        }
        else
        {
            UiText.Set(CpuTempValue, "--");
            CpuTempBar.Value = 30;
            CpuTempBar.Fill = GaugeVisual.Brush(GaugeVisual.ForCpuTemperature(30));
        }

        if (s.Gpu is { } gpu)
        {
            UiText.Set(GpuTempValue, gpu.TemperatureC.ToString());
            GpuTempBar.Value = gpu.TemperatureC;
            GpuTempBar.Fill = GaugeVisual.Brush(GaugeVisual.ForGpuTemperature(gpu.TemperatureC));

            UiText.Set(GpuUsageValue, $"{gpu.UtilizationPercent}%");
            GpuUsageBar.Value = gpu.UtilizationPercent;
            GpuUsageBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad(gpu.UtilizationPercent / 100.0));

            UiText.Set(GpuPowerValue, $"{gpu.PowerWatts:F1} / {gpu.PowerMaxWatts:F0} W");
            UiText.Set(GpuVramValue, $"{gpu.MemoryUsedMb} / {gpu.MemoryTotalMb} MB");
            UiText.Set(GpuClockValue, $"{gpu.CoreClockMhz} MHz");
            UiText.Set(GpuNameText, gpu.Name);
        }
        else
        {
            UiText.Set(GpuTempValue, "--");
            GpuTempBar.Value = 30;
            GpuTempBar.Fill = GaugeVisual.Brush(GaugeVisual.ForGpuTemperature(30));
            UiText.Set(GpuUsageValue, "--%");
            GpuUsageBar.Value = 0;
            GpuUsageBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad(0));
            UiText.Set(GpuPowerValue, "--");
            UiText.Set(GpuVramValue, "--");
            UiText.Set(GpuClockValue, "--");
            UiText.Set(GpuNameText, "未检测到独立显卡");
        }

        var cpuUsage = s.CpuUsageSmoothed ?? 0;
        UiText.Set(CpuUsageValue, $"{cpuUsage:F0}%");
        CpuUsageBar.Value = cpuUsage;
        CpuUsageBar.Fill = GaugeVisual.Brush(GaugeVisual.ForLoad(cpuUsage / 100.0));

        UiText.Set(CpuFreqValue, s.CpuCurrentMhz > 0
            ? $"{s.CpuCurrentMhz:F0} / {s.CpuMaxMhz:F0} MHz"
            : "-- MHz");

        UiText.Set(CpuPowerValue, s.CpuPowerWatts is double w ? $"{w:F1} W" : "-- W");

        RefreshSlowValues();
    }
    private DateTime _lastSlowRead = DateTime.MinValue;

    private void RefreshSlowValues()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastSlowRead).TotalSeconds < 3)
        {
            return;
        }

        _lastSlowRead = now;

        _ = Task.Run(() =>
        {
            string turbo;

            try
            {
                turbo = _session.CpuFrequency.ReadState().TurboEnabled == true ? "开启" : "关闭";
            }
            catch
            {
                turbo = "--";
            }

            _ = DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsLoaded)
                {
                    return;
                }

                CpuTurboValue.Text = turbo;
                TurboChipText.Text = turbo switch
                {
                    "开启" => "睿频 开",
                    "关闭" => "睿频 关",
                    _ => "睿频 --",
                };
            });
        });
    }
}
