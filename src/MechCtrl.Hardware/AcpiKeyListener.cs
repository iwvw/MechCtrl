using System.Management;

namespace MechCtrl.Hardware;

/// <summary>
/// Q-Key 物理按键监听器（WMI AcpiTest_EventULong）。
///
/// 实测基准（2026-10-28）：open-revo 原生 COM 与本类都能稳定收到 ULong=176，
/// 每按一次键产生 1~2 个事件，第二个需按 500ms 去抖丢弃。
/// </summary>
public sealed class AcpiKeyListener : IDisposable
{
    public const uint QKeyModeSwitch = 176;
    public const uint ScSwitchOc = 192;
    public const uint ScCustomMode = 201;
    public const uint KeyboardBrightnessDown = 177;
    public const uint KeyboardBrightnessUp = 178;
    public const uint KeyboardBrightnessCycle = 185;
    public const uint FanBoostEvent = 167;
    public const uint ModeStateEcho = 168;

    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _running;
    private ManagementEventWatcher? _watcher;
    private readonly ManualResetEventSlim _idle = new(false);
    private int _disposeState;

    public event Action<uint>? KeyPressed;
    public event Action<string>? Diagnostic;
    public event Action<Exception>? Error;

    public bool IsRunning => _running;
    public int SubscribeCount { get; private set; }
    public int ResubscribeCount => SubscribeCount;
    public int EventCount { get; private set; }
    public DateTime LastEventAt { get; private set; } = DateTime.MinValue;

    public int RestartDelayMs { get; set; } = 2000;
    public int MaxConsecutiveFailures { get; set; } = 3;

    public void Start()
    {
        if (_running || Volatile.Read(ref _disposeState) != 0)
        {
            return;
        }

        _running = true;
        _idle.Reset();

        _thread = new Thread(ListenerLoop)
        {
            Name = "acpi-wmi",
            IsBackground = true,
        };

        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private void ListenerLoop()
    {
        var failures = 0;

        while (_running)
        {
            if (failures >= MaxConsecutiveFailures)
            {
                SafeInvoke(Diagnostic, $"连续 {failures} 次订阅失败，停止监听");
                break;
            }

            if (TrySubscribe())
            {
                failures = 0;

                while (_running)
                {
                    _idle.Wait();
                }

                break;
            }

            failures++;
            Thread.Sleep(RestartDelayMs);
        }

        _running = false;
    }

    private bool TrySubscribe()
    {
        ManagementEventWatcher? watcher = null;

        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Options.EnablePrivileges = true;
            scope.Connect();

            var query = new WqlEventQuery("SELECT * FROM AcpiTest_EventULong");
            watcher = new ManagementEventWatcher(scope, query);
            watcher.EventArrived += OnEventArrived;
            watcher.Start();

            lock (_gate)
            {
                if (!_running)
                {
                    watcher.EventArrived -= OnEventArrived;
                    try
                    {
                        watcher.Stop();
                        watcher.Dispose();
                    }
                    catch
                    {
                    }

                    return false;
                }

                _watcher = watcher;
            }

            SubscribeCount++;
            SafeInvoke(Diagnostic, $"WMI 订阅已建立（第 {SubscribeCount} 次）");
            return true;
        }
        catch (Exception ex)
        {
            SafeInvoke(Diagnostic, $"订阅失败: {ex.GetType().Name}: {ex.Message}");
            SafeInvoke(Error, ex);

            if (watcher is not null)
            {
                try
                {
                    watcher.EventArrived -= OnEventArrived;
                    watcher.Stop();
                    watcher.Dispose();
                }
                catch
                {
                }
            }

            return false;
        }
    }

    private void OnEventArrived(object sender, EventArrivedEventArgs e)
    {
        try
        {
            var raw = e.NewEvent.Properties["ULong"]?.Value;
            if (raw is null)
            {
                return;
            }

            EventCount++;
            LastEventAt = DateTime.UtcNow;
            SafeInvoke(KeyPressed, Convert.ToUInt32(raw));
        }
        catch (Exception ex)
        {
            SafeInvoke(Error, ex);
        }
    }

    private static void SafeInvoke<T>(Action<T>? handler, T value)
    {
        try
        {
            handler?.Invoke(value);
        }
        catch
        {
        }
    }

    public void Stop()
    {
        _running = false;

        if (Volatile.Read(ref _disposeState) != 2)
        {
            _idle.Set();
        }

        ManagementEventWatcher? watcher;
        lock (_gate)
        {
            watcher = _watcher;
            _watcher = null;
        }

        if (watcher is not null)
        {
            try
            {
                watcher.EventArrived -= OnEventArrived;
                watcher.Stop();
            }
            catch
            {
            }
        }

        _thread?.Join(3000);
        _thread = null;

        watcher?.Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.CompareExchange(ref _disposeState, 1, 0) != 0)
        {
            return;
        }

        Stop();
        Volatile.Write(ref _disposeState, 2);
        _idle.Dispose();
    }
}
