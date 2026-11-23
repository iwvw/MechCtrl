using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

Console.OutputEncoding = System.Text.Encoding.UTF8;

if (args.Length > 0 && args[0] == "temp")
{
    Console.WriteLine("=== 温度传感器探测 ===");
    ProbeTemps();
    return 0;
}

if (args.Length > 0 && args[0] == "load")
{
    var loadSeconds = args.Length > 1 && int.TryParse(args[1], out var ls) ? ls : 15;
    RunLoad(loadSeconds);
    return 0;
}

Console.WriteLine("=== CPU 功耗/频率/温度实时采样(RAPL + PDH)===");
Console.WriteLine();

var pdh = new PdhSampler();
if (!pdh.IsReady)
{
    Console.WriteLine("PDH 初始化失败,回退到仅 RAPL。");
}

var rapl = RaplReader.TryOpen();
Console.WriteLine(rapl is null ? "RAPL: 不可用(需管理员)" : "RAPL: 已打开");
Console.WriteLine();

var seconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 15;
var self = Environment.ProcessPath;

System.Diagnostics.Process? burn = null;
if (self is not null)
{
    try
    {
        burn = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = self,
            Arguments = $"load {seconds}",
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"无法启动负载进程: {ex.Message}");
    }
}

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    TryKill(burn);
};

Console.WriteLine($"压测已启动 {seconds}s");
Console.WriteLine($"{"时间",-8} {"封装功耗",10} {"IA核功耗",10} {"频率%",8} {"温度",8}");
Console.WriteLine(new string('-', 52));

var deadline = DateTime.Now.AddSeconds(seconds + 5);
var first = true;

while (burn is { HasExited: false } && DateTime.Now < deadline)
{
    var watts = rapl?.Read().Watts ?? 0;

    if (!first)
    {
        var perf = pdh.ReadPerfPercent();
        var temp = ProbeTempCelsius();
        Console.WriteLine($"{DateTime.Now:HH:mm:ss} {watts,9:N1}W {"-",9} {perf,7:N0}% {temp,7:N0}C");
    }

    first = false;
    Thread.Sleep(1000);
}

TryKill(burn);
Console.WriteLine();
Console.WriteLine("压测结束");
pdh.Dispose();
rapl?.Dispose();
return 0;

static void RunLoad(int seconds)
{
    if (seconds <= 0)
    {
        return;
    }

    var deadline = Environment.TickCount64 + seconds * 1000L;
    var threads = Math.Max(1, Environment.ProcessorCount);
    var workers = new Thread[threads];

    for (var i = 0; i < threads; i++)
    {
        workers[i] = new Thread(() =>
        {
            var acc = 1.0;
            while (Environment.TickCount64 < deadline)
            {
                for (var k = 0; k < 200_000; k++)
                {
                    acc = Math.Sqrt(acc * 1.0000001 + 1.0);
                }

                if (acc > 1e12)
                {
                    acc = 1.0;
                }
            }
        })
        {
            IsBackground = true,
        };
        workers[i].Start();
    }

    foreach (var worker in workers)
    {
        worker.Join();
    }
}

static void TryKill(System.Diagnostics.Process? process)
{
    try
    {
        if (process is { HasExited: false })
        {
            process.Kill(entireProcessTree: true);
        }
    }
    catch
    {
    }
}

static double ProbeTempCelsius()
{
    try
    {
        using var searcher = new System.Management.ManagementObjectSearcher(
            @"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
        using var results = searcher.Get();
        var max = 0.0;
        foreach (System.Management.ManagementObject mo in results)
        {
            var t = Convert.ToDouble(mo["CurrentTemperature"]);
            var c = t / 10.0 - 273.15;
            if (c > max && c < 120)
            {
                max = c;
            }
        }

        return max;
    }
    catch
    {
        return 0;
    }
}

static void ProbeTemps()
{
    try
    {
        using var searcher = new System.Management.ManagementObjectSearcher(
            @"root\WMI", "SELECT * FROM MSAcpi_ThermalZoneTemperature");
        using var results = searcher.Get();
        var i = 0;
        foreach (System.Management.ManagementObject mo in results)
        {
            var t = Convert.ToDouble(mo["CurrentTemperature"]);
            Console.WriteLine($"  zone{i}: {t / 10.0 - 273.15:N1}C  (raw {t:N0})  {mo["InstanceName"]}");
            i++;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  失败: {ex.Message}");
    }
}

internal sealed class RaplReader : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 1;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint IoctlReadMsr = 0x80002030;
    private const uint MsrRaplPkgEnergyStatus = 0x611;
    private const double EnergyUnitJoules = 1e-6;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
        IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code,
        byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint ret, IntPtr ov);

    private readonly SafeFileHandle _handle;
    private ulong _lastRaw;
    private long _lastTimestamp;

    private RaplReader(SafeFileHandle h) => _handle = h;

    public static RaplReader? TryOpen()
    {
        try
        {
            var h = CreateFileW(@"\\.\EnergyDriver", GenericRead, FileShareRead, IntPtr.Zero,
                OpenExisting, FileAttributeNormal, IntPtr.Zero);
            if (!h.IsInvalid)
            {
                var r = new RaplReader(h);
                r.Read();
                return r;
            }
        }
        catch
        {
        }

        return null;
    }

    public (double Watts, long Timestamp) Read()
    {
        var inBuf = new byte[4];
        BitConverter.GetBytes(MsrRaplPkgEnergyStatus).CopyTo(inBuf, 0);
        var outBuf = new byte[8];
        if (!DeviceIoControl(_handle, IoctlReadMsr, inBuf, 4, outBuf, 8, out _, IntPtr.Zero))
        {
            return (0, _lastTimestamp);
        }

        var msr = BitConverter.ToUInt64(outBuf, 0);
        var raw = msr & 0xFFFFFFFF;
        var now = Environment.TickCount64;

        double watts = 0;
        if (_lastTimestamp != 0 && now > _lastTimestamp)
        {
            var dt = (now - _lastTimestamp) / 1000.0;
            var rawDelta = (raw - _lastRaw) & 0xFFFFFFFF;
            watts = rawDelta * EnergyUnitJoules / dt;
        }

        _lastRaw = raw;
        _lastTimestamp = now;
        return (watts, now);
    }

    public void Dispose() => _handle.Dispose();
}

internal sealed class PdhSampler : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? src, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint fmt, IntPtr type, out PdhFmtCounterValue value);

    [StructLayout(LayoutKind.Explicit)]
    private struct PdhFmtCounterValue
    {
        [FieldOffset(0)]
        public uint CStatus;

        [FieldOffset(8)]
        public double DoubleValue;
    }

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    private readonly IntPtr _query;
    private readonly IntPtr _counter;

    public bool IsReady { get; }

    public PdhSampler()
    {
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0)
            {
                return;
            }

            if (PdhAddEnglishCounterW(_query,
                    @"\Processor Information(_Total)\% Processor Performance",
                    IntPtr.Zero, out _counter) != 0)
            {
                PdhCloseQuery(_query);
                return;
            }

            PdhCollectQueryData(_query);
            Thread.Sleep(300);
            PdhCollectQueryData(_query);
            IsReady = true;
        }
        catch
        {
            IsReady = false;
        }
    }

    public double ReadPerfPercent()
    {
        if (!IsReady)
        {
            return 0;
        }

        PdhCollectQueryData(_query);
        return PdhGetFormattedCounterValue(_counter, 0x00000200, IntPtr.Zero, out var v) == 0 ? v.DoubleValue : 0;
    }

    public void Dispose()
    {
        if (IsReady)
        {
            PdhCloseQuery(_query);
        }
    }
}