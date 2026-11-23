using System.Diagnostics;
using System.Text.RegularExpressions;

namespace MechCtrl.Hardware;

public sealed record GpuTelemetry(
    string Name,
    string DriverVersion,
    int TemperatureC,
    int UtilizationPercent,
    int MemoryTotalMb,
    int MemoryUsedMb,
    double PowerWatts,
    double PowerLimitWatts,
    double PowerDefaultWatts,
    double PowerMaxWatts,
    int CoreClockMhz,
    int MemClockMhz)
{
    public static GpuTelemetry? Query()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=name,driver_version,temperature.gpu,utilization.gpu," +
                            "memory.total,memory.used,power.draw,power.limit,power.default_limit,power.max_limit," +
                            "clocks.current.graphics,clocks.current.memory --format=csv,noheader,nounits",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(3000);

            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            var parts = output.Trim().Split(',');
            if (parts.Length < 12)
            {
                return null;
            }

            static int Int(string s) => int.TryParse(s.Trim(), out var v) ? v : 0;
            static double Dbl(string s) => double.TryParse(s.Trim(), out var v) ? v : 0;

            return new GpuTelemetry(
                parts[0].Trim(),
                parts[1].Trim(),
                Int(parts[2]),
                Int(parts[3]),
                Int(parts[4]),
                Int(parts[5]),
                Dbl(parts[6]),
                Dbl(parts[7]),
                Dbl(parts[8]),
                Dbl(parts[9]),
                Int(parts[10]),
                Int(parts[11]));
        }
        catch
        {
            return null;
        }
    }
}

public sealed record CpuInfo(string Name, int Cores, int LogicalProcessors, int MaxClockMhz)
{
    public static CpuInfo? Query()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = key?.GetValue("ProcessorNameString") as string ?? "Unknown";

            return new CpuInfo(
                Regex.Replace(name, @"\s+", " ").Trim(),
                Environment.ProcessorCount,
                Environment.ProcessorCount,
                key?.GetValue("~MHz") is int mhz ? mhz : 0);
        }
        catch
        {
            return null;
        }
    }
}

public sealed record ThermalInfo(double MaxCelsius, string Zone)
{
    public static ThermalInfo? Query()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\WMI", "SELECT CurrentTemperature, InstanceName FROM MSAcpi_ThermalZoneTemperature");

            double max = 0;
            string zone = string.Empty;

            using var results = searcher.Get();
            foreach (System.Management.ManagementObject mo in results)
            {
                using (mo)
                {
                    var raw = Convert.ToDouble(mo["CurrentTemperature"]);
                    var celsius = raw / 10.0 - 273.15;
                    if (celsius > max && celsius < 130)
                    {
                        max = celsius;
                        zone = mo["InstanceName"] as string ?? string.Empty;
                    }
                }
            }

            return max > 0 ? new ThermalInfo(max, zone) : null;
        }
        catch
        {
            return null;
        }
    }
}
