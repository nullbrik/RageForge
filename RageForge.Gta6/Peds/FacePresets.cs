/* RAGEFORGE - Face Presets */

using System.Buffers.Binary;
using System.Collections.Concurrent;
using RageForge.Gta6.Carve;
using RageForge.Core.Hashing;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public readonly record struct FaceTextures(ulong Albedo, ulong Normal);

public sealed class FacePresets
{
    public const string ResourceSub = "7a";
    public const uint HashPool = 0x4a;
    public const uint TagTable = 0x101;
    public const uint PresetTable = 0xf795_e8ba;
    public const uint DrawableTag = 0x4bfd_27dd;

    private const ulong SysBase = 0x5000_0000;
    private const int DirectoryPointer = 0x38;
    private const int TagStride = 0x18;
    private const int TagWords = TagStride / 4;
    private const int RecordStride = 0xb8;
    private const ulong RefTypeMask = 0x3f_ffff;
    private const int RefIndexShift = 22;
    private const ulong PoolRef = 7;
    private const ulong RecordRef = 8;
    private const ulong TagRef = 13;
    private const int RecordLookBack = 0x40;
    public const uint BaseState = 0x44e21c90;
    public const uint AssetStruct = 0x147fdab5;
    public const uint KeyedTextures = 0xb70a22c1;
    public const uint AssetName = 0x7deba6f8;
    public const uint WrinkleMasks = 0xe12585d1;
    public const uint RegionMask = 0x85858f5e;
    public const uint ExtraMap = 0x2633887d;
    public static readonly uint[] ExtraKeys = [WrinkleMasks, RegionMask, ExtraMap];
    private const int TemplateHops = 4;

    private readonly Dictionary<uint, FaceTextures> _byDrawable;
    private readonly Dictionary<(string Body, string Ethnicity), string> _donors;
    private readonly Dictionary<ulong, (uint Key, ulong Texture)[]> _extras;

    private FacePresets(Dictionary<uint, FaceTextures> byDrawable, IEnumerable<string> names, Dictionary<ulong, (uint, ulong)[]>? extras = null)
    {
        _byDrawable = byDrawable;
        _extras = extras ?? [];
        var linked = names.Where(n => byDrawable.ContainsKey(Joaat.Hash(n)) && HeadKey(n) is not null)
            .OrderBy(n => n.StartsWith("head_", StringComparison.Ordinal) ? 0 : 1).ThenBy(n => n, StringComparer.Ordinal).ToList();
        _donors = [];
        foreach (var n in linked)
        {
            var key = HeadKey(n)!.Value;
            _donors.TryAdd(key, n);
        }
    }

    public static FacePresets Empty { get; } = new([], []);

    public (FaceTextures? Textures, string? Source) For(string headName)
    {
        if (_byDrawable.TryGetValue(Joaat.Hash(headName), out var own)) return (own, headName);
        if (HeadKey(headName) is not { } key) return (null, null);
        var donor = _donors.GetValueOrDefault(key);
        return donor is not null && _byDrawable.TryGetValue(Joaat.Hash(donor), out var borrowed) ? (borrowed, donor) : (null, null);
    }

    public static (string Body, string Ethnicity)? HeadKey(string name)
    {
        var t = name.Split('_');
        for (int i = 0; i + 2 < t.Length; i++)
            if (t[i] == "head" && t[i + 1].Length is >= 3 and <= 4 && t[i + 1][0] is 'm' or 'f' && char.IsDigit(t[i + 1][^1]))
                return (t[i + 1], char.IsDigit(t[i + 2][0]) ? "gen" : t[i + 2]);
        return null;
    }

    public int Count => _byDrawable.Count;

    public int WithExtras => _extras.Count;

    public IReadOnlyList<(uint Key, ulong Texture)> Extras(ulong albedo) => _extras.TryGetValue(albedo, out var x) ? x : [];

    public ulong Extra(ulong albedo, uint key) => Extras(albedo).FirstOrDefault(x => x.Key == key).Texture;

    public sealed record KitTextures(uint Kit, uint Template, ulong Albedo, (uint Key, ulong Texture)[] Own);

    public static List<KitTextures> ReadKits(MetaReader meta)
    {
        var result = new List<KitTextures>();
        if (meta.Struct(ModelWardrobes.ItemStruct) is null) return result;
        var r = meta.Resource;
        int asset = meta.Struct(ModelWardrobes.StateStruct) is { } sd && MetaReader.Member(sd, ModelWardrobes.StateAsset) is { } a ? a.Offset : 8;
        foreach (int o in meta.Objects(ModelWardrobes.ItemStruct))
            foreach (var (state, _) in meta.Array(ModelWardrobes.ItemStruct, o, ModelWardrobes.States))
            {
                if (r.U32(state) != BaseState) continue;
                var own = new List<(uint, ulong)>();
                foreach (var (entry, _) in meta.Map(AssetStruct, state + asset, KeyedTextures))
                    if (meta.TypedTarget(r.U64(entry + 8)) is var (item, at) && meta.Struct(item) is { } def && MetaReader.Member(def, AssetName) is { } name && r.U64(at + name.Offset) is var tex and not 0)
                        own.Add((r.U32(entry), tex));
                result.Add(new KitTextures(r.U32(o), r.U32(o + 4), r.U64(state + asset + ModelWardrobes.AssetAlbedo), [.. own]));
            }
        return result;
    }

    public static (uint Key, ulong Texture)[] Inherit(IReadOnlyList<(uint Key, ulong Texture)> own, uint template, IReadOnlyDictionary<uint, (uint Template, (uint Key, ulong Texture)[] Own)> kits)
    {
        var result = own.ToList();
        for (int hop = 0; hop < TemplateHops && kits.TryGetValue(template, out var parent); hop++)
        {
            foreach (var x in parent.Own)
                if (!result.Exists(o => o.Key == x.Key)) result.Add(x);
            template = parent.Template;
        }
        return [.. result.OrderBy(x => x.Key).ThenBy(x => x.Texture)];
    }

    public static Dictionary<ulong, (uint, ulong)[]> Resolve(IEnumerable<KitTextures> all)
    {
        var list = all.ToList();
        var kits = new Dictionary<uint, (uint, (uint, ulong)[])>();
        foreach (var k in list.Where(k => k.Own.Length > 0)) kits.TryAdd(k.Kit, (k.Template, k.Own));
        var extras = new Dictionary<ulong, (uint, ulong)[]>();
        foreach (var k in list.Where(k => k.Albedo != 0))
            if (Inherit(k.Own, k.Template, kits) is { Length: > 0 } x) extras.TryAdd(k.Albedo, x);
        return extras;
    }

    public bool TryGet(uint drawableHash, out FaceTextures textures) => _byDrawable.TryGetValue(drawableHash, out textures);

    private const int CacheVersion = 1;
    public const string CacheFile = "faces.txt";

    public static FacePresets Load(string gameRoot, IReadOnlyList<IndexEntry> index, CancellationToken ct = default) => Load(gameRoot, index, null, ct);

    public static FacePresets Load(string gameRoot, IReadOnlyList<IndexEntry> index, string? cacheDir, CancellationToken ct = default)
    {
        var candidates = index.Where(e => e.Tag is null && e.Sub == ResourceSub && e.Kind == ResourceKind.Resource).ToList();
        string? cache = cacheDir is null ? null : Path.Combine(cacheDir, CacheFile);
        if (cache is not null && Cached(cache, candidates) is { } known)
        {
            var quick = Scan(gameRoot, known, ct);
            if (quick.Found.Count > 0) return Build(index, quick);
        }
        var full = Scan(gameRoot, candidates, ct);
        if (cache is not null && full.Found.Count > 0)
        {
            try
            {
                System.IO.Directory.CreateDirectory(cacheDir!);
                File.WriteAllLines(cache, [$"v{CacheVersion}", .. full.Sources.OrderBy(e => e.Archive, StringComparer.Ordinal).ThenBy(e => e.Offset).Select(e => $"{e.Archive}\t{e.Offset}")]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return Build(index, full);
    }

    private sealed record ScanResult(ConcurrentDictionary<uint, FaceTextures> Found, ConcurrentBag<(ulong Offset, List<KitTextures> Kits)> Kits, ConcurrentBag<IndexEntry> Sources);

    private static List<IndexEntry>? Cached(string cache, List<IndexEntry> candidates)
    {
        try
        {
            if (!File.Exists(cache)) return null;
            using var lines = File.ReadLines(cache).GetEnumerator();
            if (!lines.MoveNext() || lines.Current != $"v{CacheVersion}") return null;
            var byKey = new Dictionary<(string, ulong), IndexEntry>();
            foreach (var e in candidates) byKey.TryAdd((e.Archive, e.Offset), e);
            var result = new List<IndexEntry>();
            while (lines.MoveNext())
            {
                var f = lines.Current.Split('\t');
                if (f.Length != 2 || !ulong.TryParse(f[1], out ulong offset) || !byKey.TryGetValue((f[0], offset), out var e)) return null;
                result.Add(e);
            }
            return result.Count > 0 ? result : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static ScanResult Scan(string gameRoot, IReadOnlyList<IndexEntry> entries, CancellationToken ct)
    {
        var result = new ScanResult(new(), new(), new());
        byte[] marker = BitConverter.GetBytes(KeyedTextures);
        Parallel.ForEach(entries, new ParallelOptions { CancellationToken = ct }, () => new Dictionary<string, FileStream>(StringComparer.Ordinal), (e, _, files) =>
        {
            try
            {
                if (!files.TryGetValue(e.Archive, out var fs))
                {
                    var path = Path.Combine(gameRoot, e.Archive);
                    if (!File.Exists(path)) return files;
                    files[e.Archive] = fs = RageResource.OpenShared(path);
                }
                var resource = e.Load(fs, withGfx: false);
                bool used = false;
                foreach (var (drawable, tex) in Parse(resource.Sys))
                {
                    result.Found.TryAdd(drawable, tex);
                    used = true;
                }
                if (resource.Sys.AsSpan().IndexOf(marker) >= 0 && ReadKits(new MetaReader(resource)) is { Count: > 0 } k)
                {
                    result.Kits.Add((e.Offset, k));
                    used = true;
                }
                if (used) result.Sources.Add(e);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
            }
            return files;
        }, files =>
        {
            foreach (var fs in files.Values) fs.Dispose();
        });
        return result;
    }

    private static FacePresets Build(IReadOnlyList<IndexEntry> index, ScanResult scan) =>
        new(new Dictionary<uint, FaceTextures>(scan.Found), index.Where(e => e.Tag == "dr").Select(e => e.Name).Distinct(),
            Resolve(scan.Kits.OrderBy(k => k.Offset).SelectMany(k => k.Kits)));

    public static List<(uint Drawable, FaceTextures Textures)> Parse(byte[] sys)
    {
        var result = new List<(uint, FaceTextures)>();
        if (sys.Length < DirectoryPointer + 8) return result;
        var dirs = Directory(sys);
        var pool = dirs.Find(d => d.Type == HashPool);
        var tags = dirs.Find(d => d.Type == TagTable);
        var presets = dirs.Find(d => d.Type == PresetTable);
        if (pool.Length == 0 || tags.Length == 0 || presets.Length == 0) return result;
        int tagDir = dirs.IndexOf(tags);

        for (int ent = tags.Offset; ent + TagStride <= tags.Offset + tags.Length; ent += TagStride)
        {
            if (U32(sys, ent) != DrawableTag) continue;
            ulong value = U64(sys, ent + 16);
            long poolAt = pool.Offset + (long)(value >> RefIndexShift) * 4;
            if ((value & RefTypeMask) != PoolRef || poolAt + 4 > pool.Offset + pool.Length) continue;
            uint drawable = U32(sys, (int)poolAt);
            int tagWord = (ent - tags.Offset) / 4;
            if (FindRecord(sys, dirs, presets, tagDir, tagWord) is { } tex)
                result.Add((drawable, tex));
        }
        return result;
    }

    private static FaceTextures? FindRecord(byte[] sys, List<(uint Type, int Offset, int Length)> dirs, (uint Type, int Offset, int Length) presets, int tagDir, int tagWord)
    {
        for (int q = presets.Offset; q + 16 <= presets.Offset + presets.Length; q += 8)
        {
            ulong v = U64(sys, q);
            if ((v & RefTypeMask) != TagRef || Target(dirs, v) != tagDir) continue;
            int first = (int)(v >> RefIndexShift), count = (int)(U32(sys, q + 8) & 0xffff);
            if (tagWord < first || tagWord >= first + Math.Max(count, 1) * TagWords) continue;
            for (int r = Math.Max(presets.Offset + 8, q - RecordLookBack); r < q; r += 8)
            {
                ulong rv = U64(sys, r);
                if ((rv & RefTypeMask) != RecordRef || Target(dirs, rv) is not { } rd) continue;
                var records = dirs[rd];
                int n = Math.Max(1, (int)U32(sys, r - 8));
                long at = records.Offset + (long)(rv >> RefIndexShift) * 4;
                for (int k = 0; k < n; k++, at += RecordStride)
                {
                    if (at + 0x20 > records.Offset + records.Length || at + 0x20 > sys.Length) break;
                    ulong albedo = U64(sys, (int)at + 0x10), normal = U64(sys, (int)at + 0x18);
                    if (albedo != 0) return new FaceTextures(albedo, normal);
                }
            }
        }
        return null;
    }

    private static int? Target(List<(uint Type, int Offset, int Length)> dirs, ulong reference)
    {
        int k = (int)(reference & RefTypeMask) - 1;
        return k >= 0 && k < dirs.Count ? k : null;
    }

    private static List<(uint Type, int Offset, int Length)> Directory(byte[] sys)
    {
        var dirs = new List<(uint, int, int)>();
        ulong head = U64(sys, DirectoryPointer);
        if (head >> 28 != SysBase >> 28) return dirs;
        int o = (int)(head - SysBase);
        while (o >= 0 && o + 16 <= sys.Length)
        {
            ulong p = U64(sys, o + 8);
            if (p >> 28 != SysBase >> 28) break;
            int off = (int)(p - SysBase), len = (int)U32(sys, o + 4);
            if (off < 0 || off + len > sys.Length) break;
            dirs.Add((U32(sys, o), off, len));
            o += 16;
        }
        return dirs;
    }

    private static uint U32(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));

    private static ulong U64(byte[] b, int o) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(o));
}
