namespace MechCtrl.Hardware;

public static class EcRegisters
{
    public const ushort ProjectId = 0x0740;
    public const ushort ApOemByte = 0x0741;

    public const ushort SupportByte1 = 0x0765;
    public const ushort SupportByte2 = 0x0766;
    public const ushort SupportByte6 = 0x078E;

    public const ushort TriggerByte = 0x0767;
    public const ushort StatusByte = 0x0768;

    public const ushort ModeIndex = 0x07AB;
    public const ushort FanBoostClamp = 0x0751;

    public const ushort BatteryProtectionMode = 0x07A6;
    public const ushort BatteryLimitUp = 0x07B9;
    public const ushort BatteryLimitDown = 0x07D0;
    public const ushort BatteryPlatformOverride = 0x0770;
    public const ushort PlatformRealId = 0x07C3;

    public const ushort MainFanRpmHigh = 0x0464;
    public const ushort MainFanRpmLow = 0x0465;
    public const ushort SecondFanRpmHigh = 0x046C;
    public const ushort SecondFanRpmLow = 0x046B;

    public const ushort PowerStatus = 0x07CC;
    public const ushort ApBiosByte = 0x07A4;
    public const ushort WaterCoolerFlag = 0x07C7;

    public const ushort BacklightWhite = 0x078C;
    public const ushort FnLock = 0x074E;
    public const ushort AcRecovery = 0x0726;
    public const ushort CameraCutoff = 0x0727;

    public const ushort CustomPl1 = 0x0783;
    public const ushort CustomPl2 = 0x0784;
    public const ushort CustomPl4 = 0x0785;
    public const ushort CustomTcc = 0x0786;
    public const ushort OfficePl1 = 0x0734;
    public const ushort OfficePl2 = 0x0735;
    public const ushort OfficePl4 = 0x0736;
    public const ushort OfficeTcc = 0x07D9;

    public const ushort BalancePl1 = 0x0730;
    public const ushort BalancePl2 = 0x0731;
    public const ushort BalancePl4 = 0x0732;
    public const ushort BalanceTcc = 0x07D8;

    public const ushort TurboPl1 = 0x07A7;
    public const ushort TurboPl2 = 0x07A8;
    public const ushort TurboPl4 = 0x07A9;
    public const ushort TurboTcc = 0x07DA;

    public const ushort FanRampRate = 0x0787;
    public const ushort FanIsolated = 0x07C5;
    public const ushort FanTableLatch = 0x07C6;

    public const ushort DbCtrl1 = 0x0743;
    public const ushort TgpOffset = 0x0744;
    public const ushort DbFlag1 = 0x0745;
    public const ushort DbWatts1 = 0x0746;
}

public static class EcMasks
{
    public const byte TriggerWinLock = 0x01;
    public const byte TriggerLightbar = 0x02;
    public const byte TriggerFanBoost = 0x04;
    public const byte TriggerSilentMode = 0x08;
    public const byte TriggerUsbCharge = 0x10;
    public const byte TriggerRgbKb = 0x20;
    public const byte TriggerRgbRainbow = 0x80;

    public const byte StatusWinLock = 0x01;
    public const byte StatusFanBoost = 0x04;

    public const byte BatteryModeLongLife = 0x01;
    public const byte BatteryModeBalance = 0x11;
    public const byte BatteryModeStation = 0x21;
    public const byte BatteryOverrideReset = 0xFF;

    public const byte TouchpadBitmask = 0x08;
    public const byte AcRecoveryBitmask = 0x08;
    public const byte CameraCutoffBitmask = 0x08;

    public const byte FanBoostClampBit = 0x40;
    public const byte SuperPerfBit = 0x10;
    public const byte PowerStatusDcJack = 0x01;
    public const byte FanTableLatchBit = 0x04;

    public const byte Support1FanBoost = 0x80;
    public const byte Support1Lightbar = 0x40;
    public const byte Support1WinLock = 0x20;
    public const byte Support2BatteryLimit = 0x40;
    public const byte Support2RgbKeyboard = 0x04;
}
