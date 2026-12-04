/* RAGEFORGE - Clothing Library */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed class ClothingLibrary
{
    public const uint Root = 0x8419ab01;
    public const uint BaseStruct = 0x6cc4c278;
    public const uint PresetStruct = 0x756aef9c;
    public const uint Occupancy = 0xb8794c89;
    public const uint Entries = 0x93c495af;
    public const uint PresetBases = 0x4a1ebc36;
    public const uint Colours = 0xfc24d9c5;
    public const uint TileTint = 0xf574261b;
    public const int SubMaterials = 8;

    private sealed record Record(uint[] Bases, (uint Name, uint Value, byte Index, byte Sub)[] Colours);

    private readonly Dictionary<uint, Record> _bases;
    private readonly Dictionary<uint, Record> _presets;

    private ClothingLibrary(Dictionary<uint, Record> bases, Dictionary<uint, Record> presets)
    {
        _bases = bases;
        _presets = presets;
    }

    public int Presets => _presets.Count;

    public static ClothingLibrary Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var bases = new Dictionary<uint, Record>();
        var presets = new Dictionary<uint, Record>();
        foreach (var e in index.Where(e => e.Archive == "data.rpf" && e.Kind == ResourceKind.Pso))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            if (data.AsSpan().IndexOf(BitConverter.GetBytes(Root)) < 0 || PsoFile.Parse(data) is not { } pso || !pso.Structs.ContainsKey(Root)) continue;
            foreach (var bucket in pso.Structs.Values)
            {
                if (MetaReader.Member(bucket, Occupancy) is not { } occupancy || MetaReader.Member(bucket, Entries) is not { } entries) continue;
                if (!pso.Structs.TryGetValue(bucket.Name - 1, out var entry) || MetaReader.Member(entry, 0x063fa3f2) is not { } item) continue;
                var target = item.Reference == PresetStruct ? presets : item.Reference == BaseStruct ? bases : null;
                if (target is null || !pso.Structs.TryGetValue(item.Reference, out var def)) continue;
                int slots = Math.Max(1, (bucket.Size - entries.Offset) / entry.Size);
                foreach (int o in pso.Objects(bucket.Name))
                    for (int k = 0; k < slots; k++)
                    {
                        if (pso.Data[o + occupancy.Offset + k] == 0) continue;
                        int at = o + entries.Offset + k * entry.Size;
                        target.TryAdd(pso.U32(at), Read(pso, def, at + item.Offset));
                    }
            }
        }
        return new ClothingLibrary(bases, presets);
    }

    private static Record Read(PsoFile pso, SchemaStruct def, int at)
    {
        var bases = new uint[SubMaterials];
        if (MetaReader.Member(def, PresetBases) is { } b)
            for (int k = 0; k < SubMaterials; k++) bases[k] = pso.U32(at + b.Offset + 4 * k);
        var colours = new List<(uint, uint, byte, byte)>();
        if (MetaReader.Member(def, Colours) is { } c)
        {
            int count = (int)pso.U32(at + c.Offset);
            if (count is > 0 and < 4096 && pso.Resolve(pso.U64(at + c.Offset + 8)) is { } list)
                for (int k = 0; k < count; k++)
                {
                    int p = list + 12 * k;
                    colours.Add((pso.U32(p), pso.U32(p + 4), pso.Data[p + 8], pso.Data[p + 9]));
                }
        }
        return new Record(bases, [.. colours]);
    }

    public bool Has(uint preset) => _presets.ContainsKey(preset);

    public uint? Colour(uint preset, int sub)
    {
        if (!_presets.TryGetValue(preset, out var p)) return null;
        foreach (var c in p.Colours)
            if (c.Name == TileTint && c.Index == 0 && c.Sub == sub) return Rgb(c.Value);
        if (sub < p.Bases.Length && _bases.TryGetValue(p.Bases[sub], out var b))
        {
            foreach (var c in b.Colours)
                if (c.Name == TileTint && c.Index == 0) return Rgb(c.Value);
        }
        return null;
    }

    public uint?[] ColoursOf(uint preset) => [.. Enumerable.Range(0, SubMaterials).Select(s => Colour(preset, s))];

    private static uint Rgb(uint abgr) => abgr & 0x00ff_ffff;
}
