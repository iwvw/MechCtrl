namespace MechCtrl.Hardware;

public enum PowerMode
{
    Office = 1,
    Balance = 2,
    Turbo = 3,
    Custom = 4,
}

public sealed record PowerTelemetry(
    PowerMode Mode,
    byte RawModeByte,
    bool FanBoost,
    bool AcOnline,
    int CpuFanRpm,
    int GpuFanRpm,
    byte BatteryProtectionMode,
    byte BatteryLimitUp,
    byte BatteryLimitDown,
    byte PlatformRealId)
{
    public static PowerTelemetry Read(EcTransport ec)
    {
        var rawMode = ec.Read(EcRegisters.ModeIndex);
        var clamp = ec.Read(EcRegisters.FanBoostClamp);
        var powerStatus = ec.Read(EcRegisters.PowerStatus);

        var cpuHi = ec.Read(EcRegisters.MainFanRpmHigh);
        var cpuLo = ec.Read(EcRegisters.MainFanRpmLow);
        var gpuHi = ec.Read(EcRegisters.SecondFanRpmHigh);
        var gpuLo = ec.Read(EcRegisters.SecondFanRpmLow);

        var cpuRpm = (cpuHi << 8) | cpuLo;
        var gpuRpm = (gpuHi << 8) | gpuLo;

        var customMode = ec.Read(CustomModeAddress);

        return new PowerTelemetry(
            Mode: DecodeMode(rawMode, clamp, customMode),
            RawModeByte: rawMode,
            FanBoost: (clamp & EcMasks.FanBoostClampBit) != 0,
            AcOnline: SystemPowerInfo.Read().AcOnline,
            CpuFanRpm: cpuRpm is > 0 and < 8000 ? cpuRpm : 0,
            GpuFanRpm: gpuRpm is > 0 and < 8000 ? gpuRpm : 0,
            BatteryProtectionMode: ec.Read(EcRegisters.BatteryProtectionMode),
            BatteryLimitUp: ec.Read(EcRegisters.BatteryLimitUp),
            BatteryLimitDown: ec.Read(EcRegisters.BatteryLimitDown),
            PlatformRealId: ec.Read(EcRegisters.PlatformRealId));
    }

    private const ushort CustomModeAddress = 0x0706;

    private static PowerMode DecodeMode(byte rawMode, byte clamp, byte customMode)
    {
        if ((customMode & 0x01) != 0)
        {
            return PowerMode.Custom;
        }

        if ((clamp & 0xE0) == 0xA0)
        {
            return PowerMode.Office;
        }

        if ((rawMode & 0x1E) != 0)
        {
            return PowerMode.Turbo;
        }

        return PowerMode.Balance;
    }
}

public sealed record PowerLimitTriplet(ushort Pl1, ushort Pl2, ushort Pl4, byte Tcc)
{
    public static PowerLimitTriplet? Read(EcTransport ec, PowerMode mode)
    {
        var (pl1, pl2, pl4, tcc) = mode switch
        {
            PowerMode.Office => (EcRegisters.OfficePl1, EcRegisters.OfficePl2, EcRegisters.OfficePl4, EcRegisters.OfficeTcc),
            PowerMode.Balance => (EcRegisters.BalancePl1, EcRegisters.BalancePl2, EcRegisters.BalancePl4, EcRegisters.BalanceTcc),
            PowerMode.Turbo => (EcRegisters.TurboPl1, EcRegisters.TurboPl2, EcRegisters.TurboPl4, EcRegisters.TurboTcc),
            _ => (EcRegisters.CustomPl1, EcRegisters.CustomPl2, EcRegisters.CustomPl4, EcRegisters.CustomTcc),
        };

        try
        {
            return new PowerLimitTriplet(
                Pl1: ec.Read(pl1),
                Pl2: ec.Read(pl2),
                Pl4: ec.Read(pl4),
                Tcc: (byte)(ec.Read(tcc) & 0x7F));
        }
        catch (EcAccessException)
        {
            return null;
        }
    }
}
