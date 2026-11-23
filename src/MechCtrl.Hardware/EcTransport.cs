using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MechCtrl.Hardware;

public enum EcTransportKind
{
    None,
    AcpiKernelDriver,
    WmiMulong,
}

public sealed class EcTransport : IDisposable
{
    private const uint GenericReadWrite = 0xC0000000;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;

    private const uint IoctlEcRead = 0x9C40A488;
    private const uint IoctlEcWrite = 0x9C40A48C;

    private const string DriverPath = @"\\.\ACPIDriver";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi, EntryPoint = "CreateFileA")]
    private static extern SafeFileHandle CreateFileA(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        byte[] lpInBuffer,
        uint nInBufferSize,
        byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    private readonly SafeFileHandle _handle;
    private readonly ManagementObject? _mulongObj;
    private readonly object _gate = new();
    private volatile bool _disposed;

    public EcTransportKind Kind { get; }
    public bool IsAvailable => !_disposed && Kind switch
    {
        EcTransportKind.WmiMulong => _mulongObj is not null,
        EcTransportKind.AcpiKernelDriver => !_handle.IsInvalid,
        _ => false,
    };

    private string ErrorLabel => Kind == EcTransportKind.WmiMulong ? "hresult" : "win32";

    private EcTransport(SafeFileHandle handle, EcTransportKind kind)
    {
        _handle = handle;
        _mulongObj = null;
        Kind = kind;
    }

    private EcTransport(ManagementObject mulongObj)
    {
        _handle = new SafeFileHandle(IntPtr.Zero, true);
        _mulongObj = mulongObj;
        Kind = EcTransportKind.WmiMulong;
    }

    public static EcTransport Open()
    {
        var handle = CreateFileA(
            DriverPath,
            GenericReadWrite,
            FileShareReadWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (!handle.IsInvalid)
        {
            var transport = new EcTransport(handle, EcTransportKind.AcpiKernelDriver);
            if (transport.TryRead(0x0751, out var probeVal, out _))
            {
                if (probeVal != 0x51
                    || !transport.TryRead(0x0751, out probeVal, out _)
                    || probeVal != 0x51)
                {
                    return transport;
                }
            }

            transport.Dispose();
        }

        var mulong = TryOpenWmiMulong();
        if (mulong is not null)
        {
            return new EcTransport(mulong);
        }

        return new EcTransport(new SafeFileHandle(IntPtr.Zero, true), EcTransportKind.None);
    }

    private static ManagementObject? TryOpenWmiMulong()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Options.EnablePrivileges = true;
            scope.Connect();

            using var searcher = new ManagementObjectSearcher(
                scope,
                new ObjectQuery("SELECT * FROM AcpiTest_MULong"));

            using var results = searcher.Get();

            ManagementObject? candidate = null;
            foreach (ManagementObject obj in results)
            {
                var inst = obj["InstanceName"]?.ToString() ?? string.Empty;
                if (inst.Contains("1_1", StringComparison.OrdinalIgnoreCase))
                {
                    candidate?.Dispose();
                    return obj;
                }

                if (candidate is null)
                {
                    candidate = obj;
                }
                else
                {
                    obj.Dispose();
                }
            }

            return candidate;
        }
        catch
        {
            return null;
        }
    }

    public bool TryRead(ushort address, out byte value, out int win32Error)
    {
        value = 0;
        win32Error = 0;

        if (!IsAvailable)
        {
            win32Error = 1168;
            return false;
        }

        if (Kind == EcTransportKind.WmiMulong)
        {
            return TryReadMulong(address, out value, out win32Error);
        }

        lock (_gate)
        {
            if (_disposed)
            {
                win32Error = 1168;
                return false;
            }

            var inBuffer = BitConverter.GetBytes((uint)address);
            var outBuffer = new byte[4];

            var ok = DeviceIoControl(
                _handle,
                IoctlEcRead,
                inBuffer,
                4,
                outBuffer,
                4,
                out _,
                IntPtr.Zero);

            win32Error = Marshal.GetLastWin32Error();
            if (!ok)
            {
                return false;
            }

            value = (byte)(BitConverter.ToUInt32(outBuffer, 0) & 0xFF);
            return true;
        }
    }

    private bool TryReadMulong(ushort address, out byte value, out int win32Error)
    {
        value = 0;
        win32Error = 0;

        if (_disposed || _mulongObj is null)
        {
            win32Error = 1168;
            return false;
        }

        try
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    win32Error = 1168;
                    return false;
                }

                long reqData = (1L << 40) | address;
                var inParams = _mulongObj.GetMethodParameters("GetSetULong");
                inParams["Data"] = reqData;
                var outParams = _mulongObj.InvokeMethod("GetSetULong", inParams, null);
                long ret = Convert.ToInt64(outParams["Return"]);
                value = (byte)(ret & 0xFF);
                return true;
            }
        }
        catch (Exception ex)
        {
            win32Error = Marshal.GetHRForException(ex);
            return false;
        }
    }

    public byte Read(ushort address)
    {
        if (!TryRead(address, out var value, out var err))
        {
            throw new EcAccessException($"EC read failed at 0x{address:X4} ({ErrorLabel}={err})", err);
        }

        return value;
    }

    public bool TryWrite(ushort address, byte value, out int win32Error)
    {
        win32Error = 0;

        if (!IsAvailable)
        {
            win32Error = 1168;
            return false;
        }

        if (Kind == EcTransportKind.WmiMulong)
        {
            return TryWriteMulong(address, value, out win32Error);
        }

        lock (_gate)
        {
            if (_disposed)
            {
                win32Error = 1168;
                return false;
            }

            var inBuffer = new byte[8];
            BitConverter.GetBytes((uint)address).CopyTo(inBuffer, 0);
            BitConverter.GetBytes((uint)value).CopyTo(inBuffer, 4);

            var outBuffer = new byte[4];
            var ok = DeviceIoControl(
                _handle,
                IoctlEcWrite,
                inBuffer,
                8,
                outBuffer,
                4,
                out _,
                IntPtr.Zero);

            win32Error = Marshal.GetLastWin32Error();
            return ok;
        }
    }

    private bool TryWriteMulong(ushort address, byte value, out int win32Error)
    {
        win32Error = 0;

        if (_disposed || _mulongObj is null)
        {
            win32Error = 1168;
            return false;
        }

        try
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    win32Error = 1168;
                    return false;
                }

                long writeData = ((long)value << 16) | address;
                var inParams = _mulongObj.GetMethodParameters("GetSetULong");
                inParams["Data"] = writeData;
                _mulongObj.InvokeMethod("GetSetULong", inParams, null);
                return true;
            }
        }
        catch (Exception ex)
        {
            win32Error = Marshal.GetHRForException(ex);
            return false;
        }
    }

    public void Write(ushort address, byte value)
    {
        if (!TryWrite(address, value, out var err))
        {
            throw new EcAccessException($"EC write failed at 0x{address:X4} <- 0x{value:X2} ({ErrorLabel}={err})", err);
        }
    }

    public byte[] ReadMany(IReadOnlyList<ushort> addresses)
    {
        var results = new byte[addresses.Count];
        for (var i = 0; i < addresses.Count; i++)
        {
            results[i] = Read(addresses[i]);
        }

        return results;
    }

    public byte Modify(ushort address, Func<byte, byte> mutator)
    {
        lock (_gate)
        {
            if (!TryRead(address, out var oldValue, out var readErr))
            {
                throw new EcAccessException($"EC read failed at 0x{address:X4} ({ErrorLabel}={readErr})", readErr);
            }

            var newValue = mutator(oldValue);
            if (newValue == oldValue)
            {
                return oldValue;
            }

            if (!TryWrite(address, newValue, out var writeErr))
            {
                throw new EcAccessException($"EC write failed at 0x{address:X4} ({ErrorLabel}={writeErr})", writeErr);
            }

            return newValue;
        }
    }

    public byte ModifyMask(ushort address, byte mask, bool enable)
    {
        return Modify(address, current => enable ? (byte)(current | mask) : (byte)(current & ~mask));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _mulongObj?.Dispose();
            _handle.Dispose();
        }
    }
}

public sealed class EcAccessException : Exception
{
    public int Win32Error { get; }

    public EcAccessException(string message, int win32Error) : base(message)
    {
        Win32Error = win32Error;
    }
}
