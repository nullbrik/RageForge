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
    public const uint HairPresetStruct = 0x6f03dd54;
    public const uint HairSetStruct = 0xcb8380c7;
    public const uint HairRoot = 0x143a8221;
    public const uint HairTip = 0x88466a37;
    private static readonly uint[] HairSlots = [0x115ff942, 0xb308b4a8, 0xc13c74b5, 0xeda9786c];

    private sealed record Record(uint[] Bases, (uint Name, uint Value, byte Index, byte Sub)[] Colours);

    private readonly Dictionary<uint, Record> _bases;
    private readonly Dictionary<uint, Record> _presets;

    private readonly Dictionary<uint, (uint Root, uint Tip)> _hairPresets;
    private readonly Dictionary<uint, uint[]> _hairSets;

    private ClothingLibrary(Dictionary<uint, Record> bases, Dictionary<uint, Record> presets, Dictionary<uint, (uint, uint)> hairPresets, Dictionary<uint, uint[]> hairSets)
    {
        _bases = bases;
        _presets = presets;
        _hairPresets = hairPresets;
        _hairSets = hairSets;
    }

    public int HairPresets => _hairPresets.Count;

    public int Presets => _presets.Count;

    public static ClothingLibrary Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var bases = new Dictionary<uint, Record>();
        var presets = new Dictionary<uint, Record>();
        var hairPresets = new Dictionary<uint, (uint, uint)>();
        var hairSets = new Dictionary<uint, uint[]>();
        foreach (var e in index.Where(e => e.Archive == "data.rpf" && e.Kind == ResourceKind.Pso))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            bool clothing = data.AsSpan().IndexOf(BitConverter.GetBytes(Root)) >= 0, hair = data.AsSpan().IndexOf(BitConverter.GetBytes(HairPresetStruct)) >= 0;
            if (!clothing && !hair || PsoFile.Parse(data) is not { } pso) continue;
            ReadHair(pso, hairPresets, hairSets);
            if (!pso.Structs.ContainsKey(Root)) continue;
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
        return new ClothingLibrary(bases, presets, hairPresets, hairSets);
    }

    private static void ReadHair(PsoFile pso, Dictionary<uint, (uint, uint)> presets, Dictionary<uint, uint[]> sets)
    {
        if (pso.Structs.TryGetValue(HairPresetStruct, out var preset) && MetaReader.Member(preset, HairRoot) is { } root && MetaReader.Member(preset, HairTip) is { } tip)
            foreach (int o in pso.Objects(HairPresetStruct))
                presets.TryAdd(pso.U32(o), (Rgb(pso.U32(o + root.Offset)), Rgb(pso.U32(o + tip.Offset))));
        if (!pso.Structs.TryGetValue(HairSetStruct, out var set)) return;
        var slots = HairSlots.Select(h => MetaReader.Member(set, h)?.Offset).ToArray();
        if (slots.Any(s => s is null)) return;
        foreach (int o in pso.Objects(HairSetStruct))
            sets.TryAdd(pso.U32(o), [.. slots.Select(s => pso.U32(o + s!.Value))]);
    }

    public (uint Root, uint Tip)[]? HairTone(uint name)
    {
        if (!_hairPresets.TryGetValue(name, out var own)) return null;
        var set = _hairSets.GetValueOrDefault(name);
        return [.. Enumerable.Range(0, HairSlots.Length).Select(i => set is not null && _hairPresets.TryGetValue(set[i], out var p) ? p : own)];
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
