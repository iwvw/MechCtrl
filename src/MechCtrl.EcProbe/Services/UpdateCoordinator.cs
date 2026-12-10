namespace MechCtrl.EcProbe.Services;

public enum UpdateStage
{
    Idle,
    Checking,
    Available,
    Downloading,
    ReadyToInstall,
    Installing,
    Error,
}

public readonly record struct UpdateState(
    UpdateStage Stage,
    UpdateInfo Info,
    double Progress,
    string ErrorMessage,
    string LastCheckedUtc)
{
    public static UpdateState Initial(string lastCheckedUtc) =>
        new(UpdateStage.Idle, UpdateInfo.None, 0, string.Empty, lastCheckedUtc);
}

/// <summary>
/// MechCtrl 更新调度中枢（与 Momomi / BetterScene 统一）。
/// 开启后台自动下载时，静默下载并校验完成后停在 <see cref="UpdateStage.ReadyToInstall"/>，
/// 不强行打断当前工作。
/// </summary>
public sealed class UpdateCoordinator : IDisposable
{
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _busy;
    private bool _disposed;
    private string? _preparedScript;
    private string? _preparedVersion;
    private UpdateState _state = UpdateState.Initial(string.Empty);

    public UpdateState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    public event Action<UpdateState>? StateChanged;

    public event Action<UpdateInfo, bool>? UpdateAvailable;

    public event Action<UpdateInfo, bool>? UpdateReadyToInstall;

    public void Start()
    {
        if (_disposed) return;

        SetState(UpdateState.Initial(App.Settings.UpdateLastCheckedUtc));
        ScheduleNextTick();

        if (!App.Settings.AutoCheckUpdate || !App.Settings.UpdateCheckOnStartup) return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
            if (_disposed) return;

            var ok = await CheckAsync(manual: false).ConfigureAwait(false);
            if (!ok && !_disposed)
            {
                await Task.Delay(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
                if (!_disposed) await CheckAsync(manual: false).ConfigureAwait(false);
            }
        });
    }

    public void Refresh()
    {
        if (_disposed) return;
        ScheduleNextTick();
    }

    public async Task<bool> CheckAsync(bool manual)
    {
        if (_disposed) return false;

        lock (_gate)
        {
            if (_busy) return true;
            _busy = true;
        }

        var prev = State;
        if (manual)
        {
            SetState(prev with { Stage = UpdateStage.Checking, ErrorMessage = string.Empty });
        }

        try
        {
            var settings = App.Settings;
            if (!manual && !settings.AutoCheckUpdate) return true;

            var (info, checkOk) = await UpdateService
                .TryCheckAsync(settings.GitHubAccelerator)
                .ConfigureAwait(false);

            if (!checkOk)
            {
                if (manual)
                {
                    SetState(prev with { Stage = UpdateStage.Error, ErrorMessage = "检查更新失败，请检查网络或加速源" });
                }
                return false;
            }

            MarkChecked();
            var checkedUtc = App.Settings.UpdateLastCheckedUtc;

            if (!info.HasUpdate)
            {
                SetState(new UpdateState(UpdateStage.Idle, UpdateInfo.None, 0, string.Empty, checkedUtc));
                return true;
            }

            if (!manual &&
                string.Equals(settings.UpdateSkippedVersion, info.LatestVersion, StringComparison.Ordinal))
            {
                SetState(new UpdateState(UpdateStage.Idle, UpdateInfo.None, 0, string.Empty, checkedUtc));
                return true;
            }

            if (HasPreparedFor(info.LatestVersion))
            {
                SetState(new UpdateState(UpdateStage.ReadyToInstall, info, 1.0, string.Empty, checkedUtc));
                return true;
            }

            SetState(new UpdateState(UpdateStage.Available, info, 0, string.Empty, checkedUtc));

            if (settings.UpdateAutoInstall)
            {
                await DownloadInternalAsync(info, autoRestart: false, notifyOnReady: !settings.UpdateSuppressNotifications)
                    .ConfigureAwait(false);
                return true;
            }

            var notify = manual || !settings.UpdateSuppressNotifications;
            Post(() => UpdateAvailable?.Invoke(info, notify));
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"update check failed: {ex.Message}");
            if (manual)
            {
                SetState(prev with { Stage = UpdateStage.Error, ErrorMessage = ex.Message });
            }
            return false;
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    public async Task<bool> StartManualUpdateAsync()
    {
        if (_disposed) return false;

        var current = State;
        if (current.Stage == UpdateStage.ReadyToInstall && HasPreparedFor(current.Info.LatestVersion))
        {
            return RestartToInstall();
        }

        if (!current.Info.HasUpdate) return false;

        lock (_gate)
        {
            if (_busy) return false;
            _busy = true;
        }

        try
        {
            return await DownloadInternalAsync(current.Info, autoRestart: true, notifyOnReady: false)
                .ConfigureAwait(false);
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    public bool RestartToInstall()
    {
        string? script;
        UpdateState current;
        lock (_gate)
        {
            script = _preparedScript;
            current = _state;
        }

        if (string.IsNullOrWhiteSpace(script) || !File.Exists(script)) return false;

        SetState(current with { Stage = UpdateStage.Installing });
        return UpdateService.LaunchPreparedAndExit(script);
    }

    private async Task<bool> DownloadInternalAsync(UpdateInfo info, bool autoRestart, bool notifyOnReady)
    {
        var checkedUtc = App.Settings.UpdateLastCheckedUtc;
        SetState(new UpdateState(UpdateStage.Downloading, info, 0, string.Empty, checkedUtc));

        double lastReported = -1;
        var progress = new Progress<double>(p =>
        {
            var clamped = Math.Clamp(p, 0, 1);
            if (Math.Abs(clamped - lastReported) < 0.01 && clamped < 1.0) return;
            lastReported = clamped;
            SetState(new UpdateState(UpdateStage.Downloading, info, clamped, string.Empty, checkedUtc));
        });

        var script = await UpdateService
            .PrepareAsync(info, App.Settings.GitHubAccelerator, progress)
            .ConfigureAwait(false);

        if (script is null)
        {
            SetState(new UpdateState(UpdateStage.Available, info, 0, "下载或校验失败，可重试", checkedUtc));
            if (!autoRestart)
            {
                var notify = !App.Settings.UpdateSuppressNotifications;
                Post(() => UpdateAvailable?.Invoke(info, notify));
            }
            return false;
        }

        lock (_gate)
        {
            _preparedScript = script;
            _preparedVersion = info.LatestVersion;
        }

        if (autoRestart)
        {
            SetState(new UpdateState(UpdateStage.Installing, info, 1.0, string.Empty, checkedUtc));
            return UpdateService.LaunchPreparedAndExit(script);
        }

        SetState(new UpdateState(UpdateStage.ReadyToInstall, info, 1.0, string.Empty, checkedUtc));
        Post(() => UpdateReadyToInstall?.Invoke(info, notifyOnReady));
        return true;
    }

    private bool HasPreparedFor(string version)
    {
        lock (_gate)
        {
            return !string.IsNullOrWhiteSpace(_preparedScript)
                && string.Equals(_preparedVersion, version, StringComparison.Ordinal)
                && File.Exists(_preparedScript);
        }
    }

    public void SkipVersion(string version)
    {
        App.Settings.UpdateSkippedVersion = version;
        App.SaveSettings();
        SetState(new UpdateState(UpdateStage.Idle, UpdateInfo.None, 0, string.Empty, App.Settings.UpdateLastCheckedUtc));
    }

    public void ClearSkip()
    {
        App.Settings.UpdateSkippedVersion = string.Empty;
        App.SaveSettings();
        SetState(State);
    }

    private void SetState(UpdateState next)
    {
        lock (_gate) _state = next;
        Post(() => StateChanged?.Invoke(next));
    }

    private static void Post(Action action)
    {
        var queue = App.Ui;
        if (queue is null) return;
        if (queue.HasThreadAccess) action();
        else queue.TryEnqueue(() => action());
    }

    private void ScheduleNextTick()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;

            var hours = App.Settings.UpdateCheckIntervalHours;
            if (hours <= 0 || _disposed) return;

            _timer = new Timer(_ => OnTick(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }
    }

    private void OnTick()
    {
        if (_disposed) return;

        try
        {
            if (!App.Settings.AutoCheckUpdate) return;
            var hours = App.Settings.UpdateCheckIntervalHours;
            if (hours <= 0 || !IsDue(hours)) return;
            _ = CheckAsync(manual: false);
        }
        catch (Exception ex)
        {
            Log.Warn($"update tick failed: {ex.Message}");
        }
    }

    private static bool IsDue(int hours)
    {
        var raw = App.Settings.UpdateLastCheckedUtc;
        if (string.IsNullOrWhiteSpace(raw)) return true;

        if (!DateTime.TryParse(raw, null,
            System.Globalization.DateTimeStyles.RoundtripKind, out var last))
        {
            return true;
        }

        var elapsed = DateTime.UtcNow - last.ToUniversalTime();
        if (elapsed < TimeSpan.Zero) return true;
        return elapsed >= TimeSpan.FromHours(hours);
    }

    private static void MarkChecked()
    {
        App.Settings.UpdateLastCheckedUtc = DateTime.UtcNow.ToString("O");
        App.SaveSettings();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
