/* RAGEFORGE - Vehicle Looks */

using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed class PartLook
{
    public uint Colour { get; set; }
    public int Mode { get; set; } = -1;
    public int Row { get; set; } = -1;
    public uint Rgb { get; set; }
    public uint Surface { get; set; }
    public float MetalLow { get; set; }
    public float MetalHigh { get; set; }
    public float RoughLow { get; set; } = 0.5f;
    public float RoughHigh { get; set; } = 0.5f;
    public uint Coat { get; set; }
    public int WearRow { get; set; } = -1;
    public uint WearRgb { get; set; }
    public float WearRough { get; set; } = 0.5f;
    public float WearMetal { get; set; }
    public ushort[] Primer { get; set; } = [0xffff, 0xffff, 0xffff];
    public byte[] Tone { get; set; } = new byte[6];
    public int WearLevel { get; set; } = -1;
    public int PrimerSets { get; set; }
    public uint Ladder { get; set; }
    public uint Detail { get; set; }

    public bool IsPrimary => Colour == VehiclePaint.PrimaryPaint;

    public bool FromPalette => (Rgb & 0x00ff_ffff) == 0 && Row >= 0 && Mode is >= 0 and < 8;

    public float Metal(float t) => Math.Clamp(MetalLow + (MetalHigh - MetalLow) * Math.Clamp(t, 0, 1), 0, 1);

    public float Rough(float t) => Math.Clamp(RoughLow + (RoughHigh - RoughLow) * Math.Clamp(t, 0, 1), 0, 1);

    public PartLook Clone() => (PartLook)MemberwiseClone();
}

public sealed record WearPreset(uint Name, uint Age, uint Edge, uint RangeA, uint RangeB, JsonObject Record);

public sealed record WearLadder(uint Name, IReadOnlyList<uint> Materials, IReadOnlyList<uint> Presets);

public sealed class VehicleLookLibrary
{
    public const uint Group = 0x000639e9;
    public const uint GroupIds = 0x3acbce85;
    public const uint GroupDef = 0x6225734f;
    public const uint DefGroup = 0x662d9b79;
    public const uint DefIds = 0xe9bf9f2d;
    public const uint Bind = 0x501ff112;
    public const uint BindChannel = 0x178cc382;
    public const uint Priority = 0x1470edc0;
    public const uint FlagColour = 0xc8d27281;
    public const uint FlagSurface = 0x7a84e7bf;
    public const uint FlagWear = 0x75939b79;
    public const uint Assign = 0xb94308f5;
    public const uint AssignChannel = 0xca2065a9;
    public const uint AssignColour = 0x2c89a8d2;
    public const uint AssignCoat = 0xa8167b82;
    public const uint PaintType = 0x1f6c6730;
    public const uint PaintTypeCoat = 0xdb4bdec4;
    public const uint OptionList = 0xf5e9d7df;
    public const uint OptionParts = 0xbf340aab;
    public const uint PartRef = 0x51aab7c1;
    public const uint RefType = 0x3165b05d;
    public const uint RefData = 0x5eb5e655;
    public const uint WearLevel = 0x08b2439a;
    public const uint Level = 0x5f89e0d0;
    public const uint PrimerSetsField = 0x47909786;
    public const uint PaintChannel = 0x7ed76b9f;
    public const uint TyreColourChannel = 0x976fe07e;
    public const uint SurfaceWearRough = 0x174770cc;
    public const uint SurfacePrimerType = 0x78b545dd;
    public const uint SurfaceDetail = 0x6c3ddabc;
    public const uint LadderStruct = 0x1b1a2e6c;
    public const uint LadderMaterials = 0x0723c6c9;
    public const uint LadderWear = 0xedad007e;
    public const uint PresetStruct = 0xcc518af0;
    public const uint PresetAge = 0x993a1850;
    public const uint PresetEdge = 0x7f1fe0a2;
    public const uint PresetRangeA = 0x879774bd;
    public const uint PresetRangeB = 0x02a27216;
    public static readonly (string Kind, uint Struct)[] WearKinds =
        [("ages", 0xfe5d32e7), ("age_ranges", 0xd8511ada), ("edges", 0x487f0f4c), ("colour_ranges", 0x3539c333), ("details", 0xcf980e6f), ("global", 0x70082353)];
    private static readonly (uint Row, uint Slice)[][] PrimerEntries =
    [
        [(VehiclePaint.ColourRow, VehiclePaint.ColourMode), (0x6076324c, 0x9dad9c4d), (0x52b096c1, 0xabe838c2)],
        [(0xaa45174e, 0xbc3d1f2b), (0x61231e48, 0xdb811fa6), (0x338bc31a, 0x48d07a43)],
    ];
    private static readonly uint[] ToneFields = [0xd3d2bcd6, 0x4b19d0cb, 0xde1ccc51];
    private const uint Name = 0xe6e17f14;

    public Dictionary<uint, (int Mode, int Row, uint Rgb)> Colours { get; } = [];
    public Dictionary<uint, ushort[][]> Primers { get; } = [];
    public Dictionary<uint, (uint Rough, uint WearColour, uint WearRough, int PrimerType, uint Ladder, uint Detail)> Surfaces { get; } = [];
    public Dictionary<uint, (float RoughLow, float RoughHigh, float MetalLow, float MetalHigh, float[] Tone)> Layers { get; } = [];
    public Dictionary<uint, byte[]> Groups { get; } = [];
    public Dictionary<uint, (uint Group, byte[] Ids)> GroupDefs { get; } = [];
    public Dictionary<uint, (uint Group, uint Channel, long Priority, bool Colour, bool Surface, bool Coat, bool Wear)> Binds { get; } = [];
    public Dictionary<uint, (uint Channel, uint Colour, uint Surface, uint Coat)> Assigns { get; } = [];
    public Dictionary<uint, (uint Channel, uint Coat)> PaintTypes { get; } = [];
    public Dictionary<uint, uint[]> Options { get; } = [];
    public Dictionary<uint, uint> Refs { get; } = [];
    public Dictionary<uint, uint[]> Lists { get; } = [];
    public Dictionary<uint, (uint Channel, int Level, int PrimerSets)> Levels { get; } = [];
    public Dictionary<uint, WearLadder> Ladders { get; } = [];
    public Dictionary<uint, WearPreset> Presets { get; } = [];
    public Dictionary<string, Dictionary<uint, JsonObject>> WearRecords { get; } = [];

    private static string K(uint h) => FieldNames.Of(h);
    private static uint U(JsonObject o, uint h) => MetaJson.U(o[K(h)]) ?? 0;
    private static long? I(JsonObject o, uint h) => MetaJson.Integer(o[K(h)]);
    private static bool B(JsonObject o, uint h) => o[K(h)] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static float F(JsonObject o, uint h, float fallback) => MetaJson.F(o[K(h)]) ?? fallback;
    private static uint[] Us(JsonNode? n) => [.. MetaJson.Items(n).Select(MetaJson.U).OfType<uint>()];

    private static byte[] Bytes(MetaReader meta, uint structName, int obj, uint member, JsonObject o)
    {
        var items = MetaJson.Items(o[K(member)]).Select(MetaJson.U).OfType<uint>().Select(x => (byte)x).ToArray();
        if (items.Length > 0) return items;
        if (meta.Struct(structName) is not { } def || MetaReader.Member(def, member) is not { } m) return [];
        var r = meta.Resource;
        int n = r.U16(obj + m.Offset + 8);
        if (n <= 0 || meta.Target(r.U64(obj + m.Offset)) is not { } p || p + n > r.Sys.Length) return [];
        return r.Sys.AsSpan(p, n).ToArray();
    }

    public static ushort[][] PrimerOf(JsonObject c)
    {
        var result = new ushort[2][];
        for (int t = 0; t < 2; t++)
        {
            (long Row, long Slice)? At(int s)
            {
                var (row, slice) = PrimerEntries[t][s];
                return I(c, row) is { } r && I(c, slice) is { } sl && r != -1 ? (r, sl) : null;
            }
            result[t] = new ushort[3];
            for (int s = 0; s < 3; s++)
                result[t][s] = (At(s) ?? At(0)) is var (row, slice) && slice is >= 0 and < 8 && row >= 0 ? (ushort)(slice * 256 + (row & 255)) : (ushort)0xffff;
        }
        return result;
    }

    public static VehicleLookLibrary? Read(MetaReader meta)
    {
        if (!meta.Has(VehiclePaint.ColourRecord)) return null;
        var json = new MetaJson(meta);
        var l = new VehicleLookLibrary();
        foreach (var c in json.All(VehiclePaint.ColourRecord))
        {
            uint name = U(c, Name);
            if (name == 0) continue;
            l.Colours.TryAdd(name, ((int)(I(c, VehiclePaint.ColourMode) ?? -1), (int)(I(c, VehiclePaint.ColourRow) ?? -1), U(c, VehiclePaint.Colour)));
            l.Primers.TryAdd(name, PrimerOf(c));
        }
        foreach (var s in json.All(VehiclePaint.SurfaceRecord))
            if (U(s, Name) is var n and not 0)
                l.Surfaces.TryAdd(n, (U(s, VehiclePaint.SurfaceLayer), U(s, VehiclePaint.SurfaceWearColour), U(s, SurfaceWearRough), (int)Math.Clamp(I(s, SurfacePrimerType) ?? 0, 0, 1), U(s, VehiclePaint.SurfaceLadder), U(s, SurfaceDetail)));
        foreach (var s in json.All(VehiclePaint.LayerRecord))
            if (U(s, Name) is var n and not 0)
                l.Layers.TryAdd(n, (F(s, VehiclePaint.RoughLow, 0.5f), F(s, VehiclePaint.RoughHigh, 0.5f), F(s, VehiclePaint.MetalLow, 0), F(s, VehiclePaint.MetalHigh, 0), [.. ToneFields.Select(h => F(s, h, 0))]));
        foreach (int o in meta.Objects(Group))
            if (json.Object(Group, o) is { } g && U(g, Name) is var n and not 0)
                l.Groups.TryAdd(n, Bytes(meta, Group, o, GroupIds, g));
        foreach (int o in meta.Objects(GroupDef))
            if (json.Object(GroupDef, o) is { } g && U(g, Name) is var n and not 0)
                l.GroupDefs.TryAdd(n, (U(g, DefGroup), Bytes(meta, GroupDef, o, DefIds, g)));
        foreach (var b in json.All(Bind))
            if (U(b, Name) is var n and not 0)
                l.Binds.TryAdd(n, (U(b, DefGroup), U(b, BindChannel), I(b, Priority) ?? 0, B(b, FlagColour), B(b, FlagSurface), B(b, PaintTypeCoat), B(b, FlagWear)));
        foreach (var a in json.All(Assign))
            if (U(a, Name) is var n and not 0)
                l.Assigns.TryAdd(n, (U(a, AssignChannel), U(a, AssignColour), U(a, FlagSurface), U(a, AssignCoat)));
        foreach (var t in json.All(PaintType))
            if (U(t, Name) is var n and not 0)
                l.PaintTypes.TryAdd(n, (U(t, AssignChannel), U(t, PaintTypeCoat)));
        foreach (var o in json.All(OptionList))
            if (U(o, Name) is var n and not 0)
                l.Options.TryAdd(n, Us(o[K(OptionParts)]));
        foreach (var r in json.All(PartRef))
        {
            var type = r[K(RefType)];
            long kind = MetaJson.Integer(type) ?? (type is JsonObject to ? MetaJson.Integer(to["tag"]) ?? -1 : -1);
            if (U(r, Name) is var n and not 0 && kind == 5 && U(r, RefData) is var p and not 0) l.Refs.TryAdd(n, p);
        }
        foreach (var p in json.All(VehicleParts.PartStruct))
            if (U(p, Name) is var n and not 0)
                l.Lists.TryAdd(n, Us(p[K(VehicleParts.ModifierList)]));
        foreach (var w in json.All(WearLevel))
            if (U(w, Name) is var n and not 0 && I(w, Level) is { } lv)
                l.Levels.TryAdd(n, (U(w, AssignChannel), (int)Math.Clamp(lv, 0, 254), (int)Math.Min(MetaJson.U64Of(w[K(PrimerSetsField)]) ?? 0, 255)));
        foreach (var x in json.All(LadderStruct))
            if (U(x, Name) is var n and not 0)
                l.Ladders.TryAdd(n, new WearLadder(n, Us(x[K(LadderMaterials)]), Us(x[K(LadderWear)])));
        foreach (var x in json.All(PresetStruct))
            if (U(x, Name) is var n and not 0)
                l.Presets.TryAdd(n, new WearPreset(n, U(x, PresetAge), U(x, PresetEdge), U(x, PresetRangeA), U(x, PresetRangeB), x));
        foreach (var (kind, h) in WearKinds)
        {
            var map = new Dictionary<uint, JsonObject>();
            foreach (var x in json.All(h))
                if (U(x, Name) is var n and not 0) map.TryAdd(n, x);
            l.WearRecords[kind] = map;
        }
        return l;
    }

    private void Collect(Func<uint, uint[]?> own, uint part, int depth, List<uint> into)
    {
        if ((own(part) ?? Lists.GetValueOrDefault(part)) is not { } list) return;
        foreach (uint m in list)
        {
            into.Add(m);
            if (depth < 3 && Options.TryGetValue(m, out var options) && options.Length > 0) Collect(own, options[0], depth + 1, into);
            if (depth < 3 && Refs.TryGetValue(m, out var reference)) Collect(own, reference, depth + 1, into);
        }
    }

    public List<uint> Modifiers(Func<uint, uint[]?> own, IEnumerable<uint> parts)
    {
        var result = new List<uint>();
        foreach (uint p in parts) Collect(own, p, 0, result);
        return result;
    }

    private void SetSurface(PartLook p, uint surface)
    {
        if (!Surfaces.TryGetValue(surface, out var s)) return;
        p.Surface = surface;
        if (Layers.TryGetValue(s.Rough, out var layer)) (p.RoughLow, p.RoughHigh, p.MetalLow, p.MetalHigh) = (layer.RoughLow, layer.RoughHigh, layer.MetalLow, layer.MetalHigh);
        p.Ladder = s.Ladder;
        p.Detail = s.Detail;
        if (Colours.TryGetValue(s.WearColour, out var wc))
        {
            p.WearRow = wc.Mode is >= 0 and < 8 && wc.Row >= 0 ? wc.Mode * 256 + (wc.Row & 255) : -1;
            p.WearRgb = wc.Rgb;
        }
        var wl = Layers.TryGetValue(s.WearRough, out var w) ? w : (0.5f, 0.5f, 0f, 0f, new float[3]);
        p.WearRough = 0.5f * (wl.Item1 + wl.Item2);
        p.WearMetal = 0.5f * (wl.Item3 + wl.Item4);
        float[] a = Layers.TryGetValue(s.Rough, out var la) ? la.Tone : [0, 0, 0], b = wl.Item5;
        p.Tone = [.. a.Concat(b).Select(v => (byte)(Math.Clamp(v, 0, 1) * 255 + 0.5f))];
    }

    private void SetColour(PartLook p, uint colour)
    {
        if (!Colours.TryGetValue(colour, out var c)) return;
        (p.Colour, p.Mode, p.Row, p.Rgb) = (colour, c.Mode, c.Row, c.Rgb);
    }

    private void Primer(PartLook p)
    {
        int t = Surfaces.TryGetValue(p.Surface, out var s) ? s.PrimerType : 0;
        if (Primers.TryGetValue(p.Colour, out var rows)) p.Primer = rows[t];
    }

    public PartLook[] Base(VehiclePart[] set)
    {
        var result = new PartLook[256];
        for (int i = 0; i < 256; i++)
        {
            var p = new PartLook { Coat = set[i].Coat };
            SetColour(p, set[i].Colour);
            p.Colour = set[i].Colour;
            SetSurface(p, set[i].Surface);
            Primer(p);
            result[i] = p;
        }
        return result;
    }

    public int Apply(PartLook[] set, List<uint> mods, IReadOnlySet<uint> coats)
    {
        var local = new Dictionary<uint, byte[]>();
        foreach (uint m in mods)
            if (GroupDefs.TryGetValue(m, out var d)) local[d.Group] = d.Ids;
        var channel = new Dictionary<uint, (uint Colour, uint Surface)>();
        var coatOf = new Dictionary<uint, uint>();
        foreach (uint m in mods)
            if (Assigns.TryGetValue(m, out var a))
            {
                channel[a.Channel] = (a.Colour, a.Surface);
                if (a.Coat != 0) coatOf[a.Channel] = a.Coat;
            }
        foreach (uint m in mods)
            if (PaintTypes.TryGetValue(m, out var t) && t.Coat != 0) coatOf[t.Channel] = t.Coat;
        var binds = mods.Where(Binds.ContainsKey).Select(m => Binds[m]).Select((b, i) => (b, i)).OrderBy(x => x.b.Priority).ThenBy(x => x.i).Select(x => x.b).ToList();
        var changed = new bool[set.Length];
        foreach (var b in binds)
        {
            if (b.Channel == TyreColourChannel) continue;
            if (!local.TryGetValue(b.Group, out var ids) && !Groups.TryGetValue(b.Group, out ids)) continue;
            var (c, s) = b.Channel == PaintChannel ? (VehiclePaint.PrimaryPaint, 0u) : channel.GetValueOrDefault(b.Channel);
            foreach (byte i in ids)
            {
                if (i >= set.Length) continue;
                var p = set[i];
                (uint, uint, uint) before = (p.Colour, p.Surface, p.Coat);
                if (b.Colour && c != 0 && Colours.ContainsKey(c)) SetColour(p, c);
                if (b.Surface && s != 0) SetSurface(p, s);
                if (b.Coat && coatOf.TryGetValue(b.Channel, out var k) && coats.Contains(k)) p.Coat = k;
                Primer(p);
                changed[i] |= before != (p.Colour, p.Surface, p.Coat);
            }
        }
        var levels = new Dictionary<uint, (int, int)>();
        foreach (uint m in mods)
            if (Levels.TryGetValue(m, out var lv)) levels[lv.Channel] = (lv.Level, lv.PrimerSets);
        if (levels.Count > 0)
        {
            var wearChannel = new uint[set.Length];
            foreach (var b in binds.Where(b => b.Wear))
                if (local.TryGetValue(b.Group, out var ids) || Groups.TryGetValue(b.Group, out ids))
                    foreach (byte i in ids)
                        if (i < set.Length) wearChannel[i] = b.Channel;
            for (int i = 0; i < set.Length; i++)
                if (levels.TryGetValue(wearChannel[i], out var lv)) (set[i].WearLevel, set[i].PrimerSets) = lv;
        }
        return changed.Count(c => c);
    }

    public WearPreset? PresetOf(PartLook p)
    {
        if (p.WearLevel < 0 || !Ladders.TryGetValue(p.Ladder, out var ladder) || p.WearLevel >= ladder.Presets.Count) return null;
        return Presets.GetValueOrDefault(ladder.Presets[p.WearLevel]);
    }

    public uint MaterialOf(PartLook p) =>
        p.WearLevel >= 0 && Ladders.TryGetValue(p.Ladder, out var ladder) && p.WearLevel < ladder.Materials.Count ? ladder.Materials[p.WearLevel] : 0;

    public static uint Ramp(RageForge.Gta6.Ttpf.DecodedTexture slice, int row, float u)
    {
        int w = (int)slice.Width;
        if (w <= 0 || row < 0 || row >= slice.Height) return 0x808080;
        int c = (int)(Math.Clamp(u, 0, 1) * (w - 1) + 0.5f);
        int from = Math.Max(0, c - 8), to = Math.Min(w, c + 9);
        long r = 0, g = 0, b = 0;
        for (int x = from; x < to; x++)
        {
            int o = 4 * (row * w + x);
            r += slice.Rgba[o];
            g += slice.Rgba[o + 1];
            b += slice.Rgba[o + 2];
        }
        int n = to - from;
        return (uint)(r / n) | (uint)(g / n) << 8 | (uint)(b / n) << 16;
    }
}
