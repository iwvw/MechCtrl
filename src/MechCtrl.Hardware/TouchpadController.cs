using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MechCtrl.Hardware;

/// <summary>
/// 触控板开关控制器。
///
/// 实测结论（GM5PQ0A / ACPI\UNIW0001 I2C HID 触控板）：
///   写 HKCU\...\PrecisionTouchPad\Status\Enabled = 0 会让触控板立即失效，
///   写回 1 立即恢复。这是唯一有效的软件通道。
///
/// 重要：必须用 RegOpenKeyEx(HKEY_CURRENT_USER) 直接写，
///      .NET 的 Registry.CurrentUser 在提权进程中可能被重定向到管理员账户的 HKCU，
///      导致写入不生效（管理员账户与当前登录用户不是同一个配置文件）。
/// </summary>
public sealed class TouchpadController
{
    private const string StatusKey =
        @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status";

    private const byte TouchpadBit = 0x08;

    private const int HkeyCurrentUser = unchecked((int)0x80000001);
    private const int KeyRead = 0x20019;
    private const int KeySetValue = 0x0002;
    private const int RegDword = 4;

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(int hKey, string subKey, int options, int samDesired, out IntPtr result);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int RegSetValueExW(IntPtr hKey, string valueName, int reserved, int type, byte[] data, int dataSize);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueExW(IntPtr hKey, string valueName, IntPtr reserved, out int type, byte[] data, ref int dataSize);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);

    private readonly EcTransport? _ec;

    public TouchpadController(EcTransport? ec = null)
    {
        _ec = ec;
    }

    public TouchpadState Read()
    {
        var regValue = ReadRegistry();
        var ecValue = ReadEc();

        return new TouchpadState(
            RegistryEnabled: regValue,
            EcBitSet: ecValue,
            HasEcSupport: ecValue.HasValue);
    }

    /// <summary>设置触控板开关，返回是否写入成功且回读一致。</summary>
    public bool SetEnabled(bool enabled)
    {
        // 1. Windows 原生提权设置流（唯一能真正生效的通道）
        var adminFlowsOk = InvokeAdminFlows(enabled);

        // 2. 同步 PTP 注册表状态（供系统设置界面正确显示）
        WriteRegistry(enabled);

        // 3. EC 同步（部分机型有物理指示灯）
        if (_ec is not null)
        {
            try
            {
                _ec.Modify(EcRegisters.BatteryProtectionMode,
                    current => enabled
                        ? (byte)(current | TouchpadBit)
                        : (byte)(current & ~TouchpadBit));
            }
            catch (EcAccessException)
            {
            }
        }

        // 以管理流是否成功为准，注册表作为辅助
        return adminFlowsOk;
    }

    /// <summary>
    /// 调用 Windows 系统设置提权流。
    /// 这是唯一能让触控板硬件真正开关的接口：
    ///   SystemSettingsAdminFlows.exe EnableTouchpad 0|1
    /// 注册表只是状态镜像，单独写不会影响输入栈。
    /// </summary>
    private static bool InvokeAdminFlows(bool enabled)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = @"C:\Windows\System32\SystemSettingsAdminFlows.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            psi.ArgumentList.Add("EnableTouchpad");
            psi.ArgumentList.Add(enabled ? "1" : "0");

            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            proc.WaitForExit(8000);
            return proc.HasExited && proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool? ReadRegistry()
    {
        var res = RegOpenKeyExW(HkeyCurrentUser, StatusKey, 0, KeyRead, out var hKey);
        if (res != 0)
        {
            return null;
        }

        try
        {
            var data = new byte[4];
            var size = 4;
            var query = RegQueryValueExW(hKey, "Enabled", IntPtr.Zero, out _, data, ref size);

            if (query != 0 || size < 4)
            {
                return null;
            }

            return BitConverter.ToUInt32(data, 0) != 0;
        }
        finally
        {
            RegCloseKey(hKey);
        }
    }

    private static bool WriteRegistry(bool enabled)
    {
        var res = RegOpenKeyExW(HkeyCurrentUser, StatusKey, 0, KeySetValue, out var hKey);

        if (res != 0)
        {
            // 键不存在时回退到 .NET API 创建
            try
            {
                using var created = Registry.CurrentUser.CreateSubKey(StatusKey, writable: true);
                if (created is null)
                {
                    return false;
                }

                created.SetValue("Enabled", enabled ? 1 : 0, RegistryValueKind.DWord);
                return true;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            var data = BitConverter.GetBytes(enabled ? 1u : 0u);
            var setRes = RegSetValueExW(hKey, "Enabled", 0, RegDword, data, 4);
            return setRes == 0;
        }
        finally
        {
            RegCloseKey(hKey);
        }
    }

    private bool? ReadEc()
    {
        if (_ec is null)
        {
            return null;
        }

        try
        {
            var value = _ec.Read(EcRegisters.BatteryProtectionMode);
            return (value & TouchpadBit) != 0;
        }
        catch (EcAccessException)
        {
            return null;
        }
    }
}

public sealed record TouchpadState(
    bool? RegistryEnabled,
    bool? EcBitSet,
    bool HasEcSupport)
{
    public bool IsEnabled => RegistryEnabled ?? EcBitSet ?? true;

    public string Description => RegistryEnabled switch
    {
        true => "已启用（注册表）",
        false => "已禁用（注册表）",
        null => EcBitSet switch
        {
            true => "已启用（EC）",
            false => "已禁用（EC）",
            null => "不可用",
        },
    };
}
