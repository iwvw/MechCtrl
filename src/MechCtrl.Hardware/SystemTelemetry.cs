using System.Diagnostics;
using System.Globalization;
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

            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(3000))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                return null;
            }

            var output = stdout.GetAwaiter().GetResult();
            _ = stderr.GetAwaiter().GetResult();

            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            var firstLine = output.Trim().Split('\n')[0].Trim();
            var parts = firstLine.Split(',');
            if (parts.Length < 12)
            {
                return null;
            }

            static int Int(string s) => int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
            static double Dbl(string s) => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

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
                PhysicalCores(),
                Environment.ProcessorCount,
                key?.GetValue("~MHz") is int mhz ? mhz : 0);
        }
        catch
        {
            return null;
        }
    }

    private static int PhysicalCores()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\CIMV2", "SELECT NumberOfCores FROM Win32_Processor");

            var total = 0;

            using var results = searcher.Get();
            foreach (System.Management.ManagementObject mo in results)
            {
                using (mo)
                {
                    if (mo["NumberOfCores"] is not null)
                    {
                        total += Convert.ToInt32(mo["NumberOfCores"]);
                    }
                }
            }

            return total > 0 ? total : Environment.ProcessorCount;
        }
        catch
        {
            return Environment.ProcessorCount;
        }
    }
}

public sealed record ThermalInfo(double MaxCelsius, string Zone)
{
    public static ThermalInfo? Query() => QueryPerformanceCounters() ?? QueryWmi();

    private static ThermalInfo? QueryPerformanceCounters()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Name, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");

            double max = 0;
            string zone = string.Empty;
            double maxCpu = 0;
            string cpuZone = string.Empty;

            using var results = searcher.Get();
            foreach (System.Management.ManagementObject mo in results)
            {
                using (mo)
                {
                    if (mo["HighPrecisionTemperature"] is null)
                    {
                        continue;
                    }

                    var celsius = Convert.ToDouble(mo["HighPrecisionTemperature"]) / 10.0 - 273.15;
                    var name = mo["Name"] as string ?? string.Empty;

                    if (celsius > max && celsius < 130)
                    {
                        max = celsius;
                        zone = name;
                    }

                    if (IsCpuZone(name) && celsius > maxCpu && celsius < 130)
                    {
                        maxCpu = celsius;
                        cpuZone = name;
                    }
                }
            }

            if (maxCpu > 0)
            {
                return new ThermalInfo(maxCpu, cpuZone);
            }

            return max > 0 ? new ThermalInfo(max, zone) : null;
        }
        catch
        {
            return null;
        }
    }

    private static ThermalInfo? QueryWmi()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\WMI", "SELECT CurrentTemperature, InstanceName FROM MSAcpi_ThermalZoneTemperature");

            double max = 0;
            string zone = string.Empty;
            double maxCpu = 0;
            string cpuZone = string.Empty;

            using var results = searcher.Get();
            foreach (System.Management.ManagementObject mo in results)
            {
                using (mo)
                {
                    var raw = Convert.ToDouble(mo["CurrentTemperature"]);
                    var celsius = raw / 10.0 - 273.15;
                    var instance = mo["InstanceName"] as string ?? string.Empty;

                    if (celsius > max && celsius < 130)
                    {
                        max = celsius;
                        zone = instance;
                    }

                    if (IsCpuZone(instance) && celsius > maxCpu && celsius < 130)
                    {
                        maxCpu = celsius;
                        cpuZone = instance;
                    }
                }
            }

            if (maxCpu > 0)
            {
                return new ThermalInfo(maxCpu, cpuZone);
            }

            return max > 0 ? new ThermalInfo(max, zone) : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsCpuZone(string instance) =>
        instance.Contains("ECTZ", StringComparison.OrdinalIgnoreCase) ||
        instance.Contains("TZ00", StringComparison.OrdinalIgnoreCase) ||
        instance.Contains("CPU", StringComparison.OrdinalIgnoreCase);
}
