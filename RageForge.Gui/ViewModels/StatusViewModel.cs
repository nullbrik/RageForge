/* RAGEFORGE - Status View Model */

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta6.Index;
using RageForge.Gta6.Ttpf;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public sealed record StatusRow(string Name, string Value, string Detail = "");

public sealed record DiskSnapshot(long When, List<DiskFolder> Folders);

public sealed record DiskFolder(string Name, long Bytes, long Files);

public sealed partial class StatusViewModel : ViewModelBase
{
    private static readonly string AppDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge");

    public static string GapsPath => Path.Combine(GameIndexer.DefaultIndexDir, "texture_gaps.tsv");

    private static string SnapshotPath => Path.Combine(AppDir, "status_snapshot.json");

    private readonly MainViewModel _main;
    private bool _measuring;

    public StatusViewModel(MainViewModel main)
    {
        _main = main;
    }

    public ObservableCollection<StatusRow> Game { get; } = [];
    public ObservableCollection<StatusRow> Archives { get; } = [];
    public ObservableCollection<StatusRow> Library { get; } = [];
    public ObservableCollection<StatusRow> Textures { get; } = [];
    public ObservableCollection<StatusRow> Gaps { get; } = [];
    public ObservableCollection<StatusRow> Disk { get; } = [];
    public ObservableCollection<StatusRow> Memory { get; } = [];

    [ObservableProperty] private string _archivesHeader = "Archives";
    [ObservableProperty] private string _diskInfo = string.Empty;
    [ObservableProperty] private string _gapsInfo = string.Empty;
    [ObservableProperty] private bool _hasMissingArchives;

    public bool IsNative => _main.IsNativeWorld;

    public async Task RefreshAsync()
    {
        var source = _main.Source;
        var gta6 = source as Gta6Source;
        string root = source.FolderPath;
        var index = gta6?.All ?? [];
        Game.Clear();
        Game.Add(new StatusRow("Game", source.Title));
        Game.Add(new StatusRow("Folder", root, Directory.Exists(root) ? string.Empty : "missing"));

        var (archiveRows, categoryRows, totalArchives, indexed) = await Task.Run(() =>
        {
            var files = new List<(string Rel, long Size)>();
            try
            {
                if (Directory.Exists(root))
                    foreach (var f in GameIndexer.FindFiles(root, "*.rpf"))
                        files.Add((Path.GetRelativePath(root, f).Replace('\\', '/'), new FileInfo(f).Length));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            var counts = index.GroupBy(e => e.Archive.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var rows = files.OrderBy(f => f.Rel, StringComparer.OrdinalIgnoreCase)
                .Select(f => counts.TryGetValue(f.Rel, out int n)
                    ? new StatusRow(f.Rel, $"{f.Size / 1e9:F1} GB", $"{n:N0} entries")
                    : new StatusRow(f.Rel, $"{f.Size / 1e9:F1} GB", "not indexed"))
                .ToList();
            var cats = index.GroupBy(e => e.Category).OrderBy(g => g.Key)
                .Select(g => new StatusRow(Categorizer.Label(g.Key), g.Count().ToString("N0", CultureInfo.CurrentCulture)))
                .ToList();
            return (rows, cats, files.Count, rows.Count(r => r.Detail != "not indexed"));
        });
        Game.Add(new StatusRow("Index", index.Count == 0 ? "not loaded" : $"{index.Count:N0} entries",
            gta6 is null ? string.Empty : index.Any(e => e.Toc is not null) ? "names from the archive tables" : "names from resource data"));
        Archives.Clear();
        foreach (var r in archiveRows) Archives.Add(r);
        ArchivesHeader = $"Archives: {indexed} of {totalArchives} indexed";
        HasMissingArchives = gta6 is not null && indexed < totalArchives;
        Library.Clear();
        foreach (var r in categoryRows) Library.Add(r);
        if (Library.Count == 0) Library.Add(new StatusRow("No index loaded", string.Empty, "Index > Load or Build"));

        Textures.Clear();
        if (gta6 is not null)
        {
            var catalog = await gta6.GetCatalogAsync();
            Textures.Add(new StatusRow("Texture stores", catalog.Stores.Count.ToString("N0", CultureInfo.CurrentCulture)));
            Textures.Add(new StatusRow("Textures", catalog.Count.ToString("N0", CultureInfo.CurrentCulture)));
            var users = new FileInfo(TextureUsers.DefaultPath);
            Textures.Add(users.Exists
                ? new StatusRow("Texture users index", $"built {Ago(users.LastWriteTime)}", $"{users.Length / 1e6:F1} MB")
                : new StatusRow("Texture users index", "not built", "needed for Used by on the Textures page"));
        }
        LoadGaps();
        RefreshMemory();
        if (Disk.Count == 0) _ = MeasureAsync();
    }

    private void LoadGaps()
    {
        Gaps.Clear();
        if (!File.Exists(GapsPath))
        {
            GapsInfo = "Not computed yet. BCPack chunks that fail to decode fall back to a lower mip or a flat colour; this report counts them.";
            return;
        }
        try
        {
            foreach (var line in File.ReadLines(GapsPath).Skip(1))
                if (line.Split('\t') is [var name, var value, var detail])
                    Gaps.Add(new StatusRow(name, value, detail));
            GapsInfo = $"Computed {Ago(File.GetLastWriteTime(GapsPath))}.";
        }
        catch (IOException ex)
        {
            GapsInfo = $"Cannot read the report: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ComputeGaps()
    {
        if (_main.Source is not Gta6Source gta6) return;
        _main.Jobs.Enqueue("Texture gaps report", (job, ct) =>
        {
            var catalog = gta6.GetCatalogAsync().GetAwaiter().GetResult();
            var total = catalog.Stores.Sum(s => s.Textures.Count);
            var counts = new Dictionary<GapStatus, int>();
            var byFormat = new Dictionary<string, (int All, int Flat, int Low)>();
            int done = 0;
            foreach (var g in TextureUsers.Gaps(catalog.Stores))
            {
                ct.ThrowIfCancellationRequested();
                if (++done % 2048 == 0) job.Report($"{done:N0}/{total:N0} textures");
                counts[g.Status] = counts.GetValueOrDefault(g.Status) + 1;
                var f = byFormat.GetValueOrDefault(g.Texture.FormatName);
                byFormat[g.Texture.FormatName] = (f.All + 1, f.Flat + (g.Status == GapStatus.Flat ? 1 : 0), f.Low + (g.Status == GapStatus.LowMip ? 1 : 0));
            }
            var lines = new List<string> { "name\tvalue\tdetail" };
            foreach (var (status, n) in counts.OrderBy(c => c.Key))
                lines.Add($"{status}\t{n:N0}\t{100.0 * n / Math.Max(1, done):F1}% of textures");
            foreach (var (format, c) in byFormat.OrderByDescending(f => f.Value.All))
                lines.Add($"{format}\t{c.All:N0}\t{100.0 * c.Flat / c.All:F1}% flat, {100.0 * c.Low / c.All:F1}% low mip");
            Directory.CreateDirectory(Path.GetDirectoryName(GapsPath)!);
            File.WriteAllLines(GapsPath, lines);
            Avalonia.Threading.Dispatcher.UIThread.Post(LoadGaps);
            return $"{done:N0} textures checked, {counts.GetValueOrDefault(GapStatus.Flat):N0} flat, {counts.GetValueOrDefault(GapStatus.LowMip):N0} low mip -> {GapsPath}";
        });
        _main.Page = MainViewModel.JobsPage;
    }

    [RelayCommand]
    private void BuildTextureUsers()
    {
        _main.BuildTextureUsers();
        _main.Page = MainViewModel.JobsPage;
    }

    [RelayCommand]
    private void IndexMissing()
    {
        _main.BuildIndexCommand.Execute(null);
    }

    [RelayCommand]
    private Task Refresh() => RefreshAsync();

    private void RefreshMemory()
    {
        Memory.Clear();
        using var p = Process.GetCurrentProcess();
        Memory.Add(new StatusRow("Process", $"{p.WorkingSet64 / 1e9:F2} GB", $"private {p.PrivateMemorySize64 / 1e9:F2} GB"));
        Memory.Add(new StatusRow("Managed heap", $"{GC.GetTotalMemory(false) / 1e9:F2} GB", $"{GC.CollectionCount(2)} full collections"));
        if (GpuMemory.TotalBytes > 0)
            Memory.Add(new StatusRow("Graphics memory", $"{GpuMemory.TotalBytes / 1e9:F1} GB"));
    }

    [RelayCommand]
    private async Task MeasureAsync()
    {
        if (_measuring) return;
        _measuring = true;
        DiskInfo = "Measuring...";
        try
        {
            DiskSnapshot? previous = null;
            try
            {
                if (File.Exists(SnapshotPath))
                    previous = JsonSerializer.Deserialize<DiskSnapshot>(await File.ReadAllTextAsync(SnapshotPath));
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
            }
            var current = await Task.Run(() =>
            {
                var folders = new List<DiskFolder>();
                if (Directory.Exists(AppDir))
                    foreach (var dir in Directory.EnumerateDirectories(AppDir).Order(StringComparer.OrdinalIgnoreCase))
                    {
                        var (bytes, files) = TreeSize(dir);
                        folders.Add(new DiskFolder(Path.GetFileName(dir), bytes, files));
                    }
                return new DiskSnapshot(DateTimeOffset.Now.ToUnixTimeSeconds(), folders);
            });
            Disk.Clear();
            foreach (var f in current.Folders)
            {
                var old = previous?.Folders.FirstOrDefault(o => o.Name == f.Name);
                string change = previous is null ? string.Empty
                    : old is null ? "new"
                    : old.Bytes == f.Bytes && old.Files == f.Files ? string.Empty
                    : $"{(f.Bytes >= old.Bytes ? "+" : "-")}{Human(Math.Abs(f.Bytes - old.Bytes))}, {f.Files - old.Files:+#;-#;0} files";
                Disk.Add(new StatusRow(f.Name, Human(f.Bytes), $"{f.Files:N0} files{(change.Length > 0 ? "   " + change : "")}"));
            }
            long total = current.Folders.Sum(f => f.Bytes);
            DiskInfo = $"{Human(total)} in {AppDir}" + (previous is null ? string.Empty : $", changes since {Ago(DateTimeOffset.FromUnixTimeSeconds(previous.When).LocalDateTime)}");
            try
            {
                Directory.CreateDirectory(AppDir);
                await File.WriteAllTextAsync(SnapshotPath, JsonSerializer.Serialize(current));
            }
            catch (IOException)
            {
            }
            RefreshMemory();
        }
        finally
        {
            _measuring = false;
        }
    }

    private static (long Bytes, long Files) TreeSize(string dir)
    {
        long bytes = 0, files = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                bytes += f.Length;
                files++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return (bytes, files);
    }

    public static string Human(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):F1} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):F1} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):F0} KB",
        _ => $"{bytes} B",
    };

    public static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 2) return "just now";
        if (d.TotalHours < 2) return $"{(int)d.TotalMinutes} minutes ago";
        if (d.TotalDays < 2) return $"{(int)d.TotalHours} hours ago";
        return $"{(int)d.TotalDays} days ago";
    }
}
