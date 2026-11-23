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

    private volatile bool _started;
    private volatile bool _disposed;
    private volatile bool _degraded;

    public bool IsAvailable => !_disposed && !_degraded && Ec.IsAvailable;

    public string? LastError { get; private set; }

    public event Action<LiveSnapshot>? SnapshotUpdated;

    public event Action<PowerMode>? ModeChanged;

    public event Action? FirmwareResetDetected;

    public event Action<bool>? TurboChanged;

    public event Action<bool>? TouchpadChanged;

    private HardwareSession()
    {
        Identity = ReadIdentity();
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
            catch (Exception ex)
            {
                RecordError("support flags", ex, degrade: false);
            }
        }

        Subscribe();
    }

    private HardwareIdentity ReadIdentity()
    {
        try
        {
            return HardwareIdentity.Read();
        }
        catch (Exception ex)
        {
            RecordError("identity", ex, degrade: true);
            return new HardwareIdentity(
                string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
        }
    }

    private void Subscribe()
    {
        try
        {
            Monitor.Updated += OnSnapshot;
            Monitor.FirmwareResetDetected += OnFirmwareReset;
            QKey.ModeChanged += OnModeChanged;
            QKey.Diagnostic += OnQKeyDiagnostic;
            QKey.Error += OnQKeyError;
        }
        catch (Exception ex)
        {
            RecordError("subscribe", ex, degrade: false);
        }
    }

    private void RecordError(string stage, Exception ex, bool degrade)
    {
        if (degrade)
        {
            _degraded = true;
        }

        LastError = LastError is null
            ? $"{stage}: {ex.Message}"
            : $"{LastError} | {stage}: {ex.Message}";

        Log.Error(ex, $"hardware session {stage} failed");
    }

    public void Start()
    {
        if (_disposed || !Ec.IsAvailable || _started)
        {
            return;
        }

        _started = true;

        Monitor.Start();
        QKey.Start();
    }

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

    private void OnFirmwareReset()
    {
        Log.Info("firmware reset detected by live-ec loop! triggering hardware state restore");
        FirmwareResetDetected?.Invoke();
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

    private static void OnQKeyDiagnostic(string message) => Log.Info($"qkey: {message}");

    private static void OnQKeyError(Exception ex) => Log.Error(ex, "qkey error");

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
        lock (Gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            Monitor.Updated -= OnSnapshot;
            Monitor.FirmwareResetDetected -= OnFirmwareReset;
            QKey.ModeChanged -= OnModeChanged;
            QKey.Diagnostic -= OnQKeyDiagnostic;
            QKey.Error -= OnQKeyError;

            SafeDispose("qkey", QKey.Dispose);
            SafeDispose("monitor", Monitor.Dispose);
            SafeDispose("ec", Ec.Dispose);
        }
    }

    private static void SafeDispose(string stage, Action dispose)
    {
        try
        {
            dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"hardware session dispose failed ({stage}): {ex.Message}");
        }
    }
}
