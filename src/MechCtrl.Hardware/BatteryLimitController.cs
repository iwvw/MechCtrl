namespace MechCtrl.Hardware;

/// <summary>
/// 电池充电阈值控制器。
///
/// 本机 EC 的 SUPPORT2 bit6 = 0（声明不支持），但实测 BATTERY_LIMIT_UP 可写并保持。
/// 因此这里采用"写入 + 验证"策略：写完回读确认，并通过充电速率判断是否真正阻断充电。
///
/// 寄存器：
///   BATTERY_LIMIT_UP        0x07B9  充电上限 %
///   BATTERY_LIMIT_DOWN      0x07D0  充电下限 %
///   BATTERY_PROTECTION_MODE 0x07A6  保护模式 0x01=100% 0x11=80% 0x21=60%
///   BATTERY_PLATFORM_OVERRIDE 0x0770  平台覆盖 0x05=激活 0xFF=复位
///   PLATFORM_REAL_ID        0x07C3  平台 ID（Sp00fing 用 0x04）
///
/// 注意：BATTERY_PROTECTION_MODE 的 bit3 (0x08) 复用给触控板开关，写入时必须保留。
/// </summary>
public sealed class BatteryLimitController
{
    private const byte TouchpadBit = 0x08;

    private const byte ModeLongLife = 0x01;
    private const byte ModeBalance = 0x11;
    private const byte ModeStation = 0x21;

    private readonly EcTransport _ec;

    public BatteryLimitController(EcTransport ec)
    {
        _ec = ec;
    }

    /// <summary>读取当前电池阈值状态与真实充电情况</summary>
    public BatteryLimitState Read()
    {
        var power = BatteryPowerInfo.Read();

        return new BatteryLimitState(
            LimitUp: _ec.Read(EcRegisters.BatteryLimitUp),
            LimitDown: _ec.Read(EcRegisters.BatteryLimitDown),
            ProtectionMode: _ec.Read(EcRegisters.BatteryProtectionMode),
            PlatformOverride: _ec.Read(EcRegisters.BatteryPlatformOverride),
            PlatformRealId: _ec.Read(EcRegisters.PlatformRealId),
            ChargePercent: power.ChargePercent,
            Charging: power.Charging,
            ChargeRateMw: power.ChargeRateMw,
            DischargeRateMw: power.DischargeRateMw,
            AcOnline: power.AcOnline);
    }

    /// <summary>
    /// 设置充电上限。limit 常用值：100（长效）/ 80（日常）/ 60（长寿）。
    /// 返回是否写入成功（回读一致）。
    /// </summary>
    public bool SetLimit(byte limit, bool usePlatformOverride = false)
    {
        if (limit is not (60 or 80 or 100))
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "充电上限仅支持 60 / 80 / 100");
        }

        var downLimit = (byte)(limit - 5);

        // 1. 平台覆盖（本机需启用才能让 EC 接受非原生阈值）
        if (usePlatformOverride && limit < 95)
        {
            _ec.Write(EcRegisters.BatteryPlatformOverride, 0x05);
            _ec.Write(EcRegisters.PlatformRealId, 0x04);
            Thread.Sleep(60);
        }

        // 2. 写上下限
        _ec.Write(EcRegisters.BatteryLimitUp, limit);
        _ec.Write(EcRegisters.BatteryLimitDown, downLimit);
        Thread.Sleep(60);

        // 3. 原子更新保护模式，保留触控板位
        var modeCode = limit switch
        {
            100 => ModeLongLife,
            80 => ModeBalance,
            _ => ModeStation,
        };
        _ec.Modify(EcRegisters.BatteryProtectionMode,
            current => (byte)((modeCode & ~TouchpadBit) | (current & TouchpadBit)));

        Thread.Sleep(250);

        // 4. 回读验证
        return _ec.Read(EcRegisters.BatteryLimitUp) == limit
               && _ec.Read(EcRegisters.BatteryLimitDown) == downLimit
               && (_ec.Read(EcRegisters.BatteryProtectionMode) & ~TouchpadBit) == modeCode;
    }

    /// <summary>恢复 100% 满充并复位平台覆盖</summary>
    public bool RestoreFullCharge()
    {
        _ec.Write(EcRegisters.BatteryLimitUp, 100);
        _ec.Write(EcRegisters.BatteryLimitDown, 95);
        Thread.Sleep(60);

        _ec.Modify(EcRegisters.BatteryProtectionMode,
            current => (byte)((ModeLongLife & ~TouchpadBit) | (current & TouchpadBit)));

        Thread.Sleep(60);

        // 复位平台覆盖
        _ec.Write(EcRegisters.BatteryPlatformOverride, 0xFF);

        var curId = _ec.Read(EcRegisters.PlatformRealId);
        if (curId is 0x04 or 0x05)
        {
            _ec.Write(EcRegisters.PlatformRealId, 0x07);
        }

        Thread.Sleep(250);

        return _ec.Read(EcRegisters.BatteryLimitUp) == 100;
    }
}

/// <summary>从 Windows 电池驱动读取真实充放电状态</summary>
public sealed record BatteryPowerInfo(
    int ChargePercent,
    bool Charging,
    bool AcOnline,
    int ChargeRateMw,
    int DischargeRateMw,
    int RemainingCapacityMwh,
    int FullChargedCapacityMwh,
    int VoltageMv)
{
    public static BatteryPowerInfo Read()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\wmi", "SELECT * FROM BatteryStatus WHERE Active = TRUE");

            int percent = 0;
            bool charging = false;
            bool acOnline = false;
            int chargeRate = 0;
            int dischargeRate = 0;
            int remaining = 0;
            int voltage = 0;

            using var results1 = searcher.Get();
            foreach (System.Management.ManagementObject mo in results1)
            {
                using (mo)
                {
                    charging = Convert.ToBoolean(mo["Charging"] ?? false);
                    acOnline = Convert.ToBoolean(mo["PowerOnline"] ?? false);
                    chargeRate = Convert.ToInt32(mo["ChargeRate"] ?? 0);
                    dischargeRate = Convert.ToInt32(mo["DischargeRate"] ?? 0);
                    remaining = Convert.ToInt32(mo["RemainingCapacity"] ?? 0);
                    voltage = Convert.ToInt32(mo["Voltage"] ?? 0);
                    break;
                }
            }

            int full = 0;
            using var searcher2 = new System.Management.ManagementObjectSearcher(
                @"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");

            using var results2 = searcher2.Get();
            foreach (System.Management.ManagementObject mo in results2)
            {
                using (mo)
                {
                    full = Convert.ToInt32(mo["FullChargedCapacity"] ?? 0);
                    break;
                }
            }

            if (full > 0 && remaining > 0)
            {
                percent = (int)Math.Round(remaining * 100.0 / full);
            }

            return new BatteryPowerInfo(percent, charging, acOnline, chargeRate, dischargeRate, remaining, full, voltage);
        }
        catch
        {
            return new BatteryPowerInfo(0, false, false, 0, 0, 0, 0, 0);
        }
    }
}

public sealed record BatteryLimitState(
    byte LimitUp,
    byte LimitDown,
    byte ProtectionMode,
    byte PlatformOverride,
    byte PlatformRealId,
    int ChargePercent,
    bool Charging,
    int ChargeRateMw,
    int DischargeRateMw,
    bool AcOnline)
{
    /// <summary>
    /// 阈值是否真正生效：
    /// 已超上限且未在充电，说明阻断成功。
    /// </summary>
    public bool LimitEnforced =>
        AcOnline && !Charging && ChargeRateMw == 0 && ChargePercent >= LimitUp - 5;

    public string ModeDescription
    {
        get
        {
            // 屏蔽 bit3（触控板复用位）后再判定模式
            var clean = (byte)(ProtectionMode & ~0x08);
            return clean switch
            {
                ModeLongLife => "长效 100%",
                ModeBalance => "日常 80%",
                ModeStation => "长寿 60%",
                _ => $"其他 0x{clean:X2}",
            };
        }
    }

    private const byte ModeLongLife = 0x01;
    private const byte ModeBalance = 0x11;
    private const byte ModeStation = 0x21;
}
