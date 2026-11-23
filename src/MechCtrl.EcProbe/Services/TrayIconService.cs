using System.Runtime.InteropServices;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using MechCtrl.Hardware;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace MechCtrl.EcProbe.Services;

internal sealed class TrayIconService : IDisposable
{
    private TaskbarIcon? _icon;
    private ElementTheme _theme = ElementTheme.Default;

    private MenuFlyoutItem? _statusItem;
    private MenuFlyoutItem? _openItem;
    private MenuFlyoutItem? _panelItem;
    private MenuFlyoutItem? _settingsItem;
    private MenuFlyoutItem? _exitItem;
    private MenuFlyoutItem? _officeItem;
    private MenuFlyoutItem? _balanceItem;
    private MenuFlyoutItem? _turboItem;
    private MenuFlyoutItem? _customItem;
    private MenuFlyoutItem? _fanBoostItem;

    private string _lastIconFile = "tray-balanced.ico";

    private Timer? _taskbarWatchdog;
    private uint _trayOwnerPid;
    private Microsoft.UI.Dispatching.DispatcherQueue? _ownerQueue;
    private (PowerMode Mode, bool FanBoost, LiveSnapshot? Snapshot)? _lastState;

    private string _lastToolTip = string.Empty;

    public event Action? LeftClicked;
    public event Action? OpenRequested;
    public event Action? PanelRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;
    public event Action<PowerMode>? ModeRequested;
    public event Action? FanBoostToggleRequested;

    public void Show(bool visible)
    {
        if (_icon is null)
        {
            if (!visible)
            {
                return;
            }

            _icon = CreateIcon();
        }

        _icon.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ApplyTheme(ElementTheme theme)
    {
        _theme = theme;

        if (_icon is not null)
        {
            _icon.RequestedTheme = theme;
        }
    }

    private TaskbarIcon CreateIcon()
    {
        var icon = (TaskbarIcon)Application.Current.Resources["MechCtrlTrayIcon"];

        _ownerQueue = icon.DispatcherQueue;
        icon.RequestedTheme = _theme;
        icon.ContextMenuMode = ContextMenuMode.SecondWindow;
        icon.LeftClickCommand = new SimpleCommand(() => LeftClicked?.Invoke());
        icon.NoLeftClickDelay = true;

        icon.DoubleClickCommand = new SimpleCommand(() => OpenRequested?.Invoke());

        if (icon.ContextFlyout is MenuFlyout menu)
        {
            _statusItem = Find<MenuFlyoutItem>(menu, "TrayStatusItem");
            _openItem = Find<MenuFlyoutItem>(menu, "TrayOpenItem");
            _panelItem = Find<MenuFlyoutItem>(menu, "TrayPanelItem");
            _settingsItem = Find<MenuFlyoutItem>(menu, "TraySettingsItem");
            _exitItem = Find<MenuFlyoutItem>(menu, "TrayExitItem");
            _officeItem = Find<MenuFlyoutItem>(menu, "TrayOfficeItem");
            _balanceItem = Find<MenuFlyoutItem>(menu, "TrayBalanceItem");
            _turboItem = Find<MenuFlyoutItem>(menu, "TrayTurboItem");
            _customItem = Find<MenuFlyoutItem>(menu, "TrayCustomItem");
            _fanBoostItem = Find<MenuFlyoutItem>(menu, "TrayFanBoostItem");

            if (_openItem is not null)
            {
                _openItem.Click += (_, _) => OpenRequested?.Invoke();
            }

            if (_panelItem is not null)
            {
                _panelItem.Click += (_, _) => PanelRequested?.Invoke();
            }

            if (_settingsItem is not null)
            {
                _settingsItem.Click += (_, _) => SettingsRequested?.Invoke();
            }

            if (_exitItem is not null)
            {
                _exitItem.Click += (_, _) => ExitRequested?.Invoke();
            }

            if (_officeItem is not null)
            {
                _officeItem.Click += (_, _) => ModeRequested?.Invoke(PowerMode.Office);
            }

            if (_balanceItem is not null)
            {
                _balanceItem.Click += (_, _) => ModeRequested?.Invoke(PowerMode.Balance);
            }

            if (_turboItem is not null)
            {
                _turboItem.Click += (_, _) => ModeRequested?.Invoke(PowerMode.Turbo);
            }

            if (_customItem is not null)
            {
                _customItem.Click += (_, _) => ModeRequested?.Invoke(PowerMode.Custom);
            }

            if (_fanBoostItem is not null)
            {
                _fanBoostItem.Click += (_, _) => FanBoostToggleRequested?.Invoke();
            }
        }

        icon.ForceCreate(enablesEfficiencyMode: false);
        AllowTaskbarCreatedMessage(icon);
        StartTaskbarWatchdog(icon);

        return icon;
    }

    private void StartTaskbarWatchdog(TaskbarIcon icon)
    {
        _trayOwnerPid = GetShellTrayOwnerPid();

        _taskbarWatchdog?.Dispose();
        _taskbarWatchdog = new Timer(_ =>
        {
            try
            {
                var pid = GetShellTrayOwnerPid();
                if (pid == 0 || pid == _trayOwnerPid)
                {
                    return;
                }

                _trayOwnerPid = pid;

                var queue = _ownerQueue;
                if (queue is null)
                {
                    return;
                }

                queue.TryEnqueue(() => Recreate(icon));
            }
            catch
            {
            }
        }, null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
    }

    private void Recreate(TaskbarIcon icon)
    {
        _ = RecreateWithRetryAsync(icon, 3);
    }

    private async Task RecreateWithRetryAsync(TaskbarIcon icon, int maxAttempts)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                if (!ReferenceEquals(icon, _icon))
                {
                    return;
                }

                if (icon.TrayIcon.IsCreated)
                {
                    try
                    {
                        _ = icon.TrayIcon.TryRemove();
                    }
                    catch
                    {
                    }
                }

                icon.ForceCreate(enablesEfficiencyMode: false);

                _lastIconFile = string.Empty;
                icon.Visibility = Visibility.Visible;

                if (_lastState is { } state)
                {
                    UpdateState(state.Mode, state.FanBoost, state.Snapshot);
                }

                Log.Info($"tray recreated successfully (attempt {attempt})");
                return;
            }
            catch (Exception ex)
            {
                Log.Warn($"tray recreate attempt {attempt}/{maxAttempts} failed: {ex.Message}");
                if (attempt < maxAttempts)
                {
                    await Task.Delay(1200);
                }
            }
        }
    }

    public void HandleSystemResume()
    {
        var icon = _icon;
        var queue = _ownerQueue;
        if (icon is null || queue is null)
        {
            return;
        }

        queue.TryEnqueue(() =>
        {
            _trayOwnerPid = GetShellTrayOwnerPid();
            _lastIconFile = string.Empty;
            Recreate(icon);
        });
    }

    private static uint GetShellTrayOwnerPid()
    {
        try
        {
            var hwnd = FindWindow("Shell_TrayWnd", null);
            if (hwnd == IntPtr.Zero)
            {
                return 0;
            }

            _ = GetWindowThreadProcessId(hwnd, out var pid);
            return pid;
        }
        catch
        {
            return 0;
        }
    }

    private static void AllowTaskbarCreatedMessage(TaskbarIcon icon)
    {
        try
        {
            var hwnd = icon.TrayIcon.MessageWindow.Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var message = RegisterWindowMessage("TaskbarCreated");
            if (message == 0)
            {
                return;
            }

            if (!ChangeWindowMessageFilterEx(hwnd, message, MsgfltAllow, IntPtr.Zero))
            {
                _ = ChangeWindowMessageFilter(message, MsgfltAllow);
            }
        }
        catch
        {
        }
    }

    private const uint MsgfltAllow = 1;

    public void UpdateState(PowerMode mode, bool fanBoost, LiveSnapshot? snapshot)
    {
        if (_icon is null)
        {
            return;
        }

        try
        {
            _lastState = (mode, fanBoost, snapshot);

            var name = ModeVisual.Name(mode);

            if (_statusItem is not null)
            {
                _statusItem.Text = $"状态：{name}";

                if (_statusItem.Icon is FontIcon icon)
                {
                    icon.Glyph = ModeVisual.Glyph(mode);
                }
            }

            if (_officeItem is not null)
            {
                _officeItem.Text = mode == PowerMode.Office ? "办公 ●" : "办公";
            }

            if (_balanceItem is not null)
            {
                _balanceItem.Text = mode == PowerMode.Balance ? "平衡 ●" : "平衡";
            }

            if (_turboItem is not null)
            {
                _turboItem.Text = mode == PowerMode.Turbo ? "狂暴 ●" : "狂暴";
            }

            if (_customItem is not null)
            {
                _customItem.Text = mode == PowerMode.Custom ? "自定义 ●" : "自定义";
            }

            if (_fanBoostItem is not null)
            {
                _fanBoostItem.Text = fanBoost ? "风扇强冷 ●" : "风扇强冷";
            }

            var tooltip = snapshot is null
                ? $"MechCtrl · {name}"
                : $"MechCtrl · {name} · CPU {snapshot.CpuCelsius:F0}°C · GPU {snapshot.Gpu?.TemperatureC ?? 0}°C";

            if (tooltip != _lastToolTip)
            {
                _icon.ToolTipText = tooltip;
                _lastToolTip = tooltip;
            }

            UpdateIcon(mode);
        }
        catch (Exception ex)
        {
            Log.Warn($"tray update state failed: {ex.Message}");
        }
    }

    private void UpdateIcon(PowerMode mode)
    {
        if (_icon is null)
        {
            return;
        }

        var file = mode switch
        {
            PowerMode.Office => "tray-office.ico",
            PowerMode.Turbo => "tray-turbo.ico",
            PowerMode.Custom => "tray-custom.ico",
            _ => "tray-balanced.ico",
        };

        if (file == _lastIconFile)
        {
            return;
        }

        try
        {
            _icon.IconSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                new Uri($"ms-appx:///Assets/{file}"));
            _lastIconFile = file;
        }
        catch (Exception ex)
        {
            Log.Warn($"tray icon update failed: {ex.Message}");
        }
    }

    private static T? Find<T>(MenuFlyout menu, string name) where T : MenuFlyoutItemBase
    {
        foreach (var item in menu.Items)
        {
            if (item is T typed && (item as FrameworkElement)?.Name == name)
            {
                return typed;
            }

            if (item is MenuFlyoutSubItem sub && Find<T>(sub, name) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static T? Find<T>(MenuFlyoutSubItem menu, string name) where T : MenuFlyoutItemBase
    {
        foreach (var item in menu.Items)
        {
            if (item is T typed && (item as FrameworkElement)?.Name == name)
            {
                return typed;
            }

            if (item is MenuFlyoutSubItem sub && Find<T>(sub, name) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    public void Dispose()
    {
        _taskbarWatchdog?.Dispose();
        _taskbarWatchdog = null;

        if (_icon is null)
        {
            return;
        }

        _icon.Visibility = Visibility.Collapsed;
        _icon.Dispose();
        _icon = null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(
        IntPtr hwnd, uint message, uint action, IntPtr pChangeFilterStruct);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilter(uint message, uint dwFlag);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    private sealed class SimpleCommand : System.Windows.Input.ICommand
    {
        private readonly Action _execute;

        public SimpleCommand(Action execute) => _execute = execute;

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter)
        {
            try
            {
                _execute();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "tray command failed");
            }
        }
    }
}
