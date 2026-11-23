namespace MechCtrl.Hardware;

/// <summary>
/// 风扇曲线控制器（同方 EC RAM 风扇表注入）。
///
/// EC 固件内置 16 级温度-转速映射表，可通过 RAM 覆盖：
///   CPU 升温阈值  0x0F00 (3840)  16 字节
///   CPU 降温阈值  0x0F10 (3856)  16 字节
///   CPU 占空比    0x0F20 (3872)  16 字节
///   GPU 升温阈值  0x0F30 (3888)  16 字节
///   GPU 降温阈值  0x0F40 (3904)  16 字节
///   GPU 占空比    0x0F50 (3920)  16 字节
///
/// 关键约束（open-revo 踩过的坑）：
///   · 第 0 级必须是 0x00（零转速待机），否则会锁死 100% 全速
///   · 温度阈值必须全部写入，留 0 会让 EC 认为任意温度都超第 15 级
///   · 写表前必须先置位 APExist，否则 EC 丢弃
///   · 先拉锁存脉冲，写完再提交
/// </summary>
public sealed class FanCurveController
{
    private const ushort CpuUptBase = 0x0F00;
    private const ushort CpuDowntBase = 0x0F10;
    private const ushort CpuDutyBase = 0x0F20;
    private const ushort GpuUptBase = 0x0F30;
    private const ushort GpuDowntBase = 0x0F40;
    private const ushort GpuDutyBase = 0x0F50;

    private const ushort AddrFanTableLatch = 0x07C6;
    private const ushort AddrFanIsolated = 0x07C5;
    private const byte FanTableLatchBit = 0x04;
    private const byte FanIsolatedBit = 0x80;

    private readonly EcTransport _ec;

    public FanCurveController(EcTransport ec)
    {
        _ec = ec;
    }

    /// <summary>读取当前 EC 中的风扇表</summary>
    public FanTable ReadTable()
    {
        var cpuUpt = new byte[16];
        var cpuDownt = new byte[16];
        var cpuDuty = new byte[16];
        var gpuUpt = new byte[16];
        var gpuDownt = new byte[16];
        var gpuDuty = new byte[16];

        for (var i = 0; i < 16; i++)
        {
            cpuUpt[i] = _ec.Read((ushort)(CpuUptBase + i));
            cpuDownt[i] = _ec.Read((ushort)(CpuDowntBase + i));
            cpuDuty[i] = _ec.Read((ushort)(CpuDutyBase + i));
            gpuUpt[i] = _ec.Read((ushort)(GpuUptBase + i));
            gpuDownt[i] = _ec.Read((ushort)(GpuDowntBase + i));
            gpuDuty[i] = _ec.Read((ushort)(GpuDutyBase + i));
        }

        return new FanTable(cpuUpt, cpuDownt, cpuDuty, gpuUpt, gpuDownt, gpuDuty);
    }

    /// <summary>
    /// 应用自定义风扇曲线。
    ///
    /// ⚠️ 本机（GM5PQ0A）实测不可用：EC 的 RAM 风扇表区域 (0x0F00-0x0F5F) 全为 0，
    /// 说明固件根本不读取这块 RAM。强行写入 FAN_ISOLATED (0x07C5) bit7 会让 EC
    /// 认为"应当使用软件表"，但因表内容为空，会导致风扇与模式状态机错乱，
    /// 表现为机身 Q-Key 模式键失效。
    ///
    /// 因此本方法默认拒绝执行。仅在确认目标机型支持 RAM 表注入时才可调用。
    /// </summary>
    /// <exception cref="NotSupportedException">本机不支持 RAM 风扇表注入</exception>
    public void Apply(FanTable table)
    {
        if (table.CpuUpT.Length != 16 || table.CpuDownT.Length != 16 || table.CpuDuty.Length != 16
            || table.GpuUpT.Length != 16 || table.GpuDownT.Length != 16 || table.GpuDuty.Length != 16)
        {
            throw new ArgumentException("风扇表 6 个数组长度必须一致且为 16", nameof(table));
        }

        if (!IsRamFanTableSupported())
        {
            throw new NotSupportedException(
                "本机 EC 不读取 RAM 风扇表（0x0F00 区域全为 0），写入会破坏模式状态机。已拒绝执行。");
        }

        var sanitized = table.Sanitize();

        // 1. 置位 APExist
        var ap = _ec.Read(EcRegisters.ApOemByte);
        if ((ap & 0x01) == 0)
        {
            _ec.Write(EcRegisters.ApOemByte, (byte)(ap | 0x01));
            Thread.Sleep(60);
        }

        // 2. 预拉锁存脉冲
        LatchFanTable(true);
        Thread.Sleep(30);

        // 3. 按 CPU UpT → CPU DownT → CPU Duty → GPU UpT → GPU DownT → GPU Duty 顺序写入
        WriteBlock(CpuUptBase, sanitized.CpuUpT);
        WriteBlock(CpuDowntBase, sanitized.CpuDownT);
        WriteBlock(CpuDutyBase, sanitized.CpuDuty);
        WriteBlock(GpuUptBase, sanitized.GpuUpT);
        WriteBlock(GpuDowntBase, sanitized.GpuDownT);
        WriteBlock(GpuDutyBase, sanitized.GpuDuty);

        // 4. 断言硬件独立输出，让 EC 使用 RAM 表而非固件表
        var iso = _ec.Read(AddrFanIsolated);
        if ((iso & FanIsolatedBit) == 0)
        {
            _ec.Write(AddrFanIsolated, (byte)(iso | FanIsolatedBit));
        }

        Thread.Sleep(30);

        // 5. 释放锁存
        LatchFanTable(false);

        // 6. 仅置位 AP Oem 的 bit0,bit7 保持原值（与 open-revo 一致）
        var ap2 = _ec.Read(EcRegisters.ApOemByte);
        _ec.Write(EcRegisters.ApOemByte, (byte)(ap2 | 0x01));
    }

    /// <summary>
    /// 探测 EC 是否真的提供 RAM 风扇表。
    /// 判据：0x0F00 区域是否存在非零数据。
    /// 全 0 说明固件不用这块 RAM，写入无意义且有害。
    /// </summary>
    public bool IsRamFanTableSupported()
    {
        var table = ReadTable();

        return table.CpuUpT.Any(v => v != 0)
               || table.CpuDuty.Any(v => v != 0)
               || table.GpuUpT.Any(v => v != 0)
               || table.GpuDuty.Any(v => v != 0);
    }

    /// <summary>恢复 EC 固件内置表（关闭独立输出）</summary>
    public void RestoreFirmwareTable()
    {
        var iso = _ec.Read(AddrFanIsolated);
        _ec.Write(AddrFanIsolated, (byte)(iso & ~FanIsolatedBit));
        Thread.Sleep(60);

        LatchFanTable(true);
        Thread.Sleep(30);
        LatchFanTable(false);
    }

    private void WriteBlock(ushort baseAddr, byte[] data)
    {
        var entries = new List<(ushort, byte)>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            entries.Add(((ushort)(baseAddr + i), data[i]));
        }

        foreach (var (addr, value) in entries)
        {
            _ec.Write(addr, value);
        }
    }

    private void LatchFanTable(bool enable)
    {
        var current = _ec.Read(AddrFanTableLatch);
        var target = enable
            ? (byte)(current | FanTableLatchBit)
            : (byte)(current & ~FanTableLatchBit);

        if (target != current)
        {
            _ec.Write(AddrFanTableLatch, target);
        }
    }
}

public sealed record FanTable(
    byte[] CpuUpT,
    byte[] CpuDownT,
    byte[] CpuDuty,
    byte[] GpuUpT,
    byte[] GpuDownT,
    byte[] GpuDuty)
{
    /// <summary>
    /// 修正危险值：
    ///   · 第 0 级强制 0（零转速待机）
    ///   · 温度阈值不能全 0（否则 EC 判定任意温度超 15 级，锁死全速）
    /// </summary>
    public FanTable Sanitize()
    {
        EnsureNotAllZero(CpuUpT, nameof(CpuUpT));
        EnsureNotAllZero(CpuDownT, nameof(CpuDownT));
        EnsureNotAllZero(GpuUpT, nameof(GpuUpT));
        EnsureNotAllZero(GpuDownT, nameof(GpuDownT));

        var cpuUpt = (byte[])CpuUpT.Clone();
        var cpuDownt = (byte[])CpuDownT.Clone();
        var cpuDuty = (byte[])CpuDuty.Clone();
        var gpuUpt = (byte[])GpuUpT.Clone();
        var gpuDownt = (byte[])GpuDownT.Clone();
        var gpuDuty = (byte[])GpuDuty.Clone();

        cpuUpt[0] = 0;
        gpuUpt[0] = 0;

        if (cpuDownt[0] == 0)
        {
            cpuDownt[0] = 40;
        }

        if (gpuDownt[0] == 0)
        {
            gpuDownt[0] = 40;
        }

        // 温度阈值必须单调递增，否则 EC 可能死循环
        EnsureMonotonic(cpuUpt);
        EnsureMonotonic(cpuDownt);
        EnsureMonotonic(gpuUpt);
        EnsureMonotonic(gpuDownt);

        return new FanTable(cpuUpt, cpuDownt, cpuDuty, gpuUpt, gpuDownt, gpuDuty);
    }

    private static void EnsureNotAllZero(byte[] values, string name)
    {
        if (values.All(v => v == 0))
        {
            throw new InvalidOperationException(
                $"风扇表 {name} 温度阈值全为 0,EC 会判定任意温度超第 15 级并锁死风扇全速,已拒绝执行。");
        }
    }

    private static void EnsureMonotonic(byte[] values)
    {
        for (var i = 1; i < values.Length; i++)
        {
            // 0xFF 是"表结束"标记，跳过
            if (values[i] == 0xFF || values[i - 1] == 0xFF)
            {
                continue;
            }

            if (values[i] < values[i - 1])
            {
                values[i] = values[i - 1];
            }
        }
    }

    /// <summary>按温度插值出 CPU 占空比（0-255）</summary>
    public byte InterpolateCpuDuty(double celsius)
    {
        return Interpolate(CpuUpT, CpuDuty, celsius);
    }

    public byte InterpolateGpuDuty(double celsius)
    {
        return Interpolate(GpuUpT, GpuDuty, celsius);
    }

    private static byte Interpolate(byte[] temps, byte[] duties, double celsius)
    {
        if (celsius <= temps[0])
        {
            return duties[0];
        }

        for (var i = 0; i < temps.Length - 1; i++)
        {
            if (temps[i] == 0xFF)
            {
                return duties[i];
            }

            var t1 = temps[i];
            var t2 = temps[i + 1] == 0xFF ? (byte)110 : temps[i + 1];

            if (celsius >= t1 && celsius <= t2)
            {
                if (t2 == t1)
                {
                    return duties[i];
                }

                var ratio = (celsius - t1) / (t2 - t1);
                var d1 = duties[i];
                var d2 = duties[i + 1];
                return (byte)Math.Clamp(d1 + (d2 - d1) * ratio, 0, 255);
            }
        }

        return duties[^1];
    }
}
