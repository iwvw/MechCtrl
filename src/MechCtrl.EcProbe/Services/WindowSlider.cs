using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Windows.Graphics;

namespace MechCtrl.EcProbe.Services;

internal enum SlideDirection
{
    BottomUp,
    TopDown,
    RightToLeft,
    LeftToRight,
}

internal static class SlideMath
{
    public const int Overshoot = 20;

    public static RectInt32 Hidden(RectInt32 target, SlideDirection direction) => direction switch
    {
        SlideDirection.BottomUp => new RectInt32(
            target.X, target.Y + target.Height + Overshoot, target.Width, target.Height),
        SlideDirection.TopDown => new RectInt32(
            target.X, target.Y - target.Height - Overshoot, target.Width, target.Height),
        SlideDirection.RightToLeft => new RectInt32(
            target.X + target.Width + Overshoot, target.Y, target.Width, target.Height),
        _ => new RectInt32(target.X - target.Width - Overshoot, target.Y, target.Width, target.Height),
    };

    public static double EaseOutCubic(double t)
    {
        var inv = 1 - t;
        return 1 - inv * inv * inv;
    }

    public static double EaseInQuad(double t) => t * t;
}

internal sealed class WindowSlider : IDisposable
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZorder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZorder = 0x0200;
    private const uint SwpAsyncWindowPos = 0x4000;

    private const int MaxFrameRate = 120;
    private const double FrameIntervalMs = 1000.0 / MaxFrameRate;
    private const int MinDurationMs = 140;

    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue _dispatcher;
    private readonly object _gate = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _worker;

    private RectInt32 _to;
    private int _durationMs;
    private bool _easeIn;
    private Action? _onCompleted;
    private RectInt32? _fromOverride;
    private int _generation;
    private int _disposeState;
    private volatile bool _hasRequest;
    private volatile bool _disposed;

    private static int _timerResRaised;

    public WindowSlider(IntPtr hwnd, DispatcherQueue dispatcher)
    {
        _hwnd = hwnd;
        _dispatcher = dispatcher;
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
            Name = "MechCtrl.Slide",
        };
        _worker.Start();
    }

    public bool IsRunning => _hasRequest;

    public void Animate(RectInt32 to, int durationMs, bool easeIn, Action? onCompleted, RectInt32? from = null)
    {
        lock (_gate)
        {
            _generation++;
            _to = to;
            _durationMs = durationMs <= 0 ? 0 : Math.Max(MinDurationMs, durationMs);
            _easeIn = easeIn;
            _onCompleted = onCompleted;
            _fromOverride = from;
            _hasRequest = true;
        }

        _signal.Set();
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _generation++;
            _hasRequest = false;
            _onCompleted = null;
            _fromOverride = null;
        }

        _signal.Set();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) == 1)
        {
            return;
        }

        lock (_gate)
        {
            _generation++;
            _hasRequest = false;
            _onCompleted = null;
            _fromOverride = null;
        }

        _disposed = true;
        _signal.Set();

        if (_worker.Join(500))
        {
            _signal.Dispose();
        }
    }

    private void WorkerLoop()
    {
        try
        {
            while (!_disposed)
            {
                if (!_hasRequest)
                {
                    _signal.WaitOne(250);
                    continue;
                }

                RectInt32 to;
                int durationMs;
                int generation;
                bool easeIn;
                Action? onCompleted;
                RectInt32? fromOverride;

                lock (_gate)
                {
                    if (!_hasRequest || _disposed)
                    {
                        continue;
                    }

                    to = _to;
                    durationMs = _durationMs;
                    easeIn = _easeIn;
                    generation = _generation;
                    onCompleted = _onCompleted;
                    fromOverride = _fromOverride;
                }

                var finished = RunAnimation(generation, to, durationMs, easeIn, fromOverride);

                if (!finished)
                {
                    _signal.Reset();
                    continue;
                }

                lock (_gate)
                {
                    if (generation != _generation)
                    {
                        continue;
                    }

                    _hasRequest = false;
                    _onCompleted = null;
                    _fromOverride = null;
                }

                if (onCompleted is not null)
                {
                    _ = _dispatcher.TryEnqueue(() => onCompleted());
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"slide worker stopped: {ex.Message}");
        }
    }

    private bool RunAnimation(int generation, RectInt32 to, int durationMs, bool easeIn, RectInt32? fromOverride)
    {
        var from = fromOverride ?? WindowChrome.GetCurrentRect(_hwnd);
        if (from.Width <= 0 || from.Height <= 0)
        {
            from = to;
        }

        double dx = to.X - from.X;
        double dy = to.Y - from.Y;
        double dw = to.Width - from.Width;
        double dh = to.Height - from.Height;

        var sizeFixed = dw == 0 && dh == 0;

        if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1 && Math.Abs(dw) < 1 && Math.Abs(dh) < 1)
        {
            ApplyFrame(to, true, sizeFixed);
            return true;
        }

        if (durationMs <= 0)
        {
            ApplyFrame(to, true, sizeFixed);
            return true;
        }

        var vertical = Math.Abs(dy) >= Math.Abs(dx);
        var reference = vertical
            ? to.Height + SlideMath.Overshoot
            : to.Width + SlideMath.Overshoot;

        var distance = vertical ? Math.Abs(dy) : Math.Abs(dx);
        var ratio = reference > 0 ? Math.Min(1.0, distance / reference) : 1.0;
        var effective = Math.Clamp((int)Math.Round(durationMs * ratio), MinDurationMs, durationMs);

        EnsureTimerResolution();

        var clock = Stopwatch.StartNew();
        var frame = 0;

        while (true)
        {
            lock (_gate)
            {
                if (generation != _generation || _disposed)
                {
                    return false;
                }
            }

            var elapsed = clock.Elapsed.TotalMilliseconds;
            var progress = elapsed / effective;

            if (progress >= 1.0)
            {
                ApplyFrame(to, true, sizeFixed);
                return true;
            }

            var eased = easeIn ? SlideMath.EaseInQuad(progress) : SlideMath.EaseOutCubic(progress);

            var rect = new RectInt32(
                (int)Math.Round(from.X + dx * eased),
                (int)Math.Round(from.Y + dy * eased),
                (int)Math.Round(from.Width + dw * eased),
                (int)Math.Round(from.Height + dh * eased));

            ApplyFrame(rect, true, sizeFixed);

            frame++;
            var nextDeadline = Math.Min(effective, frame * FrameIntervalMs);
            var wait = nextDeadline - clock.Elapsed.TotalMilliseconds;

            Thread.Sleep(wait > 1.0 ? (int)Math.Round(wait) : 1);
        }
    }

    private static void EnsureTimerResolution()
    {
        if (Interlocked.Exchange(ref _timerResRaised, 1) == 0)
        {
            _ = timeBeginPeriod(1);
        }
    }

    private void ApplyFrame(RectInt32 rect, bool async, bool sizeFixed)
    {
        var flags = SwpNoZorder | SwpNoActivate | SwpNoOwnerZorder;
        if (async)
        {
            flags |= SwpAsyncWindowPos;
        }

        if (sizeFixed)
        {
            flags |= SwpNoSize;
        }

        _ = SetWindowPos(_hwnd, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, flags);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint uPeriod);
}
