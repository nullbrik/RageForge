/* RAGEFORGE - RDR2 Source */

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using RageForge.Gta5.Models;
using RageForge.Gta6.Model;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;
using RageForge.Rdr2;
using RageForge.Rdr2.Rpf8;

namespace RageForge.Gui.Sources;

public sealed partial class Rdr2Source : IGameSource
{
    private const int MaxPreviewBytes = 4 * 1024 * 1024;
    private const int HexBytes = 64 * 1024;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xml", ".meta", ".txt", ".ini", ".cfg", ".csv", ".json", ".lua", ".dat", ".ide", ".ipl", ".log",
    };

    private static readonly Dictionary<string, string> TypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [".ydr"] = "Drawable",
        [".ydd"] = "Drawable dictionary",
        [".yft"] = "Fragment",
        [".ytd"] = "Texture dictionary",
        [".ybn"] = "Collision bounds",
        [".ymap"] = "Map placement",
        [".ytyp"] = "Archetypes",
        [".ycd"] = "Clip dictionary",
        [".yad"] = "Animation dictionary",
        [".yed"] = "Expressions",
        [".yfd"] = "Frame filters",
        [".yld"] = "Cloth",
        [".ypt"] = "Particles",
        [".ypmd"] = "Pose matcher",
        [".ynv"] = "Navmesh",
        [".ynd"] = "Path nodes",
        [".ymt"] = "Meta",
        [".ymf"] = "Manifest",
        [".ych"] = "Map cache",
        [".ysc"] = "Script",
        [".yldb"] = "Text database",
        [".awc"] = "Audio (AWC)",
        [".meta"] = "XML",
        [".xml"] = "XML",
        [".gfx"] = "Scaleform GFX",
        [".rpf"] = "RPF8 archive",
        [".bin"] = "Binary",
    };

    private readonly TreeNode _root = new() { Kind = NodeKind.ArchivesRoot, Name = "Archives" };
    private readonly TreeNode _openedRoot = new() { Kind = NodeKind.Category, Name = "Opened files", TypeName = "Opened files", Payload = new Container() };
    private readonly ObservableCollection<TreeNode> _roots;
    private IBrowserHost? _host;
    private Rdr2FileSystem? _fs;
    private IReadOnlyList<RowItem> _worldItems = [];

    public Rdr2Source(string folder)
    {
        FolderPath = folder;
        _roots = [_root];
    }

    public GameKind Kind => GameKind.Rdr2;
    public string Title => "Red Dead Redemption 2";
    public string FolderPath { get; private set; }
    public IReadOnlyList<TreeNode> Roots => _roots;
    public bool HasWorld => true;
    public bool HasIndex => _fs is not null;
    public bool CanExport => true;
    public IReadOnlyList<RowItem> WorldItems => _worldItems;

    private IBrowserHost Host => _host ?? throw new InvalidOperationException("Source is not attached.");

    public void Attach(IBrowserHost host) => _host = host;

    private sealed class Container
    {
        public string? FullPath { get; init; }
        public List<Rdr2File> Files { get; } = [];
    }

    public async Task OpenFolderAsync(string folder)
    {
        FolderPath = folder;
        Host.ResetHistory();
        _root.Children.Clear();
        _root.Count = -1;
        _fs?.Dispose();
        _fs = null;
        _worldItems = [];
        ResetWorld();
        ResetCaches();
        _openedRoot.Children.Clear();
        ((Container)_openedRoot.Payload!).Files.Clear();
        _roots.Remove(_openedRoot);
        Host.Navigate(_root);

        if (!Directory.Exists(folder))
        {
            Host.Status = "Use File > Open game folder to start.";
            return;
        }

        Host.IsBusy = true;
        Host.Status = "Loading RDR2 keys and archives...";
        try
        {
            var (fs, children, world) = await Task.Run(() =>
            {
                var context = Rdr2Game.LoadContext(folder);
                var opened = Rdr2FileSystem.Open(folder, context);
                return (opened, BuildTree(opened), WorldRows(opened));
            });
            if (folder != FolderPath)
            {
                fs.Dispose();
                return;
            }
            _fs = fs;
            _worldItems = world;
            foreach (var c in children)
                _root.Children.Add(c);
            _root.Count = _root.Children.Count;
            _root.IsExpanded = true;
            Host.SourceDataChanged();
            Host.Navigate(_root, record: false);
            int entries = fs.Archives.Sum(a => a.EntryCount);
            int resolved = fs.Archives.Sum(a => a.Resolved);
            var names = fs.Context.Names.Count == 0 ? ", no name list (set one with 'rageforge rdr2 names')" : $", {resolved * 100.0 / Math.Max(1, entries):F1}% names resolved";
            var errors = fs.Errors.Count > 0 ? $", {fs.Errors.Count} could not be read" : string.Empty;
            Host.Status = $"{fs.Archives.Count:N0} archives, {fs.Files.Count:N0} files{names}{errors}.";
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Host.Status = $"Cannot open RDR2: {ex.Message}";
        }
        catch (Exception ex)
        {
            CrashLog.Write("open RDR2", ex);
            Host.Status = $"Cannot open RDR2: {ex.Message} (details in {CrashLog.PathName})";
        }
        finally
        {
            Host.IsBusy = false;
        }
    }

    private List<TreeNode> BuildTree(Rdr2FileSystem fs)
    {
        var nested = fs.Archives.Where(a => a.Parent is not null && a.ParentEntry is not null)
            .ToDictionary(a => (a.Parent!, a.ParentEntry!.Index));
        var top = new List<TreeNode>();
        var dirs = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);

        TreeNode DiskDir(string rel)
        {
            if (dirs.TryGetValue(rel, out var existing)) return existing;
            int slash = rel.LastIndexOf('\\');
            var parentRel = slash < 0 ? string.Empty : rel[..slash];
            var parent = parentRel.Length == 0 ? _root : DiskDir(parentRel);
            var node = new TreeNode
            {
                Kind = NodeKind.Directory,
                Name = rel[(slash + 1)..],
                Parent = parent,
                Payload = new Container { FullPath = rel },
            };
            if (parentRel.Length == 0) top.Add(node); else parent.Children.Add(node);
            dirs[rel] = node;
            return node;
        }

        foreach (var archive in fs.TopLevelArchives.OrderBy(a => a.Path, StringComparer.OrdinalIgnoreCase))
        {
            int slash = archive.Path.LastIndexOf('\\');
            var parent = slash < 0 ? _root : DiskDir(archive.Path[..slash]);
            var node = ArchiveNode(archive, parent, nested);
            if (slash < 0) top.Add(node); else parent.Children.Add(node);
        }

        foreach (var node in dirs.Values)
            node.Count = node.Children.Count;
        SortContainersFirst(top);
        foreach (var node in dirs.Values)
            SortChildren(node);
        return top;
    }

    private static TreeNode ArchiveNode(Rpf8Archive archive, TreeNode parent, Dictionary<(Rpf8Archive, int), Rpf8Archive> nested)
    {
        var node = new TreeNode
        {
            Kind = NodeKind.Archive,
            Name = archive.Name,
            Parent = parent,
            TypeName = "RPF8 archive",
            Payload = new Container { FullPath = archive.Path },
        };
        FillDirectory(node, archive, archive.Root, nested);
        return node;
    }

    private static void FillDirectory(TreeNode node, Rpf8Archive archive, Rpf8Entry dir, Dictionary<(Rpf8Archive, int), Rpf8Archive> nested)
    {
        var container = (Container)node.Payload!;
        foreach (var child in dir.Children)
        {
            if (child.IsDirectory)
            {
                var sub = new TreeNode
                {
                    Kind = NodeKind.Directory,
                    Name = child.Name,
                    Parent = node,
                    Payload = new Container { FullPath = archive.Path + "\\" + child.Path },
                };
                FillDirectory(sub, archive, child, nested);
                node.Children.Add(sub);
            }
            else if (child.IsArchive && nested.TryGetValue((archive, child.Index), out var inner))
            {
                node.Children.Add(ArchiveNode(inner, node, nested));
            }
            else
            {
                container.Files.Add(new Rdr2File(archive, child));
            }
        }
        SortChildren(node);
        node.Count = node.Children.Count + container.Files.Count;
    }

    private static void SortChildren(TreeNode node)
    {
        var sorted = node.Children.ToList();
        SortContainersFirst(sorted);
        node.Children.Clear();
        foreach (var c in sorted)
            node.Children.Add(c);
    }

    private static void SortContainersFirst(List<TreeNode> nodes) =>
        nodes.Sort((a, b) => a.Kind != b.Kind
            ? (a.Kind == NodeKind.Directory ? -1 : 1)
            : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

    public string? CannotSearchReason => _fs is null ? "The RDR2 archives are not loaded yet." : null;

    public string? OnTreeNodeSelected(TreeNode node) => null;

    public string? EmptyNodeHint(TreeNode node) => null;

    public (List<RowItem> Rows, int Total) BuildRows(TreeNode node, List<TreeNode> folders, string filter, string column, bool descending, int maxRows, CancellationToken ct)
    {
        bool Match(string name) => filter.Length == 0 || name.Contains(filter, StringComparison.OrdinalIgnoreCase);
        var order = RowItem.Order(column, descending);

        var folderRows = folders.Where(f => Match(f.Name)).Select(RowItem.ForFolder).ToList();
        folderRows.Sort(order);

        IEnumerable<Rdr2File> files = node.Kind == NodeKind.Search
            ? (_fs?.Files ?? []).Where(f => !f.Entry.IsArchive && f.Entry.Path.Contains(node.Query ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            : node.Payload is Container c ? c.Files.Where(f => Match(f.Entry.Name)) : [];

        var fileRows = new List<RowItem>();
        foreach (var f in files)
        {
            if ((fileRows.Count & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
            fileRows.Add(RowFor(f, node.Kind is NodeKind.Search or NodeKind.Category));
        }
        fileRows.Sort(order);
        int total = folderRows.Count + fileRows.Count;
        folderRows.AddRange(fileRows.Take(Math.Max(0, maxRows - folderRows.Count)));
        return (folderRows, total);
    }

    private static RowItem RowFor(Rdr2File f, bool showLocation) => new()
    {
        Name = f.Entry.Name,
        Type = TypeOf(f.Entry),
        Size = (ulong)f.Entry.Length,
        Location = showLocation ? f.Container + (f.Entry.Parent is { Path.Length: > 0 } p ? "\\" + p.Path : string.Empty) : string.Empty,
        Glyph = GlyphOf(f.Entry),
        Payload = f,
    };

    private static string TypeOf(Rpf8Entry e)
    {
        var name = TypeNames.TryGetValue(e.Extension, out var n) ? n : e.Extension.Length > 1 ? e.Extension[1..].ToUpperInvariant() + " file" : "File";
        return e.IsResource ? $"{name} (v{e.ResourceVersion})" : name;
    }

    private static string GlyphOf(Rpf8Entry e) => e.Extension switch
    {
        ".awc" => "",
        ".ytd" => "",
        ".ydr" or ".ydd" or ".yft" => "",
        ".ysc" => "",
        _ when TextExtensions.Contains(e.Extension) || e.Extension is ".ymt" => "",
        _ => "",
    };

    public PreviewViewModel? Open(RowItem row)
    {
        if (row.Payload is not Rdr2File file) return null;
        var vm = new PreviewViewModel(row, FolderPath, () => Task.FromResult(new TextureCatalog())) { CanSave = true };
        vm.ShowText("Loading...", string.Empty);
        if (TryOpenResource(file, vm))
            return vm;
        _ = Task.Run(() =>
        {
            string info, text;
            try
            {
                var e = file.Entry;
                var data = file.Read();
                if (!e.IsResource && LooksLikeText(data) && (TextExtensions.Contains(e.Extension) || e.Extension == ".bin"))
                {
                    info = $"{e.Name}    {RowItem.FormatSize((ulong)data.Length)}";
                    text = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, MaxPreviewBytes));
                }
                else
                {
                    info = $"{e.Name}    {TypeOf(e)}    {RowItem.FormatSize((ulong)data.Length)}    hex view (first {RowItem.FormatSize((ulong)Math.Min(data.Length, HexBytes))})";
                    text = Hex(data, HexBytes);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or NotSupportedException)
            {
                info = "Cannot read this file";
                text = ex.Message;
            }
            Dispatcher.UIThread.Post(() => vm.ShowText(info, text));
        });
        return vm;
    }

    public bool CanOpenFiles => _fs is not null;

    public async Task<RowItem?> OpenFilesAsync(IReadOnlyList<string> paths)
    {
        if (_fs is not { } fs)
            throw new InvalidOperationException("The RDR2 archives are not loaded yet.");
        var opened = (Container)_openedRoot.Payload!;
        var loose = new List<Rdr2File>();
        TreeNode? lastArchive = null;
        foreach (var path in paths.Where(File.Exists))
        {
            if (Path.GetExtension(path).Equals(".rpf", StringComparison.OrdinalIgnoreCase))
            {
                var archives = await Task.Run(() => fs.Mount(path));
                var nested = archives.Where(a => a.Parent is not null && a.ParentEntry is not null).ToDictionary(a => (a.Parent!, a.ParentEntry!.Index));
                lastArchive = ArchiveNode(archives[0], _openedRoot, nested);
                _openedRoot.Children.Add(lastArchive);
            }
            else
            {
                var file = Rdr2File.Loose(path);
                opened.Files.RemoveAll(f => f.Path.Equals(file.Path, StringComparison.OrdinalIgnoreCase));
                opened.Files.Add(file);
                loose.Add(file);
            }
        }
        _openedRoot.Count = _openedRoot.Children.Count + opened.Files.Count;
        _openedRoot.IsExpanded = true;
        if (!_roots.Contains(_openedRoot))
            _roots.Insert(0, _openedRoot);
        Host.SourceDataChanged();
        if (loose.Count == 1 && lastArchive is null)
        {
            Host.Navigate(_openedRoot);
            return RowFor(loose[0], true);
        }
        Host.Navigate(lastArchive ?? _openedRoot);
        return null;
    }


    private static bool LooksLikeText(byte[] data)
    {
        int n = Math.Min(data.Length, 4096);
        if (n == 0) return false;
        for (int i = 0; i < n; i++)
            if (data[i] == 0)
                return false;
        return true;
    }

    private static string Hex(byte[] data, int max)
    {
        int n = Math.Min(data.Length, max);
        var sb = new StringBuilder(n * 4 + 64);
        for (int off = 0; off < n; off += 16)
        {
            sb.Append(off.ToString("X8")).Append("  ");
            int len = Math.Min(16, n - off);
            for (int i = 0; i < 16; i++)
                sb.Append(i < len ? data[off + i].ToString("X2") + " " : "   ");
            sb.Append(' ');
            for (int i = 0; i < len; i++)
            {
                byte b = data[off + i];
                sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public PreviewViewModel? Properties(RowItem row)
    {
        string text;
        if (row.Payload is Rdr2File f)
        {
            var e = f.Entry;
            text =
                $"Path           {f.Path}\n" +
                (f.Archive is { } a ? $"Archive        {a.Path} (tag 0x{a.DecryptionTag:X2})\n" : "Archive        none (file on disk)\n") +
                $"Name hash      0x{e.Hash:X8}{(e.NameResolved ? string.Empty : " (not in the name list)")}\n" +
                $"Kind           {(e.IsResource ? "resource" : "binary")}\n" +
                $"Type           {TypeOf(e)}\n" +
                $"Size           {e.Length:N0} bytes\n" +
                $"Stored         {e.StoredSize:N0} bytes{(e.IsCompressed ? $", compressor {e.Compressor}" : string.Empty)}{(e.IsEncrypted ? $", key 0x{e.KeyId:X2}, bands 0x{e.Config:X2}" : string.Empty)}\n" +
                $"Offset         0x{e.Offset:X}" +
                (e.IsResource ? $"\nVirtual        {e.VirtualSize:N0} bytes (flags 0x{e.VirtualFlags:X8})\nPhysical       {e.PhysicalSize:N0} bytes (flags 0x{e.PhysicalFlags:X8})" : string.Empty);
        }
        else if (row.Folder is { Payload: Container c } node)
        {
            var archive = _fs?.Archives.FirstOrDefault(a => a.Path.Equals(c.FullPath, StringComparison.OrdinalIgnoreCase));
            text =
                $"Path           {c.FullPath ?? node.Path}\n" +
                $"Type           {row.Type}\n" +
                $"Items          {node.Count:N0} ({c.Files.Count:N0} files here)" +
                (archive is null ? string.Empty : $"\nEncryption     {(archive.IsEncrypted ? $"tag 0x{archive.DecryptionTag:X2}" : "none")}\nEntries        {archive.EntryCount:N0} ({archive.Resolved:N0} named)\nSize           {RowItem.FormatSize((ulong)archive.Length)}");
        }
        else
        {
            return null;
        }
        var vm = new PreviewViewModel(row, FolderPath, () => Task.FromResult(new TextureCatalog()));
        vm.ShowText("Properties", text);
        return vm;
    }

    public string PathOf(RowItem row) => row.Payload is Rdr2File f
        ? f.Path
        : row.Folder?.Payload is Container c ? c.FullPath ?? row.Folder.Path : row.Name;

    public Task<Gta5ExportResult> ExportConvertedAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct)
    {
        if (_fs is not { } fs)
            throw new InvalidOperationException("The RDR2 archives are not loaded yet.");
        var jobs = Jobs(fs, rows);
        var resolver = Resolver();
        var names = Names;
        return Task.Run(() => RageForge.Rdr2.Export.Rdr2BatchExporter.Export(resolver, names, jobs, outDir, progress, ct), ct);
    }

    private static List<(Rdr2File File, string Relative)> Jobs(Rdr2FileSystem fs, IReadOnlyList<RowItem> rows)
    {
        var jobs = new List<(Rdr2File File, string Relative)>();
        foreach (var row in rows)
        {
            if (row.Payload is Rdr2File f)
                jobs.Add((f, f.Entry.Name));
            else if (row.Folder?.Payload is Container { FullPath: null } category)
            {
                foreach (var file in category.Files)
                    jobs.Add((file, Path.Combine(string.Join("_", row.Folder.Name.Split(Path.GetInvalidFileNameChars())), file.IsLoose ? file.Entry.Name : file.Path)));
            }
            else if (row.Folder?.Payload is Container c && c.FullPath is { } full)
            {
                int cut = full.LastIndexOf('\\') + 1;
                foreach (var file in fs.Under(full))
                    if (!file.Entry.IsArchive)
                        jobs.Add((file, file.Path[cut..]));
            }
        }
        return jobs;
    }

    public async Task<int> ExportAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct)
    {
        if (_fs is not { } fs) return 0;
        var jobs = Jobs(fs, rows);
        int done = 0, failed = 0;
        await Task.Run(() =>
        {
            foreach (var (file, rel) in jobs)
            {
                ct.ThrowIfCancellationRequested();
                var target = Path.Combine(outDir, rel);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, file.Read());
                    done++;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
                {
                    failed++;
                }
                if ((done + failed) % 50 == 0)
                    progress.Report($"Exporting {done + failed:N0}/{jobs.Count:N0}  {file.Entry.Name}");
            }
        }, ct);
        progress.Report($"Exported {done:N0} files to {outDir}{(failed > 0 ? $" ({failed:N0} could not be read)" : string.Empty)}.");
        return done;
    }

    public void Dispose() => _fs?.Dispose();
}
