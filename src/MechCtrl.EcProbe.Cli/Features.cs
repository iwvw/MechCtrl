using MechCtrl.Hardware;

internal static class Features
{
    public static int Run(string[] args)
    {
        using var ec = EcTransport.Open();
        if (!ec.IsAvailable)
        {
            Console.WriteLine("EC 不可用，需管理员权限");
            return 1;
        }

        var cmd = args.Length > 0 ? args[0] : "read";

        switch (cmd)
        {
            case "read":
                ReadAll(ec);
                break;
            case "cpu":
                return CpuTest(ec, args.Skip(1).ToArray());
            case "fan":
                FanTest(ec, args.Skip(1).ToArray());
                break;
            case "battery":
                return BatteryTest(ec, args.Skip(1).ToArray());
            case "touchpad":
                TouchpadTest(ec, args.Skip(1).ToArray());
                break;
            default:
                Console.WriteLine($"未知子命令: {cmd}");
                Console.WriteLine("用法: feat [read|cpu|fan|battery|touchpad]");
                return 2;
        }

        return 0;
    }

    private static void ReadAll(EcTransport ec)
    {
        Console.WriteLine("=== 四项功能当前状态 ===");
        Console.WriteLine();

        // 4. CPU 频率
        Console.WriteLine("── 4. CPU 频率 ──");
        var cpuState = new CpuFrequencyController().ReadState();
        Console.WriteLine($"  激活方案      {cpuState.ActiveSchemeGuid}");
        Console.WriteLine($"  睿频开关      {FormatBool(cpuState.TurboEnabled)}");
        Console.WriteLine($"  最大状态      {(cpuState.MaxProcessorPercent is int p ? $"{p}%" : "读取失败")}");
        Console.WriteLine($"  硬件最大频率  {cpuState.HardwareMaxMhz} MHz");
        Console.WriteLine($"  当前频率      {cpuState.CurrentMhz:F0} MHz");
        Console.WriteLine($"  折算上限      {cpuState.EffectiveMaxMhz} MHz");
        Console.WriteLine();

        // 5. 风扇曲线
        Console.WriteLine("── 5. 风扇曲线 ──");
        var fan = new FanCurveController(ec);
        var table = fan.ReadTable();
        Console.WriteLine($"  CPU 升温阈值  {FormatArray(table.CpuUpT)}");
        Console.WriteLine($"  CPU 降温阈值  {FormatArray(table.CpuDownT)}");
        Console.WriteLine($"  CPU 占空比    {FormatArray(table.CpuDuty)}");
        Console.WriteLine($"  GPU 升温阈值  {FormatArray(table.GpuUpT)}");
        Console.WriteLine($"  GPU 占空比    {FormatArray(table.GpuDuty)}");

        var iso = ec.Read(0x07C5);
        Console.WriteLine($"  FAN_ISOLATED  0x{iso:X2}  (bit7 独立输出={(iso & 0x80) != 0})");
        Console.WriteLine($"  50°C 时 CPU 占空比插值 = {table.InterpolateCpuDuty(50)}");
        Console.WriteLine($"  80°C 时 CPU 占空比插值 = {table.InterpolateCpuDuty(80)}");
        Console.WriteLine();

        // 6. 电池阈值
        Console.WriteLine("── 6. 电池充电阈值 ──");
        var battery = new BatteryLimitController(ec).Read();
        Console.WriteLine($"  充电上限      {battery.LimitUp}%");
        Console.WriteLine($"  充电下限      {battery.LimitDown}%");
        Console.WriteLine($"  保护模式      0x{battery.ProtectionMode:X2}  ({battery.ModeDescription})");
        Console.WriteLine($"  平台覆盖      0x{battery.PlatformOverride:X2}");
        Console.WriteLine($"  平台 ID       0x{battery.PlatformRealId:X2}");
        Console.WriteLine($"  当前电量      {(battery.ChargePercent >= 0 ? $"{battery.ChargePercent}%" : "未知")}");
        Console.WriteLine($"  AC 在线       {FormatBool(battery.AcOnline)}");
        Console.WriteLine($"  充电中        {FormatBool(battery.Charging)}");
        Console.WriteLine($"  充电速率      {battery.ChargeRateMw} mW");
        Console.WriteLine($"  放电速率      {battery.DischargeRateMw} mW");
        Console.WriteLine($"  阈值是否生效  {FormatBool(battery.LimitEnforced)}");
        Console.WriteLine();

        // 8. 触控板
        Console.WriteLine("── 8. 触控板锁定 ──");
        var touchpad = new TouchpadController(ec).Read();
        Console.WriteLine($"  注册表状态    {FormatBool(touchpad.RegistryEnabled)}");
        Console.WriteLine($"  EC 位状态     {FormatBool(touchpad.EcBitSet)}");
        Console.WriteLine($"  综合判定      {touchpad.IsEnabled}  ({touchpad.Description})");
    }

    private static int CpuTest(EcTransport ec, string[] args)
    {
        var ctrl = new CpuFrequencyController();

        if (args.Length == 0)
        {
            var s = ctrl.ReadState();
            Console.WriteLine($"睿频={FormatBool(s.TurboEnabled)}  最大状态={s.MaxProcessorPercent}%  " +
                              $"当前={s.CurrentMhz:F0}MHz / {s.HardwareMaxMhz}MHz");
            return 0;
        }

        switch (args[0])
        {
            case "turbo-off":
                Console.WriteLine($"关闭睿频... 结果={ctrl.SetTurboBoost(false)}");
                break;
            case "turbo-on":
                Console.WriteLine($"开启睿频... 结果={ctrl.SetTurboBoost(true)}");
                break;
            case "max":
                if (args.Length < 2 || !int.TryParse(args[1], out var pct) || pct is < 0 or > 100)
                {
                    Console.WriteLine("用法: feat cpu max <百分比 0-100>");
                    return 2;
                }

                Console.WriteLine($"设置最大状态 {pct}%... 结果={ctrl.SetMaxProcessorState(pct)}");
                break;
            case "restore":
                Console.WriteLine($"恢复默认方案... 结果={ctrl.RestoreDefaultScheme()}");
                ctrl.SetTurboBoost(true);
                ctrl.SetMaxProcessorState(100);
                break;
            default:
                Console.WriteLine($"未知子命令: {args[0]}");
                Console.WriteLine("用法: feat cpu [turbo-on|turbo-off|max <百分比>|restore]");
                return 2;
        }

        return 0;
    }

    private static void FanTest(EcTransport ec, string[] args)
    {
        var ctrl = new FanCurveController(ec);

        if (args.Length == 0)
        {
            var t = ctrl.ReadTable();
            Console.WriteLine($"CPU UpT: {FormatArray(t.CpuUpT)}");
            Console.WriteLine($"CPU Duty: {FormatArray(t.CpuDuty)}");
            return;
        }

        switch (args[0])
        {
            case "quiet":
                // 静音曲线：更低占空比，更高触发温度
                var quiet = new FanTable(
                    CpuUpT: new byte[] { 0, 60, 65, 70, 75, 80, 85, 90, 255, 255, 255, 255, 255, 255, 255, 255 },
                    CpuDownT: new byte[] { 50, 63, 68, 73, 78, 83, 88, 93, 255, 255, 255, 255, 255, 255, 255, 255 },
                    CpuDuty: new byte[] { 0, 50, 55, 65, 80, 100, 130, 170, 200, 200, 200, 200, 200, 200, 200, 200 },
                    GpuUpT: new byte[] { 0, 60, 65, 70, 75, 80, 85, 90, 255, 255, 255, 255, 255, 255, 255, 255 },
                    GpuDownT: new byte[] { 50, 63, 68, 73, 78, 83, 88, 93, 255, 255, 255, 255, 255, 255, 255, 255 },
                    GpuDuty: new byte[] { 0, 50, 55, 65, 80, 100, 130, 170, 200, 200, 200, 200, 200, 200, 200, 200 });

                Console.WriteLine("应用静音曲线...");
                ctrl.Apply(quiet);
                Console.WriteLine($"完成。回读 UpT: {FormatArray(ctrl.ReadTable().CpuUpT)}");
                break;

            case "aggressive":
                var aggressive = new FanTable(
                    CpuUpT: new byte[] { 0, 45, 50, 55, 60, 65, 70, 75, 255, 255, 255, 255, 255, 255, 255, 255 },
                    CpuDownT: new byte[] { 40, 48, 53, 58, 63, 68, 73, 78, 255, 255, 255, 255, 255, 255, 255, 255 },
                    CpuDuty: new byte[] { 0, 90, 110, 130, 150, 170, 190, 220, 240, 240, 240, 240, 240, 240, 240, 240 },
                    GpuUpT: new byte[] { 0, 45, 50, 55, 60, 65, 70, 75, 255, 255, 255, 255, 255, 255, 255, 255 },
                    GpuDownT: new byte[] { 40, 48, 53, 58, 63, 68, 73, 78, 255, 255, 255, 255, 255, 255, 255, 255 },
                    GpuDuty: new byte[] { 0, 90, 110, 130, 150, 170, 190, 220, 240, 240, 240, 240, 240, 240, 240, 240 });

                Console.WriteLine("应用激进曲线...");
                ctrl.Apply(aggressive);
                Console.WriteLine($"完成。回读 UpT: {FormatArray(ctrl.ReadTable().CpuUpT)}");
                break;

            case "restore":
                Console.WriteLine("恢复固件表...");
                ctrl.RestoreFirmwareTable();
                break;
        }
    }

    private static int BatteryTest(EcTransport ec, string[] args)
    {
        var ctrl = new BatteryLimitController(ec);

        if (args.Length == 0)
        {
            var s = ctrl.Read();
            Console.WriteLine($"上限={s.LimitUp}%  模式={s.ModeDescription}  电量={(s.ChargePercent >= 0 ? $"{s.ChargePercent}%" : "未知")}  " +
                              $"充电中={s.Charging}  生效={s.LimitEnforced}");
            return 0;
        }

        switch (args[0])
        {
            case "set":
                if (args.Length < 2 || !byte.TryParse(args[1], out var limit) || limit is not (60 or 80 or 100))
                {
                    Console.WriteLine("用法: feat battery set <60|80|100>");
                    return 2;
                }

                Console.WriteLine($"设置充电上限 {limit}%...");
                var ok = ctrl.SetLimit(limit);
                var after = ctrl.Read();
                Console.WriteLine($"  写入={ok}  回读上限={after.LimitUp}%  模式={after.ModeDescription}");
                break;

            case "restore":
                Console.WriteLine($"恢复满充... 结果={ctrl.RestoreFullCharge()}");
                break;

            default:
                Console.WriteLine($"未知子命令: {args[0]}");
                Console.WriteLine("用法: feat battery [set <60|80|100>|restore]");
                return 2;
        }

        return 0;
    }

    private static void TouchpadTest(EcTransport ec, string[] args)
    {
        var ctrl = new TouchpadController(ec);

        if (args.Length == 0)
        {
            var s = ctrl.Read();
            Console.WriteLine($"注册表={FormatBool(s.RegistryEnabled)}  EC={FormatBool(s.EcBitSet)}  " +
                              $"综合={s.IsEnabled}  ({s.Description})");
            return;
        }

        switch (args[0])
        {
            case "off":
                Console.WriteLine($"禁用触控板... 结果={ctrl.SetEnabled(false)}");
                break;
            case "on":
                Console.WriteLine($"启用触控板... 结果={ctrl.SetEnabled(true)}");
                break;
        }
    }

    private static string FormatArray(byte[] arr) =>
        string.Join(" ", arr.Select(b => b == 0xFF ? ".." : b.ToString()));

    private static string FormatBool(bool? value) => value switch
    {
        true => "是",
        false => "否",
        null => "未知",
    };
}
