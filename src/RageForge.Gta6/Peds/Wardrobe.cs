/* RAGEFORGE - Wardrobe */

using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed class Wardrobe
{
    public const uint ItemStruct = 0xf795e8ba;
    public const uint ItemId = 0x65121749;
    public const uint ItemParent = 0x080eec39;
    public const uint ItemPalette = 0x5ecf9331;
    public const uint ItemTint = 0xc4d75d79;
    public const uint ItemTextureSets = 0xebacf18c;
    public const string DefaultPalette = "ped_tint_vstation_generic";
    public const int RampStart = 2;
    public const int RampLength = 54;
    private const int PaletteWidth = 64;
    private const int TextureSlots = 4;

    private sealed record Item(int Resource, uint Id, uint Parent, uint Palette, byte Tint, uint Colour);

    private readonly Dictionary<ulong, List<Item>> _byTexture;
    private readonly Dictionary<(int, uint), Item> _byId;
    private readonly Dictionary<uint, DecodedTexture> _palettes;

    private Wardrobe(Dictionary<ulong, List<Item>> byTexture, Dictionary<(int, uint), Item> byId, Dictionary<uint, DecodedTexture> palettes)
    {
        _byTexture = byTexture;
        _byId = byId;
        _palettes = palettes;
    }

    public int Items => _byId.Count;

    public int Palettes => _palettes.Count;

    public static Wardrobe Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var items = new ConcurrentBag<(Item Item, ulong[] Textures)>();
        var wardrobes = index.Where(e => e.Archive == "packs.rpf" && e.Kind == ResourceKind.Resource && e.Sub == "7a").ToList();
        Parallel.For(0, wardrobes.Count, i =>
        {
            var e = wardrobes[i];
            try
            {
                var meta = new MetaReader(e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false));
                if (!meta.Has(ItemStruct)) return;
                var r = meta.Resource;
                foreach (int o in meta.Objects(ItemStruct))
                {
                    var textures = new List<ulong>();
                    uint colour = 0;
                    foreach (var (at, _) in meta.Array(ItemStruct, o, ItemTextureSets))
                    {
                        if (colour == 0) colour = r.U32(at + 4);
                        for (int k = 0; k < TextureSlots; k++)
                            if (r.U64(at + 8 + 8 * k) is var h and not 0) textures.Add(h);
                    }
                    byte tint = meta.Struct(ItemStruct) is { } def && MetaReader.Member(def, ItemTint) is { } t ? r.Sys[o + t.Offset] : (byte)0;
                    items.Add((new Item(i, meta.U32(ItemStruct, o, ItemId) ?? 0, meta.U32(ItemStruct, o, ItemParent) ?? 0, meta.U32(ItemStruct, o, ItemPalette) ?? 0, tint, colour), [.. textures.Distinct()]));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        var byTexture = new Dictionary<ulong, List<Item>>();
        var byId = new Dictionary<(int, uint), Item>();
        foreach (var (item, textures) in items)
        {
            byId.TryAdd((item.Resource, item.Id), item);
            foreach (ulong h in textures)
            {
                if (!byTexture.TryGetValue(h, out var list)) byTexture[h] = list = [];
                list.Add(item);
            }
        }
        return new Wardrobe(byTexture, byId, LoadPalettes(index, gameRoot));
    }

    private static Dictionary<uint, DecodedTexture> LoadPalettes(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var result = new Dictionary<uint, DecodedTexture>();
        foreach (var e in index.Where(e => e.Archive == "textures.rpf" && e.Category == AssetCategory.TextureDicts))
        {
            try
            {
                var dictionary = TextureDictionary.Read(e.Load(Path.Combine(gameRoot, e.Archive)));
                foreach (var t in dictionary.Values)
                    if (t.Name.StartsWith("ped_tint", StringComparison.OrdinalIgnoreCase) && t.Width == PaletteWidth && t.Decode() is { } decoded)
                        result.TryAdd(Joaat.Hash(t.Name), decoded);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            if (result.Count > 0) break;
        }
        return result;
    }

    public uint[]? Ramp(IEnumerable<ulong> textures)
    {
        var votes = new Dictionary<Item, int>();
        foreach (ulong h in textures.Distinct())
            if (_byTexture.TryGetValue(h, out var list))
                foreach (var item in list)
                    votes[item] = votes.GetValueOrDefault(item) + 1;
        foreach (var item in votes.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(8))
            if (Resolve(item) is { } ramp) return ramp;
        return null;
    }

    private uint[]? Resolve(Item start)
    {
        var item = start;
        for (int depth = 0; depth < 16 && item is not null; depth++)
        {
            if (item.Tint is not (0 or 255))
            {
                uint palette = item.Palette != 0 ? item.Palette : Joaat.Hash(DefaultPalette);
                if (!_palettes.TryGetValue(palette, out var texture)) _palettes.TryGetValue(Joaat.Hash(DefaultPalette), out texture);
                if (texture.Rgba is null || item.Tint >= texture.Height) return null;
                var ramp = new uint[RampLength];
                for (int k = 0; k < RampLength; k++)
                    ramp[k] = BitConverter.ToUInt32(texture.Rgba, ((int)item.Tint * PaletteWidth + RampStart + k) * 4);
                return ramp;
            }
            item = item.Parent != 0 ? _byId.GetValueOrDefault((item.Resource, item.Parent)) : null;
        }
        return null;
    }
}
