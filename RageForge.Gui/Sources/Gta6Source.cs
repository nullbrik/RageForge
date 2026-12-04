/* RAGEFORGE - GTA VI Source */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Sources;

public sealed class Gta6Source : IGameSource
{
    public const string EncryptedTocNotice =
        "The archive's table of contents is encrypted and RageForge does not decrypt it. Entries were located by scanning for compressed data: archive paths and file names from the table of contents are not available. Displayed names come from data inside each resource, or are generated.";

    private readonly TreeNode _categoriesRoot = new() { Kind = NodeKind.CategoriesRoot, Name = "Categories" };
    private readonly TreeNode _archivesRoot = new() { Kind = NodeKind.ArchivesRoot, Name = "Archives" };
    private readonly TreeNode _texturesRoot = new() { Kind = NodeKind.TexturesRoot, Name = "Texture stores" };
    private readonly List<TreeNode> _archiveNodes = [];
    private readonly Lock _modelEntriesGate = new();

    private IBrowserHost? _host;
    private Dictionary<AssetCategory, List<IndexEntry>> _byCategory = [];
    private Dictionary<(string, AssetCategory), List<IndexEntry>> _byArchive = [];
    private List<IndexEntry> _all = [];
    private Task<TextureCatalog>? _catalogTask;
    private string? _catalogRoot;
    private CancellationTokenSource? _indexCts;
    private ModelLookup? _modelEntries;
    private RageForge.Gta6.Vehicles.VehicleData? _vehicles;
    private IReadOnlyList<IndexEntry>? _vehiclesSource;

    private RageForge.Gta6.Vehicles.VehicleData? Vehicles()
    {
        lock (_modelEntriesGate)
        {
            if (!ReferenceEquals(_vehiclesSource, _all))
            {
                _vehicles = RageForge.Gta6.Vehicles.VehicleData.Load(_all, FolderPath);
                _vehiclesSource = _all;
            }
            return _vehicles;
        }
    }

    private RageForge.Gta6.Vehicles.VehiclePaint? _paint;

    private RageForge.Gta6.Vehicles.VehiclePaint Paint()
    {
        lock (_modelEntriesGate)
            return _paint ??= RageForge.Gta6.Vehicles.VehiclePaint.Load(_all, FolderPath);
    }

    private IReadOnlyList<RageForge.Gta6.Model.DecodedMesh> Attachments(IndexEntry entry, RageResource body, TextureCatalog catalog, IReadOnlyList<RageForge.Gta6.Model.DecodedMesh> meshes)
    {
        if (entry.Category != AssetCategory.Vehicles || Vehicles() is not { } data) return [];
        RageForge.Gta6.Vehicles.VehicleAssembler.Paint(meshes, entry.Name, data, Paint());
        return RageForge.Gta6.Vehicles.VehicleAssembler.Wheels(body, entry.Name, data, ModelEntries(), FolderPath, catalog);
    }
    private List<IndexEntry>? _modelEntriesSource;

    public Gta6Source(string folder)
    {
        FolderPath = folder;
        Roots = [_categoriesRoot, _archivesRoot, _texturesRoot];
    }

    public GameKind Kind => GameKind.Gta6;
    public string Title => "GTA VI";
    public string FolderPath { get; private set; }
    public IReadOnlyList<TreeNode> Roots { get; }
    public bool HasWorld => true;
    public bool CanExport => true;
    public IReadOnlyList<RowItem> WorldItems => [];
    public bool HasIndex => _all.Count > 0;
    public List<IndexEntry> All => _all;
    public bool IsIndexing => _indexCts is not null;

    private IBrowserHost Host => _host ?? throw new InvalidOperationException("Source is not attached.");

    public void Attach(IBrowserHost host) => _host = host;

    public Task<TextureCatalog> GetCatalogAsync()
    {
        var root = FolderPath;
        if (_catalogTask is null || _catalogRoot != root)
        {
            _catalogRoot = root;
            _catalogTask = Task.Run(() =>
            {
                try
                {
                    return Directory.Exists(root) ? TextureCatalog.Build(root) : new TextureCatalog();
                }
                catch (Exception)
                {
                    return new TextureCatalog();
                }
            });
        }
        return _catalogTask;
    }

    public async Task OpenFolderAsync(string folder)
    {
        FolderPath = folder;
        try
        {
            await InitializeCoreAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write("open game folder", ex);
            Host.Status = $"Cannot open the game folder: {ex.Message} (details in {CrashLog.PathName})";
        }
    }

    private async Task InitializeCoreAsync()
    {
        Host.ResetHistory();
        _all = [];
        _byCategory = [];
        _byArchive = [];
        _catalogTask = null;
        foreach (var r in Roots)
        {
            r.Children.Clear();
            r.Count = -1;
        }

        RageForge.Gta6.Rpf9.TocCipher.Use(Directory.Exists(FolderPath) ? FolderPath : null);
        if (!Directory.Exists(FolderPath))
        {
            Host.Status = "Use File > Open game folder to start.";
            Host.Navigate(_archivesRoot);
            return;
        }

        _archiveNodes.Clear();
        var dirs = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in GameIndexer.FindFiles(FolderPath, "*.rpf").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var rel = Path.GetRelativePath(FolderPath, file).Replace('\\', '/');
            int slash = rel.LastIndexOf('/');
            var parent = DirectoryNode(dirs, slash < 0 ? string.Empty : rel[..slash]);
            var node = new TreeNode { Kind = NodeKind.Archive, Name = rel[(slash + 1)..], Archive = rel, Parent = parent };
            parent.Children.Add(node);
            _archiveNodes.Add(node);
        }
        _archivesRoot.Count = _archiveNodes.Count;
        _archivesRoot.IsExpanded = true;
        Host.Navigate(_archivesRoot);

        await LoadIndexAsync();
        _ = LoadTextureStoresAsync();
    }

    private TreeNode DirectoryNode(Dictionary<string, TreeNode> dirs, string rel)
    {
        if (rel.Length == 0) return _archivesRoot;
        if (dirs.TryGetValue(rel, out var existing)) return existing;
        int slash = rel.LastIndexOf('/');
        var parent = DirectoryNode(dirs, slash < 0 ? string.Empty : rel[..slash]);
        var node = new TreeNode { Kind = NodeKind.Directory, Name = rel[(slash + 1)..], Parent = parent };
        int at = parent.Children.TakeWhile(c => c.Kind == NodeKind.Directory).Count();
        parent.Children.Insert(at, node);
        dirs[rel] = node;
        return node;
    }

    private async Task LoadTextureStoresAsync()
    {
        var task = GetCatalogAsync();
        TextureCatalog catalog;
        try
        {
            catalog = await task;
        }
        catch (Exception ex)
        {
            CrashLog.Write("texture stores", ex);
            Host.Status = $"Cannot read the texture stores: {ex.Message} (details in {CrashLog.PathName})";
            return;
        }
        if (task != _catalogTask) return;
        _texturesRoot.Children.Clear();
        foreach (var s in catalog.Stores.OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase))
        {
            var rel = Path.GetRelativePath(FolderPath, s.Path).Replace('\\', '/');
            _texturesRoot.Children.Add(new TreeNode { Kind = NodeKind.TextureStore, Name = rel, Store = s, Parent = _texturesRoot, Count = s.Textures.Count });
        }
        _texturesRoot.Count = _texturesRoot.Children.Count;
        if (Host.CurrentNode == _texturesRoot)
            Host.RefreshRows();
    }

    public async Task LoadIndexAsync()
    {
        var root = FolderPath;
        if (!Directory.Exists(root)) return;
        Host.IsBusy = true;
        Host.Status = "Loading index...";
        try
        {
            var all = await Task.Run(() => GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir));
            if (root != FolderPath) return;
            await SetIndexAsync(all);
            bool toc = RageForge.Gta6.Rpf9.TocCipher.IsAvailable(root);
            Host.Status = all.Count == 0
                ? "No index for this folder yet. Use Index > Build index (one-time scan, cached per archive)."
                : $"Index loaded: {all.Count:N0} entries ({IndexSource(toc)}).";
            if (all.Count > 0 && toc && !all.Any(e => e.Toc is not null))
            {
                Host.IsBusy = false;
                _ = BuildIndexAsync();
                return;
            }
        }
        catch (Exception ex)
        {
            Host.Status = $"Cannot load the index: {ex.Message}";
        }
        finally
        {
            Host.IsBusy = false;
        }
    }

    public async Task BuildIndexAsync()
    {
        var root = FolderPath;
        if (!Directory.Exists(root))
        {
            Host.Status = "Open the game folder first.";
            return;
        }
        Host.IsBusy = true;
        using var cts = _indexCts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<string>(s => Host.Status = s);
            var all = await Task.Run(() => GameIndexer.IndexGame(root, GameIndexer.DefaultIndexDir, progress, cts.Token, RageForge.Gta6.Rpf9.TocCipher.Current), cts.Token);
            if (root != FolderPath) return;
            await SetIndexAsync(all);
            Host.Status = $"Index ready: {all.Count:N0} entries ({IndexSource(RageForge.Gta6.Rpf9.TocCipher.Current is not null)}).";
        }
        catch (OperationCanceledException)
        {
            Host.Status = "Indexing cancelled. Finished archives stay cached.";
        }
        catch (Exception ex)
        {
            Host.Status = $"Indexing failed: {ex.Message}";
        }
        finally
        {
            _indexCts = null;
            Host.IsBusy = false;
        }
    }

    public void CancelIndex() => _indexCts?.Cancel();

    private static string IndexSource(bool toc) => toc
        ? "found by scanning and completed with the tables of contents read through the game executable"
        : $"found by scanning; tables of contents not read: {(RageForge.Gta6.Rpf9.TocCipher.Reason.Length > 0 ? RageForge.Gta6.Rpf9.TocCipher.Reason : "game executable not available")}";

    private async Task SetIndexAsync(List<IndexEntry> all)
    {
        var (byCat, byArc) = await Task.Run(() =>
        {
            var c = all.GroupBy(e => e.Category).ToDictionary(g => g.Key, g => g.ToList());
            var a = all.GroupBy(e => (e.Archive, e.Category)).ToDictionary(g => g.Key, g => g.ToList());
            return (c, a);
        });
        _all = all;
        _byCategory = byCat;
        _byArchive = byArc;
        Host.SourceDataChanged();

        _categoriesRoot.Children.Clear();
        foreach (var (cat, list) in byCat.OrderBy(k => k.Key))
            _categoriesRoot.Children.Add(new TreeNode { Kind = NodeKind.Category, Name = Categorizer.Label(cat), Category = cat, Parent = _categoriesRoot, Count = list.Count });
        _categoriesRoot.Count = all.Count > 0 ? all.Count : -1;
        _categoriesRoot.IsExpanded = all.Count > 0;

        var perArchive = byArc.GroupBy(k => k.Key.Item1).ToDictionary(g => g.Key, g => g.OrderBy(k => k.Key.Item2).ToList());
        foreach (var arc in _archiveNodes)
        {
            arc.Children.Clear();
            if (arc.Archive is null || !perArchive.TryGetValue(arc.Archive, out var groups))
            {
                arc.Count = -1;
                continue;
            }
            foreach (var g in groups)
                arc.Children.Add(new TreeNode { Kind = NodeKind.ArchiveCategory, Name = Categorizer.Label(g.Key.Item2), Category = g.Key.Item2, Archive = arc.Archive, Parent = arc, Count = g.Value.Count });
            arc.Count = groups.Sum(g => g.Value.Count);
        }

        if (all.Count > 0 && Host.CurrentNode == _archivesRoot)
            Host.Navigate(_categoriesRoot, record: false);
        else
            Host.RefreshRows();
    }

    public string? CannotSearchReason => HasIndex ? null : "Global search needs the index (Index > Load or Build).";

    public string? OnTreeNodeSelected(TreeNode node) =>
        node.Kind == NodeKind.Archive ? $"{node.Name}: {EncryptedTocNotice}" : null;

    public string? EmptyNodeHint(TreeNode node) =>
        node.Kind == NodeKind.Archive && node.Children.Count == 0
            ? "Build the index (Index > Build index) to browse this archive."
            : null;

    private List<IndexEntry> EntriesOf(TreeNode node) => node.Kind switch
    {
        NodeKind.Category when node.Category is { } c => _byCategory.GetValueOrDefault(c) ?? [],
        NodeKind.ArchiveCategory when node.Category is { } c && node.Archive is { } a => _byArchive.GetValueOrDefault((a, c)) ?? [],
        _ => [],
    };

    public (List<RowItem> Rows, int Total) BuildRows(TreeNode node, List<TreeNode> folders, string filter, string column, bool descending, int maxRows, CancellationToken ct)
    {
        bool Match(string name) => filter.Length == 0 || name.Contains(filter, StringComparison.OrdinalIgnoreCase);

        var rowOrder = RowItem.Order(column, descending);
        var folderRows = folders.Where(f => Match(f.Name)).Select(RowItem.ForFolder).ToList();
        folderRows.Sort(rowOrder);
        int room = Math.Max(0, maxRows - folderRows.Count);

        if (node.Kind == NodeKind.TextureStore && node.Store is { } store)
        {
            var textures = store.Textures.Where(t => Match(t.HashHex) || Match(t.FormatName)).Select(t => RowItem.ForTexture(store, t)).ToList();
            ct.ThrowIfCancellationRequested();
            textures.Sort(rowOrder);
            int totalTex = folderRows.Count + textures.Count;
            folderRows.AddRange(textures.Take(room));
            return (folderRows, totalTex);
        }

        var source = node.Kind == NodeKind.Search ? _all : EntriesOf(node);
        var needle = node.Kind == NodeKind.Search ? node.Query ?? string.Empty : filter;
        var matched = new List<IndexEntry>();
        for (int i = 0; i < source.Count; i++)
        {
            if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
            var e = source[i];
            if (needle.Length == 0 || e.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                matched.Add(e);
        }
        int total = folderRows.Count + matched.Count;

        IEnumerable<IndexEntry> ordered;
        if (column == "Type")
        {
            var keys = new string[matched.Count];
            for (int i = 0; i < keys.Length; i++) keys[i] = RowItem.TypeOf(matched[i]);
            var arr = matched.ToArray();
            Array.Sort(keys, arr, StringComparer.OrdinalIgnoreCase);
            ordered = descending ? arr.Reverse() : arr;
        }
        else
        {
            Comparison<IndexEntry> cmp = column switch
            {
                "Size" => (a, b) => a.Size.CompareTo(b.Size),
                "Location" => (a, b) => string.Compare(a.Archive, b.Archive, StringComparison.OrdinalIgnoreCase) is var c and not 0 ? c : a.Offset.CompareTo(b.Offset),
                _ => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) is var c and not 0 ? c : string.CompareOrdinal(a.Tag, b.Tag),
            };
            matched.Sort(descending ? (a, b) => cmp(b, a) : cmp);
            ordered = matched;
        }
        ct.ThrowIfCancellationRequested();

        folderRows.AddRange(ordered.Take(room).Select(RowItem.ForEntry));
        return (folderRows, total);
    }

    public PreviewViewModel? Open(RowItem row) => new(row, FolderPath, GetCatalogAsync, ModelEntries) { Attachments = Attachments };

    public ModelLookup ModelEntries()
    {
        lock (_modelEntriesGate)
        {
            var source = _all;
            if (_modelEntries is { } cached && ReferenceEquals(_modelEntriesSource, source))
                return cached;
            var map = ModelLookup.Build(source);
            _modelEntries = map;
            _modelEntriesSource = source;
            return map;
        }
    }

    public IndexEntry? FindByName(string name) =>
        _all.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && Categorizer.IsModel(e.Category))
        ?? _all.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public IndexEntry? FindPlace(string name) =>
        _all.FirstOrDefault(e => e.Tag is "it" or "mp" && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public PreviewViewModel? Properties(RowItem row)
    {
        if (row.Folder is not { Kind: NodeKind.Archive, Archive: { } rel }) return null;
        try
        {
            var a = ArchiveEntry.FromFile(Path.Combine(FolderPath, rel), FolderPath);
            int indexed = row.Folder.Count;
            var text =
                $"Archive        {a.RelativePath}\n" +
                $"Size           {RowItem.FormatSize((ulong)new FileInfo(a.FullPath).Length)}\n" +
                $"Entries (TOC)  {a.Count:N0}\n" +
                $"Indexed        {(indexed >= 0 ? indexed.ToString("N0") : "not indexed")}\n" +
                $"Shape          {a.ShapeText}\n" +
                $"Key id         {a.KeyIdHex}\n" +
                $"TOC hash       {a.TocHashHex}\n" +
                $"TOC end        0x{a.TocEnd:x}\n" +
                $"Names size     {a.NamesSize:N0}\n" +
                $"Layout ok      {a.LayoutOk}\n" +
                $"TOC            encrypted";
            var vm = new PreviewViewModel(row, FolderPath, GetCatalogAsync);
            vm.ShowText("Archive properties", text);
            return vm;
        }
        catch (Exception ex)
        {
            Host.Status = $"Cannot read archive header: {ex.Message}";
            return null;
        }
    }

    public string PathOf(RowItem row) => row.Entry is { } e
        ? $"{e.Archive}@0x{e.Offset:x}/{e.Display}"
        : row.Store is { } s ? $"{Path.GetRelativePath(FolderPath, s.Path)}/{row.Name}" : row.Folder?.Path ?? row.Name;

    public async Task<int> ExportAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct)
    {
        var jobs = new List<(IndexEntry Entry, string Relative)>();
        foreach (var row in rows)
        {
            if (row.Entry is { } e)
                jobs.Add((e, FileName(e)));
            else if (row.Folder is { } folder)
                foreach (var entry in EntriesOf(folder))
                    jobs.Add((entry, Path.Combine(RageForge.Gta5.Writers.GltfWriter.SafeName(folder.Name), FileName(entry))));
        }
        int done = 0, failed = 0;
        string root = FolderPath;
        await Task.Run(() =>
        {
            foreach (var (entry, relative) in jobs)
            {
                ct.ThrowIfCancellationRequested();
                var target = Path.Combine(outDir, relative);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, entry.ReadAll(Path.Combine(root, entry.Archive)));
                    done++;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
                {
                    failed++;
                }
                if ((done + failed) % 50 == 0)
                    progress.Report($"Exporting {done + failed:N0}/{jobs.Count:N0}  {entry.Display}");
            }
        }, ct);
        progress.Report($"Exported {done:N0} files to {outDir}{(failed > 0 ? $" ({failed:N0} could not be read)" : string.Empty)}.");
        return done;
    }

    private static string FileName(IndexEntry e)
    {
        string ext = e.Kind switch
        {
            ResourceKind.Xml => "xml",
            ResourceKind.Pso => "pso",
            ResourceKind.Rbf => "rbf",
            ResourceKind.Gfx => "gfx",
            ResourceKind.Dds => "dds",
            ResourceKind.Png => "png",
            ResourceKind.Text => "txt",
            ResourceKind.Audio => "awc",
            ResourceKind.Video => "bk2",
            ResourceKind.Shader => "psocache",
            ResourceKind.Resource or ResourceKind.RageObj => e.Tag is { } tag ? $"{tag}.rsc" : "rsc",
            _ => "bin",
        };
        return $"{RageForge.Gta5.Writers.GltfWriter.SafeName(e.Name)}.{ext}";
    }

    public void Dispose() => _indexCts?.Cancel();

    public bool CanExportModel(RowItem row) => row.Entry is { Tag: "dr" or "ft" } or { Kind: ResourceKind.RageObj or ResourceKind.Resource, Tag: null };

    public bool CanOpenFiles => false;

    public Task<RowItem?> OpenFilesAsync(IReadOnlyList<string> paths) =>
        throw new NotSupportedException("Opening loose files is only available for GTA V.");

    public bool ExportHasParts(RowItem row) => false;

    public async Task<RageForge.Gta5.Models.Gta5ExportResult> ExportModelAsync(RowItem row, string outDir, RageForge.Gta5.Models.Gta5ModelExport what, IProgress<string> progress, CancellationToken ct)
    {
        if (row.Entry is not { } entry) throw new InvalidOperationException("Select a model first.");
        var catalog = await GetCatalogAsync();
        string archive = Path.Combine(FolderPath, entry.Archive);
        var fragments = _all.Where(e => e.Tag == "ft").GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MaxBy(e => e.Size)!, StringComparer.OrdinalIgnoreCase);
        string root = FolderPath;
        Skeleton? Reference(string name)
        {
            if (!fragments.TryGetValue(name, out var f) || f == entry) return null;
            try { return Skeleton.Find(f.Load(Path.Combine(root, f.Archive))); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or NotSupportedException) { return null; }
        }
        return await Task.Run(() => ExportModel(entry, archive, catalog, Reference, outDir, what, progress, ct, Attachments), ct);
    }

    private static RageForge.Gta5.Models.Gta5ExportResult ExportModel(IndexEntry entry, string archive, TextureCatalog catalog, Func<string, Skeleton?> reference, string outDir, RageForge.Gta5.Models.Gta5ModelExport what, IProgress<string> progress, CancellationToken ct,
        Func<IndexEntry, RageResource, TextureCatalog, IReadOnlyList<RageForge.Gta6.Model.DecodedMesh>, IReadOnlyList<RageForge.Gta6.Model.DecodedMesh>>? attachments = null)
    {
        string stem = RageForge.Gta5.Writers.GltfWriter.SafeName(entry.Name);
        string root = Path.Combine(outDir, stem);
        Directory.CreateDirectory(root);
        int files = 0, failed = 0;
        void Write(string path, Func<byte[]> build)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, build());
                files++;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                failed++;
            }
        }

        RageResource? resource = null;
        RageResource Resource() => resource ??= entry.Load(archive);
        List<RageForge.Gta6.Model.DecodedMesh>? meshes = null;
        List<RageForge.Gta6.Model.DecodedMesh> Meshes() => meshes ??= RageForge.Gta6.World.WorldShapes.Mesh(Resource()) is { } shape
            ? [shape]
            : WithAttachments(RageForge.Gta6.Model.Drawable.ExtractMeshes(Resource(), catalog));
        List<RageForge.Gta6.Model.DecodedMesh> WithAttachments(List<RageForge.Gta6.Model.DecodedMesh> body)
        {
            if (attachments is not null) body.AddRange(attachments(entry, Resource(), catalog, body));
            return body;
        }
        if (what.HasFlag(RageForge.Gta5.Models.Gta5ModelExport.Model))
        {
            progress.Report($"{stem}: model...");
            Write(Path.Combine(root, stem + ".glb"), () => { var own = Skeleton.FindAll(Resource()); return BuildGlb(Meshes(), Rig(entry.Name, own, Meshes(), reference), own); });
        }
        if (what.HasFlag(RageForge.Gta5.Models.Gta5ModelExport.Textures))
        {
            progress.Report($"{stem}: textures...");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in TryMeshes())
                foreach (var (texture, suffix) in new[] { (m.Texture, ""), (m.NormalMap, "_n"), (m.SpecularMap, "_s") })
                    if (texture is { } t && t.Width > 0 && seen.Add(TextureName(m, suffix)))
                        Write(Path.Combine(root, "textures", TextureName(m, suffix) + ".png"), () => RageForge.Gta5.Writers.PngWriter.Write(t.Rgba, t.Width, t.Height));
        }
        if (what.HasFlag(RageForge.Gta5.Models.Gta5ModelExport.Raw))
        {
            progress.Report($"{stem}: raw files...");
            Write(Path.Combine(root, "raw", FileName(entry)), () => entry.ReadAll(archive));
        }
        return new RageForge.Gta5.Models.Gta5ExportResult(files, failed);

        List<RageForge.Gta6.Model.DecodedMesh> TryMeshes()
        {
            try { return Meshes(); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException) { failed++; return []; }
        }
    }

    private static string TextureName(RageForge.Gta6.Model.DecodedMesh m, string suffix) =>
        RageForge.Gta5.Writers.GltfWriter.SafeName((m.TextureName ?? (m.TextureHash is { } h ? h.ToString("x16") : "texture")) + suffix);

    private static uint[]? UsedHashes(RageForge.Gta6.Model.DecodedMesh m, IReadOnlyList<Skeleton> own)
    {
        if (m.Joints is not { } joints || m.Weights is not { } weights) return null;
        var used = new HashSet<uint>();
        for (int i = 0; i < joints.Length; i++)
        {
            if (weights[i] == 0) continue;
            int j = joints[i];
            if (m.BonePalette is { } palette)
            {
                if (j >= palette.Length) return null;
                used.Add(palette[j]);
            }
            else
            {
                if (own.Count == 0 || j >= own[0].Bones.Count) return null;
                used.Add(own[0].Bones[j].NameHash);
            }
        }
        return [.. used];
    }

    private static Skeleton? Rig(string name, List<Skeleton> own, List<RageForge.Gta6.Model.DecodedMesh> meshes, Func<string, Skeleton?> reference)
    {
        var needed = meshes.Select(m => UsedHashes(m, own)).OfType<uint[]>().SelectMany(h => h).ToHashSet();
        if (needed.Count == 0) return null;
        needed.UnionWith(own.SelectMany(sk => sk.Bones).Where(bone => bone.Parent < 0 && bone.ParentHash != 0).Select(bone => bone.ParentHash));
        var local = Skeleton.Compose(own, null);
        if (local.Bones.Count > 0 && local.Resolves(needed)) return local;
        var candidates = new List<string>();
        for (int cut = name.LastIndexOf('_'); cut > 0; cut = name.LastIndexOf('_', cut - 1))
            candidates.Add(name[..cut]);
        candidates.Add("ambient_femalebody");
        candidates.Add("ambient_malebody");
        Skeleton? best = local.Bones.Count > 0 ? local : null;
        int bestCount = best is null ? -1 : needed.Count(h => local.IndexOf(h) is not null);
        foreach (var candidate in candidates)
        {
            if (reference(candidate) is not { } refSkeleton) continue;
            var composed = Skeleton.Compose(own, refSkeleton);
            int count = needed.Count(h => composed.IndexOf(h) is not null);
            if (count == needed.Count) return composed;
            if (count > bestCount) (best, bestCount) = (composed, count);
        }
        return best;
    }

    private static (ushort[] Joints, float[] Weights)? Skin(RageForge.Gta6.Model.DecodedMesh m, Skeleton? rig, IReadOnlyList<Skeleton> own)
    {
        if (rig is null || m.Joints is not { } joints || m.Weights is not { } weights || UsedHashes(m, own) is not { } used || !rig.Resolves(used)) return null;
        var outJoints = new ushort[joints.Length];
        var outWeights = new float[joints.Length];
        for (int v = 0; v < joints.Length / 4; v++)
        {
            int sum = weights[4 * v] + weights[4 * v + 1] + weights[4 * v + 2] + weights[4 * v + 3];
            for (int k = 0; k < 4; k++)
            {
                int i = 4 * v + k;
                if (weights[i] == 0 || sum == 0) continue;
                uint hash = m.BonePalette is { } palette ? palette[joints[i]] : own[0].Bones[joints[i]].NameHash;
                outJoints[i] = (ushort)rig.IndexOf(hash)!.Value;
                outWeights[i] = weights[i] / (float)sum;
            }
            if (sum == 0) outWeights[4 * v] = 1;
        }
        return (outJoints, outWeights);
    }

    private static byte[] BuildGlb(List<RageForge.Gta6.Model.DecodedMesh> source, Skeleton? rig = null, List<Skeleton>? own = null)
    {
        own ??= [];
        var meshes = new List<RageForge.Gta5.Writers.GltfMesh>();
        var materials = new List<RageForge.Gta5.Writers.GltfMaterial>();
        var byTexture = new Dictionary<(object?, object?, RageForge.Gta5.Writers.GltfAlpha), int>();
        foreach (var m in source)
        {
            if (m.Positions.Count == 0 || m.Indices.Count < 3) continue;
            var uv = m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == m.Positions.Count ? m.Uvs[0].Uv : null;
            var alpha = m.TextureCutout ? RageForge.Gta5.Writers.GltfAlpha.Mask : m.IsTranslucent ? RageForge.Gta5.Writers.GltfAlpha.Blend : RageForge.Gta5.Writers.GltfAlpha.Opaque;
            var texture = uv is null ? null : m.Texture;
            var normal = uv is null ? null : m.NormalMap;
            var key = ((object?)texture?.Rgba, (object?)normal?.Rgba, alpha);
            if (!byTexture.TryGetValue(key, out int material))
            {
                material = materials.Count;
                byTexture[key] = material;
                materials.Add(new RageForge.Gta5.Writers.GltfMaterial(TextureName(m, string.Empty),
                    texture is { Width: > 0 } t ? RageForge.Gta5.Writers.PngWriter.Write(t.Rgba, t.Width, t.Height) : null,
                    normal is { Width: > 0 } n ? RageForge.Gta5.Writers.PngWriter.Write(n.Rgba, n.Width, n.Height) : null, alpha));
            }
            var skin = Skin(m, rig, own);
            meshes.Add(new RageForge.Gta5.Writers.GltfMesh($"mesh_{meshes.Count}",
                [.. m.Positions.Select(p => new System.Numerics.Vector3(p.X, p.Y, p.Z))],
                m.Normals is { } normals && normals.Count == m.Positions.Count ? [.. normals.Select(p => new System.Numerics.Vector3(p.X, p.Y, p.Z))] : null,
                uv is null ? null : [.. uv.Select(p => new System.Numerics.Vector2(p.U, p.V))],
                [.. m.Indices], material, skin?.Joints, skin?.Weights));
        }
        if (meshes.Count == 0) throw new InvalidDataException("no geometry to export.");
        var bones = meshes.Any(m => m.Joints is not null) && rig is not null
            ? rig.Bones.Select(b => new RageForge.Gta5.Writers.GltfBone(b.Name, b.Parent, b.Bind)).ToList()
            : null;
        return RageForge.Gta5.Writers.GltfWriter.WriteGlb(meshes, materials, bones: bones);
    }

    public Task<WorldScene> LoadWorldAsync(RowItem row, IProgress<string> progress, CancellationToken ct) =>
        throw new NotSupportedException("GTA VI uses its own World view.");
}
