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

public sealed partial class Gta6Source : IGameSource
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

    private IReadOnlyList<RageForge.Gta6.Model.DecodedMesh> Attachments(IndexEntry entry, RageResource body, TextureCatalog catalog, IReadOnlyList<RageForge.Gta6.Model.DecodedMesh> meshes) =>
        Attachments(entry, body, catalog, meshes, null);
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
        if (_indexCts is not null) return;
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
            if (ReferenceEquals(_indexCts, cts)) _indexCts = null;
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

    public PreviewViewModel? Open(RowItem row) => OpenWithGarage(row);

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
        var textures = new List<(RageForge.Gta6.Ttpf.TtpfStore Store, List<RageForge.Gta6.Ttpf.TtpfTexture> Textures, string Folder)>();
        foreach (var row in rows)
        {
            if (row.Entry is { } e)
                jobs.Add((e, FileName(e)));
            else if (row.Store is { } store && row.Texture is { } texture)
                textures.Add((store, [texture], outDir));
            else if (row.Folder is { Kind: NodeKind.TextureStore, Store: { } folderStore } storeFolder)
                textures.Add((folderStore, [.. folderStore.Textures], Path.Combine(outDir, RageForge.Gta5.Writers.GltfWriter.SafeName(Path.GetFileNameWithoutExtension(storeFolder.Name)))));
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
            foreach (var (store, list, folder) in textures)
            {
                progress.Report($"Exporting {list.Count:N0} textures of {Path.GetFileName(store.Path)} as PNG...");
                var result = RageForge.Gta6.Export.Gta6MediaExporter.ExportStoreTextures(store, list, folder, false, _ => { }, ct);
                done += result.Written;
                failed += result.Failed;
            }
        }, ct);
        progress.Report($"Exported {done:N0} files to {outDir}{(failed > 0 ? $" ({failed:N0} could not be read)" : string.Empty)}.");
        return done;
    }

    public async Task<RageForge.Gta5.Models.Gta5ExportResult> ExportConvertedAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct)
    {
        var models = new List<(RowItem Row, string Folder)>();
        var others = new List<RowItem>();
        foreach (var row in rows)
        {
            if (row.Entry is not null && CanExportModel(row))
                models.Add((row, outDir));
            else if (row.Folder is { Kind: not NodeKind.TextureStore } folder && row.Entry is null && row.Store is null)
            {
                var target = Path.Combine(outDir, RageForge.Gta5.Writers.GltfWriter.SafeName(folder.Name));
                foreach (var entry in EntriesOf(folder))
                {
                    var item = RowItem.ForEntry(entry);
                    if (CanExportModel(item)) models.Add((item, target));
                    else others.Add(item);
                }
            }
            else
                others.Add(row);
        }
        int files = 0, failed = 0;
        foreach (var (row, folder) in models)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var result = await ExportModelAsync(row, folder, RageForge.Gta5.Models.Gta5ModelExport.Model | RageForge.Gta5.Models.Gta5ModelExport.Textures, progress, ct);
                files += result.Files;
                failed += result.Failed;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                failed++;
                progress.Report($"{row.Name}: {ex.Message}");
            }
        }
        if (others.Count > 0)
            files += await ExportAsync(others, outDir, progress, ct);
        progress.Report($"Exported {files:N0} files to {outDir}{(failed > 0 ? $" ({failed:N0} failed)" : string.Empty)}.");
        return new RageForge.Gta5.Models.Gta5ExportResult(files, failed);
    }

    public Task<RageForge.Gta5.Models.Gta5ExportResult> ExportAreaAsync(System.Numerics.Vector3 center, float radius, string path, IProgress<string> progress, CancellationToken ct) =>
        throw new NotSupportedException("Area export is available for the GTA V and RDR2 world views.");

    private static string FileName(IndexEntry e) => RageForge.Gta6.Export.Gta6ModelExporter.FileName(e);

    public void Dispose() => _indexCts?.Cancel();

    public bool CanExportModel(RowItem row) => row.Entry is { Tag: "dr" or "ft" } or { Kind: ResourceKind.RageObj or ResourceKind.Resource, Tag: null };

    public bool CanOpenFiles => false;

    public Task<RowItem?> OpenFilesAsync(IReadOnlyList<string> paths) =>
        throw new NotSupportedException("Opening loose files is only available for GTA V.");

    public bool ExportHasParts(RowItem row) => row.Entry is { } e && RageForge.Gta6.Export.Gta6ModelExporter.IsWardrobe(e);

    private Task<RageForge.Gta6.Export.Gta6PedKit>? _pedKit;
    private IReadOnlyList<IndexEntry>? _pedKitSource;

    private Task<RageForge.Gta6.Export.Gta6PedKit> PedKit()
    {
        lock (_modelEntriesGate)
        {
            if (_pedKit is null || !ReferenceEquals(_pedKitSource, _all))
            {
                var all = _all;
                string root = FolderPath;
                _pedKitSource = all;
                _pedKit = Task.Run(() => RageForge.Gta6.Export.Gta6PedKit.Load(root, all));
            }
            return _pedKit;
        }
    }

    public async Task<RageForge.Gta5.Models.Gta5ExportResult> ExportModelAsync(RowItem row, string outDir, RageForge.Gta5.Models.Gta5ModelExport what, IProgress<string> progress, CancellationToken ct)
    {
        if (row.Entry is not { } entry) throw new InvalidOperationException("Select a model first.");
        var catalog = await GetCatalogAsync();
        string root = FolderPath;
        if (RageForge.Gta6.Export.Gta6ModelExporter.IsWardrobe(entry))
        {
            progress.Report($"{entry.Display}: reading the wardrobes...");
            var kit = await PedKit();
            if (kit.OfWardrobe(entry) is { } character)
                return await Task.Run(() =>
                {
                    progress.Report($"{character.Name}: assembling {character.Pieces.Count} parts...");
                    var ped = kit.Assemble(character, catalog);
                    return RageForge.Gta6.Export.Gta6ModelExporter.ExportPed(ped, root, kit.Bodies(), outDir, what, progress, ct);
                }, ct);
        }
        var reference = RageForge.Gta6.Export.Gta6ModelExporter.SkeletonReference(root, _all, entry);
        return await Task.Run(() => RageForge.Gta6.Export.Gta6ModelExporter.Export(entry, root, catalog, reference, outDir, what, progress, ct, Attachments), ct);
    }

    public Task<WorldScene> LoadWorldAsync(RowItem row, IProgress<string> progress, CancellationToken ct) =>
        throw new NotSupportedException("GTA VI uses its own World view.");
}
