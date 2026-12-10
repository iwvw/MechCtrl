using MechCtrl.EcProbe.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace MechCtrl.EcProbe.Flyout;

public sealed partial class FlyoutWindow : Window
{
    private const int MinHeightDip = 140;
    private const int MarginRight = 12;
    private const int MarginBottom = 12;
    private const int HeightSlackDip = 1;

    private const int ShowDurationMs = 260;
    private const int HideDurationMs = 220;
    private const int ResizeDurationMs = 240;
    private const int SnapBackDurationMs = 160;
    private const double DragDismissThresholdRatio = 0.28;

    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly WindowSlider _slider;

    private bool _wantVisible;
    private bool _windowShown;
    private RectInt32 _targetRect;
    private int _widthDip = 380;
    private int _heightDip = 200;
    private double _contentHeightDip;
    private bool _closing;

    private int _showGeneration;
    private EventHandler<object>? _pendingFirstFrame;
    private DispatcherQueueTimer? _firstFrameFallback;

    public event Action? UpdateRequested;

    public FlyoutWindow()
    {
        InitializeComponent();

        _hwnd = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(
            Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd));

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        _appWindow.SetPresenter(presenter);
        _appWindow.IsShownInSwitchers = false;

        WindowChrome.SetToolWindow(_hwnd);
        WindowChrome.SetRoundCorner(_hwnd);
        WindowChrome.RemoveNonClientFrame(_hwnd);

        TrySetBackdrop();

        _targetRect = DpiLayout.ComputeBottomRight(_appWindow, _widthDip, _heightDip, MarginRight, MarginBottom);
        _appWindow.MoveAndResize(_targetRect);
        _appWindow.Hide();

        _slider = new WindowSlider(_hwnd, DispatcherQueue);

        Panel.CollapseRequested += Hide;
        Panel.OpenRequested += () =>
        {
            Hide();
            App.Main?.ShowAndActivate();
        };
        Panel.UpdateRequested += () =>
        {
            Hide();
            UpdateRequested?.Invoke();
        };
        Panel.LayoutHeightChanged += OnLayoutHeightChanged;
        Panel.PointerEntered += (_, _) => RestartAutoHideTimer();
        Panel.PointerMoved += (_, _) => RestartAutoHideTimer();
        Panel.PointerPressed += (_, _) => RestartAutoHideTimer();
        Panel.GotFocus += (_, _) => RestartAutoHideTimer();
        Panel.DragGestureStarted += OnDragStarted;
        Panel.DragGestureMoved += OnDragMoved;
        Panel.DragGestureEnded += OnDragEnded;
        Panel.Loaded += OnPanelLoadedForDisplay;
    }

    private bool _displayHooked;
    private uint _lastDpi;

    private void OnPanelLoadedForDisplay(object sender, RoutedEventArgs e)
    {
        if (_displayHooked || Panel.XamlRoot is null)
        {
            return;
        }

        _displayHooked = true;
        _lastDpi = WindowChrome.GetDpiForWindowSafe(_hwnd);
        Panel.XamlRoot.Changed += OnXamlRootChanged;
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (_closing)
        {
            return;
        }

        var dpi = WindowChrome.GetDpiForWindowSafe(_hwnd);
        if (dpi == _lastDpi)
        {
            return;
        }

        _lastDpi = dpi;
        RefreshForDisplayChange();
    }

    public void RefreshForDisplayChange()
    {
        if (_closing)
        {
            return;
        }

        Panel.UpdateLayout();

        var measured = Panel.MeasureContent();
        if (measured > 0)
        {
            _contentHeightDip = measured;
            _heightDip = HeightFromContent(measured);
        }

        _targetRect = ComputeTargetRect();

        CancelPendingFirstFrame();
        _slider.Cancel();
        _appWindow.MoveAndResize(_targetRect);

        if (_windowShown)
        {
            WindowChrome.PlaceBelowTaskbar(_hwnd);
        }
    }

    private bool _dragging;
    private RectInt32 _dragStartRect;
    private int _dragStartCursorY;
    private bool _hasAnchor;
    private int _anchorX;
    private int _anchorY;

    private void CaptureAnchor()
    {
        if (WindowChrome.GetCursorPos(out var point))
        {
            _hasAnchor = true;
            _anchorX = point.X;
            _anchorY = point.Y;
        }
    }

    private RectInt32 ComputeTargetRect()
    {
        return _hasAnchor
            ? DpiLayout.ComputeBottomRight(
                _appWindow, _anchorX, _anchorY, _widthDip, _heightDip, MarginRight, MarginBottom)
            : DpiLayout.ComputeBottomRight(
                _appWindow, _widthDip, _heightDip, MarginRight, MarginBottom);
    }

    private void OnDragStarted()
    {
        if (!_windowShown)
        {
            return;
        }

        CancelPendingFirstFrame();
        _slider.Cancel();
        _dragging = true;
        _dragStartRect = WindowChrome.GetCurrentRect(_hwnd);
        WindowChrome.GetCursorPos(out var point);
        _dragStartCursorY = point.Y;
        WindowChrome.PlaceBelowTaskbar(_hwnd);
    }

    private void OnDragMoved()
    {
        if (!_dragging)
        {
            return;
        }

        WindowChrome.GetCursorPos(out var point);
        var dy = point.Y - _dragStartCursorY;
        var y = Math.Max(_dragStartRect.Y, _dragStartRect.Y + dy);

        _appWindow.Move(new PointInt32(_dragStartRect.X, y));
    }

    private void OnDragEnded()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;

        WindowChrome.GetCursorPos(out var point);
        var dy = point.Y - _dragStartCursorY;

        if (dy >= _dragStartRect.Height * DragDismissThresholdRatio)
        {
            DismissFromDrag();
        }
        else
        {
            SnapBackFromDrag();
        }
    }

    private void DismissFromDrag()
    {
        _wantVisible = false;
        _dragging = false;

        var target = ComputeTargetRect();
        var from = WindowChrome.GetCurrentRect(_hwnd);

        // 不把窗口瞬移回 target：直接从松手时的真实位置 from 向下滑出，
        // 避免在动画起步前闪回顶部。隐藏后的归位由 OnHiddenSettled 负责。
        BeginHideAnimation(target, from);
    }

    private void SnapBackFromDrag()
    {
        _wantVisible = true;
        _targetRect = ComputeTargetRect();
        _slider.Animate(_targetRect, AnimationSettings.Scale(SnapBackDurationMs), false, OnShownSettled);
    }

    private DispatcherQueueTimer? _autoHideTimer;
    private int _autoHideArmedMs;

    private void RestartAutoHideTimer()
    {
        if (_closing || !_wantVisible)
        {
            return;
        }

        var ms = App.Settings.MiniPanelAutoHideMs;

        if (ms <= 0)
        {
            _autoHideTimer?.Stop();
            _autoHideArmedMs = 0;
            return;
        }

        _autoHideTimer ??= CreateAutoHideTimer();

        if (_autoHideArmedMs != ms)
        {
            _autoHideArmedMs = ms;
        }

        _autoHideTimer.Stop();
        _autoHideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(ms, 1000, 600_000));
        _autoHideTimer.Start();
    }

    private DispatcherQueueTimer CreateAutoHideTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.IsRepeating = false;

        timer.Tick += (_, _) =>
        {
            timer.Stop();

            if (!_wantVisible || _closing)
            {
                return;
            }

            if (IsCursorOverPanel() || IsFocusInsidePanel())
            {
                RestartAutoHideTimer();
                return;
            }

            Hide();
        };

        return timer;
    }

    private bool IsCursorOverPanel()
    {
        if (!WindowChrome.GetCursorPos(out var cursor))
        {
            return false;
        }

        var position = _appWindow.Position;
        var size = _appWindow.Size;
        return cursor.X >= position.X && cursor.X < position.X + size.Width
            && cursor.Y >= position.Y && cursor.Y < position.Y + size.Height;
    }

    private bool IsFocusInsidePanel()
    {
        var focused = FocusManager.GetFocusedElement(Panel.XamlRoot) as DependencyObject;
        for (var node = focused; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, Panel))
            {
                return true;
            }
        }

        return false;
    }

    public void ApplyAutoHideSetting() => RestartAutoHideTimer();

    private void StopAutoHideTimer() => _autoHideTimer?.Stop();

    private static int HeightFromContent(double contentDip) =>
        (int)Math.Ceiling(Math.Max(contentDip, MinHeightDip)) + HeightSlackDip;

    private void OnLayoutHeightChanged(double heightDip)
    {
        if (heightDip <= 0)
        {
            return;
        }

        _contentHeightDip = heightDip;

        if (!_windowShown)
        {
            _heightDip = HeightFromContent(heightDip);
            return;
        }

        ApplyContentSize(heightDip);
    }

    public void Toggle()
    {
        _wantVisible = !_wantVisible;

        if (_wantVisible)
        {
            CaptureAnchor();
        }

        ApplyIntent();
    }

    public void Show()
    {
        _wantVisible = true;
        CaptureAnchor();
        ApplyIntent();
    }

    public void Hide()
    {
        _wantVisible = false;
        ApplyIntent();
    }

    private void ApplyIntent()
    {
        if (_closing)
        {
            return;
        }

        if (_wantVisible)
        {
            if (_windowShown)
            {
                AnimateToShown();
            }
            else
            {
                ShowFromHidden();
            }
        }
        else if (_windowShown)
        {
            AnimateToHidden();
        }
    }

    private void ShowFromHidden()
    {
        WorkingSetTrimmer.BeginActivity("Flyout");

        // 滑入期间暂不启动实时遥测渲染与硬件刷新，避免后台回调在动画中途抢占 UI 线程。
        Panel.SetActive(false);
        Panel.SetWindowSettled(false);
        Panel.ResetInteractionState();

        _targetRect = ComputeTargetRect();

        var needsMeasure = _contentHeightDip <= 0;

        _appWindow.MoveAndResize(SlideMath.Hidden(_targetRect, SlideDirection.BottomUp));
        _appWindow.Show();
        _windowShown = true;

        if (WindowChrome.GetForegroundWindow() != _hwnd)
        {
            WindowChrome.BringToForeground(_hwnd);
        }

        WindowChrome.PlaceBelowTaskbar(_hwnd);

        Panel.SetWindowSettled(true);

        if (needsMeasure)
        {
            Panel.ApplySettings();
            Panel.UpdateLayout();

            var measured = Panel.MeasureContent();
            if (measured > 0)
            {
                _contentHeightDip = measured;
                _heightDip = HeightFromContent(measured);
                _targetRect = ComputeTargetRect();
                _appWindow.MoveAndResize(SlideMath.Hidden(_targetRect, SlideDirection.BottomUp));
            }
        }

        // 等 XAML/DWM 提交完首帧再起表滑入，吸收冷启动/长闲置后的首帧唤醒延迟。
        StartSlideAfterFirstFrame();
        RestartAutoHideTimer();
    }

    private void StartSlideAfterFirstFrame()
    {
        CancelPendingFirstFrame();
        var gen = ++_showGeneration;

        void BeginSlide()
        {
            if (gen != _showGeneration || _closing || !_wantVisible || !_windowShown)
            {
                return;
            }

            CancelPendingFirstFrame();
            WindowChrome.PlaceBelowTaskbar(_hwnd);
            _slider.Animate(_targetRect, AnimationSettings.Scale(ShowDurationMs), false, OnShownSettled);
        }

        _pendingFirstFrame = (_, _) => BeginSlide();
        CompositionTarget.Rendering += _pendingFirstFrame;

        _firstFrameFallback ??= CreateFirstFrameFallback();
        _firstFrameFallback.Stop();
        _firstFrameFallback.Interval = TimeSpan.FromMilliseconds(120);
        _firstFrameFallback.Start();
    }

    private DispatcherQueueTimer CreateFirstFrameFallback()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_pendingFirstFrame is null)
            {
                return;
            }

            if (_closing || !_wantVisible || !_windowShown)
            {
                CancelPendingFirstFrame();
                return;
            }

            CancelPendingFirstFrame();
            WindowChrome.PlaceBelowTaskbar(_hwnd);
            _slider.Animate(_targetRect, AnimationSettings.Scale(ShowDurationMs), false, OnShownSettled);
        };
        return timer;
    }

    private void CancelPendingFirstFrame()
    {
        _showGeneration++;
        if (_pendingFirstFrame is not null)
        {
            CompositionTarget.Rendering -= _pendingFirstFrame;
            _pendingFirstFrame = null;
        }

        _firstFrameFallback?.Stop();
    }

    private void PrepareContent()
    {
        if (!_windowShown || !_wantVisible || _closing)
        {
            return;
        }

        Panel.SetActive(true);
        Panel.ApplySettings();
        Panel.RefreshState();
        Panel.UpdateLayout();

        var measured = Panel.MeasureContent();
        if (measured > 0)
        {
            _contentHeightDip = measured;
        }

        if (_contentHeightDip <= 0)
        {
            return;
        }

        var height = HeightFromContent(_contentHeightDip);

        if (Math.Abs(height - _heightDip) >= 2 && !_slider.IsRunning)
        {
            ApplyContentSize(_contentHeightDip);
        }
    }

    private void AnimateToShown()
    {
        CancelPendingFirstFrame();
        WorkingSetTrimmer.BeginActivity("Flyout");

        if (!_windowShown)
        {
            ShowFromHidden();
            return;
        }

        Panel.SetWindowSettled(true);
        WindowChrome.PlaceBelowTaskbar(_hwnd);

        _targetRect = ComputeTargetRect();

        _slider.Animate(_targetRect, AnimationSettings.Scale(ShowDurationMs), false, OnShownSettled);
        RestartAutoHideTimer();
    }

    private void OnShownSettled()
    {
        if (!_wantVisible || !_windowShown)
        {
            return;
        }

        PrepareContent();
    }

    private void AnimateToHidden()
    {
        BeginHideAnimation(ComputeTargetRect());
    }

    private void BeginHideAnimation(RectInt32 targetRect, RectInt32? from = null)
    {
        CancelPendingFirstFrame();
        Panel.SetActive(false);
        Panel.SetWindowSettled(false);
        StopAutoHideTimer();
        _targetRect = targetRect;

        WindowChrome.PlaceBelowTaskbar(_hwnd);

        var hidden = SlideMath.Hidden(_targetRect, SlideDirection.BottomUp);
        _slider.Animate(hidden, AnimationSettings.Scale(HideDurationMs), true, OnHiddenSettled, from);
    }

    private void OnHiddenSettled()
    {
        _appWindow.Hide();
        _windowShown = false;
        _appWindow.MoveAndResize(_targetRect);

        if (_wantVisible)
        {
            _wantVisible = false;
        }

        WorkingSetTrimmer.EndActivity("Flyout");
    }

    private void ApplyContentSize(double contentHeightDip)
    {
        if (!_windowShown || contentHeightDip <= 0)
        {
            return;
        }

        var height = HeightFromContent(contentHeightDip);

        if (height == _heightDip)
        {
            return;
        }

        _heightDip = height;

        _targetRect = ComputeTargetRect();

        if (_wantVisible)
        {
            _slider.Animate(_targetRect, AnimationSettings.Scale(ResizeDurationMs), false, null);
        }
    }

    public void WarmUp()
    {
        if (_windowShown || _closing)
        {
            return;
        }

        try
        {
            var offscreen = _targetRect;
            offscreen.X = -32000;
            offscreen.Y = -32000;

            var foreground = WindowChrome.GetForegroundWindow();

            _appWindow.MoveAndResize(offscreen);
            _appWindow.Show(false);

            if (foreground != IntPtr.Zero && WindowChrome.GetForegroundWindow() == _hwnd)
            {
                WindowChrome.BringToForeground(foreground);
            }

            Panel.SetActive(true);
            Panel.ApplySettings();
            Panel.RefreshState();
            Panel.UpdateLayout();

            var measured = Panel.MeasureContent();
            if (measured > 0)
            {
                _contentHeightDip = measured;
                _heightDip = HeightFromContent(measured);
            }

            _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (_windowShown || _closing)
                {
                    return;
                }

                _appWindow.Hide();
                _appWindow.MoveAndResize(_targetRect);
                Panel.SetActive(false);
                WorkingSetTrimmer.EndActivity("Flyout");
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"flyout warm up failed: {ex.Message}");
        }
    }

    public void MaybeWarmUp()
    {
        if (_closing || _windowShown)
        {
            return;
        }

        WarmUp();
    }

    public void RefreshState() => Panel.RefreshState();

    public void ReloadPresets() => Panel.ReloadPresets();

    public void RefreshControls()
    {
        Panel.ApplySettings();
        Panel.RefreshState();
        Panel.UpdateLayout();

        var measured = Panel.MeasureContent();
        if (measured > 0 && _windowShown)
        {
            ApplyContentSize(measured);
        }
    }

    public bool IsVisible => _windowShown;

    public void ApplyUpdateState(UpdateState state) => Panel.ApplyUpdateState(state);

    public void CloseFlyout()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        CancelPendingFirstFrame();
        _firstFrameFallback = null;

        StopAutoHideTimer();
        _autoHideTimer = null;

        if (_displayHooked && Panel.XamlRoot is not null)
        {
            Panel.XamlRoot.Changed -= OnXamlRootChanged;
        }

        Panel.Loaded -= OnPanelLoadedForDisplay;
        _displayHooked = false;

        _slider.Dispose();
        Panel.Detach();
        _appWindow.Destroy();
    }

    private void TrySetBackdrop()
    {
        try
        {
            SystemBackdrop = BackdropFactory.Create(App.Settings.Backdrop);
        }
        catch (Exception ex)
        {
            Log.Warn($"flyout backdrop failed: {ex.Message}");
            SystemBackdrop = null;
        }

        Panel.SetCardBackground(SystemBackdrop is null);
    }

    public void ApplyBackdrop(string style)
    {
        if (_closing)
        {
            return;
        }

        TrySetBackdrop();
    }

    public void ApplyTheme()
    {
        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = SystemTheme.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        }

        Panel.SetCardBackground(SystemBackdrop is null);
    }
}
