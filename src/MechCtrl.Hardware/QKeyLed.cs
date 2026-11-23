namespace MechCtrl.Hardware;

/// <summary>
/// 机身 Q-Key（电源键旁模式切换键）指示灯控制器。
///
/// 白色 LED 由两个独立寄存器的单个位组合控制：
///   AC_RECOVERY   (0x0726) bit7 = 0x80
///   CAMERA_CUTOFF (0x0727) bit6 = 0x40
///
/// 注意：这两位复用寄存器，其余位分别代表 AC 通电自启和摄像头硬件开关，
///      修改时必须保留，不能整体覆盖。
///
/// 时序要求：必须在进入 Custom 模式（CUSTOM_MODE 写 65）之后置位才生效，
///          且锁存（TRIGGER_BYTE |= 0x20）后需要再确认一次，否则会被 EC 状态机回滚。
/// </summary>
public sealed class QKeyLed
{
    private const byte MaskWhiteLow = 0x80;
    private const byte MaskWhiteHigh = 0x40;

    private readonly EcTransport _ec;

    public QKeyLed(EcTransport ec)
    {
        _ec = ec;
    }

    public void SetWhite(bool enable)
    {
        var ac = _ec.Read(EcRegisters.AcRecovery);
        var cam = _ec.Read(EcRegisters.CameraCutoff);

        _ec.Write(EcRegisters.AcRecovery,
            enable ? (byte)(ac | MaskWhiteLow) : (byte)(ac & ~MaskWhiteLow));
        _ec.Write(EcRegisters.CameraCutoff,
            enable ? (byte)(cam | MaskWhiteHigh) : (byte)(cam & ~MaskWhiteHigh));
    }

    public QKeyLedState Read()
    {
        var ac = _ec.Read(EcRegisters.AcRecovery);
        var cam = _ec.Read(EcRegisters.CameraCutoff);

        return new QKeyLedState(
            AcRecovery: ac,
            CameraCutoff: cam,
            WhiteEnabled: (ac & MaskWhiteLow) != 0 && (cam & MaskWhiteHigh) != 0);
    }
}

public sealed record QKeyLedState(byte AcRecovery, byte CameraCutoff, bool WhiteEnabled);
