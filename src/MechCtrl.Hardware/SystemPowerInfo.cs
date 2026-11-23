using System.Runtime.InteropServices;

namespace MechCtrl.Hardware;

public sealed record SystemPowerInfo(int BatteryPercent, bool AcOnline, bool Charging, int BatteryLifeSeconds)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    public static SystemPowerInfo Read()
    {
        if (!GetSystemPowerStatus(out var s))
        {
            return new SystemPowerInfo(100, true, false, -1);
        }

        var percent = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : 100;
        var ac = s.AcLineStatus == 1;
        var charging = (s.BatteryFlag & 0x08) != 0;

        return new SystemPowerInfo(percent, ac, charging, (int)s.BatteryLifeTime);
    }
}
