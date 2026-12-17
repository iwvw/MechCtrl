using MechCtrl.EcProbe.Flyout;
using MechCtrl.EcProbe.Pages;
using MechCtrl.EcProbe.Services;
using MechCtrl.Hardware;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Reflection;
using Windows.UI;
using WinRT.Interop;

namespace MechCtrl.EcProbe;

public sealed partial class MainWindow : Window
{
    private readonly TrayIconService _tray;
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private OverlappedPresenter? _presenter;
    private uint _lastDpi;

    private FlyoutWindow? _flyout;
    private int _flyoutWarmupState;
    private bool _forceExit;
    private bool _initialPageLoaded;
    private bool _windowIconApplied;
    private PowerMode _lastMode = PowerMode.Balance;
    private bool _lastFanBoost;

    private const int WindowWidth = 1400;
    private const int WindowHeight = 960;
    private const int WindowMinWidthDip = 1100;
    private const int WindowMinHeightDip = 700;

    public MainWindow(bool startMinimized)
    {
        _tray = new TrayIconService();

        InitializeComponent();

        _hwnd = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_hwnd));

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        _appWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        ApplyCaptionButtonTheme(SystemTheme.IsDark);
        ApplyVersionText();

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            _presenter = presenter;
            ApplyMinimumSize();
        }

        _appWindow.Changed += (s, args) =>
        {
            if (_presenter?.State == OverlappedPresenterState.Minimized)
            {
                WorkingSetTrimmer.EndActivity("MainWindow");
                SetMonitorBackground(true);
                ScheduleIdleTrim();
            }
        };

        _appWindow.Resize(new Windows.Graphics.SizeInt32(DipToPixels(WindowWidth), DipToPixels(WindowHeight)));

        TrySetBackdrop(App.Settings.Backdrop);

        _appWindow.Closing += OnAppWindowClosing;

        CreateTray();

        RegisterPowerNotifications();
        RegisterGlobalHotkeys();

        NavView.SelectionChanged += OnNavSelectionChanged;
        Activated += OnActivated;

        if (Content is FrameworkElement root)
        {
            root.Loaded += (_, _) =>
            {
                if (root.XamlRoot is not null)
                {
                    root.XamlRoot.Changed += OnXamlRootChanged;
                }
            };
        }

        if (startMinimized)
        {
            _appWindow.Hide();
            ScheduleIdleTrim();
            ScheduleFlyoutWarmUp(1000);
        }
        else
        {
            WorkingSetTrimmer.BeginActivity("MainWindow");
            LoadInitialPage();
        }

        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            var session = HardwareSession.Current;

            session.SnapshotUpdated += OnSnapshot;
            session.ModeChanged += OnModeChanged;
            session.FirmwareResetDetected += OnSystemPowerResume;
            UpdateModeBadge(session.QKey.CurrentMode);

            _ = Task.Run(() => RestoreHardwareStateAsync(session, isStartup: true));
        });
    }

    private void RestoreHardwareStateAsync(HardwareSession session, bool isStartup)
    {
        try
        {
            var mode = session.QKey.CurrentMode;

            var applyResult = session.Orchestrator.ApplyMode(mode);
            Log.Info($"hardware restore (isStartup={isStartup}) mode={mode}: ec={applyResult.EcOk} turbo={applyResult.TurboOk} {applyResult.Detail}");

            RestoreBacklight(session);

            Dispatch(() =>
            {
                UpdateModeBadge(mode);
                _tray.UpdateState(mode, _lastFanBoost, session.Monitor.Current);
                session.NotifyTurboChanged(session.CpuFrequency.GetTurboBoost() == true);
                _flyout?.RefreshState();
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"hardware state restore failed: {ex.Message}");
        }
    }

    private static void RestoreBacklight(HardwareSession session)
    {
        try
        {
            var s = App.Settings;
            if (s.BacklightConfigured)
            {
                var level = Math.Clamp(s.BacklightLevel, 0, 4);

                session.Backlight.Apply(
                    level > 0,
                    level,
                    s.BacklightRed,
                    s.BacklightGreen,
                    s.BacklightBlue);

                Log.Info($"backlight restored: level={level} rgb=({s.BacklightRed},{s.BacklightGreen},{s.BacklightBlue})");
            }
            else
            {
                var cur = session.Backlight.Read();
                var (r, g, b) = cur.ToRgb255();
                s.BacklightConfigured = true;
                s.BacklightLevel = cur.Enabled ? Math.Clamp(cur.Level, 1, 4) : 0;
                s.BacklightEnabled = s.BacklightLevel > 0;
                s.BacklightRed = r;
                s.BacklightGreen = g;
                s.BacklightBlue = b;
                App.SaveSettings();

                Log.Info($"backlight initial captured: level={s.BacklightLevel} rgb=({r},{g},{b})");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"backlight restore failed: {ex.Message}");
        }
    }

    public void OnSystemPowerResume()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                Log.Info("handling system power resume...");
                await Task.Delay(1500);

                var session = HardwareSession.Current;
                if (session.IsAvailable)
                {
                    try
                    {
                        session.QKey.ReassertHardware();
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"qkey reassert after resume failed: {ex.Message}");
                    }

                    RestoreHardwareStateAsync(session, isStartup: false);
                }

                _tray.HandleSystemResume();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "system power resume handler failed");
            }
        });
    }

    public static void Dispatch(Action action)
    {
        var main = App.Main;
        if (main is null)
        {
            Log.Warn("dispatch dropped: main window is unavailable");
            return;
        }

        if (main.DispatcherQueue.HasThreadAccess)
        {
            action();
        }
        else
        {
            main.DispatcherQueue.TryEnqueue(() => action());
        }
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            WorkingSetTrimmer.EndActivity("MainWindow");
            SetMonitorBackground(true);
        }
        else
        {
            WorkingSetTrimmer.BeginActivity("MainWindow");
            CancelIdleTrim();
            EnsurePageContent();
            SetMonitorBackground(false);

            if (SystemBackdrop is null && !BackdropFactory.IsSolid(App.Settings.Backdrop))
            {
                TrySetBackdrop(App.Settings.Backdrop);
            }
        }

        if (!_sizeApplied)
        {
            _sizeApplied = true;
            ApplyInitialSize();
        }

        if (!_windowIconApplied)
        {
            _windowIconApplied = true;
            ApplyWindowIcon();
        }

        ScheduleFlyoutWarmUp();

        ApplyCaptionButtonTheme(SystemTheme.IsDark);
    }

    private bool _sizeApplied;

    private void ApplyInitialSize()
    {
        var work = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;

        var width = Math.Min(DipToPixels(WindowWidth), work.Width);
        var height = Math.Min(DipToPixels(WindowHeight), work.Height);

        var x = work.X + (work.Width - width) / 2;
        var y = work.Y + (work.Height - height) / 2;

        _ = SetWindowPos(_hwnd, IntPtr.Zero, x, y, width, height, SwpNoZOrder | SwpNoActivate);

        Log.Info($"main window size applied: {width}x{height} px at ({x},{y})");
    }

    private void ApplyMinimumSize()
    {
        if (_presenter is null)
        {
            return;
        }

        var dpi = GetDpiForWindowSafe();
        _lastDpi = dpi;

        var minWidth = (int)Math.Round(WindowMinWidthDip * dpi / 96.0);
        var minHeight = (int)Math.Round(WindowMinHeightDip * dpi / 96.0);

        try
        {
            var work = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            minWidth = Math.Min(minWidth, work.Width);
            minHeight = Math.Min(minHeight, work.Height);
        }
        catch
        {
        }

        _presenter.PreferredMinimumWidth = minWidth;
        _presenter.PreferredMinimumHeight = minHeight;
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (_presenter is null)
        {
            return;
        }

        var dpi = GetDpiForWindowSafe();
        if (dpi == _lastDpi)
        {
            return;
        }

        ApplyMinimumSize();
    }

    private int DipToPixels(int dip)
    {
        var dpi = GetDpiForWindowSafe();
        return (int)Math.Round(dip * dpi / 96.0);
    }

    private uint GetDpiForWindowSafe()
    {
        try
        {
            var dpi = GetDpiForWindow(_hwnd);
            return dpi == 0 ? 96u : dpi;
        }
        catch
        {
            return 96;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private void LoadInitialPage()
    {
        if (_initialPageLoaded)
        {
            return;
        }

        _initialPageLoaded = true;

        var tag = App.Settings.LastPage;

        if (tag == "settings")
        {
            NavView.SelectedItem = NavView.SettingsItem;
            Navigate(typeof(SettingsPage));
            return;
        }

        NavigateTo(tag);

        var item = FindMenuItem(tag);
        if (item is not null)
        {
            NavView.SelectedItem = item;
        }
        else
        {
            NavView.SelectedItem = NavView.MenuItems[0];
        }
    }

    private void ApplyWindowIcon()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(path))
            {
                _appWindow.SetIcon(path);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"window icon failed: {ex.Message}");
        }
    }

    private void ApplyVersionText()
    {
        try
        {
            var version = typeof(MainWindow).Assembly
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(version))
            {
                version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            }

            var plus = version.IndexOf('+');
            if (plus > 0)
            {
                version = version[..plus];
            }

            AppVersionText.Text = $"v{version}";
        }
        catch (Exception ex)
        {
            Log.Warn($"version text failed: {ex.Message}");
        }
    }

    public void ShowAndActivate()
    {
        WorkingSetTrimmer.BeginActivity("MainWindow");
        CancelIdleTrim();
        SetMonitorBackground(false);
        EnsurePageContent();

        _appWindow.Show();
        Activate();

        if (_appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ApplyWindowIcon);
    }

    public void HideToTray()
    {
        Log.Info("hide to tray triggered");
        WorkingSetTrimmer.EndActivity("MainWindow");
        SetMonitorBackground(true);
        _appWindow.Hide();

        ScheduleIdleTrim();
    }

    private DispatcherQueueTimer? _idleTrimTimer;
    private const int IdleTrimDelayMs = 90_000;
    private const double IdleTrimThresholdMb = 300;

    private void ScheduleIdleTrim()
    {
        _idleTrimTimer ??= CreateIdleTrimTimer();
        _idleTrimTimer.Stop();

        var minutes = App.Settings.MemorySaverAfterMinutes;
        if (minutes <= 0)
        {
            return;
        }

        _idleTrimTimer.Interval = TimeSpan.FromMinutes(minutes);
        _idleTrimTimer.Start();
    }

    private void CancelIdleTrim() => _idleTrimTimer?.Stop();

    private DispatcherQueueTimer CreateIdleTrimTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.IsRepeating = false;

        timer.Tick += (_, _) =>
        {
            timer.Stop();

            if (WorkingSetTrimmer.IsUiActive || _forceExit || App.Api?.HasClients == true)
            {
                return;
            }

            var minutes = App.Settings.MemorySaverAfterMinutes;
            if (minutes <= 0)
            {
                return;
            }

            Log.Info($"memory saver: releasing idle page content after {minutes} min hidden");
            NavFrame.Content = null;
            NavFrame.BackStack.Clear();
            _initialPageLoaded = false;
            ReleaseBackdrop();
            WorkingSetTrimmer.TryTrim("内存回收(长时间隐藏)");
        };

        return timer;
    }

    private static void SetMonitorBackground(bool background)
    {
        try
        {
            HardwareSession.Current.Monitor.BackgroundMode = background;
        }
        catch
        {
        }
    }

    private void EnsurePageContent()
    {
        if (NavFrame.Content is not null)
        {
            return;
        }

        _initialPageLoaded = false;
        LoadInitialPage();
    }

    private void CreateTray()    {
        _tray.LeftClicked += () => Dispatch(ToggleFlyout);
        _tray.OpenRequested += () => Dispatch(ShowAndActivate);
        _tray.PanelRequested += () => Dispatch(ToggleFlyout);
        _tray.SettingsRequested += () => Dispatch(OpenSettings);
        _tray.ExitRequested += () => Dispatch(ExitFromTray);
        _tray.ModeRequested += mode => Dispatch(() => ApplyMode(mode));
        _tray.FanBoostToggleRequested += () => Dispatch(ToggleFanBoost);

        _tray.Show(App.Settings.ShowTrayIcon);
        _tray.ApplyTheme(SystemTheme.IsDark ? ElementTheme.Dark : ElementTheme.Light);

        ApplyWindowIcon();
    }

    public void ToggleFlyout()
    {
        _flyout ??= CreateFlyout();
        _flyout.Toggle();
    }

    public void ShowMiniPanel()
    {
        _flyout ??= CreateFlyout();
        _flyout.Show();
    }

    public void HideMiniPanel() => _flyout?.Hide();

    public void OnApiFanBoostChanged(bool enabled)
    {
        _lastFanBoost = enabled;
        _tray.UpdateState(_lastMode, enabled, HardwareSession.Current.Monitor.Current);
        _flyout?.RefreshState();
        App.EnsureOsd().PresentFanBoost(enabled);
    }

    public void OnApiPresetsChanged()
    {
        _flyout?.ReloadPresets();
        _flyout?.RefreshState();
    }

    public void ApplyExternalSettings()
    {
        TrySetBackdrop(App.Settings.Backdrop);
        ApplyTheme();
        _tray.Show(App.Settings.ShowTrayIcon);
        _flyout?.ApplyBackdrop(App.Settings.Backdrop);
        _flyout?.ApplyAutoHideSetting();
        _flyout?.RefreshControls();
    }

    public void RestoreHardware()
    {
        _ = Task.Run(() => RestoreHardwareStateAsync(HardwareSession.Current, isStartup: false));
    }

    public void OpenSettings()
    {
        ShowAndActivate();
        NavView.SelectedItem = NavView.SettingsItem;
    }

    private FlyoutWindow CreateFlyout()
    {
        var flyout = new FlyoutWindow();
        flyout.UpdateRequested += () =>
        {
            if (App.Updates?.State.Stage == UpdateStage.ReadyToInstall)
            {
                App.Updates.RestartToInstall();
                return;
            }
            ShowAndActivate();
            _ = ShowUpdateDialogAsync();
        };
        if (App.Updates is { } updates)
        {
            flyout.ApplyUpdateState(updates.State);
        }
        return flyout;
    }

    private static readonly SolidColorBrush ReadyPillBrush =
        new(Windows.UI.Color.FromArgb(0xFF, 0x10, 0x7C, 0x10));

    private static readonly SolidColorBrush ReadyPillForeground =
        new(Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));

    private bool _updateDialogOpen;

    private void SetPillAccentTheme()
    {
        UpdatePillSurface.ClearValue(Panel.BackgroundProperty);
        UpdatePillDot.ClearValue(Microsoft.UI.Xaml.Shapes.Shape.FillProperty);
        UpdatePillText.ClearValue(TextBlock.ForegroundProperty);
    }

    private void SetPillReadyTheme()
    {
        UpdatePillSurface.Background = ReadyPillBrush;
        UpdatePillDot.Fill = ReadyPillForeground;
        UpdatePillText.Foreground = ReadyPillForeground;
    }

    public void ApplyUpdateState(UpdateState state)
    {
        _flyout?.ApplyUpdateState(state);

        if (UpdatePill is null || UpdatePillText is null) return;

        switch (state.Stage)
        {
            case UpdateStage.Available when state.Info.HasUpdate:
                SetPillAccentTheme();
                UpdatePillText.Text = $"v{state.Info.LatestVersion} 可更新";
                ToolTipService.SetToolTip(UpdatePill, "发现新版本，点击查看更新说明或立即更新");
                UpdatePill.Visibility = Visibility.Visible;
                break;

            case UpdateStage.Downloading when state.Info.HasUpdate:
                SetPillAccentTheme();
                UpdatePillText.Text = $"下载 {state.Progress * 100:0}%";
                ToolTipService.SetToolTip(UpdatePill, $"正在后台下载 v{state.Info.LatestVersion}");
                UpdatePill.Visibility = Visibility.Visible;
                break;

            case UpdateStage.ReadyToInstall when state.Info.HasUpdate:
                SetPillReadyTheme();
                UpdatePillText.Text = $"v{state.Info.LatestVersion} 重启更新";
                ToolTipService.SetToolTip(UpdatePill, "新版本已下载就绪，点击重启完成更新");
                UpdatePill.Visibility = Visibility.Visible;
                break;

            case UpdateStage.Installing:
                SetPillReadyTheme();
                UpdatePillText.Text = "正在重启…";
                UpdatePill.Visibility = Visibility.Visible;
                break;

            default:
                UpdatePill.Visibility = Visibility.Collapsed;
                break;
        }
    }

    public void NotifyUpdateAvailable(UpdateInfo info, bool notify)
    {
        if (!notify || !App.Settings.ShowTrayIcon) return;
        _tray.ShowNotification("MechCtrl 有新版本", $"v{info.LatestVersion} 已发布，点击顶栏胶囊或迷你面板即可更新。");
    }

    public void NotifyUpdateReadyToInstall(UpdateInfo info, bool notify)
    {
        if (!notify || !App.Settings.ShowTrayIcon) return;
        _tray.ShowNotification("MechCtrl 更新已就绪", $"v{info.LatestVersion} 已在后台下载完成，点击胶囊即可重启更新。");
    }

    private async void OnUpdatePillClick(object sender, RoutedEventArgs e)
    {
        await ShowUpdateDialogAsync();
    }

    public async Task ShowUpdateDialogAsync()
    {
        if (_updateDialogOpen) return;
        var updates = App.Updates;
        if (updates is null) return;

        var state = updates.State;
        if (!state.Info.HasUpdate) return;
        if (state.Stage is UpdateStage.Downloading or UpdateStage.Installing) return;

        _updateDialogOpen = true;
        try
        {
            var ready = state.Stage == UpdateStage.ReadyToInstall;
            var notes = SummarizeReleaseNotes(state.Info.Notes);
            var body = $"当前版本 v{UpdateService.CurrentVersion()} → 最新版本 v{state.Info.LatestVersion}\n\n"
                     + (notes is null ? string.Empty : notes + "\n\n")
                     + (ready
                         ? "安装包已在后台下载并校验完成，点击「立即重启更新」即可完成升级。"
                         : "更新将下载安装包并自动重启 MechCtrl，硬件配置与预设不会丢失。");

            var dialog = new ContentDialog
            {
                Title = ready ? "更新已就绪" : "发现新版本",
                Content = new ScrollViewer
                {
                    MaxHeight = 360,
                    Content = new TextBlock
                    {
                        Text = body,
                        TextWrapping = TextWrapping.Wrap,
                    },
                },
                PrimaryButtonText = ready ? "立即重启更新" : "立即更新",
                SecondaryButtonText = ready ? null : "跳过此版本",
                CloseButtonText = "稍后",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot,
            };

            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Secondary && !ready)
            {
                updates.SkipVersion(state.Info.LatestVersion);
                return;
            }

            if (result != ContentDialogResult.Primary) return;

            var ok = await updates.StartManualUpdateAsync();
            if (!ok)
            {
                var errDialog = new ContentDialog
                {
                    Title = "更新失败",
                    Content = "下载或校验更新包失败，请检查网络或下载加速设置后重试。",
                    CloseButtonText = "知道了",
                    XamlRoot = Content.XamlRoot,
                };
                await errDialog.ShowAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"update dialog failed: {ex.Message}");
        }
        finally
        {
            _updateDialogOpen = false;
        }
    }

    private static string? SummarizeReleaseNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return null;

        var lines = notes.Replace("\r\n", "\n").Split('\n');
        var kept = new List<string>();
        var chars = 0;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("## 产物下载", StringComparison.Ordinal)
                || line.StartsWith("---", StringComparison.Ordinal))
            {
                break;
            }

            if (line.Length == 0 && kept.Count == 0) continue;

            kept.Add(line);
            chars += line.Length;
            if (chars > 600)
            {
                kept.Add("…");
                break;
            }
        }

        var text = string.Join("\n", kept).Trim();
        return text.Length == 0 ? null : text;
    }

    public void WarmUpFlyout()
    {
        if (_forceExit)
        {
            return;
        }

        try
        {
            _flyout ??= CreateFlyout();
            _flyout.MaybeWarmUp();
        }
        catch (Exception ex)
        {
            Log.Warn($"flyout warmup failed: {ex.Message}");
        }
    }

    private void ScheduleFlyoutWarmUp(int delayMs = 0)
    {
        if (Interlocked.CompareExchange(ref _flyoutWarmupState, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs);
                }

                for (var attempt = 0; attempt < 40; attempt++)
                {
                    if (HardwareSession.Current.IsAvailable)
                    {
                        break;
                    }

                    await Task.Delay(250);
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"flyout warmup wait failed: {ex.Message}");
            }

            _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                try
                {
                    WarmUpFlyout();
                }
                finally
                {
                    Interlocked.Exchange(ref _flyoutWarmupState, 2);
                }
            });
        });
    }

    public void RefreshFlyoutContent() => _flyout?.RefreshControls();

    public void ApplyAutoHideSetting() => _flyout?.ApplyAutoHideSetting();

    public void ApplyMemorySaverSetting()
    {
        if (_appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }
            || !_appWindow.IsVisible)
        {
            ScheduleIdleTrim();
        }
        else
        {
            CancelIdleTrim();
        }
    }

    public void ApplyBackdrop(string style)
    {        TrySetBackdrop(style);
        _flyout?.ApplyBackdrop(style);
        App.Osd?.ApplyBackdrop(style);
    }

    public void ApplyTheme()
    {
        ApplyCaptionButtonTheme(SystemTheme.IsDark);
        _tray.ApplyTheme(SystemTheme.IsDark ? ElementTheme.Dark : ElementTheme.Light);
        _flyout?.ApplyTheme();
    }

    private void ApplyCaptionButtonTheme(bool dark)
    {
        try
        {
            var titleBar = _appWindow.TitleBar;

            var foreground = dark
                ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
                : Windows.UI.Color.FromArgb(255, 0, 0, 0);

            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = dark
                ? Windows.UI.Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)
                : Windows.UI.Color.FromArgb(0x99, 0x00, 0x00, 0x00);
            titleBar.ForegroundColor = foreground;

            titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            titleBar.ButtonHoverBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(24, 255, 255, 255)
                : Windows.UI.Color.FromArgb(24, 0, 0, 0);
            titleBar.ButtonPressedBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(32, 255, 255, 255)
                : Windows.UI.Color.FromArgb(32, 0, 0, 0);
        }
        catch (Exception ex)
        {
            Log.Warn($"caption button theme failed: {ex.Message}");
        }
    }

    private void TrySetBackdrop(string style)
    {
        try
        {
            SystemBackdrop = BackdropFactory.Create(style);
            RootGrid.Background = BackdropFactory.IsSolid(style)
                ? (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"]
                : new SolidColorBrush(Colors.Transparent);
        }
        catch (Exception ex)
        {
            Log.Warn($"backdrop failed: {ex.Message}");
        }
    }

    private void ReleaseBackdrop()
    {
        if (SystemBackdrop is null)
        {
            return;
        }

        try
        {
            SystemBackdrop = null;
            RootGrid.Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
        }
        catch (Exception ex)
        {
            Log.Warn($"release backdrop failed: {ex.Message}");
        }
    }

    public void ApplyMode(PowerMode mode)
    {
        var session = HardwareSession.Current;
        if (!session.IsAvailable)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var result = session.Orchestrator.ApplyMode(mode);

                Dispatch(() =>
                {
                    UpdateModeBadge(mode);
                    _tray.UpdateState(mode, _lastFanBoost, session.Monitor.Current);
                    _flyout?.RefreshState();
                    session.NotifyTurboChanged(session.CpuFrequency.GetTurboBoost() == true);
                });

                Log.Info($"apply mode {mode}: ec={result.EcOk} turbo={result.TurboOk} {result.Detail}");
            }
            catch (Exception ex)
            {
                Log.Error(ex, $"apply mode {mode} failed");
                Dispatch(() =>
                {
                    _tray.UpdateState(_lastMode, _lastFanBoost, session.Monitor.Current);
                    App.EnsureOsd().PresentText("\uE783", "模式切换失败");
                });
            }
        });
    }

    public void ToggleFanBoost()
    {
        HardwareSession session;
        try
        {
            session = HardwareSession.Current;
            if (!session.IsAvailable)
            {
                Dispatch(() => _tray.UpdateState(_lastMode, _lastFanBoost, null));
                return;
            }

            if (session.Flags is { } flags && !flags.FanBoost)
            {
                Dispatch(() =>
                {
                    _tray.UpdateState(_lastMode, _lastFanBoost, session.Monitor.Current);
                    App.EnsureOsd().PresentText("\uE783", "此机型不支持风扇强冷");
                });
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"fan boost availability check failed: {ex.Message}");
            Dispatch(() => _tray.UpdateState(_lastMode, _lastFanBoost, null));
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var enable = (session.Ec.Read(EcRegisters.FanBoostClamp) & EcMasks.FanBoostClampBit) == 0;
                session.Ec.ModifyMask(EcRegisters.FanBoostClamp, EcMasks.FanBoostClampBit, enable);

                Dispatch(() =>
                {
                    _lastFanBoost = enable;
                    _tray.UpdateState(_lastMode, enable, session.Monitor.Current);
                    _flyout?.RefreshState();
                    App.EnsureOsd().PresentFanBoost(enable);
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "toggle fan boost failed");
                Dispatch(() =>
                {
                    _tray.UpdateState(_lastMode, _lastFanBoost, null);
                    App.EnsureOsd().PresentText("\uE783", "风扇强冷切换失败");
                });
            }
        });
    }

    private void OnSnapshot(LiveSnapshot snapshot)
    {
        if (snapshot.RawModeByte == 0 && snapshot.CustomMode == 0)
        {
            return;
        }

        _lastFanBoost = snapshot.FanBoost;
        _tray.UpdateState(_lastMode, snapshot.FanBoost, snapshot);
    }

    private void OnModeChanged(PowerMode mode)
    {
        UpdateModeBadge(mode);
        _tray.UpdateState(mode, _lastFanBoost, HardwareSession.Current.Monitor.Current);
        _flyout?.RefreshState();
        App.EnsureOsd().PresentMode(mode);
    }

    private void UpdateModeBadge(PowerMode mode)
    {
        _lastMode = mode;

        if (ModeSegmented is not null)
        {
            var index = mode switch
            {
                PowerMode.Office => 0,
                PowerMode.Balance => 1,
                PowerMode.Turbo => 2,
                _ => 3,
            };

            if (ModeSegmented.SelectedIndex != index)
            {
                _suppressModeSegment = true;
                ModeSegmented.SelectedIndex = index;
                _suppressModeSegment = false;
            }
        }
    }

    private bool _suppressModeSegment;

    private void OnModeSegmentedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressModeSegment)
        {
            return;
        }

        if (ModeSegmented?.SelectedItem is not CommunityToolkit.WinUI.Controls.SegmentedItem item
            || item.Tag is not string tag
            || !byte.TryParse(tag, out var value))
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

        if (mode == _lastMode)
        {
            return;
        }

        ApplyMode(mode);
    }

    private object? FindMenuItem(string tag)
    {
        foreach (var item in NavView.MenuItems)
        {
            if (item is NavigationViewItem nvi && nvi.Tag as string == tag)
            {
                return nvi;
            }
        }

        return null;
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            Navigate(typeof(SettingsPage));
            App.Settings.LastPage = "settings";
            App.SaveSettings();
            return;
        }

        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        NavigateTo(tag);
        App.Settings.LastPage = tag;
        App.SaveSettings();
    }

    private void NavigateTo(string tag)
    {
        var type = tag switch
        {
            "performance" => typeof(PerformancePage),
            "peripherals" => typeof(PeripheralsPage),
            "debug" => typeof(DebugPage),
            "about" => typeof(AboutPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(OverviewPage),
        };

        Navigate(type);
    }

    private void Navigate(Type pageType)
    {
        if (NavFrame.Content is not null && NavFrame.CurrentSourcePageType == pageType)
        {
            return;
        }

        NavFrame.Navigate(pageType, null, new EntranceNavigationTransitionInfo());
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_forceExit)
        {
            return;
        }

        args.Cancel = true;

        if (!App.Settings.CloseToTray || !App.Settings.ShowTrayIcon)
        {
            _ = DispatcherQueue.TryEnqueue(ExitFromTray);
            return;
        }

        HideToTray();
    }

    private void ExitFromTray()
    {
        if (_forceExit)
        {
            return;
        }

        _forceExit = true;

        UnregisterGlobalHotkeys();
        UnregisterPowerNotifications();
        App.StopApi();

        try
        {
            _flyout?.CloseFlyout();
        }
        catch (Exception ex)
        {
            Log.Warn($"close flyout failed: {ex.Message}");
        }
        _flyout = null;

        try
        {
            App.Osd?.CloseOverlay();
        }
        catch (Exception ex)
        {
            Log.Warn($"close osd failed: {ex.Message}");
        }

        _tray.Dispose();

        try
        {
            HardwareSession.Current.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"dispose hardware session failed: {ex.Message}");
        }

        SettingsStore.FlushNow();
        Log.Flush();

        Environment.Exit(0);
    }

    public void UpdateTray()
    {
        _tray.Show(App.Settings.ShowTrayIcon);
    }

    public void OnDisplaySettingsChanged()
    {
        Dispatch(() => _flyout?.RefreshForDisplayChange());
    }

    private IntPtr _powerNotifyHandle;
    private SUBCLASSPROC? _powerSubclassProc;

    private const int HotkeyOffice = 0x4D01;
    private const int HotkeyBalance = 0x4D02;
    private const int HotkeyTurbo = 0x4D03;
    private const int HotkeyFanBoost = 0x4D04;
    private const int HotkeyBacklight = 0x4D05;

    private void RegisterGlobalHotkeys()
    {
        const uint modifiers = 0x0001 | 0x0002 | 0x4000;

        TryRegisterHotkey(HotkeyOffice, "Ctrl+Alt+1 省电", modifiers, 0x31);
        TryRegisterHotkey(HotkeyBalance, "Ctrl+Alt+2 均衡", modifiers, 0x32);
        TryRegisterHotkey(HotkeyTurbo, "Ctrl+Alt+3 性能", modifiers, 0x33);
        TryRegisterHotkey(HotkeyFanBoost, "Ctrl+Alt+F 强冷", modifiers, 0x46);
        TryRegisterHotkey(HotkeyBacklight, "Ctrl+Alt+K 键盘灯", modifiers, 0x4B);
    }

    private void TryRegisterHotkey(int id, string name, uint modifiers, uint vk)
    {
        try
        {
            if (RegisterHotKey(_hwnd, id, modifiers, vk))
            {
                Log.Info($"hotkey registered: {name} (mods=0x{modifiers:X}, vk=0x{vk:X2})");
            }
            else
            {
                Log.Warn($"hotkey registration failed: {name} (win32={System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"hotkey registration failed: {name}: {ex.Message}");
        }
    }

    private void UnregisterGlobalHotkeys()
    {
        try
        {
            _ = UnregisterHotKey(_hwnd, HotkeyOffice);
            _ = UnregisterHotKey(_hwnd, HotkeyBalance);
            _ = UnregisterHotKey(_hwnd, HotkeyTurbo);
            _ = UnregisterHotKey(_hwnd, HotkeyFanBoost);
            _ = UnregisterHotKey(_hwnd, HotkeyBacklight);
        }
        catch
        {
        }
    }

    private void HandleHotkey(int id)
    {
        switch (id)
        {
            case HotkeyOffice:
                ApplyMode(PowerMode.Office);
                break;
            case HotkeyBalance:
                ApplyMode(PowerMode.Balance);
                break;
            case HotkeyTurbo:
                ApplyMode(PowerMode.Turbo);
                break;
            case HotkeyFanBoost:
                ToggleFanBoost();
                break;
            case HotkeyBacklight:
                ToggleBacklight();
                break;
        }
    }

    private void ToggleBacklight()
    {
        var session = HardwareSession.Current;
        if (!session.IsAvailable)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var state = session.Backlight.Read();
                var enable = !state.Enabled;
                var settings = App.Settings;
                var level = settings.BacklightLevel is > 0 ? settings.BacklightLevel : 2;

                session.Backlight.Apply(
                    enable,
                    level,
                    settings.BacklightRed,
                    settings.BacklightGreen,
                    settings.BacklightBlue);

                Dispatch(() =>
                {
                    settings.BacklightEnabled = enable;
                    App.SaveSettings();
                    App.EnsureOsd().PresentText("\uE7EA", enable ? "键盘灯 开" : "键盘灯 关");
                    _flyout?.RefreshState();
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "hotkey backlight toggle failed");
            }
        });
    }

    private void RegisterPowerNotifications()
    {
        try
        {
            _powerSubclassProc = PowerSubclassProc;
            _ = SetWindowSubclass(_hwnd, _powerSubclassProc, 2, IntPtr.Zero);
            _powerNotifyHandle = RegisterSuspendResumeNotification(_hwnd, 0);
            Log.Info($"power notifications registered: handle={_powerNotifyHandle}");
        }
        catch (Exception ex)
        {
            Log.Warn($"register power notifications failed: {ex.Message}");
        }
    }

    private void UnregisterPowerNotifications()
    {
        try
        {
            if (_powerNotifyHandle != IntPtr.Zero)
            {
                UnregisterSuspendResumeNotification(_powerNotifyHandle);
                _powerNotifyHandle = IntPtr.Zero;
            }

            if (_powerSubclassProc is not null)
            {
                RemoveWindowSubclass(_hwnd, _powerSubclassProc, 2);
                _powerSubclassProc = null;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"unregister power notifications failed: {ex.Message}");
        }
    }

    private IntPtr PowerSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint id, IntPtr data)
    {
        const uint WmPowerBroadcast = 0x0218;
        const uint WmHotkey = 0x0312;
        const int PbtApmResumeAutomatic = 0x0012;
        const int PbtApmResumeSuspend = 0x0007;

        if (msg == WmHotkey)
        {
            HandleHotkey(wParam.ToInt32());
        }
        else if (msg == WmPowerBroadcast)
        {
            var pbt = wParam.ToInt32();
            if (pbt is PbtApmResumeAutomatic or PbtApmResumeSuspend)
            {
                Log.Info($"WM_POWERBROADCAST resume received: 0x{pbt:X4}");
                OnSystemPowerResume();
            }
        }

        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private delegate IntPtr SUBCLASSPROC(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint id, IntPtr data);

    [System.Runtime.InteropServices.DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, uint uIdSubclass, IntPtr dwRefData);

    [System.Runtime.InteropServices.DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, uint uIdSubclass);

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterSuspendResumeNotification(IntPtr hRecipient, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool UnregisterSuspendResumeNotification(IntPtr handle);
}
