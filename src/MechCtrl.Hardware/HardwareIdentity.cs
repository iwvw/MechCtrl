namespace MechCtrl.Hardware;

public sealed record HardwareIdentity(
    string BaseBoardManufacturer,
    string BaseBoardProduct,
    string SystemManufacturer,
    string SystemProductName,
    string BiosVersion,
    string BiosReleaseDate)
{
    public static HardwareIdentity Read()
    {
        using var bios = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        string Get(string name) => bios?.GetValue(name) as string ?? string.Empty;

        return new HardwareIdentity(
            Get("BaseBoardManufacturer"),
            Get("BaseBoardProduct"),
            Get("SystemManufacturer"),
            Get("SystemProductName"),
            Get("BIOSVersion"),
            Get("BIOSReleaseDate"));
    }
}

public sealed record SupportFlags(
    byte RawByte1,
    byte RawByte2,
    byte RawByte6,
    bool FanBoost,
    bool Lightbar,
    bool WinKeyLock,
    bool FnLock,
    bool BatteryChargeLimit,
    bool RgbKeyboard,
    bool WaterCooler)
{
    public static SupportFlags FromEc(EcTransport ec)
    {
        var b1 = ec.Read(EcRegisters.SupportByte1);
        var b2 = ec.Read(EcRegisters.SupportByte2);
        var b6 = ec.Read(EcRegisters.SupportByte6);

        var biosByte = ec.Read(EcRegisters.ApBiosByte);
        var coolerFlag = ec.Read(EcRegisters.WaterCoolerFlag);
        var hasCooler = (biosByte & 0x80) != 0 || (coolerFlag & 0x10) != 0;

        return new SupportFlags(
            RawByte1: b1,
            RawByte2: b2,
            RawByte6: b6,
            FanBoost: (b1 & EcMasks.Support1FanBoost) != 0,
            Lightbar: (b1 & EcMasks.Support1Lightbar) != 0,
            WinKeyLock: (b1 & EcMasks.Support1WinLock) != 0,
            FnLock: true,
            BatteryChargeLimit: (b2 & EcMasks.Support2BatteryLimit) != 0,
            RgbKeyboard: (b2 & EcMasks.Support2RgbKeyboard) != 0,
            WaterCooler: hasCooler);
    }
}
