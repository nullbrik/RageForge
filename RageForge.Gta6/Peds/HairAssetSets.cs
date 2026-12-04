/* RAGEFORGE - Hair Asset Sets */

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public readonly record struct HairSets(uint Colour, uint Parameter);

public sealed class HairAssetSets
{
    public const uint RecordStruct = 0x20e0f6ed;
    public const uint RecordGuid = 0x9a7b6e6d;
    public const uint RecordType = 0x2d4958cf;
    public const uint RecordProperties = 0xe6657b17;
    public const uint PropertyKey = 0x6098a50e;
    public const uint PropertyValues = 0x063fa3f2;
    public const uint ColourSetProperty = 960033653;
    public const uint ParameterSetProperty = 2259149558;
    public const int HairType = 30;
    private const int CacheVersion = 1;

    private readonly Dictionary<ulong, HairSets> _sets;

    private HairAssetSets(Dictionary<ulong, HairSets> sets) => _sets = sets;

    public int Count => _sets.Count;

    public HairSets? Of(ulong asset) => _sets.TryGetValue(asset, out var s) ? s : null;

    public static HairAssetSets Load(string root, IReadOnlyList<IndexEntry> index, string cacheDir)
    {
        string cache = Path.Combine(cacheDir, "hair_asset_sets.txt");
        if (File.Exists(cache) && File.ReadLines(cache).FirstOrDefault() == $"v{CacheVersion}")
        {
            var cached = new Dictionary<ulong, HairSets>();
            foreach (var line in File.ReadLines(cache).Skip(1))
                if (line.Split('\t') is [var guid, var colour, var parameter])
                    cached[ulong.Parse(guid, NumberStyles.HexNumber, CultureInfo.InvariantCulture)] = new HairSets(uint.Parse(colour, NumberStyles.HexNumber, CultureInfo.InvariantCulture), uint.Parse(parameter, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            return new HairAssetSets(cached);
        }
        var found = new ConcurrentDictionary<ulong, HairSets>();
        var marker = BitConverter.GetBytes(RecordStruct);
        Parallel.ForEach(index.Where(e => e.Archive == HairStrandTables.Archive && e.Kind == ResourceKind.Pso), new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { return; }
            if (data.AsSpan().IndexOf(marker) < 0 || PsoFile.Parse(data) is not { } pso || !pso.Structs.ContainsKey(RecordStruct)) return;
            var json = new MetaJson(pso);
            foreach (uint block in pso.Blocks.Select(b => b.Hash).Distinct())
                foreach (var node in json.All(block))
                    Collect(node, found);
        });
        var sets = new Dictionary<ulong, HairSets>(found);
        Directory.CreateDirectory(cacheDir);
        File.WriteAllLines(cache, [$"v{CacheVersion}", .. sets.Select(s => $"{s.Key:x16}\t{s.Value.Colour:x8}\t{s.Value.Parameter:x8}")]);
        return new HairAssetSets(sets);
    }

    private static void Collect(JsonNode? node, ConcurrentDictionary<ulong, HairSets> found)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array) Collect(item, found);
            return;
        }
        if (node is not JsonObject obj) return;
        if (obj["_struct"]?.GetValue<string>() == MetaJson.Hex(RecordStruct))
        {
            Record(obj, found);
            return;
        }
        foreach (var (_, child) in obj) Collect(child, found);
    }

    private static void Record(JsonObject record, ConcurrentDictionary<ulong, HairSets> found)
    {
        if (MetaJson.Integer(record[FieldNames.Of(RecordType)]) != HairType || MetaJson.U64Of(record[FieldNames.Of(RecordGuid)]) is not { } guid || guid == 0) return;
        uint colour = 0, parameter = 0;
        foreach (var property in MetaJson.Items(record[FieldNames.Of(RecordProperties)]))
        {
            if (property is not JsonObject p) continue;
            uint key = MetaJson.U(p[FieldNames.Of(PropertyKey)]) ?? 0;
            uint first = MetaJson.Items(p[FieldNames.Of(PropertyValues)]).Select(MetaJson.U).FirstOrDefault(v => v is not null) ?? 0;
            if (key == ColourSetProperty) colour = first;
            else if (key == ParameterSetProperty) parameter = first;
        }
        if (colour != 0 || parameter != 0) found.TryAdd(guid, new HairSets(colour, parameter));
    }
}
