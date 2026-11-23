using System.Runtime.InteropServices;
using System.Text;

namespace MechCtrl.Hardware;

public sealed record GpuClockOffsets(int CoreMhz, int MemoryMhz);

public static class NvApi
{
    private const int NvapiOk = 0;

    private const uint IdInitialize = 0x0150E828;
    private const uint IdEnumPhysicalGpus = 0xE5AC921F;
    private const uint IdGetPstates20 = 0x6FF81213;
    private const uint IdSetPstates20 = 0x0F4DAE6B;
    private const uint IdSetThermalPolicies = 0x34C0B13D;

    private const int Pstates20SizeV1 = 7316;
    private const uint Pstates20VerV1 = 0x00011C94;
    private const int Pstates20SizeV2 = 7416;
    private const uint Pstates20VerV2 = 0x00021CF8;

    private const int Pstates20NumPstatesOffset = 8;
    private const int Pstates20NumClocksOffset = 12;
    private const int Pstates20PstateIdOffset = 20;
    private const int Pstates20ClocksOffset = 28;
    private const int Pstate20ClockStride = 44;
    private const int Pstate20ClockFreqDeltaOffset = 12;
    private const int Pstate20MaxClocks = 8;
    private const int Pstate20PstateP0 = 0;

    private const int ThermalLimitSizeV2 = 56;
    private const uint ThermalLimitVerV2 = 0x00020038;
    private const int ThermalLimitCountOffset = 4;
    private const int ThermalLimitEntryControllerOffset = 8;
    private const int ThermalLimitEntryValueOffset = 12;
    private const int ThermalLimitEntryClientController = 1;

    private const uint ClockDomainGraphics = 0;
    private const uint ClockDomainMemory = 4;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr QueryInterfaceDelegate(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InitializeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EnumPhysicalGpusDelegate(IntPtr handles, out uint count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetPstates20Delegate(IntPtr handle, IntPtr buffer);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetPstates20Delegate(IntPtr handle, IntPtr buffer);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetThermalPoliciesDelegate(IntPtr handle, IntPtr buffer);

    private static readonly object Gate = new();

    private static bool _initialized;
    private static bool _available;
    private static IntPtr _gpuHandle;
    private static GetPstates20Delegate? _getPstates;
    private static SetPstates20Delegate? _setPstates;
    private static SetThermalPoliciesDelegate? _setThermal;

    public static bool IsAvailable
    {
        get
        {
            EnsureInitialized();
            return _available;
        }
    }

    private static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            if (!NativeLibrary.TryLoad("nvapi64.dll", out var lib))
            {
                return;
            }

            if (!NativeLibrary.TryGetExport(lib, "nvapi_QueryInterface", out var queryPtr))
            {
                return;
            }

            _initialized = true;

            var query = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDelegate>(queryPtr);

            var initPtr = query(IdInitialize);
            if (initPtr == IntPtr.Zero)
            {
                return;
            }

            var initialize = Marshal.GetDelegateForFunctionPointer<InitializeDelegate>(initPtr);
            if (initialize() != NvapiOk)
            {
                return;
            }

            var getPtr = query(IdGetPstates20);
            var setPtr = query(IdSetPstates20);

            if (getPtr != IntPtr.Zero)
            {
                _getPstates = Marshal.GetDelegateForFunctionPointer<GetPstates20Delegate>(getPtr);
            }

            if (setPtr != IntPtr.Zero)
            {
                _setPstates = Marshal.GetDelegateForFunctionPointer<SetPstates20Delegate>(setPtr);
            }

            var setThermalPtr = query(IdSetThermalPolicies);
            if (setThermalPtr != IntPtr.Zero)
            {
                _setThermal = Marshal.GetDelegateForFunctionPointer<SetThermalPoliciesDelegate>(setThermalPtr);
            }

            var enumPtr = query(IdEnumPhysicalGpus);
            if (enumPtr == IntPtr.Zero)
            {
                return;
            }

            var enumGpus = Marshal.GetDelegateForFunctionPointer<EnumPhysicalGpusDelegate>(enumPtr);
            var handles = Marshal.AllocHGlobal(64 * IntPtr.Size);

            try
            {
                if (enumGpus(handles, out var count) != NvapiOk || count == 0)
                {
                    return;
                }

                _gpuHandle = SelectGpuHandle(handles, count);
            }
            finally
            {
                Marshal.FreeHGlobal(handles);
            }

            _available = _gpuHandle != IntPtr.Zero && _getPstates is not null && _setPstates is not null;
        }
    }

    private static IntPtr SelectGpuHandle(IntPtr handles, uint count)
    {
        var first = IntPtr.Zero;

        for (var i = 0u; i < count; i++)
        {
            var handle = Marshal.ReadIntPtr(handles, (int)i * IntPtr.Size);
            if (handle == IntPtr.Zero)
            {
                continue;
            }

            if (first == IntPtr.Zero)
            {
                first = handle;
            }

            if (_getPstates is not null && ProbePstates(handle))
            {
                return handle;
            }
        }

        return first;
    }

    private static bool ProbePstates(IntPtr handle)
    {
        var buffer = Marshal.AllocHGlobal(Pstates20SizeV1);

        try
        {
            Marshal.Copy(new byte[Pstates20SizeV1], 0, buffer, Pstates20SizeV1);
            Marshal.WriteInt32(buffer, 0, unchecked((int)Pstates20VerV1));
            return _getPstates!(handle, buffer) == NvapiOk;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static bool SupportsClockOffsets => IsAvailable;

    public static bool SupportsThermalLimit
    {
        get
        {
            EnsureInitialized();
            return _available && _setThermal is not null;
        }
    }

    public static bool SetClockOffsets(int coreMhz, int memoryMhz)
    {
        EnsureInitialized();

        if (!_available || _setPstates is null)
        {
            return false;
        }

        lock (Gate)
        {
            var coreApplied = ApplyOffset(ClockDomainGraphics, coreMhz);
            var memoryApplied = ApplyOffset(ClockDomainMemory, memoryMhz);

            if (coreApplied && memoryApplied)
            {
                return true;
            }

            if (coreApplied)
            {
                ApplyOffset(ClockDomainGraphics, 0);
            }

            if (memoryApplied)
            {
                ApplyOffset(ClockDomainMemory, 0);
            }

            return false;
        }
    }

    private static bool ApplyOffset(uint domain, int deltaMhz)
    {
        var isMemory = domain == ClockDomainMemory;
        var size = isMemory ? Pstates20SizeV1 : Pstates20SizeV2;
        var version = isMemory ? Pstates20VerV1 : Pstates20VerV2;

        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.Copy(new byte[size], 0, buffer, size);

            Marshal.WriteInt32(buffer, 0, unchecked((int)version));
            Marshal.WriteInt32(buffer, Pstates20NumPstatesOffset, 1);
            Marshal.WriteInt32(buffer, Pstates20NumClocksOffset, 1);
            Marshal.WriteInt32(buffer, Pstates20PstateIdOffset, Pstate20PstateP0);
            Marshal.WriteInt32(buffer, Pstates20ClocksOffset, unchecked((int)domain));
            Marshal.WriteInt32(buffer, Pstates20ClocksOffset + Pstate20ClockFreqDeltaOffset, unchecked(deltaMhz * 1000));

            return _setPstates!(_gpuHandle, buffer) == NvapiOk;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static GpuClockOffsets? ReadClockOffsets()
    {
        EnsureInitialized();

        if (!_available || _getPstates is null)
        {
            return null;
        }

        lock (Gate)
        {
            var buffer = Marshal.AllocHGlobal(Pstates20SizeV1);

            try
            {
                Marshal.Copy(new byte[Pstates20SizeV1], 0, buffer, Pstates20SizeV1);

                Marshal.WriteInt32(buffer, 0, unchecked((int)Pstates20VerV1));

                if (_getPstates(_gpuHandle, buffer) != NvapiOk)
                {
                    return null;
                }

                var core = 0;
                var memory = 0;
                var numClocks = Math.Min(Marshal.ReadInt32(buffer, Pstates20NumClocksOffset), Pstate20MaxClocks);

                for (var i = 0; i < numClocks; i++)
                {
                    var clockOffset = Pstates20ClocksOffset + i * Pstate20ClockStride;
                    var domain = (uint)Marshal.ReadInt32(buffer, clockOffset);
                    var delta = Marshal.ReadInt32(buffer, clockOffset + Pstate20ClockFreqDeltaOffset) / 1000;

                    if (domain == ClockDomainGraphics)
                    {
                        core = delta;
                    }
                    else if (domain == ClockDomainMemory)
                    {
                        memory = delta;
                    }
                }

                return new GpuClockOffsets(core, memory);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    public static bool ResetClockOffsets() => SetClockOffsets(0, 0);

    public static bool SetThermalLimit(int celsius)
    {
        EnsureInitialized();

        if (!_available || _setThermal is null)
        {
            return false;
        }

        lock (Gate)
        {
            var buffer = Marshal.AllocHGlobal(ThermalLimitSizeV2);

            try
            {
                Marshal.Copy(new byte[ThermalLimitSizeV2], 0, buffer, ThermalLimitSizeV2);

                Marshal.WriteInt32(buffer, 0, unchecked((int)ThermalLimitVerV2));
                Marshal.WriteInt32(buffer, ThermalLimitCountOffset, 1);
                Marshal.WriteInt32(buffer, ThermalLimitEntryControllerOffset, ThermalLimitEntryClientController);
                Marshal.WriteInt32(buffer, ThermalLimitEntryValueOffset, Math.Clamp(celsius, 65, 95) << 8);

                return _setThermal(_gpuHandle, buffer) == NvapiOk;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}
