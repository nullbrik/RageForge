/* RAGEFORGE - GTA V Source */

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using RageForge.Gta5;
using RageForge.Gta5.Maps;
using RageForge.Gta5.Writers;
using RageForge.Gta5.Models;
using RageForge.Gta5.Resources;
using RageForge.Gta5.Rpf7;
using RageForge.Gta6.Model;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Sources;

public sealed class Gta5Source : IGameSource
{
    private const int MaxPreviewBytes = 4 * 1024 * 1024;
    private const int HexBytes = 64 * 1024;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xml", ".meta", ".txt", ".ini", ".cfg", ".csv", ".json", ".lua", ".dat", ".ide", ".ipl", ".gfx.txt", ".log",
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
        [".yed"] = "Expressions",
        [".yfd"] = "Frame filters",
        [".yld"] = "Cloth",
        [".ypt"] = "Particles",
        [".ypdb"] = "Pose matcher",
        [".ynv"] = "Navmesh",
        [".ynd"] = "Path nodes",
        [".ymt"] = "Meta",
        [".ymf"] = "Manifest",
        [".ysc"] = "Script",
        [".awc"] = "Audio (AWC)",
        [".rel"] = "Audio data",
        [".gxt2"] = "Text table",
        [".meta"] = "XML",
        [".xml"] = "XML",
        [".bik"] = "Video (Bink)",
        [".gfx"] = "Scaleform GFX",
        [".rpf"] = "RPF7 archive",
    };

    private readonly TreeNode _categoriesRoot = new() { Kind = NodeKind.CategoriesRoot, Name = "Categories" };
    private readonly TreeNode _root = new() { Kind = NodeKind.ArchivesRoot, Name = "Archives" };
    private readonly TreeNode _openedRoot = new() { Kind = NodeKind.Category, Name = "Opened files", TypeName = "Opened files", Payload = new Container() };
    private readonly ObservableCollection<TreeNode> _roots;
    private IReadOnlyList<RowItem> _worldItems = [];
    private IBrowserHost? _host;
    private Gta5FileSystem? _fs;
    private ILookup<string, Gta5File>? _dictionaries;
    private RageForge.Gta5.Crypto.Gta5Keys? _keys;

    public Gta5Source(string folder)
    {
        FolderPath = folder;
        _roots = [_categoriesRoot, _root];
    }

    public GameKind Kind => GameKind.Gta5;
    public string Title => "GTA V";
    public string FolderPath { get; private set; }
    public IReadOnlyList<TreeNode> Roots => _roots;
    public bool HasWorld => true;
    public bool HasIndex => _fs is not null;
    public bool CanExport => true;

    private IBrowserHost Host => _host ?? throw new InvalidOperationException("Source is not attached.");

    public void Attach(IBrowserHost host) => _host = host;

    private sealed class Container
    {
        public string? FullPath { get; init; }
        public List<Gta5File> Files { get; } = [];
    }

    public async Task OpenFolderAsync(string folder)
    {
        FolderPath = folder;
        Host.ResetHistory();
        _root.Children.Clear();
        _root.Count = -1;
        _categoriesRoot.Children.Clear();
        _categoriesRoot.Count = -1;
        _worldItems = [];
        _fs?.Dispose();
        _fs = null;
        _dictionaries = null;
        _keys = null;
        _world = null;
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
        Host.Status = "Loading GTA V keys and archives...";
        try
        {
            var (keys, fs, dictionaries, children, categories, world) = await Task.Run(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var keys = Gta5Game.LoadKeys(folder);
                MemoryLog.Event($"gta5 keys {clock.Elapsed.TotalSeconds:F2}s");
                var opened = Gta5FileSystem.Open(folder, keys);
                MemoryLog.Event($"gta5 archives {clock.Elapsed.TotalSeconds:F2}s");
                var files = opened.Files.Where(f => !f.Entry.IsArchive).ToList();
                var dictionaries = Gta5ModelResolver.IndexDictionaries(files);
                MemoryLog.Event($"gta5 dictionaries {clock.Elapsed.TotalSeconds:F2}s");
                var tree = BuildTree(opened);
                var categories = BuildCategories(files);
                MemoryLog.Event($"gta5 tree {clock.Elapsed.TotalSeconds:F2}s");
                var rows = WorldRows(files);
                MemoryLog.Event($"gta5 world rows {clock.Elapsed.TotalSeconds:F2}s");
                return (keys, opened, dictionaries, tree, categories, rows);
            });
            if (folder != FolderPath)
            {
                fs.Dispose();
                return;
            }
            _keys = keys;
            _dictionaries = dictionaries;
            _fs = fs;
            foreach (var c in children)
                _root.Children.Add(c);
            _root.Count = _root.Children.Count;
            foreach (var c in categories)
                _categoriesRoot.Children.Add(c);
            _categoriesRoot.Count = categories.Sum(c => c.Count);
            _categoriesRoot.IsExpanded = true;
            _worldItems = world;
            Host.SourceDataChanged();
            Host.Navigate(_categoriesRoot, record: false);
            var errors = fs.Errors.Count > 0 ? $", {fs.Errors.Count} could not be read" : string.Empty;
            Host.Status = $"{fs.Archives.Count:N0} archives, {fs.Files.Count:N0} files{errors}.";
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Host.Status = $"Cannot open GTA V: {ex.Message}";
        }
        catch (Exception ex)
        {
            CrashLog.Write("open GTA V", ex);
            Host.Status = $"Cannot open GTA V: {ex.Message} (details in {CrashLog.PathName})";
        }
        finally
        {
            Host.IsBusy = false;
        }
    }

    public IReadOnlyList<RowItem> WorldItems => _worldItems;


    private List<TreeNode> BuildCategories(List<Gta5File> files)
    {
        var categories = new Gta5Category[files.Count];
        Parallel.For(0, files.Count, i => categories[i] = Gta5Categorizer.Of(files[i].Path));
        var groups = new SortedDictionary<Gta5Category, List<Gta5File>>();
        for (int i = 0; i < files.Count; i++)
        {
            if (!groups.TryGetValue(categories[i], out var list)) groups[categories[i]] = list = [];
            list.Add(files[i]);
        }
        var nodes = new List<TreeNode>();
        foreach (var group in groups)
        {
            var container = new Container();
            container.Files.AddRange(group.Value);
            nodes.Add(new TreeNode
            {
                Kind = NodeKind.Category,
                Name = Gta5Categorizer.Label(group.Key),
                Parent = _categoriesRoot,
                TypeName = "Category",
                Payload = container,
                Count = container.Files.Count,
            });
        }
        return nodes;
    }

    private static List<RowItem> WorldRows(List<Gta5File> files) =>
        files.Where(f => f.Entry.Extension == ".ymap" && f.Entry.IsResource)
            .GroupBy(f => f.Entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(Gta5World.Priority).ThenByDescending(f => f.Path, StringComparer.OrdinalIgnoreCase).First())
            .OrderBy(f => f.Entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new RowItem
            {
                Name = Path.GetFileNameWithoutExtension(f.Entry.Name),
                Type = Gta5Categorizer.Of(f.Path) == Gta5Category.Interiors || f.Entry.Name.Contains("int", StringComparison.OrdinalIgnoreCase) ? "Interior" : "Map",
                Size = (ulong)f.Entry.Size,
                Location = f.Container,
                Glyph = "\uE909",
                Payload = f,
            })
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private List<TreeNode> BuildTree(Gta5FileSystem fs)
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

    private static TreeNode ArchiveNode(Rpf7Archive archive, TreeNode parent, Dictionary<(Rpf7Archive, int), Rpf7Archive> nested)
    {
        var node = new TreeNode
        {
            Kind = NodeKind.Archive,
            Name = archive.Name,
            Parent = parent,
            TypeName = "RPF7 archive",
            Payload = new Container { FullPath = archive.Path },
        };
        FillDirectory(node, archive, archive.Root, nested);
        return node;
    }

    private static void FillDirectory(TreeNode node, Rpf7Archive archive, Rpf7Entry dir, Dictionary<(Rpf7Archive, int), Rpf7Archive> nested)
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
                container.Files.Add(new Gta5File(archive, child));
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

    public string? CannotSearchReason => _fs is null ? "The GTA V archives are not loaded yet." : null;

    public string? OnTreeNodeSelected(TreeNode node) => null;

    public string? EmptyNodeHint(TreeNode node) => null;

    public (List<RowItem> Rows, int Total) BuildRows(TreeNode node, List<TreeNode> folders, string filter, string column, bool descending, int maxRows, CancellationToken ct)
    {
        bool Match(string name) => filter.Length == 0 || name.Contains(filter, StringComparison.OrdinalIgnoreCase);
        var order = RowItem.Order(column, descending);

        var folderRows = folders.Where(f => Match(f.Name)).Select(RowItem.ForFolder).ToList();
        folderRows.Sort(order);

        IEnumerable<Gta5File> files = node.Kind == NodeKind.Search
            ? (_fs?.Files ?? []).Where(f => !f.Entry.IsArchive && f.Entry.Name.Contains(node.Query ?? string.Empty, StringComparison.OrdinalIgnoreCase))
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

    private static RowItem RowFor(Gta5File f, bool showLocation) => new()
    {
        Name = f.Entry.Name,
        Type = TypeOf(f.Entry),
        Size = (ulong)f.Entry.Size,
        Location = showLocation ? f.Container + (f.Entry.Parent is { Path.Length: > 0 } p ? "\\" + p.Path : string.Empty) : string.Empty,
        Glyph = GlyphOf(f.Entry),
        Payload = f,
    };

    private static string TypeOf(Rpf7Entry e)
    {
        var name = TypeNames.TryGetValue(e.Extension, out var n) ? n : e.Extension.Length > 1 ? e.Extension[1..].ToUpperInvariant() + " file" : "File";
        return e.IsResource ? $"{name} (v{e.ResourceVersion})" : name;
    }

    private static string GlyphOf(Rpf7Entry e) => e.Extension switch
    {
        ".awc" or ".rel" => "",
        ".bik" => "",
        ".ytd" => "",
        ".ydr" or ".ydd" or ".yft" => "",
        ".ysc" => "",
        _ when TextExtensions.Contains(e.Extension) || e.Extension is ".gxt2" or ".ymt" => "",
        _ => "",
    };

    public PreviewViewModel? Open(RowItem row)
    {
        if (row.Payload is not Gta5File file) return null;
        var vm = new PreviewViewModel(row, FolderPath, () => Task.FromResult(new TextureCatalog())) { CanSave = true };
        vm.ShowText("Loading...", string.Empty);
        if (file.Entry.IsResource && file.Entry.Extension == ".ytd")
        {
            OpenTextureDictionary(file, vm);
            return vm;
        }
        if (file.Entry.Extension == ".awc" && _keys is { } keys)
        {
            OpenAudio(keys, file, vm);
            return vm;
        }
        if (file.Entry.IsResource && Gta5Drawables.IsModel(file.Entry.Extension) && Resolver() is { } resolver)
        {
            vm.ExportHasParts = HasParts(file);
            vm.ModelExport = (what, dir, progress) => Task.Run(() => Gta5ModelExporter.Export(Resolver()!, file, dir, what, progress));
            OpenModel(new Gta5ModelLoader(resolver), file, vm);
            return vm;
        }
        _ = Task.Run(() =>
        {
            string info, text;
            try
            {
                var e = file.Entry;
                var data = file.Read();
                if (!e.IsResource && TextExtensions.Contains(e.Extension) && LooksLikeText(data))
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
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                info = "Cannot read this file";
                text = ex.Message;
            }
            Dispatcher.UIThread.Post(() => vm.ShowText(info, text));
        });
        return vm;
    }

    private static void OpenAudio(RageForge.Gta5.Crypto.Gta5Keys keys, Gta5File file, PreviewViewModel vm) => _ = Task.Run(() =>
    {
        try
        {
            var raw = file.Read();
            var streams = RageForge.Gta5.Audio.Gta5Awc.Decode(raw, keys.AwcKey);
            var tracks = RageForge.Gta5.Audio.Gta5Awc.Pair(streams);
            var codecs = string.Join("/", streams.Select(s => s.Codec).Distinct());
            var info = $"{file.Entry.Name}    {tracks.Count} track(s)    {codecs}    {RowItem.FormatSize((ulong)raw.Length)}";
            Dispatcher.UIThread.Post(() => vm.ShowAudio(tracks, info));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            Dispatcher.UIThread.Post(() => vm.ShowText("Cannot read this audio file", ex.Message));
        }
    });

    public bool CanOpenFiles => _fs is not null;

    public async Task<RowItem?> OpenFilesAsync(IReadOnlyList<string> paths)
    {
        if (_fs is not { } fs)
            throw new InvalidOperationException("The GTA V archives are not loaded yet.");
        var opened = (Container)_openedRoot.Payload!;
        var loose = new List<Gta5File>();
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
                var file = Gta5File.Loose(path);
                opened.Files.RemoveAll(f => f.Path.Equals(file.Path, StringComparison.OrdinalIgnoreCase));
                opened.Files.Add(file);
                loose.Add(file);
            }
        }
        if (lastArchive is not null)
        {
            _dictionaries = await Task.Run(() => Gta5ModelResolver.IndexDictionaries(fs.Files.Where(f => !f.Entry.IsArchive)));
            _world = null;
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

    public async Task<WorldScene> LoadWorldAsync(RowItem row, IProgress<string> progress, CancellationToken ct)
    {
        if (row.Payload is not Gta5File { Entry.Extension: ".ymap" } file)
            throw new InvalidOperationException("Select a map placement (ymap) first.");
        var world = await WorldAsync(progress, ct);
        int hour = Hour;
        return await Task.Run(() => new Gta5WorldLoader(world) { Hour = hour }.Load(file, progress, ct), ct);
    }

    public int Hour { get; set; } = 13;

    public bool Dlc { get; set; }

    public async Task<Gta5World> WorldAsync(IProgress<string> progress, CancellationToken ct, bool? dlc = null)
    {
        if (_fs is not { } fs)
            throw new InvalidOperationException("The GTA V archives are not loaded yet.");
        bool withDlc = dlc ?? Dlc;
        Dlc = withDlc;
        if (_world is { } current && current.Dlc != withDlc) _world = null;
        var (_, build) = _world ??= (withDlc, Task.Run(() => { var clock = System.Diagnostics.Stopwatch.StartNew(); var world = Gta5World.Build(fs.Files.ToList(), progress, default, withDlc); MemoryLog.Event($"gta5 world index {clock.Elapsed.TotalSeconds:F1}s"); return world; }));
        try
        {
            return await build.WaitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_world?.Build == build) _world = null;
            throw;
        }
    }

    private (bool Dlc, Task<Gta5World> Build)? _world;

    public static Vector3? CenterOf(RowItem row)
    {
        if (row.Payload is not Gta5File { Entry.Extension: ".ymap" } file) return null;
        try
        {
            var map = Gta5MapData.Read(file.ReadResource());
            return map.Entities.Count == 0 ? null : (map.EntitiesMin + map.EntitiesMax) * 0.5f;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private Gta5ModelResolver? Resolver() =>
        _fs is { } fs && _dictionaries is { } dictionaries ? new Gta5ModelResolver(fs, dictionaries) : null;

    public bool ExportHasParts(RowItem row) => row.Payload is Gta5File file && HasParts(file);

    private static bool HasParts(Gta5File file) => Gta5ModelResolver.IsPed(file) || file.Entry.Extension == ".ydd";

    public bool CanExportModel(RowItem row) => row.Payload is Gta5File file && file.Entry.IsResource && Gta5Drawables.IsModel(file.Entry.Extension);

    public Task<Gta5ExportResult> ExportModelAsync(RowItem row, string outDir, Gta5ModelExport what, IProgress<string> progress, CancellationToken ct)
    {
        if (row.Payload is not Gta5File file || Resolver() is not { } resolver)
            throw new InvalidOperationException("The GTA V archives are not loaded yet.");
        return Task.Run(() => Gta5ModelExporter.Export(resolver, file, outDir, what, progress, ct), ct);
    }

    private static void OpenModel(Gta5ModelLoader loader, Gta5File file, PreviewViewModel vm) => _ = Task.Run(() =>
    {
        try
        {
            var (meshes, info) = loader.Load(file);
            Dispatcher.UIThread.Post(() =>
            {
                if (meshes.Count == 0)
                    vm.ShowText($"{file.Entry.Name}    no geometry", info);
                else
                    vm.ShowMeshes(meshes, info);
            });
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException)
        {
            Dispatcher.UIThread.Post(() => vm.ShowText("Cannot read this model", ex.Message));
        }
    });

    private static void OpenTextureDictionary(Gta5File file, PreviewViewModel vm) => _ = Task.Run(() =>
    {
        try
        {
            var resource = file.ReadResource();
            bool editable = file.IsLoose;
            var textures = Gta5TextureDictionary.Read(resource)
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => new DictTexture(t.Name, t.Width, t.Height, t.FormatName,
                    () => t.Decodable ? t.Decode() : null, () => DdsWriter.Write(t),
                    editable && t.CanReplace ? t.Replace : null))
                .ToList();
            if (editable && file.LoosePath is { } path)
                vm.SaveChanges = () => Task.Run(() => File.WriteAllBytes(path, resource.ToFile()));
            Dispatcher.UIThread.Post(() => vm.ShowDictionary(textures, $"{file.Entry.Name}    empty texture dictionary"));
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException)
        {
            Dispatcher.UIThread.Post(() => vm.ShowText("Cannot read this texture dictionary", ex.Message));
        }
    });

    private static bool LooksLikeText(byte[] data)
    {
        int n = Math.Min(data.Length, 4096);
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
        if (row.Payload is Gta5File f)
        {
            var e = f.Entry;
            text =
                $"Path           {f.Path}\n" +
                (f.Archive is { } a ? $"Archive        {a.Path} ({a.Encryption})\n" : "Archive        none (file on disk)\n") +
                $"Kind           {(e.IsResource ? "resource" : "binary")}\n" +
                $"Type           {TypeOf(e)}\n" +
                $"Size           {e.Size:N0} bytes\n" +
                $"Stored         {e.SizeInArchive:N0} bytes{(e.IsCompressed ? ", compressed" : string.Empty)}{(e.IsEncrypted ? ", encrypted" : string.Empty)}\n" +
                $"Offset         0x{e.DataOffset:X}" +
                (e.IsResource ? $"\nSystem pages   {e.SystemSize:N0} bytes (flags 0x{e.SystemFlags:X8})\nGraphics pages {e.GraphicsSize:N0} bytes (flags 0x{e.GraphicsFlags:X8})" : string.Empty);
        }
        else if (row.Folder is { Payload: Container c } node)
        {
            var archive = _fs?.Archives.FirstOrDefault(a => a.Path.Equals(c.FullPath, StringComparison.OrdinalIgnoreCase));
            text =
                $"Path           {c.FullPath ?? node.Path}\n" +
                $"Type           {row.Type}\n" +
                $"Items          {node.Count:N0} ({c.Files.Count:N0} files here)" +
                (archive is null ? string.Empty : $"\nEncryption     {archive.Encryption}\nEntries        {archive.Entries.Count:N0}\nSize           {RowItem.FormatSize((ulong)archive.Length)}");
        }
        else
        {
            return null;
        }
        var vm = new PreviewViewModel(row, FolderPath, () => Task.FromResult(new TextureCatalog()));
        vm.ShowText("Properties", text);
        return vm;
    }

    public string PathOf(RowItem row) => row.Payload is Gta5File f
        ? f.Path
        : row.Folder?.Payload is Container c ? c.FullPath ?? row.Folder.Path : row.Name;

    public Task<Gta5ExportResult> ExportConvertedAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct)
    {
        if (_fs is not { } fs || Resolver() is not { } resolver)
            throw new InvalidOperationException("The GTA V archives are not loaded yet.");
        var jobs = Jobs(fs, rows);
        var keys = _keys;
        return Task.Run(() => Gta5BatchExporter.Export(resolver, keys, jobs, outDir, progress, ct), ct);
    }

    public async Task<Gta5ExportResult> ExportAreaAsync(Vector3 center, float radius, string path, IProgress<string> progress, CancellationToken ct)
    {
        var world = await WorldAsync(progress, ct);
        return await Task.Run(() =>
        {
            var loader = new Gta5WorldLoader(world, RageForge.Gta6.Export.SceneGlbExporter.TextureSize) { Hour = Hour };
            var (scene, stats) = loader.Export(new Vector2(center.X, center.Y), radius, ct, d => progress.Report($"Exporting the area: models {d}"));
            var glb = RageForge.Gta6.Export.SceneGlbExporter.Write(scene.Models, scene.Instances, ct);
            File.WriteAllBytes(path, glb.Glb);
            progress.Report($"Exported {glb.Instances:N0} objects ({glb.Models:N0} models, {stats.MissingTextures:N0} textures not found) to {path}");
            return new Gta5ExportResult(1, stats.Absent);
        }, ct);
    }

    private static List<(Gta5File File, string Relative)> Jobs(Gta5FileSystem fs, IReadOnlyList<RowItem> rows)
    {
        var jobs = new List<(Gta5File File, string Relative)>();
        foreach (var row in rows)
        {
            if (row.Payload is Gta5File f)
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
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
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
