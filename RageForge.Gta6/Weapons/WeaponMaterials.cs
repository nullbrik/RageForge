/* RAGEFORGE - Weapon Materials */

using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Weapons;

public readonly record struct WeaponAbrasion(float Threshold, float Range, uint Colour, float Metallic, float Roughness, float Height, float VariationBlend)
{
    public float Mask(float specularBlue)
    {
        float lo = Threshold - Range, hi = Threshold + Range;
        if (hi - lo < 1e-6f) return specularBlue >= hi ? 1 : 0;
        float t = Math.Clamp((specularBlue - lo) / (hi - lo), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

public sealed record WeaponMaterialBlock(uint Preset, IReadOnlyList<uint> Bases, IReadOnlyList<uint?> Colours, IReadOnlyList<WeaponAbrasion> Abrasion);

public sealed class WeaponMaterials
{
    public const uint Root = 0x8419ab01;
    public const uint BaseStruct = 0x6cc4c278;
    public const uint PresetStruct = 0x756aef9c;
    public const uint DefaultsRoot = 0xe5f515b3;
    public const uint Occupancy = 0xb8794c89;
    public const uint Entries = 0x93c495af;
    public const uint MapValue = 0x063fa3f2;
    public const uint PresetBases = 0x4a1ebc36;
    public const uint Colours = 0xfc24d9c5;
    public const uint Floats = 0x1652fce8;
    public const uint TileTint = 0xf574261b;
    public const int SubMaterials = 8;
    public static readonly uint AbrasionThreshold = 0x42a9cc0c;
    public static readonly uint AbrasionRange = 0x444977ac;
    public static readonly uint AbrasionColour = 0x6fdc43f9;
    public static readonly uint AbrasionMetallic = 0x0e555ef5;
    public static readonly uint AbrasionRoughness = 0x83472381;
    public static readonly uint AbrasionHeight = 0xc6646f71;
    public static readonly uint AbrasionVariation = 0x28b58568;
    public const float DefaultHeight = 126f / 255f;

    private sealed record Param(uint Name, uint Value, byte Index, byte Sub);

    private sealed record Record(uint[] Bases, Param[] Colours, Param[] Floats);

    private readonly Dictionary<uint, Record> _presets = [];
    private readonly Dictionary<uint, Record> _bases = [];
    private readonly Dictionary<uint, uint> _defaultFloats = [];
    private readonly Dictionary<uint, uint> _defaultColours = [];

    public int Presets => _presets.Count;

    public bool Has(uint preset) => _presets.ContainsKey(preset);

    private static Record Read(PsoFile pso, SchemaStruct def, int at)
    {
        var bases = new uint[SubMaterials];
        if (MetaReader.Member(def, PresetBases) is { } b)
            for (int k = 0; k < SubMaterials; k++) bases[k] = pso.U32(at + b.Offset + 4 * k);
        Param[] List(uint member)
        {
            if (MetaReader.Member(def, member) is not { } c) return [];
            int count = (int)pso.U32(at + c.Offset);
            if (count is <= 0 or >= 4096 || pso.Resolve(pso.U64(at + c.Offset + 8)) is not { } list) return [];
            var values = new Param[count];
            for (int k = 0; k < count; k++)
            {
                int p = list + 12 * k;
                values[k] = new Param(pso.U32(p), pso.U32(p + 4), pso.Data[p + 8], pso.Data[p + 9]);
            }
            return values;
        }
        return new Record(bases, List(Colours), List(Floats));
    }

    private static void ReadMap(PsoFile pso, SchemaStruct root, int o, uint member, Dictionary<uint, uint> into)
    {
        if (MetaReader.Member(root, member) is not { } map) return;
        int at = o + map.Offset;
        int buckets = (int)pso.U32(at);
        ulong reference = pso.U64(at + 8);
        int block = (int)(reference & 0xfff) - 1;
        if (buckets is <= 0 or > 4096 || block < 0 || block >= pso.Blocks.Count || pso.Resolve(reference) is not { } first) return;
        if (!pso.Structs.TryGetValue(pso.Blocks[block].Hash, out var bucket) || MetaReader.Member(bucket, Occupancy) is not { } occupancy || MetaReader.Member(bucket, Entries) is not { } entries) return;
        if (!pso.Structs.TryGetValue(bucket.Name - 1, out var entry) || MetaReader.Member(entry, MapValue) is not { } item) return;
        int slots = Math.Max(1, (bucket.Size - entries.Offset) / entry.Size);
        for (int b = 0; b < buckets; b++)
            for (int k = 0; k < slots; k++)
            {
                int head = first + b * bucket.Size;
                if (head + bucket.Size > pso.Data.Length || pso.Data[head + occupancy.Offset + k] == 0) continue;
                int e = head + entries.Offset + k * entry.Size;
                into.TryAdd(pso.U32(e), pso.U32(e + item.Offset));
            }
    }

    public static WeaponMaterials Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var result = new WeaponMaterials();
        byte[] rootMarker = BitConverter.GetBytes(Root), defaultsMarker = BitConverter.GetBytes(DefaultsRoot);
        foreach (var e in index.Where(e => e.Archive == "data.rpf" && e.Kind == ResourceKind.Pso))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            bool library = data.AsSpan().IndexOf(rootMarker) >= 0, defaults = data.Length < 1 << 16 && data.AsSpan().IndexOf(defaultsMarker) >= 0;
            if (!library && !defaults || PsoFile.Parse(data) is not { } pso) continue;
            if (pso.Structs.TryGetValue(DefaultsRoot, out var droot))
                foreach (int o in pso.Objects(DefaultsRoot))
                {
                    ReadMap(pso, droot, o, Floats, result._defaultFloats);
                    ReadMap(pso, droot, o, Colours, result._defaultColours);
                }
            if (!pso.Structs.ContainsKey(Root)) continue;
            foreach (var bucket in pso.Structs.Values)
            {
                if (MetaReader.Member(bucket, Occupancy) is not { } occupancy || MetaReader.Member(bucket, Entries) is not { } entries) continue;
                if (!pso.Structs.TryGetValue(bucket.Name - 1, out var entry) || MetaReader.Member(entry, MapValue) is not { } item) continue;
                var target = item.Reference switch { PresetStruct => result._presets, BaseStruct => result._bases, _ => null };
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
        return result;
    }

    private uint? Find(Record preset, int sub, Func<Record, Param[]> list, uint name, Dictionary<uint, uint> defaults)
    {
        foreach (var p in list(preset))
            if (p.Name == name && p.Index is 0 or 255 && p.Sub == sub) return p.Value;
        foreach (var p in list(preset))
            if (p.Name == name && p.Index is 0 or 255 && p.Sub == 255) return p.Value;
        if (sub < preset.Bases.Length && _bases.TryGetValue(preset.Bases[sub], out var b))
            foreach (var p in list(b))
                if (p.Name == name && p.Index is 0 or 255) return p.Value;
        return defaults.TryGetValue(name, out var d) ? d : null;
    }

    private float F(Record r, int sub, uint name, float fallback) =>
        Find(r, sub, x => x.Floats, name, _defaultFloats) is { } v ? BitConverter.UInt32BitsToSingle(v) : fallback;

    private static uint Rgb(uint stored) => stored & 0x00ff_ffff;

    public WeaponAbrasion? Abrasion(uint preset, int sub)
    {
        if (!_presets.TryGetValue(preset, out var r)) return null;
        return new WeaponAbrasion(F(r, sub, AbrasionThreshold, 0), F(r, sub, AbrasionRange, 0),
            Find(r, sub, x => x.Colours, AbrasionColour, _defaultColours) is { } c ? Rgb(c) : 0,
            F(r, sub, AbrasionMetallic, 0), F(r, sub, AbrasionRoughness, 0), F(r, sub, AbrasionHeight, DefaultHeight), F(r, sub, AbrasionVariation, 0));
    }

    public WeaponMaterialBlock? Block(uint preset)
    {
        if (!_presets.TryGetValue(preset, out var r)) return null;
        var colours = new uint?[SubMaterials];
        var abrasion = new WeaponAbrasion[SubMaterials];
        for (int s = 0; s < SubMaterials; s++)
        {
            colours[s] = Find(r, s, x => x.Colours, TileTint, []) is { } c ? Rgb(c) : null;
            abrasion[s] = Abrasion(preset, s)!.Value;
        }
        return new WeaponMaterialBlock(preset, r.Bases, colours, abrasion);
    }

    public static uint NameHash(string name) => Joaat.Hash(name);
}
