/* RAGEFORGE - CLI Entry Point */

using RageForge.Gta6.Rpf9;
using RageForge.Gta6.Ttpf;
using RageForge.Core.Imaging;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;

if (Environment.GetEnvironmentVariable("RAGEFORGE_TRACE") is { Length: > 0 })
    RageForge.Gta6.Peds.PedAssembler.Trace = Console.Error.WriteLine;

if (OperatingSystem.IsWindows() && args is [GameExecutable.HostArgument, var cipherExe])
    return GameCipherHost.Run(cipherExe);

if (args is ["cutscene", var cutRoot, var cutScene, var cutOut])
    return WorldDataCommands.Cutscene(cutRoot, cutScene, cutOut);

if (args is ["anim", var animRoot, var animDictionary, var animOut])
    return WorldDataCommands.Animations(animRoot, animDictionary, animOut);

if (args is ["roads", var roadsRoot, var roadsOut])
    return WorldDataCommands.Roads(roadsRoot, roadsOut);

if (args is ["heightmap", var heightRoot, var heightOut])
    return WorldDataCommands.HeightMap(heightRoot, heightOut);

if (EnvironmentCommands.Run(args) is { } environmentResult)
    return environmentResult;

if (GeometryCommands.Run(args) is { } geometryResult)
    return geometryResult;

if (WorldLayerCommands.Run(args) is { } worldLayerResult)
    return worldLayerResult;

if (args is ["toc-match", var matchRoot])
    return TocCommand.Match(matchRoot);

if (args is ["toc", var tocRoot, var tocArchive, ..])
    return TocCommand.Run(tocRoot, tocArchive, args.Contains("--read"));

if (MetaCommands.Run(args) is { } metaResult)
    return metaResult;

if (TextCommands.Run(args) is { } textResult)
    return textResult;

if (MediaCommands.Run(args) is { } mediaResult)
    return mediaResult;

if (NamesCommands.Run(args) is { } namesResult)
    return namesResult;

if (TextureCommands.Run(args) is { } textureResult)
    return textureResult;

if (ShaderDbCommands.Run(args) is { } shaderDbResult)
    return shaderDbResult;

if (PedCommands.Run(args) is { } pedResult)
    return pedResult;
if (HairCommands.Run(args) is { } hairResult)
    return hairResult;
if (AnimCommands.Run(args) is { } animResult)
    return animResult;

if (StoryCommands.Run(args) is { } storyResult)
    return storyResult;

if (AudioCommands.Run(args) is { } audioResult)
    return audioResult;

if (Gta5Commands.Run(args) is { } gta5Result)
    return gta5Result;

if (Rdr2Commands.Run(args) is { } rdr2Result)
    return rdr2Result;

if (UserCommands.Run(args) is { } userResult)
    return userResult;

if (Gta6ExportCommands.Run(args) is { } exportResult)
    return exportResult;
if (VehicleCommands.Run(args) is { } vehicleResult)
    return vehicleResult;
if (PhysicsCommands.Run(args) is { } physicsResult)
    return physicsResult;

if (args is ["index", var gameRoot])
{
    if (!Directory.Exists(gameRoot)) { Console.Error.WriteLine($"Folder not found: {gameRoot}"); return 1; }
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var progress = new SyncProgress(s => Console.Error.Write($"\r{s,-90}"));
    TocCipher.Use(gameRoot);
    var all = GameIndexer.IndexGame(gameRoot, GameIndexer.DefaultIndexDir, progress, default, TocCipher.Current);
    Console.Error.WriteLine();
    Console.Error.WriteLine(TocCipher.Current is null ? $"tables of contents not read: {TocCipher.Reason}" : $"{all.Count(e => e.Toc is not null):N0} entries come from the tables of contents");
    Console.Error.WriteLine();
    foreach (var g in all.GroupBy(e => e.Category).OrderBy(g => g.Key))
        Console.WriteLine($"  {Categorizer.Label(g.Key),-20} {g.Count(),9:N0}");
    Console.WriteLine($"{all.Count:N0} entries in {sw.Elapsed.TotalMinutes:F1} min");
    return 0;
}

if (args is ["list", var lRoot, ..])
{
    var all = GameIndexer.LoadCached(lRoot, GameIndexer.DefaultIndexDir);
    IEnumerable<IndexEntry> rows = all;
    if (args.Length >= 3 && Enum.TryParse<AssetCategory>(args[2], true, out var lCat))
        rows = rows.Where(e => e.Category == lCat);
    int take = args.Length >= 4 && int.TryParse(args[3], out var lt) ? lt : 50;
    foreach (var e in rows.Take(take))
        Console.WriteLine($"{e.Display,-50} {Categorizer.Label(e.Category),-18} {e.Archive}");
    return 0;
}

if (args is ["materials", var mRoot, var mName])
{
    var all = GameIndexer.LoadCached(mRoot, GameIndexer.DefaultIndexDir);
    var hit = all.FirstOrDefault(e => e.Name.Equals(mName, StringComparison.OrdinalIgnoreCase) && Categorizer.IsModel(e.Category));
    if (hit is null) { Console.Error.WriteLine($"'{mName}' not in the index."); return 1; }
    var catalog = TextureCatalog.Build(mRoot);
    var res = hit.Load(Path.Combine(mRoot, hit.Archive), withGfx: true);
    foreach (var line in Materials.Describe(res, catalog))
        Console.WriteLine(line);
    return 0;
}

if (args is ["shaders", var sArchive, ..])
{
    var sEntry = Rpf9Carver.ScanArchive(sArchive, null).FirstOrDefault(e => e.Kind == ResourceKind.Shader);
    if (sEntry is null) { Console.Error.WriteLine("No PS09 pipeline cache found."); return 1; }
    var cache = RageForge.Gta6.Shaders.Ps09Cache.Parse(RageResource.ReadAll(sArchive, sEntry));
    if (cache is null) { Console.Error.WriteLine("Invalid PS09 cache."); return 1; }
    if (args.Length >= 3 && int.TryParse(args[2], out var si) && si >= 0 && si < cache.Shaders.Count)
    {
        var sh = cache.Shaders[si];
        Console.WriteLine(args is [_, _, _, "--hlsl"]
            ? RageForge.Gta6.Shaders.Rdna2Disassembler.PseudoHlsl(sh, cache.Code(sh))
            : RageForge.Gta6.Shaders.Rdna2Disassembler.Listing(sh, cache.Code(sh)));
        return 0;
    }
    if (args is [_, _, "--coverage"])
    {
        var unknown = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        long total = 0;
        Parallel.ForEach(cache.Shaders, sh =>
        {
            var insns = RageForge.Gta6.Shaders.Rdna2Disassembler.Decode(RageForge.Gta6.Shaders.Rdna2Disassembler.SkipPrologue(cache.Code(sh)));
            Interlocked.Add(ref total, insns.Count);
            foreach (var i in insns.Where(i => i.Mnemonic.Contains("_op") || i.Mnemonic.Contains("_sop") || i.Mnemonic.Contains("_vop") || i.Mnemonic == ".word"))
                unknown.AddOrUpdate($"{i.Encoding} {i.Mnemonic}", 1, (_, c) => c + 1);
        });
        long bad = unknown.Values.Sum();
        Console.WriteLine($"{total:N0} instructions, {bad:N0} unresolved ({100.0 * bad / Math.Max(1, total):F3}%)");
        foreach (var kv in unknown.OrderByDescending(k => k.Value).Take(30))
            Console.WriteLine($"  {kv.Value,9:N0}  {kv.Key}");
        return 0;
    }
    Console.WriteLine($"id {cache.Id}  driver {cache.Driver}  graphics PSOs {cache.GraphicsPsos:N0}  compute PSOs {cache.ComputePsos:N0}  code base 0x{cache.CodeBase:x}");
    foreach (var g in cache.Shaders.GroupBy(s => s.Stage).OrderBy(g => g.Key))
        Console.WriteLine($"  {g.Key,-12} {g.Count(),7:N0}");
    Console.WriteLine($"{cache.Shaders.Count:N0} shaders");
    return 0;
}

if (args is ["ttpf", "list", var storePath])
{
    if (!File.Exists(storePath))
    {
        Console.Error.WriteLine($"File not found: {storePath}");
        return 1;
    }

    var store = TtpfStore.Open(storePath);
    Console.WriteLine($"TTPF store: {Path.GetFileName(storePath)}  ({store.Textures.Count} textures)");
    foreach (var t in store.Textures)
    {
        var flag = t.Decodable ? " " : "!";
        Console.WriteLine($"  {flag} {t.HashHex}  {t.Width,5}x{t.Height,-5} {t.FormatName,-16} mips={t.Mips} tile={t.TileMode} size={t.Size}");
    }
    return 0;
}

if (args is ["info", var path])
{
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"File not found: {path}");
        return 1;
    }

    var buffer = new byte[Rpf9Header.Size];
    using (var fs = File.OpenRead(path))
    {
        int read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (read < Rpf9Header.Size)
        {
            Console.Error.WriteLine("File too small to contain an RPF9 header.");
            return 1;
        }
    }

    Rpf9Header h;
    try
    {
        h = Rpf9Header.Read(buffer);
    }
    catch (InvalidDataException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }

    Console.WriteLine($"RPF9 archive: {Path.GetFileName(path)}");
    Console.WriteLine($"  count       : {h.Count}");
    Console.WriteLine($"  shape       : {(h.Shape == 2 ? "hierarchical" : "flat")} (flags byte0=0x{h.Shape:x2})");
    Console.WriteLine($"  key_id      : {h.KeyId:x8}");
    Console.WriteLine($"  toc_end     : {h.TocEnd}");
    Console.WriteLine($"  toc_field_b : {h.TocFieldB}");
    Console.WriteLine($"  names_size  : {h.NamesSize} (decompressed)");
    Console.WriteLine($"  tail_size   : {h.TailSize}");
    Console.WriteLine($"  toc_hash    : {h.TocHashHex}");
    Console.WriteLine($"  layout ok   : {h.ConstantsMatch}");
    Console.WriteLine("  toc         : encrypted, not decrypted by RageForge (entries are located by scanning; paths and file names from the table of contents are unavailable, displayed names come from resource data or are generated)");
    return 0;
}

UserCommands.PrintUsage();
VehicleCommands.PrintUsage();
PhysicsCommands.PrintUsage();
Console.WriteLine();
Gta6ExportCommands.PrintUsage();
Console.WriteLine();
WorldLayerCommands.PrintUsage();
Console.WriteLine();
EnvironmentCommands.PrintUsage();
Console.WriteLine();
TextCommands.PrintUsage();
Console.WriteLine();
MediaCommands.PrintUsage();
Console.WriteLine();
NamesCommands.PrintUsage();
Console.WriteLine();
TextureCommands.PrintUsage();
Console.WriteLine();
ShaderDbCommands.PrintUsage();
Console.WriteLine();
PedCommands.PrintUsage();
HairCommands.PrintUsage();
AnimCommands.PrintUsage();
StoryCommands.PrintUsage();
Console.WriteLine();
AudioCommands.PrintUsage();
Console.WriteLine();
MetaCommands.PrintUsage();
Console.WriteLine();
Gta5Commands.PrintUsage();
Console.WriteLine();
Rdr2Commands.PrintUsage();
return args.Length == 0 ? 0 : 1;

sealed class SyncProgress(Action<string> report) : IProgress<string>
{
    private readonly object _gate = new();

    public void Report(string value)
    {
        lock (_gate)
            report(value);
    }
}
