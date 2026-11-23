using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace MechCtrl.EcProbe.Services;

public interface IStartupService
{
    bool IsEnabled();

    bool SetEnabled(bool enabled);

    bool RepairIfNeeded();
}

public sealed class StartupService : IStartupService
{
    private const string TaskName = "MechCtrl";

    public bool IsEnabled()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"startup task query failed: {ex.Message}");
            return false;
        }
    }

    public bool SetEnabled(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                return RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            }

            var exe = ResolveExecutable();
            var xml = BuildTaskXml(exe);
            var tmp = Path.Combine(Path.GetTempPath(), $"mechctrl-task-{Guid.NewGuid():N}.xml");

            try
            {
                File.WriteAllText(tmp, xml, new UnicodeEncoding(false, true));
                RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
                return RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F");
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"startup task update failed: {ex.Message}");
            return false;
        }
    }

    public bool RepairIfNeeded()
    {
        try
        {
            if (!IsEnabled())
            {
                return false;
            }

            var xml = QueryXml();
            if (string.IsNullOrEmpty(xml))
            {
                return false;
            }

            if (!NeedsRepair(xml))
            {
                return false;
            }

            return SetEnabled(true);
        }
        catch (Exception ex)
        {
            Log.Warn($"startup task repair failed: {ex.Message}");
            return false;
        }
    }

    private static bool NeedsRepair(string xml)
    {
        if (xml.Contains("<StopIfGoingOnBatteries>true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (xml.Contains("<DisallowStartIfOnBatteries>true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (xml.Contains("<StopOnIdleEnd>true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!xml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!xml.Contains("<Arguments>--minimized</Arguments>", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var command = ExtractCommand(xml)?.Trim().Trim('"');
        if (string.IsNullOrEmpty(command) || !File.Exists(command))
        {
            return true;
        }

        return false;
    }

    private static string? ExtractCommand(string xml)
    {
        var match = Regex.Match(xml, "<Command>(.*?)</Command>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string ResolveExecutable()
    {
        var exe = Process.GetCurrentProcess().MainModule?.FileName;
        return string.IsNullOrEmpty(exe)
            ? Path.Combine(AppContext.BaseDirectory, "MechCtrl.EcProbe.exe")
            : exe;
    }

    private static string? QueryXml()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\" /XML",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(5000);
            return proc.ExitCode == 0 ? output : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"startup task xml query failed: {ex.Message}");
            return null;
        }
    }

    private static string BuildTaskXml(string exe)
    {
        string user;
        try
        {
            user = WindowsIdentity.GetCurrent().User?.Value
                ?? WindowsIdentity.GetCurrent().Name;
        }
        catch
        {
            user = Environment.UserName;
        }

        var author = SecurityElement.Escape(user) ?? user;
        var command = SecurityElement.Escape(exe) ?? exe;

        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Author>{author}</Author>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{author}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{command}</Command>
      <Arguments>--minimized</Arguments>
    </Exec>
  </Actions>
</Task>
""";
    }

    private static bool RunSchtasks(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            proc.WaitForExit(15000);
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"schtasks failed: {ex.Message}");
            return false;
        }
    }
}