namespace MechCtrl.Hardware;

public sealed record GpuPowerState(
    bool DbEnabled,
    byte DbWatts,
    byte DbCtrl,
    byte DbFlag,
    byte TgpOffset,
    bool HandshakeOk)
{
    public int EffectiveDbWatts => DbEnabled ? DbWatts : 0;

    public string Description => DbEnabled
        ? $"Dynamic Boost {DbWatts}W"
        : "Dynamic Boost 关闭";
}

public sealed class GpuPowerController
{
    public const byte MaxDbWatts = 25;
    public const byte MinDbWatts = 5;
    public const int CtgpFloorWatts = 115;

    private const byte DbCtrlEnable = 0x07;
    private const byte DbCtrlDisable = 0x05;
    private const byte DbFlagHandshake = 0xFF;

    private readonly EcTransport _ec;

    public GpuPowerController(EcTransport ec)
    {
        _ec = ec;
    }

    public GpuPowerState Read()
    {
        var ctrl = _ec.Read(EcRegisters.DbCtrl1);
        var flag = _ec.Read(EcRegisters.DbFlag1);
        var watts = _ec.Read(EcRegisters.DbWatts1);
        var offset = ReadTgpOffset();

        var enabled = (ctrl & 0x02) != 0 && watts > 0;

        return new GpuPowerState(
            DbEnabled: enabled,
            DbWatts: watts,
            DbCtrl: ctrl,
            DbFlag: flag,
            TgpOffset: offset,
            HandshakeOk: flag == DbFlagHandshake);
    }

    private byte ReadTgpOffset()
    {
        try
        {
            return _ec.Read(EcRegisters.TgpOffset);
        }
        catch (EcAccessException)
        {
            return 0;
        }
    }

    public GpuPowerState Apply(byte dbWatts, bool enabled = true)
    {
        if (dbWatts == 0)
        {
            return Disable();
        }

        var target = enabled ? Math.Clamp(dbWatts, MinDbWatts, MaxDbWatts) : (byte)0;

        var flag = ReadOrZero(EcRegisters.DbFlag1);
        if (flag != DbFlagHandshake)
        {
            _ec.Write(EcRegisters.DbFlag1, DbFlagHandshake);
        }

        _ec.Write(EcRegisters.DbCtrl1, enabled && target > 0 ? DbCtrlEnable : DbCtrlDisable);
        _ec.Write(EcRegisters.DbWatts1, target);

        return Read();
    }

    public GpuPowerState Disable()
    {
        var flag = ReadOrZero(EcRegisters.DbFlag1);
        if (flag != DbFlagHandshake)
        {
            _ec.Write(EcRegisters.DbFlag1, DbFlagHandshake);
        }

        _ec.Write(EcRegisters.DbCtrl1, DbCtrlDisable);
        _ec.Write(EcRegisters.DbWatts1, 0);

        return Read();
    }

    private byte ReadOrZero(ushort address)
    {
        try
        {
            return _ec.Read(address);
        }
        catch (EcAccessException)
        {
            return 0;
        }
    }
}
