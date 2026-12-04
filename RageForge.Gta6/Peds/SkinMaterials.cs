/* RAGEFORGE - Skin Materials */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed class SkinMaterials
{
    public const uint MaterialStruct = 0x28689f25;
    public const uint Guid = 0x9a7b6e6d;
    public const uint Textures = 0x53760af2;
    public const uint SpecKey = 0x179eb44a;
    public const uint Spec2Key = 0x4cf41ef4;
    private const uint Occupancy = 0xb8794c89;
    private const uint Entries = 0x93c495af;
    private const uint EntryItem = 0x063fa3f2;
    private const uint TextureKey = 0x6098a50e;
    private const uint TextureItem = 0x063fa3f2;

    private readonly Dictionary<ulong, (ulong Spec, ulong Spec2)> _materials;

    private SkinMaterials(Dictionary<ulong, (ulong, ulong)> materials) => _materials = materials;

    public int Count => _materials.Count;

    public (ulong Spec, ulong Spec2)? Of(ulong material) => _materials.TryGetValue(material, out var s) ? s : null;

    public static SkinMaterials Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var materials = new Dictionary<ulong, (ulong, ulong)>();
        foreach (var e in index.Where(e => e.Archive == "packs.rpf" && e.Kind == ResourceKind.Pso))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            if (data.AsSpan().IndexOf(BitConverter.GetBytes(MaterialStruct)) < 0 || PsoFile.Parse(data) is not { } pso || !pso.Structs.TryGetValue(MaterialStruct, out var record)) continue;
            if (MetaReader.Member(record, Guid) is not { } guid || MetaReader.Member(record, Textures) is not { } textures) continue;
            foreach (var bucket in pso.Structs.Values)
            {
                if (MetaReader.Member(bucket, Occupancy) is not { } occupancy || MetaReader.Member(bucket, Entries) is not { } entries) continue;
                if (!pso.Structs.TryGetValue(bucket.Name - 1, out var entry) || MetaReader.Member(entry, EntryItem) is not { Reference: MaterialStruct } item) continue;
                int slots = Math.Max(1, (bucket.Size - entries.Offset) / entry.Size);
                foreach (int o in pso.Objects(bucket.Name))
                    for (int k = 0; k < slots; k++)
                    {
                        if (pso.Data[o + occupancy.Offset + k] == 0) continue;
                        int at = o + entries.Offset + k * entry.Size + item.Offset;
                        ulong id = pso.U64(at + guid.Offset);
                        var pair = Read(pso, at + textures.Offset);
                        if (id != 0 && (pair.Item1 != 0 || pair.Item2 != 0)) materials.TryAdd(id, pair);
                    }
            }
        }
        return new SkinMaterials(materials);
    }

    private static (ulong, ulong) Read(PsoFile pso, int map)
    {
        int count = pso.U16(map + 16);
        if (count is <= 0 or > 256 || pso.Resolve(pso.U64(map + 8)) is not { } list) return (0, 0);
        ulong spec = 0, spec2 = 0;
        for (int i = 0; i < count; i++)
        {
            int at = list + 16 * i;
            uint key = pso.U32(at);
            if (key == SpecKey) spec = pso.U64(at + 8);
            else if (key == Spec2Key) spec2 = pso.U64(at + 8);
        }
        return (spec, spec2);
    }
}
