using System.Text.Json;

namespace MechCtrl.Hardware;

/// <summary>
/// Q-Key 四档循环控制器，逐条对齐 open-revo 的 ec_mode.rs / wmi_event_listener.rs。
///
/// 监听通道：AcpiKeyListener（WMI AcpiTest_EventULong，与 open-revo 同事件源）
/// EC 序列：apply_ec_hardware_mode 的逐寄存器复刻
///
/// 关键实测结论（2026-10-28，用 open-revo 本体带 --debug 作为基准）：
///
/// 1. WMI 通道从未损坏
///    open-revo 的原生 COM 订阅稳定收到 ULong=176，EC 色码同时正常。
///    此前判定「WMI 不可恢复故障」是错的，根因是我自己的 COM 编组错误。
///
/// 2. APExist 决定按键走哪条通道（核心发现）
///    AP_OEM(0x0741) bit0 = 0 → EC 固件自己处理按键，改 CLAMP 色码，不发 WMI 事件
///    AP_OEM(0x0741) bit0 = 1 → EC 把按键交给 OS，发 WMI 事件 176，色码不变
///    open-revo 启动即置位 APExist，之后完全依赖 WMI。
///    实测：置位前按 3 下 WMI 收 0 个事件；置位后按 3 下 WMI 收 3 个事件。
///
/// 3. PL 寄存器映射（之前全部错位）
///    PL1=0x0783  PL2=0x0784  PL4=0x0785  TCC=0x0786
///
/// 4. 四档色码
///    办公 CLAMP=0xA0 + MODE=0x00
///    平衡 CLAMP=0x00 + MODE=0x00
///    狂暴 CLAMP=0x10 + MODE=0x10
///    自定义 CLAMP=0x10 + MODE=0x10 + CUSTOM=0x41 + 白灯
/// </summary>
public sealed record CustomParameters(byte Pl1, byte Pl2, byte Pl4, byte Tcc);

public sealed class QKeyModeController : IDisposable
{
    private const ushort AddrCustomMode = 0x0706;
    private const ushort AddrTurboTrigger = 0x045B;

    private const byte ClampOffice = 0xA0;
    private const byte ClampBalance = 0x00;
    private const byte ClampTurbo = 0x10;

    private static readonly string ConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MechCtrl", "power_mode.json");

    private readonly EcTransport _ec;
    private readonly AcpiKeyListener _listener = new();
    private readonly object _gate = new();

    private volatile PowerMode _uiMode;
    private long _lastKeyTicks;

    public event Action<PowerMode>? ModeChanged;
    public event Action<PowerMode>? KeyPressed;
    public event Action<string>? Diagnostic;
    public event Action<Exception>? Error;

    public Func<PowerMode, bool>? ModeApplier { get; set; }

    public PowerMode CurrentMode => _uiMode;

    public bool IsRunning => _listener.IsRunning;
    public bool WmiAvailable => _listener.IsRunning;
    public int SubscribeCount => _listener.SubscribeCount;
    public int EventCount => _listener.EventCount;

    public TimeSpan KeyDebounce { get; set; } = TimeSpan.FromMilliseconds(500);
    public bool UnlockBatteryLimit { get; set; }

    public QKeyModeController(EcTransport ec)
    {
        _ec = ec;
        _uiMode = LoadPersistedMode();
    }

    public void Start()
    {
        ReassertHardware();

        if (_listener.IsRunning)
        {
            return;
        }

        _listener.KeyPressed += OnKeyPressed;
        _listener.Diagnostic += OnListenerDiagnostic;
        _listener.Error += OnListenerError;

        _listener.Start();
    }

    public void ReassertHardware()
    {
        try
        {
            AssertApExist();
            Diagnostic?.Invoke("APExist 已确认置位（按键交由 OS）");
        }
        catch (Exception ex)
        {
            Diagnostic?.Invoke($"APExist 置位失败: {ex.Message}");
            Error?.Invoke(ex);
        }
    }

    public void AssertApExist()
    {
        var ap = _ec.Read(EcRegisters.ApOemByte);
        if ((ap & 0x01) == 0)
        {
            _ec.Write(EcRegisters.ApOemByte, (byte)(ap | 0x01));
        }
    }

    public void Stop()
    {
        _listener.KeyPressed -= OnKeyPressed;
        _listener.Diagnostic -= OnListenerDiagnostic;
        _listener.Error -= OnListenerError;
        _listener.Stop();
    }

    private void OnListenerDiagnostic(string message) => Diagnostic?.Invoke(message);

    private void OnListenerError(Exception ex) => Error?.Invoke(ex);

    private bool TryPassDebounce()
    {
        var now = DateTime.UtcNow.Ticks;
        var window = KeyDebounce.Ticks;

        while (true)
        {
            var last = Interlocked.Read(ref _lastKeyTicks);
            if (now - last < window)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _lastKeyTicks, now, last) == last)
            {
                return true;
            }
        }
    }

    private void OnKeyPressed(uint code)
    {
        if (code is not (AcpiKeyListener.QKeyModeSwitch
            or AcpiKeyListener.ScSwitchOc
            or AcpiKeyListener.ScCustomMode))
        {
            return;
        }

        if (!TryPassDebounce())
        {
            Diagnostic?.Invoke($"去抖忽略 code={code}");
            return;
        }

        var current = _uiMode;
        var isAc = SystemPowerInfo.Read().AcOnline;
        var next = Cycle(current, isAc);

        Diagnostic?.Invoke($"Q-Key code={code}  {Name(current)} → {Name(next)}  (AC={isAc})");

        CommitMode(next, isAc, async: true);
    }

    public void SimulateModeSwitch()
    {
        Interlocked.Exchange(ref _lastKeyTicks, DateTime.UtcNow.Ticks);

        var current = _uiMode;
        var isAc = SystemPowerInfo.Read().AcOnline;
        var next = Cycle(current, isAc);

        Diagnostic?.Invoke($"模拟按键  {Name(current)} → {Name(next)}  (AC={isAc})");

        CommitMode(next, isAc, async: false);
    }

    private void CommitMode(PowerMode next, bool isAc, bool async)
    {
        _uiMode = next;
        SavePersistedMode(next, isAc);

        KeyPressed?.Invoke(next);

        if (async)
        {
            var captured = next;
            var thread = new Thread(() => ApplyRequestedMode(captured))
            {
                IsBackground = true,
                Name = $"apply-mode-{captured}",
            };
            thread.Start();
        }
        else
        {
            ApplyRequestedMode(next);
        }
    }

    private void ApplyRequestedMode(PowerMode mode)
    {
        try
        {
            if (ModeApplier is { } applier)
            {
                if (!applier(mode))
                {
                    Diagnostic?.Invoke("模式应用失败");
                    return;
                }
            }
            else
            {
                ApplyMode(mode);
            }

            ModeChanged?.Invoke(mode);
        }
        catch (Exception ex)
        {
            Diagnostic?.Invoke($"EC 写入失败: {ex.Message}");
            Error?.Invoke(ex);
        }
    }

    private PowerMode Cycle(PowerMode current, bool isAc)
    {
        if (isAc || UnlockBatteryLimit)
        {
            return current switch
            {
                PowerMode.Office => PowerMode.Balance,
                PowerMode.Balance => PowerMode.Turbo,
                PowerMode.Turbo => PowerMode.Custom,
                PowerMode.Custom => PowerMode.Office,
                _ => PowerMode.Balance,
            };
        }

        return current switch
        {
            PowerMode.Office => PowerMode.Balance,
            _ => PowerMode.Office,
        };
    }

    public void ApplyMode(PowerMode mode, byte pl1 = 55, byte pl2 = 65, byte pl4 = 140, byte tcc = 5)
    {
        lock (_gate)
        {
            AssertApExist();

            switch (mode)
            {
                case PowerMode.Office:
                    ApplyOffice();
                    break;
                case PowerMode.Balance:
                    ApplyBalance();
                    break;
                case PowerMode.Turbo:
                    ApplyTurbo();
                    break;
                case PowerMode.Custom:
                    ApplyCustom(pl1, pl2, pl4, tcc);
                    break;
            }
        }
    }

    private void ApplyOffice()
    {
        ClearQKeyWhite();
        WriteClamp(ClampOffice);
        WriteModeIndex(0x00);
        WriteTrigger(0x28);
        _ec.Write(AddrTurboTrigger, 0x01);
        WriteFanIsolated(false);
        _ec.Write(EcRegisters.FanRampRate, 0x83);
        _ec.Write(AddrCustomMode, 0x40);
    }

    private void ApplyBalance()
    {
        ClearQKeyWhite();
        WriteClamp(ClampBalance);
        WriteModeIndex(0x00);
        WriteTrigger(0x20);
        _ec.Write(AddrTurboTrigger, 0x00);
        WriteFanIsolated(false);
        _ec.Write(EcRegisters.FanRampRate, 0x83);
        _ec.Write(AddrCustomMode, 0x40);
    }

    private void ApplyTurbo()
    {
        ClearQKeyWhite();
        WriteClampWithSuper(ClampTurbo);
        WriteModeIndex(0x10);
        WriteTrigger(0x20);
        _ec.Write(AddrTurboTrigger, 0x00);
        WriteFanIsolated(false);
        _ec.Write(EcRegisters.FanRampRate, 0x00);
        _ec.Write(AddrCustomMode, 0x40);
    }

    public void WriteCustomParameters(byte pl1, byte pl2, byte pl4, byte tcc)
    {
        ValidateCustom(pl1, pl2, pl4);

        lock (_gate)
        {
            AssertApExist();

            _ec.Write(AddrCustomMode, 0x41);
            WriteCustomWall(pl1, pl2, pl4, tcc);
            WriteTrigger(0x20);
        }
    }

    private static void ValidateCustom(byte pl1, byte pl2, byte pl4)
    {
        if (pl2 < pl1)
        {
            throw new InvalidOperationException($"PL2 ({pl2}W) 必须 ≥ PL1 ({pl1}W)");
        }

        if (pl4 < pl2 + 20)
        {
            throw new InvalidOperationException($"PL4 ({pl4}W) 必须 ≥ PL2 + 20W = {pl2 + 20}W");
        }
    }

    private void WriteCustomWall(byte pl1, byte pl2, byte pl4, byte tcc)
    {
        _ec.Write(EcRegisters.CustomPl4, pl4);
        _ec.Write(EcRegisters.CustomTcc, (byte)(0x80 | (tcc & 0x7F)));
        _ec.Write(EcRegisters.CustomPl2, pl2);
        _ec.Write(EcRegisters.CustomPl1, pl1);
    }

    private void ApplyCustom(byte pl1, byte pl2, byte pl4, byte tcc)
    {
        ValidateCustom(pl1, pl2, pl4);

        _ec.Write(AddrCustomMode, 0x41);

        SetQKeyWhite();

        WriteClampWithSuper(ClampTurbo);
        WriteModeIndex(0x10);
        _ec.Write(AddrTurboTrigger, 0x00);

        WriteCustomWall(pl1, pl2, pl4, tcc);
        WriteTrigger(0x20);

        WriteFanIsolated(false);
        _ec.Write(EcRegisters.FanRampRate, 0x00);

        var white = _ec.Read(EcRegisters.BacklightWhite);
        _ec.Write(EcRegisters.BacklightWhite, (byte)(white & ~0x10));

        SetQKeyWhite();
    }

    private void WriteModeIndex(byte modeCode)
    {
        var cur = _ec.Read(EcRegisters.ModeIndex);
        _ec.Write(EcRegisters.ModeIndex, (byte)((cur & 0xE0) | (modeCode & 0x1E) | (cur & 0x01)));
    }

    private void WriteTrigger(byte value)
    {
        var cur = _ec.Read(EcRegisters.TriggerByte);
        _ec.Write(EcRegisters.TriggerByte, (byte)((cur & 0x10) | value));
    }

    private void WriteClamp(byte baseValue)
    {
        var cur = _ec.Read(EcRegisters.FanBoostClamp);
        var boost = (byte)(cur & EcMasks.FanBoostClampBit);
        _ec.Write(EcRegisters.FanBoostClamp, (byte)((baseValue & ~EcMasks.SuperPerfBit) | boost));
    }

    private void WriteClampWithSuper(byte baseValue)
    {
        var cur = _ec.Read(EcRegisters.FanBoostClamp);
        var boost = (byte)(cur & EcMasks.FanBoostClampBit);
        _ec.Write(EcRegisters.FanBoostClamp,
            (byte)((baseValue & ~EcMasks.SuperPerfBit) | EcMasks.SuperPerfBit | boost));
    }

    private void WriteFanIsolated(bool enable)
    {
        var cur = _ec.Read(EcRegisters.FanIsolated);
        _ec.Write(EcRegisters.FanIsolated, enable ? (byte)(cur | 0x80) : (byte)(cur & ~0x80));
    }

    private void SetQKeyWhite()
    {
        var ac = _ec.Read(EcRegisters.AcRecovery);
        _ec.Write(EcRegisters.AcRecovery, (byte)(ac | 0x80));

        var cam = _ec.Read(EcRegisters.CameraCutoff);
        _ec.Write(EcRegisters.CameraCutoff, (byte)(cam | 0x40));
    }

    private void ClearQKeyWhite()
    {
        var ac = _ec.Read(EcRegisters.AcRecovery);
        _ec.Write(EcRegisters.AcRecovery, (byte)(ac & ~0x80));

        var cam = _ec.Read(EcRegisters.CameraCutoff);
        _ec.Write(EcRegisters.CameraCutoff, (byte)(cam & ~0x40));
    }

    public void SetMode(PowerMode mode, byte pl1 = 55, byte pl2 = 65, byte pl4 = 140, byte tcc = 5)
    {
        _uiMode = mode;
        Interlocked.Exchange(ref _lastKeyTicks, DateTime.UtcNow.Ticks);
        SavePersistedMode(mode, SystemPowerInfo.Read().AcOnline);

        ApplyMode(mode, pl1, pl2, pl4, tcc);
        ModeChanged?.Invoke(mode);
    }

    public CustomParameters ReadCustomParameters()
    {
        var pl1 = _ec.Read(EcRegisters.CustomPl1);
        var pl2 = _ec.Read(EcRegisters.CustomPl2);
        var pl4 = _ec.Read(EcRegisters.CustomPl4);
        var tccRaw = _ec.Read(EcRegisters.CustomTcc);

        return new CustomParameters(pl1, pl2, pl4, (byte)(tccRaw & 0x7F));
    }

    public void SetModeWithStoredCustom()
    {
        var stored = ReadCustomParameters();

        var pl1 = stored.Pl1 == 0 ? (byte)55 : stored.Pl1;
        var pl2 = stored.Pl2 == 0 ? (byte)65 : stored.Pl2;
        var pl4 = stored.Pl4 == 0 ? (byte)140 : stored.Pl4;
        var tcc = stored.Tcc;

        if (pl2 < pl1)
        {
            pl2 = pl1;
        }

        if (pl4 < pl2 + 20)
        {
            pl4 = (byte)Math.Min(250, pl2 + 20);
        }

        SetMode(PowerMode.Custom, pl1, pl2, pl4, tcc);
    }

    private static PowerMode LoadPersistedMode()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                return PowerMode.Balance;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
            var root = doc.RootElement;

            var preferredKey = SystemPowerInfo.Read().AcOnline ? "power_mode_ac" : "power_mode_battery";
            if (root.TryGetProperty(preferredKey, out var preferred)
                && preferred.TryGetInt32(out var preferredValue)
                && preferredValue is >= 1 and <= 4)
            {
                return (PowerMode)preferredValue;
            }

            if (root.TryGetProperty("power_mode", out var fallback)
                && fallback.TryGetInt32(out var fallbackValue)
                && fallbackValue is >= 1 and <= 4)
            {
                return (PowerMode)fallbackValue;
            }

            return PowerMode.Balance;
        }
        catch
        {
            return PowerMode.Balance;
        }
    }

    private static void SavePersistedMode(PowerMode mode, bool isAc)
    {
        try
        {
            var dir = Path.GetDirectoryName(ConfigPath);
            if (dir is not null && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var payload = new Dictionary<string, object>
            {
                ["power_mode"] = (int)mode,
                [isAc ? "power_mode_ac" : "power_mode_battery"] = (int)mode,
            };

            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(payload,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    public static string Name(PowerMode mode) => mode switch
    {
        PowerMode.Office => "办公",
        PowerMode.Balance => "平衡",
        PowerMode.Turbo => "狂暴",
        PowerMode.Custom => "自定义",
        _ => "未知",
    };

    public static string ColorOf(PowerMode mode) => mode switch
    {
        PowerMode.Office => "绿",
        PowerMode.Balance => "蓝",
        PowerMode.Turbo => "玫红",
        PowerMode.Custom => "白",
        _ => "?",
    };

    public void Dispose()
    {
        Stop();
        _listener.Dispose();
    }
}
