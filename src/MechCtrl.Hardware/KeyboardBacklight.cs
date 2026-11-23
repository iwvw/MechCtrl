namespace MechCtrl.Hardware;

/// <summary>
/// 单区 RGB 键盘背光控制器（同方 EC 协议）。
///
/// 协议要点（实测验证）：
///   BACKLIGHT_WHITE (0x078C) 的位语义：
///     bit0      单色模式使能
///     bit1      背光供电禁用（1 = 关灯）
///     bit4      锁存提交标志，写入后 EC 会自动清除
///     bit7:4    亮度档位 0x30 / 0x50 / 0x70 / 0x90（对应 1~4 档）
///
///   关键：仅写 BACKLIGHT_WHITE 只是暂存到 EC RAM，
///        必须再写 TRIGGER_BYTE |= 0x20 才会推送到硬件 PWM。
///        这是背光"改了没反应"的唯一原因。
///
///   RGB_RED/GREEN/BLUE (0x0769/0x076A/0x076B) 采用 0..50 刻度，不是 0..255。
/// </summary>
public sealed class KeyboardBacklight
{
    private const ushort AddrRgbRed = 0x0769;
    private const ushort AddrRgbGreen = 0x076A;
    private const ushort AddrRgbBlue = 0x076B;

    private const byte BitPowerDisable = 0x02;
    private const byte BitSingleColorMode = 0x01;
    private const byte MaskLowNibble = 0x0F;
    private const byte BitRainbowMode = 0x80;
    private const byte BitLatch = 0x20;

    private const byte MaxRgbScale = 50;

    private readonly EcTransport _ec;
    private bool _rainbowMode;

    public KeyboardBacklight(EcTransport ec)
    {
        _ec = ec;
    }

    public static byte BrightnessToNibble(int level) => level switch
    {
        <= 1 => 0x30,
        2 => 0x50,
        3 => 0x70,
        _ => 0x90,
    };

    public static byte ScaleRgb(byte value)
    {
        if (value == 0)
        {
            return 0;
        }

        return (byte)Math.Clamp(value * MaxRgbScale / 255, 1, MaxRgbScale);
    }

    /// <summary>
    /// 应用背光状态。level 为 1~4，enabled=false 或 level=0 时关灯。
    /// </summary>
    public void Apply(bool enabled, int level, byte r, byte g, byte b)
    {
        var current = _ec.Read(EcRegisters.BacklightWhite);

        byte target;
        var isOn = enabled && level > 0;

        if (isOn)
        {
            target = (byte)(current & ~BitPowerDisable);
            target = (byte)(target & MaskLowNibble & ~BitSingleColorMode);
            target |= BrightnessToNibble(level);
        }
        else
        {
            target = (byte)((current & 0x0D) | 0x12);
        }

        _ec.Write(EcRegisters.BacklightWhite, target);
        Thread.Sleep(60);

        Latch();

        if (isOn)
        {
            _ec.Write(AddrRgbRed, ScaleRgb(r));
            _ec.Write(AddrRgbGreen, ScaleRgb(g));
            _ec.Write(AddrRgbBlue, ScaleRgb(b));
        }
        else
        {
            _ec.Write(AddrRgbRed, 0);
            _ec.Write(AddrRgbGreen, 0);
            _ec.Write(AddrRgbBlue, 0);
        }

        Thread.Sleep(60);

        LatchExitRainbow();
    }

    /// <summary>
    /// 单色白光模式（部分机型使用，与 RGB 模式互斥）。
    /// </summary>
    public void ApplyMonochrome(bool enabled, int level)
    {
        var current = _ec.Read(EcRegisters.BacklightWhite);

        byte target;
        if (!enabled || level <= 0)
        {
            target = (byte)(current | BitPowerDisable);
        }
        else
        {
            var step = level == 1 ? (byte)0x20 : (byte)0x40;
            target = (byte)((current & ~BitPowerDisable & MaskLowNibble) | step | BitSingleColorMode);
        }

        _ec.Write(EcRegisters.BacklightWhite, target);
        Thread.Sleep(60);
        Latch();
    }

    /// <summary>
    /// 只提交锁存，不修改任何值。用于 EC 掉电恢复后重新推送。
    /// </summary>
    public void Latch()
    {
        var trigger = _ec.Read(EcRegisters.TriggerByte);
        _ec.Write(EcRegisters.TriggerByte, (byte)(trigger | BitLatch));
    }

    private void LatchExitRainbow()
    {
        var trigger = _ec.Read(EcRegisters.TriggerByte);
        _ec.Write(EcRegisters.TriggerByte, (byte)((trigger & ~BitRainbowMode) | BitLatch));
        _rainbowMode = false;
    }

    /// <summary>
    /// 读取当前背光状态。注意 EC 会清除 bit4，所以读回的亮度档位比写入值小 0x10。
    /// </summary>
    public BacklightState Read()
    {
        var raw = _ec.Read(EcRegisters.BacklightWhite);

        // 写入 0x30/0x50/0x70/0x90 回读为 0x20/0x40/0x60/0x80
        var nibble = (byte)(raw >> 4);
        var level = nibble switch
        {
            2 or 3 => 1,
            4 or 5 => 2,
            6 or 7 => 3,
            8 or 9 => 4,
            _ => 0,
        };

        var powerDisabled = (raw & BitPowerDisable) != 0;
        var isOn = level > 0 && !powerDisabled;

        return new BacklightState(
            Raw: raw,
            Enabled: isOn,
            Level: isOn ? level : 0,
            Red: _ec.Read(AddrRgbRed),
            Green: _ec.Read(AddrRgbGreen),
            Blue: _ec.Read(AddrRgbBlue),
            SingleColorMode: (raw & BitSingleColorMode) != 0,
            RainbowMode: _rainbowMode);
    }
}

public sealed record BacklightState(
    byte Raw,
    bool Enabled,
    int Level,
    byte Red,
    byte Green,
    byte Blue,
    bool SingleColorMode,
    bool RainbowMode)
{
    /// <summary>把 0..50 刻度还原为 0..255 用于 UI 显示。</summary>
    public (byte R, byte G, byte B) ToRgb255()
    {
        static byte Unscale(byte v) => v == 0 ? (byte)0 : (byte)Math.Clamp(v * 255 / 50, 0, 255);
        return (Unscale(Red), Unscale(Green), Unscale(Blue));
    }
}
