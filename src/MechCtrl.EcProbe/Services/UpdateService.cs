using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MechCtrl.EcProbe.Services;

public readonly record struct UpdateInfo(
    bool HasUpdate,
    string LatestVersion,
    string DownloadUrl,
    string ReleaseUrl,
    string Notes,
    string DownloadDigest)
{
    public static UpdateInfo None => new(false, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
}

/// <summary>
/// MechCtrl 在线更新服务（与 Momomi / BetterScene 同源）：
/// 通过 GitHub Releases（iwvw/MechCtrl）检查版本、走镜像链下载、SHA-256 校验，
/// 并支持先准备脚本后由用户决定何时重启完成安装。
/// </summary>
public static class UpdateService
{
    private const string Repo = "iwvw/MechCtrl";
    private const string AppExeName = "MechCtrl.EcProbe.exe";

    private static readonly string[] Mirrors =
    [
        "https://gh-proxy.org/",
        "https://ghproxy.net/",
        "https://ghfast.top/",
        string.Empty,
    ];

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MechCtrl/{CurrentVersion()}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static bool IsInstalled =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public static string CurrentVersion()
    {
        try
        {
            var info = typeof(UpdateService).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }

            var v = typeof(UpdateService).Assembly.GetName().Version;
            return v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
        catch
        {
            return "0.0.0";
        }
    }

    public static async Task<(UpdateInfo Info, bool Ok)> TryCheckAsync(
        string? accelerator = null,
        CancellationToken token = default)
    {
        var apiUrl = $"https://api.github.com/repos/{Repo}/releases/latest";
        var json = await GetStringWithMirrorsAsync(apiUrl, accelerator, token).ConfigureAwait(false);
        if (json is null) return (UpdateInfo.None, false);

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            var releaseUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? string.Empty : string.Empty;
            var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? string.Empty : string.Empty;

            if (string.IsNullOrWhiteSpace(tag)) return (UpdateInfo.None, false);

            var trimmed = tag.Length > 0 && (tag[0] is 'v' or 'V') ? tag[1..] : tag;
            var latest = new string(trimmed.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
            if (latest.Length == 0) return (UpdateInfo.None, false);
            if (CompareVersions(latest, CurrentVersion()) <= 0) return (UpdateInfo.None, true);

            var (download, digest) = FindDownloadAsset(root, latest);
            if (string.IsNullOrWhiteSpace(download)) return (UpdateInfo.None, true);

            return (new UpdateInfo(true, latest, download, releaseUrl, notes, digest), true);
        }
        catch
        {
            return (UpdateInfo.None, false);
        }
    }

    public static async Task<string?> PrepareAsync(
        UpdateInfo info,
        string? accelerator = null,
        IProgress<double>? progress = null,
        CancellationToken token = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(info.DownloadUrl)) return null;

            var version = info.LatestVersion;
            var workDir = Path.Combine(Path.GetTempPath(), "MechCtrl", $"update-{version}");
            CleanStaleDownloads();
            Directory.CreateDirectory(workDir);

            var fileName = Path.GetFileName(new Uri(info.DownloadUrl).AbsolutePath);
            var target = Path.Combine(workDir, fileName);

            var downloaded = await DownloadWithMirrorsAsync(info.DownloadUrl, target, accelerator, progress, token)
                .ConfigureAwait(false);
            if (downloaded is null) return null;

            if (!await VerifyDigestAsync(downloaded, info.DownloadDigest, token).ConfigureAwait(false))
            {
                try { File.Delete(downloaded); } catch { }
                return null;
            }

            var isSetup = downloaded.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            if (!isSetup)
            {
                var extractDir = Path.Combine(workDir, "extract");
                if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
                ZipFile.ExtractToDirectory(downloaded, extractDir, overwriteFiles: true);
            }

            return WriteUpdateScript(downloaded, workDir, isSetup);
        }
        catch (Exception ex)
        {
            Log.Warn($"update prepare failed: {ex.Message}");
            return null;
        }
    }

    public static bool LaunchPreparedAndExit(string script)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(script) || !File.Exists(script)) return false;

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{script}\"\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });

            Environment.Exit(0);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "update launch failed");
            return false;
        }
    }

    private static string WriteUpdateScript(string download, string workDir, bool isSetup)
    {
        var app = AppContext.BaseDirectory.TrimEnd('\\');
        var script = Path.Combine(workDir, "update.cmd");
        var extract = Path.Combine(workDir, "extract");

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine(":WAIT");
        sb.AppendLine($"tasklist /FI \"IMAGENAME eq {AppExeName}\" 2>nul | find /I \"{AppExeName}\" >nul");
        sb.AppendLine("if not errorlevel 1 ( timeout /t 1 /nobreak >nul & goto WAIT )");

        if (isSetup)
        {
            sb.AppendLine($"\"{download}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /DIR=\"{app}\" /LOG=\"%~dp0install.log\"");
            sb.AppendLine($"del /f /q \"{download}\" >nul 2>&1");
        }
        else
        {
            sb.AppendLine($"robocopy \"{extract}\" \"{app}\" /E /NFL /NDL /NJH /NJS /R:1 /W:1 >nul");
            sb.AppendLine($"rmdir /s /q \"{extract}\" 2>nul");
            sb.AppendLine($"del /f /q \"{download}\" >nul 2>&1");
        }

        sb.AppendLine($"start \"\" /D \"{app}\" \"{app}\\{AppExeName}\"");
        sb.AppendLine("del \"%~f0\"");

        File.WriteAllText(script, sb.ToString(), new UTF8Encoding(false));
        return script;
    }

    private static (string Url, string Digest) FindDownloadAsset(JsonElement root, string version)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return (string.Empty, string.Empty);

        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var preferredSuffix = IsInstalled ? "-setup.exe" : ".zip";

        string fallbackUrl = string.Empty;
        string fallbackDigest = string.Empty;

        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? string.Empty : string.Empty;

            if (string.IsNullOrWhiteSpace(url)) continue;

            if (name.Contains(arch, StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(preferredSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return (url, digest);
            }

            if (string.IsNullOrEmpty(fallbackUrl)
                && name.Contains(arch, StringComparison.OrdinalIgnoreCase)
                && (name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                fallbackUrl = url;
                fallbackDigest = digest;
            }
        }

        return (fallbackUrl, fallbackDigest);
    }

    private static IEnumerable<string> BuildCandidates(string url, string? accelerator)
    {
        if (!string.IsNullOrWhiteSpace(accelerator))
        {
            var prefix = accelerator.Trim().TrimEnd('/') + "/";
            yield return prefix + url;
        }

        foreach (var mirror in Mirrors)
        {
            yield return string.IsNullOrEmpty(mirror) ? url : mirror + url;
        }
    }

    private static async Task<string?> GetStringWithMirrorsAsync(string url, string? accelerator, CancellationToken ct)
    {
        foreach (var candidate in BuildCandidates(url, accelerator))
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(12));
                using var resp = await Http.GetAsync(candidate, cts.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var text = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(text) && text.TrimStart().StartsWith('{'))
                    return text;
            }
            catch
            {
            }
        }
        return null;
    }

    private static async Task<string?> DownloadWithMirrorsAsync(
        string url, string destPath, string? accelerator, IProgress<double>? progress, CancellationToken ct)
    {
        foreach (var candidate in BuildCandidates(url, accelerator))
        {
            try
            {
                using var resp = await Http.GetAsync(candidate, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;

                var total = resp.Content.Headers.ContentLength ?? -1L;
                await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                var buffer = new byte[81920];
                long readTotal = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    readTotal += read;
                    if (total > 0) progress?.Report((double)readTotal / total);
                }

                progress?.Report(1.0);
                return destPath;
            }
            catch
            {
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
            }
        }

        return null;
    }

    private static async Task<bool> VerifyDigestAsync(string path, string? digest, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(digest)) return true;
        if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return true;

        var expected = digest["sha256:".Length..].Trim();
        await using var fs = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        var actual = Convert.ToHexString(hash);
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.', '-');
        var pb = b.Split('.', '-');
        var len = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < len; i++)
        {
            var va = i < pa.Length && int.TryParse(pa[i], out var ia) ? ia : 0;
            var vb = i < pb.Length && int.TryParse(pb[i], out var ib) ? ib : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    private static void CleanStaleDownloads()
    {
        try
        {
            var root = Path.Combine(Path.GetTempPath(), "MechCtrl");
            if (!Directory.Exists(root)) return;
            foreach (var dir in Directory.GetDirectories(root, "update-*"))
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }
        catch
        {
        }
    }
}
