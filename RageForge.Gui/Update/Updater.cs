/* RAGEFORGE - Updater */

using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RageForge.Gui.Update;

public sealed record UpdateInfo(Version Version, string Tag, string PageUrl, string? PackageUrl);

public static class Updater
{
    private const string Repository = "nullbrik/RageForge";
    private const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string DownloadPrefix = ReleasesPage + "/download/";
    private const string PackageName = "RageForge-gui-win-x64.zip";
    private const string OldSuffix = ".old";
    public const string FinishArgument = "--finish-update";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("RageForge-Updater");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static Version CurrentVersion
    {
        get
        {
            var assembly = Assembly.GetEntryAssembly();
            var info = assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var text = info?.Split('+')[0];
            var v = Version.TryParse(text, out var parsed) ? parsed : assembly?.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", ct);
        if (!resp.IsSuccessStatusCode)
            return null;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;

        var tag = root.GetProperty("tag_name").GetString() ?? string.Empty;
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest))
            return null;
        latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
        if (latest <= CurrentVersion)
            return null;

        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() : null;
        string? package = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var asset in assets.EnumerateArray())
                if (asset.TryGetProperty("name", out var n) && n.GetString() == PackageName
                    && asset.TryGetProperty("browser_download_url", out var u) && u.GetString() is { } url && IsPackageUrl(url))
                    package = url;
        return new UpdateInfo(latest, tag, IsReleasePage(page) ? page! : ReleasesPage, package);
    }

    public static bool IsPackageUrl(string? url) =>
        url is not null && url.StartsWith(DownloadPrefix, StringComparison.Ordinal) && url.EndsWith("/" + PackageName, StringComparison.Ordinal)
        && Uri.IsWellFormedUriString(url, UriKind.Absolute);

    public static bool CanInstall(UpdateInfo info) =>
        OperatingSystem.IsWindows() && IsPackageUrl(info.PackageUrl) && Environment.ProcessPath is { } exe
        && string.Equals(Path.GetFileName(exe), "RageForge.Gui.exe", StringComparison.OrdinalIgnoreCase);

    public static async Task<string> InstallAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (!CanInstall(info) || Environment.ProcessPath is not { } exe)
            throw new InvalidOperationException("This copy of RageForge cannot update itself.");
        string appDir = Path.GetDirectoryName(exe)!;
        string work = Path.Combine(Path.GetTempPath(), "RageForge-update", info.Tag);
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        Directory.CreateDirectory(work);
        string zip = Path.Combine(work, PackageName);
        using (var resp = await Http.GetAsync(info.PackageUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(zip);
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        string files = Path.Combine(work, "files");
        ZipFile.ExtractToDirectory(zip, files);
        if (!File.Exists(Path.Combine(files, "RageForge.Gui.exe")))
            throw new InvalidDataException("The downloaded package has no RageForge.Gui.exe.");
        string helper = Path.Combine(work, "updater", "RageForge.Gui.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(helper)!);
        File.Copy(exe, helper, overwrite: true);
        using var self = Process.GetCurrentProcess();
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = work };
        start.ArgumentList.Add(FinishArgument);
        start.ArgumentList.Add(self.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add(files);
        start.ArgumentList.Add(appDir);
        Process.Start(start)?.Dispose();
        return exe;
    }

    public static int Finish(string pid, string from, string appDir)
    {
        string target = Path.Combine(appDir, "RageForge.Gui.exe");
        try
        {
            if (int.TryParse(pid, out int id))
            {
                try
                {
                    using var old = Process.GetProcessById(id);
                    old.WaitForExit(60_000);
                }
                catch (ArgumentException) { }
            }
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    Replace(from, appDir);
                    break;
                }
                catch (IOException) when (attempt < 20)
                {
                    Thread.Sleep(500);
                }
                catch (UnauthorizedAccessException) when (attempt < 20)
                {
                    Thread.Sleep(500);
                }
            }
            Restart(target);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            CrashLog.Write("update", ex);
            if (File.Exists(target)) Restart(target);
            return 1;
        }
    }

    private static void Replace(string from, string appDir)
    {
        var moved = new List<(string Target, string? Old)>();
        try
        {
            foreach (var source in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(appDir, Path.GetRelativePath(from, source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? old = null;
                if (File.Exists(target))
                {
                    old = target + OldSuffix;
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(target, old);
                }
                moved.Add((target, old));
                File.Copy(source, target);
            }
        }
        catch
        {
            for (int i = moved.Count - 1; i >= 0; i--)
            {
                var (target, old) = moved[i];
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                    if (old is not null) File.Move(old, target);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    public static void Restart(string exe) =>
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();

    public static void CleanOldFiles()
    {
        if (Environment.ProcessPath is not { } exe || Path.GetDirectoryName(exe) is not { } appDir) return;
        try
        {
            foreach (var old in Directory.EnumerateFiles(appDir, "*" + OldSuffix, SearchOption.AllDirectories))
            {
                try { File.Delete(old); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static bool IsReleasePage(string? url) =>
        url is not null && url.StartsWith(ReleasesPage + "/", StringComparison.Ordinal) && Uri.IsWellFormedUriString(url, UriKind.Absolute);

    public static void OpenReleasePage(UpdateInfo info) =>
        Process.Start(new ProcessStartInfo(IsReleasePage(info.PageUrl) ? info.PageUrl : ReleasesPage) { UseShellExecute = true })?.Dispose();
}
