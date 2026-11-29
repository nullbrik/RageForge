/* RAGEFORGE - Vehicle Paint */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed class VehiclePaint
{
    public const uint PartSet = 0xf14244fd;
    public const uint SetColours = 0x78476477;
    public const uint ColourEntries = 0x2efff0ae;
    public const uint EntryColour = 0x4f9f7603;
    public const uint ColourRecord = 0xf1379639;
    public const uint Name = 0xe6e17f14;
    public const uint Colour = 0x5bdc13e3;

    public required IReadOnlyDictionary<uint, uint> Colours { get; init; }
    public required IReadOnlyDictionary<ulong, uint[]> PartSets { get; init; }

    public static Dictionary<uint, uint> ReadLibrary(RageResource r)
    {
        var result = new Dictionary<uint, uint>();
        var meta = new MetaReader(r);
        if (!meta.Has(ColourRecord)) return result;
        foreach (int o in meta.Objects(ColourRecord))
            if (meta.U32(ColourRecord, o, Name) is { } name && meta.U32(ColourRecord, o, Colour) is { } colour)
                result.TryAdd(name, colour);
        return result;
    }

    public static Dictionary<ulong, uint[]> ReadPartSets(RageResource r)
    {
        var result = new Dictionary<ulong, uint[]>();
        var meta = new MetaReader(r);
        if (!meta.Has(PartSet)) return result;
        foreach (int o in meta.Objects(PartSet))
        {
            if (meta.U64(PartSet, o, Name) is not { } name) continue;
            var table = meta.Array(PartSet, o, SetColours).FirstOrDefault();
            if (table.Offset == 0 || table.Element.Reference == 0) continue;
            uint inner = table.Element.Reference;
            var entries = meta.Array(inner, table.Offset, ColourEntries).ToList();
            if (entries.Count != 256) continue;
            var colours = new uint[256];
            for (int k = 0; k < 256; k++)
            {
                var (at, element) = entries[k];
                colours[k] = meta.U32(element.Reference, at, EntryColour) ?? 0;
            }
            result.TryAdd(name, colours);
        }
        return result;
    }

    public static VehiclePaint Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var colours = new System.Collections.Concurrent.ConcurrentDictionary<uint, uint>();
        var sets = new System.Collections.Concurrent.ConcurrentDictionary<ulong, uint[]>();
        Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive is "packs.rpf" or "data.rpf"), e =>
        {
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                if (e.Archive == "data.rpf")
                    foreach (var (k, v) in ReadLibrary(r)) colours.TryAdd(k, v);
                else
                    foreach (var (k, v) in ReadPartSets(r)) sets.TryAdd(k, v);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return new VehiclePaint { Colours = new Dictionary<uint, uint>(colours), PartSets = new Dictionary<ulong, uint[]>(sets) };
    }
}
