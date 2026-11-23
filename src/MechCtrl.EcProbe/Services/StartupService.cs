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
            using var proc = StartSchtasks($"/Query /TN \"{TaskName}\"");
            if (proc is null)
            {
                return false;
            }

            if (!DrainAndWait(proc, 5000, out _, out _))
            {
                return false;
            }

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
                if (!IsEnabled())
                {
                    return true;
                }

                return RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            }

            var exe = ResolveExecutable();
            var xml = BuildTaskXml(exe);
            if (xml is null)
            {
                Log.Warn("startup task principal could not be resolved");
                return false;
            }

            var backup = IsEnabled() ? QueryXml() : null;
            var tmp = WriteTaskXml(xml);
            string? backupFile = null;

            try
            {
                if (RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F"))
                {
                    return true;
                }

                if (!string.IsNullOrEmpty(backup))
                {
                    backupFile = WriteTaskXml(backup);
                    RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{backupFile}\" /F");
                }

                return false;
            }
            finally
            {
                TryDelete(tmp);
                if (backupFile is not null)
                {
                    TryDelete(backupFile);
                }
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
            using var proc = StartSchtasks($"/Query /TN \"{TaskName}\" /XML");
            if (proc is null)
            {
                return null;
            }

            if (!DrainAndWait(proc, 5000, out var output, out _))
            {
                return null;
            }

            return proc.ExitCode == 0 ? output : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"startup task xml query failed: {ex.Message}");
            return null;
        }
    }

    private static string? BuildTaskXml(string exe)
    {
        var user = ResolvePrincipal();
        if (string.IsNullOrEmpty(user))
        {
            return null;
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

    private static string? ResolvePrincipal()
    {
        try
        {
            var identity = WindowsIdentity.GetCurrent();
            var sid = identity.User?.Value;
            if (!string.IsNullOrEmpty(sid))
            {
                return sid;
            }

            if (!string.IsNullOrEmpty(identity.Name))
            {
                return identity.Name;
            }
        }
        catch
        {
        }

        var userName = Environment.UserName;
        var domain = Environment.UserDomainName;
        if (string.IsNullOrEmpty(userName) || string.IsNullOrEmpty(domain))
        {
            return null;
        }

        return $"{domain}\\{userName}";
    }

    private static string WriteTaskXml(string xml)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MechCtrl");
        Directory.CreateDirectory(dir);

        var path = Path.Combine(dir, $"mechctrl-task-{Guid.NewGuid():N}.xml");
        File.WriteAllText(path, xml, new UnicodeEncoding(false, true));
        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
        }
    }

    private static Process? StartSchtasks(string arguments)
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

        return Process.Start(psi);
    }

    private static bool DrainAndWait(Process proc, int timeoutMs, out string stdout, out string stderr)
    {
        stdout = string.Empty;
        stderr = string.Empty;

        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            try
            {
                proc.Kill(true);
            }
            catch
            {
            }

            return false;
        }

        stdout = outTask.GetAwaiter().GetResult();
        stderr = errTask.GetAwaiter().GetResult();
        return true;
    }

    private static bool RunSchtasks(string arguments)
    {
        try
        {
            using var proc = StartSchtasks(arguments);
            if (proc is null)
            {
                return false;
            }

            if (!DrainAndWait(proc, 15000, out _, out _))
            {
                Log.Warn("schtasks timed out");
                return false;
            }

            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"schtasks failed: {ex.Message}");
            return false;
        }
    }
}
