using MechCtrl.Hardware;

namespace MechCtrl.EcProbe.Services;

internal sealed class HardwareSession : IDisposable
{
    private static HardwareSession? _current;
    private static readonly object Gate = new();

    public static HardwareSession Current
    {
        get
        {
            lock (Gate)
            {
                return _current ??= new HardwareSession();
            }
        }
    }

    public EcTransport Ec { get; }

    public LiveMonitor Monitor { get; }

    public KeyboardBacklight Backlight { get; }

    public QKeyModeController QKey { get; }

    public CpuFrequencyController CpuFrequency { get; }

    public TouchpadController Touchpad { get; }

    public BatteryLimitController Battery { get; }

    public FanCurveController FanCurve { get; }

    public GpuPowerController GpuPower { get; }

    public ModeOrchestrator Orchestrator { get; }

    public ModeStateStore ModeState { get; }

    public HardwareIdentity Identity { get; }

    public SupportFlags? Flags { get; }

    public string CpuName { get; }

    public bool IsAvailable => Ec.IsAvailable;

    public event Action<LiveSnapshot>? SnapshotUpdated;

    public event Action<PowerMode>? ModeChanged;

    public event Action? FirmwareResetDetected;

    public event Action<bool>? TurboChanged;

    public event Action<bool>? TouchpadChanged;

    private HardwareSession()
    {
        Identity = HardwareIdentity.Read();
        Ec = EcTransport.Open();

        Backlight = new KeyboardBacklight(Ec);
        CpuFrequency = new CpuFrequencyController();
        Touchpad = new TouchpadController(Ec);
        Battery = new BatteryLimitController(Ec);
        FanCurve = new FanCurveController(Ec);
        Monitor = new LiveMonitor(Ec);
        QKey = new QKeyModeController(Ec);
        GpuPower = new GpuPowerController(Ec);
        ModeState = ModeStateStore.Load();
        Orchestrator = new ModeOrchestrator(Ec, QKey, CpuFrequency, GpuPower, ModeState);

        CpuName = CpuInfo.Query()?.Name ?? string.Empty;

        if (Ec.IsAvailable)
        {
            try
            {
                Flags = SupportFlags.FromEc(Ec);
            }
            catch (EcAccessException)
            {
            }
        }

        Monitor.Updated += OnSnapshot;
        Monitor.FirmwareResetDetected += () =>
        {
            Log.Info("firmware reset detected by live-ec loop! triggering hardware state restore");
            FirmwareResetDetected?.Invoke();
        };
        QKey.ModeChanged += OnModeChanged;
        QKey.Diagnostic += message => Log.Info($"qkey: {message}");
        QKey.Error += ex => Log.Error(ex, "qkey error");
    }

    public void Start()
    {
        if (!Ec.IsAvailable || _started)
        {
            return;
        }

        _started = true;

        Monitor.Start();
        QKey.Start();
    }

    private bool _started;

    private void OnSnapshot(LiveSnapshot snapshot)
    {
        var handler = SnapshotUpdated;
        if (handler is null || !WorkingSetTrimmer.IsUiActive)
        {
            return;
        }

        var queue = App.Ui;
        if (queue is null)
        {
            return;
        }

        _ = queue.TryEnqueue(() => handler(snapshot));
    }

    private void OnModeChanged(PowerMode mode)
    {
        var handler = ModeChanged;
        if (handler is null)
        {
            return;
        }

        var queue = App.Ui;
        if (queue is null)
        {
            return;
        }

        _ = queue.TryEnqueue(() => handler(mode));
    }

    public void NotifyTurboChanged(bool enabled)
    {
        var handler = TurboChanged;
        if (handler is null)
        {
            return;
        }

        var queue = App.Ui;
        if (queue is null)
        {
            return;
        }

        _ = queue.TryEnqueue(() => handler(enabled));
    }

    public void NotifyTouchpadChanged(bool enabled)
    {
        var handler = TouchpadChanged;
        if (handler is null)
        {
            return;
        }

        var queue = App.Ui;
        if (queue is null)
        {
            return;
        }

        _ = queue.TryEnqueue(() => handler(enabled));
    }

    public void Dispose()
    {
        Monitor.Updated -= OnSnapshot;
        QKey.ModeChanged -= OnModeChanged;

        QKey.Dispose();
        Monitor.Dispose();
        Ec.Dispose();
        _current = null;
    }
}
