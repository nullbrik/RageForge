/* RAGEFORGE - Part Skins */

using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed record PartSkinPreset(uint Name, string? Own, uint Slot, ulong Albedo, ulong Normal, ulong Guid, byte[] Tint, uint Palette, uint[] Drawables)
{
    public bool Untinted => Palette == 0 || Tint.All(t => t == 255) || Tint.All(t => t == 0);
}

public sealed record PartSkinSet(string[] Roots, PartSkinPreset[] Presets);

public sealed record PartSkinChoice(ulong Albedo, ulong Normal, uint Preset, byte[] Tint, uint Palette, string SlotSource, int Count, int Index, int Usable, bool Tinted);

public sealed class PartSkins
{
    public const uint ItemStruct = 0xf795e8ba;
    public const uint ItemName = 0x65121749;
    public const uint SlotMember = 0xb53667be;
    public const uint PaletteMember = 0x5ecf9331;
    public const uint TintMember = 0xc4d75d79;
    public const uint StatesMember = 0xebacf18c;
    public const uint StateName = 0x3eaddcd7;
    public const uint StateAsset = 0xe7cb9e1b;
    public const uint BaseState = 0x44e21c90;
    public const uint DrawableTag = 0x1c114e61;
    public const uint BodySlot = 0xac82ad6b;
    public const string PalettePrefix = "animal_tint";
    private const int AssetGuid = 0;
    private const int AssetAlbedo = 8;
    private const int AssetNormal = 16;

    private readonly Dictionary<uint, DecodedTexture> _palettes;

    private PartSkins(List<PartSkinSet> sets, Dictionary<uint, DecodedTexture> palettes)
    {
        Sets = sets;
        _palettes = palettes;
    }

    public IReadOnlyList<PartSkinSet> Sets { get; }

    public int Palettes => _palettes.Count;

    public static bool IsAnimal(string name) => name.Length > 4 && name.StartsWith("cr", StringComparison.Ordinal) && char.IsAsciiLetterLower(name[2]) && name[3] == '_';

    public static string? AnimalRoot(string name)
    {
        if (!IsAnimal(name)) return null;
        var tokens = name.Split('_');
        int at = 0;
        for (int i = 0; i < tokens.Length; i++)
        {
            bool numbered = i + 1 < tokens.Length && tokens[i + 1].Length == 2 && tokens[i + 1].All(char.IsAsciiDigit);
            if (tokens[i] is "m" or "f" && numbered && i > 0) return name[..(at + tokens[i].Length + 3)];
            at += tokens[i].Length + 1;
        }
        return null;
    }

    public static PartSkins Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var names = new Dictionary<uint, string>();
        foreach (var e in index.Where(e => e.Tag == "dr" && IsAnimal(e.Name)))
            names.TryAdd(Joaat.Hash(e.Name.ToLowerInvariant()), e.Name.ToLowerInvariant());
        var found = new ConcurrentBag<(ulong Offset, PartSkinSet Set)>();
        var metas = index.Where(e => e.Archive == "packs.rpf" && e.Kind == ResourceKind.Resource && e.Sub == "7a").ToList();
        string path = Path.Combine(root, "packs.rpf");
        if (File.Exists(path))
            Parallel.ForEach(metas, () => RageResource.OpenShared(path), (e, _, fs) =>
            {
                try
                {
                    var meta = new MetaReader(e.Load(fs, withGfx: false));
                    if (meta.Has(ItemStruct) && Read(meta, names) is { Count: > 0 } presets)
                    {
                        var roots = presets.SelectMany(p => (p.Own is null ? [] : new[] { p.Own }).Concat(p.Drawables.Select(d => names.GetValueOrDefault(d)).OfType<string>()))
                            .Select(AnimalRoot).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                        if (roots.Length > 0) found.Add((e.Offset, new PartSkinSet(roots, [.. presets])));
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
                {
                }
                return fs;
            }, fs => fs.Dispose());
        return new PartSkins([.. found.OrderBy(f => f.Offset).Select(f => f.Set)], LoadPalettes(root, index));
    }

    public static List<PartSkinPreset> Read(MetaReader meta, IReadOnlyDictionary<uint, string> names)
    {
        var result = new List<PartSkinPreset>();
        var r = meta.Resource;
        if (meta.Struct(ItemStruct) is not { } def) return result;
        int Off(SchemaStruct s, uint member, int fallback) => MetaReader.Member(s, member)?.Offset ?? fallback;
        int nameAt = Off(def, ItemName, 0), slotAt = Off(def, SlotMember, -1), paletteAt = Off(def, PaletteMember, -1), tintAt = Off(def, TintMember, -1);
        var stateDef = meta.Struct(0x37e52277);
        int stateNameAt = stateDef is null ? 0 : Off(stateDef, StateName, 0), assetAt = stateDef is null ? 8 : Off(stateDef, StateAsset, 8);
        foreach (int o in meta.Objects(ItemStruct))
        {
            int? state = null;
            foreach (var (s, _) in meta.Array(ItemStruct, o, StatesMember))
                if (r.U32(s + stateNameAt) == BaseState)
                {
                    state = s;
                    break;
                }
            if (state is not { } st) continue;
            int asset = st + assetAt;
            ulong albedo = r.U64(asset + AssetAlbedo);
            if (albedo == 0) continue;
            uint name = r.U32(o + nameAt);
            var drawables = new List<uint>();
            foreach (var (entry, entryDef) in meta.Map(ItemStruct, o, ModelWardrobes.Tags))
                if (r.U32(entry + Off(entryDef, ModelWardrobes.TagKey, 0)) == DrawableTag)
                    drawables.AddRange(meta.U32Array(entryDef, entry, ModelWardrobes.TagValues));
            byte[] tint = tintAt >= 0 ? [r.Sys[o + tintAt], r.Sys[o + tintAt + 1], r.Sys[o + tintAt + 2]] : [255, 255, 255];
            result.Add(new PartSkinPreset(name, names.GetValueOrDefault(name), slotAt >= 0 ? r.U32(o + slotAt) : 0, albedo, r.U64(asset + AssetNormal), r.U64(asset + AssetGuid), tint,
                paletteAt >= 0 ? r.U32(o + paletteAt) : 0, [.. drawables]));
        }
        return result;
    }

    private static Dictionary<uint, DecodedTexture> LoadPalettes(string root, IReadOnlyList<IndexEntry> index)
    {
        var result = new Dictionary<uint, DecodedTexture>();
        foreach (var e in index.Where(e => e.Archive == "textures.rpf" && e.Category == AssetCategory.TextureDicts))
        {
            try
            {
                foreach (var t in TextureDictionary.Read(e.Load(Path.Combine(root, e.Archive))).Values)
                    if (t.Name.StartsWith(PalettePrefix, StringComparison.OrdinalIgnoreCase) && t.Decode() is { } decoded)
                        result.TryAdd(Joaat.Hash(t.Name.ToLowerInvariant()), decoded);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            if (result.Count > 0) break;
        }
        return result;
    }

    public DecodedTexture? Palette(uint hash) => _palettes.TryGetValue(hash, out var p) ? p : null;

    public bool Tintable(PartSkinPreset p) => !p.Untinted && p.Tint[0] != 255 && _palettes.ContainsKey(p.Palette);

    public PartSkinChoice? Choose(string name, ulong bound, Func<ulong, bool> painted, Func<PartSkinPreset, bool> tintable, int index = 0)
    {
        name = name.ToLowerInvariant();
        if (AnimalRoot(name) is not { } root) return null;
        uint h = Joaat.Hash(name);
        var sets = Sets.Where(s => s.Roots.Contains(root, StringComparer.Ordinal)).ToList();
        (PartSkinSet Set, uint Slot, string Source)? match = null;
        foreach (var s in sets)
            if (s.Presets.FirstOrDefault(p => p.Name == h) is { } p) { match = (s, p.Slot, "name"); break; }
        if (match is null)
            foreach (var s in sets)
                if (s.Presets.FirstOrDefault(p => p.Drawables.Contains(h)) is { } p) { match = (s, p.Slot, "drawable tag"); break; }
        if (match is null && bound != 0)
            foreach (var s in sets)
                if (s.Presets.FirstOrDefault(p => p.Albedo == bound) is { } p) { match = (s, p.Slot, "bound texture"); break; }
        if (match is not { } found) return null;
        var (set, slot, source) = found;
        var candidates = set.Presets.Where(p => p.Slot == slot && (p.Own is null || p.Own == name)).ToList();
        var usable = new List<(PartSkinPreset Preset, bool Tinted)>();
        var seen = new HashSet<(ulong, uint, int)>();
        IEnumerable<(PartSkinPreset, bool)>[] tiers =
        [
            candidates.Where(p => p.Name == h && painted(p.Albedo)).Select(p => (p, false)),
            candidates.Where(p => bound != 0 && p.Albedo == bound && tintable(p)).Select(p => (p, true)),
            candidates.Where(p => p.Untinted && painted(p.Albedo)).Select(p => (p, false)),
            candidates.Where(tintable).Select(p => (p, true)),
            candidates.Where(p => painted(p.Albedo)).Select(p => (p, false)),
        ];
        foreach (var tier in tiers)
            foreach (var (p, tinted) in tier)
                if (seen.Add((p.Albedo, tinted ? p.Palette : 0, tinted ? p.Tint[0] | p.Tint[1] << 8 | p.Tint[2] << 16 : 0)))
                    usable.Add((p, tinted));
        if (usable.Count == 0) return null;
        int pick = (index % usable.Count + usable.Count) % usable.Count;
        var (chosen, isTinted) = usable[pick];
        return new PartSkinChoice(chosen.Albedo, chosen.Normal, chosen.Name, chosen.Tint, chosen.Palette, source, candidates.Count, pick, usable.Count, isTinted);
    }

    public static bool IsSrgb(TtpfTexture? t) => t?.DxgiFormat is 29 or 72 or 75 or 78 or 91 or 93 or 99;

    public static byte[] Tint(byte[] mask, DecodedTexture palette, byte[] rows)
    {
        if (rows[0] == 255) return (byte[])mask.Clone();
        int w = (int)palette.Width, h = (int)palette.Height;
        float[] Row(byte row)
        {
            int y = Math.Min(row, h - 1);
            var lut = new float[256 * 3];
            for (int g = 0; g < 256; g++)
            {
                float x = Math.Clamp(g / 255f * w - 0.5f, 0f, w - 1);
                int x0 = (int)MathF.Floor(x), x1 = Math.Min(x0 + 1, w - 1);
                float f = x - x0;
                for (int k = 0; k < 3; k++)
                {
                    float a = DecorationBake.SrgbToLinear(palette.Rgba[4 * (y * w + x0) + k] / 255f), b = DecorationBake.SrgbToLinear(palette.Rgba[4 * (y * w + x1) + k] / 255f);
                    lut[3 * g + k] = a + (b - a) * f;
                }
            }
            return lut;
        }
        var lut0 = Row(rows[0]);
        var lut1 = rows[1] != 255 && rows[1] != rows[0] ? Row(rows[1]) : null;
        var lut2 = rows[2] != 255 ? Row(rows[2]) : null;
        var result = new byte[mask.Length];
        for (int o = 0; o + 3 < mask.Length; o += 4)
        {
            int g = mask[o + 1];
            Span<float> c = [lut0[3 * g], lut0[3 * g + 1], lut0[3 * g + 2]];
            if (lut1 is not null)
            {
                float t = mask[o] / 255f;
                for (int k = 0; k < 3; k++) c[k] += (lut1[3 * g + k] - c[k]) * t;
            }
            if (lut2 is not null)
            {
                float t = mask[o + 2] / 255f;
                for (int k = 0; k < 3; k++) c[k] += (lut2[3 * g + k] - c[k]) * t;
            }
            for (int k = 0; k < 3; k++) result[o + k] = (byte)MathF.Round(DecorationBake.LinearToSrgb(c[k]) * 255f);
            result[o + 3] = mask[o + 3];
        }
        return result;
    }

    public int Apply(PedCharacter character, IReadOnlyList<DecodedMesh>[] pieces, TextureCatalog catalog, int coat = 0)
    {
        int applied = 0;
        var cache = new Dictionary<(ulong, uint, int), DecodedTexture?>();
        for (int i = 0; i < pieces.Length && i < character.Pieces.Count; i++)
        {
            string name = character.Pieces[i].Name;
            if (!IsAnimal(name)) continue;
            foreach (var m in pieces[i])
            {
                if (m.Strands) continue;
                ulong bound = m.TextureHash ?? 0;
                bool missing = m.Texture is null || bound != 0 && catalog.Find(bound) is null;
                bool mask = bound != 0 && catalog.Find(bound) is { } bt && !IsSrgb(bt);
                if (!missing && !mask) continue;
                bool body = name.EndsWith("_body_00", StringComparison.Ordinal);
                if (Choose(name, bound, h => IsSrgb(catalog.Find(h)), Tintable, body ? coat : 0) is not { } choice) continue;
                var key = (choice.Albedo, choice.Tinted ? choice.Palette : 0, choice.Tinted ? choice.Tint[0] | choice.Tint[1] << 8 | choice.Tint[2] << 16 : 0);
                if (!cache.TryGetValue(key, out var texture))
                {
                    texture = catalog.Decode(choice.Albedo);
                    if (texture is { } t && choice.Tinted && Palette(choice.Palette) is { } palette)
                        texture = new DecodedTexture { Rgba = Tint(t.Rgba, palette, choice.Tint), Width = t.Width, Height = t.Height, Mip = t.Mip, Key = t.Key ^ 0x5054_0000_0000_0000UL ^ ((ulong)key.Item3 << 16) ^ key.Item2 };
                    cache[key] = texture;
                }
                if (texture is not { } chosen) continue;
                m.Texture = chosen;
                m.TextureHash = chosen.Key;
                m.TextureFallback = false;
                if (choice.Normal != 0 && catalog.Decode(choice.Normal) is { } normal) m.NormalMap = normal;
                applied++;
            }
        }
        return applied;
    }
}
