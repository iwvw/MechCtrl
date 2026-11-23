using System.Runtime.InteropServices;
using System.Text;

namespace MechCtrl.Hardware;

internal static class Nvml
{
    private const string DllName = "nvml.dll";

    public const int Success = 0;

    [DllImport(DllName, EntryPoint = "nvmlInit_v2")]
    public static extern int Init();

    [DllImport(DllName, EntryPoint = "nvmlShutdown")]
    public static extern int Shutdown();

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetCount_v2")]
    public static extern int GetCount(out uint count);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    public static extern int GetHandleByIndex(uint index, out IntPtr handle);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetName")]
    public static extern int GetName(IntPtr handle, StringBuilder name, uint length);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetTemperature")]
    public static extern int GetTemperature(IntPtr handle, int sensorType, out uint temp);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetUtilizationRates")]
    public static extern int GetUtilization(IntPtr handle, out NvmlUtilization utilization);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetPowerUsage")]
    public static extern int GetPowerUsage(IntPtr handle, out uint milliwatts);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetPowerManagementLimit")]
    public static extern int GetPowerLimit(IntPtr handle, out uint milliwatts);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetPowerManagementDefaultLimit")]
    public static extern int GetPowerDefaultLimit(IntPtr handle, out uint milliwatts);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetPowerManagementLimitConstraints")]
    public static extern int GetPowerLimitConstraints(IntPtr handle, out uint min, out uint max);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetClockInfo")]
    public static extern int GetClockInfo(IntPtr handle, int clockType, out uint mhz);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetMemoryInfo")]
    public static extern int GetMemoryInfo(IntPtr handle, out NvmlMemory memory);

    [DllImport(DllName, EntryPoint = "nvmlDeviceGetMemoryInfo_v2")]
    public static extern int GetMemoryInfoV2(IntPtr handle, ref NvmlMemoryV2 memory);

    [DllImport(DllName, EntryPoint = "nvmlSystemGetDriverVersion")]
    public static extern int GetDriverVersion(StringBuilder version, uint length);

    [StructLayout(LayoutKind.Sequential)]
    public struct NvmlUtilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NvmlMemoryV2
    {
        public uint Version;
        public ulong Total;
        public ulong Reserved;
        public ulong Free;
        public ulong Used;
    }

    public const int TemperatureGpu = 0;
    public const int ClockGraphics = 0;
    public const int ClockMemory = 2;

    public const uint MemoryV2Version = 40u | (2u << 24);
}
