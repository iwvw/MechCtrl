using MechCtrl.Hardware;

internal static class Probe
{
    public static int Run(string[] args)
    {
        var command = args.Length > 0 ? args[0] : "all";

        if (command is not ("all" or "probe" or "battery"))
        {
            Console.WriteLine($"未知命令: {command}");
            Console.WriteLine("用法: probe [all|probe|battery]");
            return 2;
        }

        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用，需管理员权限。");
            return 1;
        }

        if (command is "all" or "probe")
        {
            RunFullProbe(ec);
        }

        if (command is "all" or "battery")
        {
            RunBatteryProbe(ec);
        }

        return 0;
    }

    static void RunFullProbe(EcTransport ec)
{
    var id = HardwareIdentity.Read();
    var flags = SupportFlags.FromEc(ec);
    var power = SystemPowerInfo.Read();
    var cpu = CpuInfo.Query();
    var gpu = GpuTelemetry.Query();
    var thermal = ThermalInfo.Query();

    Section("机型");
    Console.WriteLine($"系统      : {id.SystemManufacturer} {id.SystemProductName}");
    Console.WriteLine($"主板      : {id.BaseBoardManufacturer} {id.BaseBoardProduct}");
    Console.WriteLine($"BIOS      : {id.BiosVersion} ({id.BiosReleaseDate})");
    Console.WriteLine($"CPU       : {cpu?.Name ?? "未知"}  逻辑核 {cpu?.LogicalProcessors ?? 0}");
    Console.WriteLine($"GPU       : {gpu?.Name ?? "未检测到"}");
    Console.WriteLine($"EC 通道   : {ec.Kind}");

    Section("能力矩阵 (EC 自述)");
    Console.WriteLine($"SUPPORT1 = 0x{flags.RawByte1:X2}   SUPPORT2 = 0x{flags.RawByte2:X2}   SUPPORT6 = 0x{flags.RawByte6:X2}");
    Console.WriteLine($"风扇强冷  : {Yn(flags.FanBoost)}     尾部光带 : {Yn(flags.Lightbar)}");
    Console.WriteLine($"Win 键锁  : {Yn(flags.WinKeyLock)}     Fn 锁    : {Yn(flags.FnLock)}");
    Console.WriteLine($"电池阈值  : {Yn(flags.BatteryChargeLimit)}     RGB 键盘 : {Yn(flags.RgbKeyboard)}");
    Console.WriteLine($"外置水冷  : {Yn(flags.WaterCooler)}");

    Section("电源与电池");
    Console.WriteLine($"AC 在线   : {power.AcOnline}    充电中: {power.Charging}    电量: {(power.BatteryPercent >= 0 ? $"{power.BatteryPercent}%" : "未知")}");
    Console.WriteLine($"EC POWER_STATUS (0x07CC) = 0x{ec.Read(EcRegisters.PowerStatus):X2}  ← 与本机实际不符");
    Console.WriteLine($"EC 电池保护模式 = 0x{ec.Read(EcRegisters.BatteryProtectionMode):X2}");
    Console.WriteLine($"EC 电池上限/下限 = {ec.Read(EcRegisters.BatteryLimitUp)}% / {ec.Read(EcRegisters.BatteryLimitDown)}%");

    Section("风扇与温度");
    var t = PowerTelemetry.Read(ec);
    Console.WriteLine($"CPU 风扇  : {t.CpuFanRpm} RPM");
    Console.WriteLine($"GPU 风扇  : {t.GpuFanRpm} RPM");
    Console.WriteLine($"温度      : {(thermal is null ? "不可用" : $"{thermal.MaxCelsius:N1}°C ({thermal.Zone})")}");
    if (gpu is not null)
    {
        Console.WriteLine($"GPU 温度  : {gpu.TemperatureC}°C   利用率 {gpu.UtilizationPercent}%");
    }

    Section("功耗模式");
    Console.WriteLine($"MODE_INDEX = 0x{t.RawModeByte:X2}  →  {t.Mode}");
    Console.WriteLine($"FAN_BOOST_CLAMP = 0x{ec.Read(EcRegisters.FanBoostClamp):X2}  (bit6 强冷={t.FanBoost}, 低 4 位为 Q-Key LED 色码)");
    Console.WriteLine($"STATUS_BYTE = 0x{ec.Read(EcRegisters.StatusByte):X2}");
    Console.WriteLine($"AP_OEM_BYTE = 0x{ec.Read(EcRegisters.ApOemByte):X2}  (bit0 APExist = {(ec.Read(EcRegisters.ApOemByte) & 0x01)})");

    Section("出厂功耗墙");
    Console.WriteLine($"{"模式",-10} {"PL1",6} {"PL2",6} {"PL4",6} {"TCC",5}");
    foreach (var mode in new[] { PowerMode.Office, PowerMode.Balance, PowerMode.Turbo })
    {
        var limits = PowerLimitTriplet.Read(ec, mode);
        if (limits is null)
        {
            Console.WriteLine($"{mode,-10} 读取失败");
            continue;
        }
        Console.WriteLine($"{mode,-10} {limits.Pl1,5}W {limits.Pl2,5}W {limits.Pl4,5}W {limits.Tcc,4}°");
    }

    Section("Custom 功耗墙");
    Console.WriteLine($"CUSTOM_MODE (0x0706) = 0x{ec.Read(0x0706):X2}   (65=开启, 64=关闭)");
    Console.WriteLine($"PL1 = {ec.Read(EcRegisters.CustomPl1)}W   PL2 = {ec.Read(EcRegisters.CustomPl2)}W   " +
                      $"PL4 = {ec.Read(EcRegisters.CustomPl4)}W   TCC = {ec.Read(EcRegisters.CustomTcc)}");

    if (gpu is not null)
    {
        Section("GPU 功耗");
        Console.WriteLine($"当前功耗  : {gpu.PowerWatts:N1} W");
        Console.WriteLine($"默认上限  : {gpu.PowerDefaultWatts:N1} W");
        Console.WriteLine($"最大上限  : {gpu.PowerMaxWatts:N1} W");
        Console.WriteLine($"显存      : {gpu.MemoryUsedMb} / {gpu.MemoryTotalMb} MB");
        Console.WriteLine($"核心/显存频率: {gpu.CoreClockMhz} / {gpu.MemClockMhz} MHz");
        Console.WriteLine($"驱动      : {gpu.DriverVersion}");
    }

    Section("外设开关寄存器");
    Console.WriteLine($"FN_LOCK     (0x074E) = 0x{ec.Read(EcRegisters.FnLock):X2}");
    Console.WriteLine($"AC_RECOVERY (0x0726) = 0x{ec.Read(EcRegisters.AcRecovery):X2}");
    Console.WriteLine($"CAMERA      (0x0727) = 0x{ec.Read(EcRegisters.CameraCutoff):X2}  (bit5 置位 = 摄像头已断电)");
    Console.WriteLine($"BACKLIGHT   (0x078C) = 0x{ec.Read(EcRegisters.BacklightWhite):X2}");

    Section("键盘灯控 (ITE HID)");
    Console.WriteLine("EC 自述支持 RGB 键盘，但未发现 VID_048D 的 HID 设备。");
    Console.WriteLine("→ 需要进一步枚举 HID 接口确认灯控总线。");
}

    static void RunBatteryProbe(EcTransport ec)
{
    Section("电池阈值写入测试");

    var flags = SupportFlags.FromEc(ec);
    if (!flags.BatteryChargeLimit)
    {
        Console.WriteLine("EC 能力字节 SUPPORT2 bit6 = 0，声明不支持电池阈值。");
        Console.WriteLine($"SUPPORT2 = 0x{flags.RawByte2:X2}");
        Console.WriteLine();
        Console.WriteLine("但当前 BATTERY_LIMIT_UP 读数为 " +
                          $"{ec.Read(EcRegisters.BatteryLimitUp)}%，BATTERY_PROTECTION_MODE = " +
                          $"0x{ec.Read(EcRegisters.BatteryProtectionMode):X2}。");
        Console.WriteLine("存在矛盾：需实测写入能否生效。");
        Console.WriteLine();

        var origUp = ec.Read(EcRegisters.BatteryLimitUp);
        var origMode = ec.Read(EcRegisters.BatteryProtectionMode);

        Console.WriteLine($"原始: LIMIT_UP={origUp}%  PROT_MODE=0x{origMode:X2}");
        Console.WriteLine("尝试写入 LIMIT_UP = 80%（仅改上限，不动平台覆盖）...");

        ec.Write(EcRegisters.BatteryLimitUp, 80);
        Thread.Sleep(500);
        var afterUp = ec.Read(EcRegisters.BatteryLimitUp);
        Console.WriteLine($"回读: LIMIT_UP={afterUp}%  写入生效={afterUp == 80}");

        // 恢复
        ec.Write(EcRegisters.BatteryLimitUp, origUp);
        Thread.Sleep(300);
        Console.WriteLine($"已恢复 LIMIT_UP={ec.Read(EcRegisters.BatteryLimitUp)}%");
    }
    else
    {
        Console.WriteLine("EC 声明支持电池阈值，可正常写入。");
    }
}

    static void Section(string title)
{
    Console.WriteLine();
    Console.WriteLine($"── {title} ──");
}

    static string Yn(bool v) => v ? "支持" : "不支持";
}
