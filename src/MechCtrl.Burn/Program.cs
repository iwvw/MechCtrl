using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

if (args.Length > 0 && args[0] == "temp")
{
    Console.WriteLine("=== 温度传感器探测 ===");
    ProbeTemps();
    return 0;
}

Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine("=== CPU 功耗/频率/温度实时采样（RAPL + PDH）===");
Console.WriteLine();

var pdh = new PdhSampler();
if (!pdh.IsReady)
{
    Console.WriteLine("PDH 初始化失败，回退到仅 RAPL。");
}

var rapl = RaplReader.TryOpen();
Console.WriteLine(rapl is null ? "RAPL: 不可用（需管理员）" : "RAPL: 已打开");
Console.WriteLine();

var seconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 15;
var burnExe = @"E:\Code\mechctrl\src\MechCtrl.Burn\bin\Release\net10.0\MechCtrl.Burn.exe";
var burn = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
{
    FileName = burnExe,
    Arguments = seconds.ToString(),
    UseShellExecute = false,
    CreateNoWindow = true,
});

Console.WriteLine($"压测已启动 {seconds}s");
Console.WriteLine($"{"时间",-8} {"封装功耗",10} {"IA核功耗",10} {"频率%",8} {"温度",8}");
Console.WriteLine(new string('-', 52));

var start = DateTime.Now;
double prevEnergy = 0;
var prevTime = 0L;
var first = true;

while (burn is { HasExited: false })
{
    var (energy, elapsed) = rapl?.Read() ?? (0, 0);
    if (!first && elapsed > prevTime)
    {
        var watts = (energy - prevEnergy) / (elapsed - prevTime);
        var perf = pdh.ReadPerfPercent();
        var temp = ProbeTempCelsius();
        Console.WriteLine($"{DateTime.Now:HH:mm:ss} {watts,9:N1}W {"-",9} {perf,7:N0}% {temp,7:N0}C");
    }

    prevEnergy = energy;
    prevTime = elapsed;
    first = false;
    Thread.Sleep(1000);
}

burn?.WaitForExit();
Console.WriteLine();
Console.WriteLine("压测结束");
pdh.Dispose();
rapl?.Dispose();
return 0;

static double ProbeTempCelsius()
{
    try
    {
        using var searcher = new System.Management.ManagementObjectSearcher(
            @"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
        var max = 0.0;
        foreach (System.Management.ManagementObject mo in searcher.Get())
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
        var i = 0;
        foreach (System.Management.ManagementObject mo in searcher.Get())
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

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
        IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code,
        byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint ret, IntPtr ov);

    private readonly SafeFileHandle _handle;
    private double _lastEnergy;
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
        var energy = (msr & 0xFFFFFFFF) / 1000.0 / 1000.0;
        var now = Environment.TickCount64;

        double watts = 0;
        if (_lastTimestamp != 0 && now > _lastTimestamp)
        {
            var dt = (now - _lastTimestamp) / 1000.0;
            var de = energy - _lastEnergy;
            if (de < 0)
            {
                de += 262144;
            }
            watts = de / dt;
        }

        _lastEnergy = energy;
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
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint fmt, IntPtr type, out double value);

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
        return PdhGetFormattedCounterValue(_counter, 0x00000200, IntPtr.Zero, out var v) == 0 ? v : 0;
    }

    public void Dispose()
    {
        if (IsReady)
        {
            PdhCloseQuery(_query);
        }
    }
}
