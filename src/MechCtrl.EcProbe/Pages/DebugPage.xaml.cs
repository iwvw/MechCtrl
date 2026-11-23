using MechCtrl.EcProbe.Services;
using MechCtrl.Hardware;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MechCtrl.EcProbe.Pages;

public sealed partial class DebugPage : Page
{
    private readonly HardwareSession _session = HardwareSession.Current;

    public DebugPage()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _session.SnapshotUpdated += OnSnapshot;

        var identity = _session.Identity;
        IdentityText.Text =
            $"{identity.SystemManufacturer} {identity.SystemProductName} · " +
            $"{identity.BaseBoardProduct} · BIOS {identity.BiosVersion} ({identity.BiosReleaseDate})";

        EcKindText.Text = _session.IsAvailable
            ? _session.Ec.Kind.ToString()
            : "EC 不可用(机型可能不受支持)";

        if (_session.Flags is { } flags)
        {
            FlagsText.Text =
                $"SUPPORT1 0x{flags.RawByte1:X2} · SUPPORT2 0x{flags.RawByte2:X2} · SUPPORT6 0x{flags.RawByte6:X2}\n" +
                $"风扇强冷 {Yes(flags.FanBoost)} · 灯条 {Yes(flags.Lightbar)} · " +
                $"Win 键锁定 {Yes(flags.WinKeyLock)} · 电池阈值 {Yes(flags.BatteryChargeLimit)} · " +
                $"RGB 键盘 {Yes(flags.RgbKeyboard)} · 水冷 {Yes(flags.WaterCooler)}";
        }
        else
        {
            FlagsText.Text = "无法读取";
        }

        Render(_session.Monitor.Current);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _session.SnapshotUpdated -= OnSnapshot;
    }

    private static string Yes(bool value) => value ? "✓" : "✗";

    private void OnSnapshot(LiveSnapshot snapshot) => Render(snapshot);

    private void Render(LiveSnapshot s)
    {
        RegModeClamp.Text =
            $"MODE_INDEX 0x{s.RawModeByte:X2} · FAN_CLAMP 0x{s.FanBoostClamp:X2}";

        RegTriggerStatus.Text =
            $"TRIGGER 0x{s.TriggerByte:X2} · STATUS 0x{s.StatusByte:X2}";

        RegApCustom.Text =
            $"AP_OEM 0x{s.ApOemByte:X2} (APExist={s.ApOemByte & 0x01}) · " +
            $"CUSTOM 0x{s.CustomMode:X2} ({((s.CustomMode & 0x01) != 0 ? "开" : "关")})";

        RegBattery.Text =
            $"BAT_MODE 0x{s.BatteryProtectionMode:X2} · " +
            $"BAT_LIMIT {s.BatteryLimitUp}% / {s.BatteryLimitDown}%";

        RegLed.Text =
            $"AC_RECOVERY 0x{s.AcRecovery:X2} (白灯 {(s.AcRecovery & 0x80) != 0}) · " +
            $"CAMERA 0x{s.CameraCutoff:X2} (白灯 {(s.CameraCutoff & 0x40) != 0})";

        RegSupport.Text =
            $"SUPPORT1 0x{s.SupportByte1:X2} · SUPPORT2 0x{s.SupportByte2:X2} · " +
            $"SUPPORT6 0x{s.SupportByte6:X2} · PLAT_ID 0x{s.PlatformRealId:X2}";

        StatusText.Text = $"最后刷新 {s.Timestamp:HH:mm:ss.fff}";
    }

    private async void OnDumpClick(object sender, RoutedEventArgs e)
    {
        if (!_session.IsAvailable)
        {
            StatusText.Text = "EC 不可用，无法导出";
            return;
        }

        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            $"ec_snapshot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.txt");

        StatusText.Text = "正在读取 EC...";

        var entries = await Task.Run(() =>
        {
            var list = new List<(ushort Addr, byte Value)>(4096);
            for (var addr = 0; addr <= 0x0FFF; addr++)
            {
                if (_session.Ec.TryRead((ushort)addr, out var value, out _))
                {
                    list.Add(((ushort)addr, value));
                }
            }
            return list;
        });

        try
        {
            await Task.Run(() =>
            {
                var identity = _session.Identity;
                using var writer = new StreamWriter(path);

                writer.WriteLine($"EC 快照  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                writer.WriteLine($"机型  {identity.SystemManufacturer} {identity.SystemProductName}");
                writer.WriteLine($"主板  {identity.BaseBoardProduct}   BIOS {identity.BiosVersion}");
                writer.WriteLine($"EC    {_session.Ec.Kind}");
                writer.WriteLine();
                writer.WriteLine("ADDR   HEX   DEC");
                writer.WriteLine(new string('-', 24));

                foreach (var (addr, value) in entries)
                {
                    writer.WriteLine($"0x{addr:X4}  0x{value:X2}  {value,3}");
                }
            });

            StatusText.Text = $"快照已导出：{path}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"导出失败：{ex.Message}";
        }
    }

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (!_session.IsAvailable)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "复位到平衡模式",
            Content = "将当前性能模式复位为「平衡」。正在运行高负载任务时请谨慎操作。",
            PrimaryButtonText = "复位",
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
                var result = _session.Orchestrator.ApplyMode(PowerMode.Balance);
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!IsLoaded)
                    {
                        return;
                    }

                    StatusText.Text = result.EcOk && result.TurboOk
                        ? "已复位到平衡模式"
                        : $"已复位到平衡模式：{result.Detail}";
                });
            }
            catch (Exception ex)
            {
                DispatcherQueue.TryEnqueue(() => StatusText.Text = $"复位失败：{ex.Message}");
            }
        });
    }
}
