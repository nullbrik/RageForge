/* RAGEFORGE - Vehicle Liveries */

using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record StickerLayout(uint Name, IReadOnlyList<uint> Zones, Vector2 Position, Vector2 Size, float Rotation, int UvSet, uint Location);

public sealed record Sticker(uint Name, ulong Texture, uint[] Colours, bool Mask, float ScaleLow, float Turn, int Layer);

public sealed record PlacedSticker(uint Slot, uint Part, int Option, int Options, float Probability, Sticker? Sticker, StickerLayout? Layout, uint StickerPack)
{
    public float[] Transform(float scaleDraw = 0.5f, float turnDraw = 0.5f)
    {
        if (Layout is not { } l) return [1, 0, 0, 1, 0, 0];
        float low = Sticker?.ScaleLow ?? 1f;
        if (low <= 0) low = 1f;
        float k = low + (1 - low) * scaleDraw;
        float sx = l.Size.X / k, sy = l.Size.Y / k;
        float a = (l.Rotation + (Sticker?.Turn ?? 0) * (2 * turnDraw - 1)) * MathF.PI / 180f;
        float s = MathF.Sin(a), c = MathF.Cos(a);
        float px = l.Position.X - 0.5f, py = l.Position.Y - 0.5f;
        return [sx * c, -sx * s, sy * s, sy * c, sx * (c * px - s * py) + 0.5f, sy * (s * px + c * py) + 0.5f];
    }
}

public sealed record VehicleLivery(uint Brand, uint Model, IReadOnlyList<PlacedSticker> Stickers);

public sealed class VehicleLiveries
{
    public const uint Variation = 0xfc1c7000;
    public const uint Part = 0x0caef606;
    public const uint PartList = 0x61e1e572;
    public const uint Entry = 0x86cdf3df;
    public const uint EntryPreset = 0xb13f2c2f;
    public const uint EntryStickerPack = 0x9887498b;
    public const uint StickerRecord = 0xed9cf5df;
    public const uint StickerTexture = 0x3950a760;
    public const uint StickerMask = 0x54ec9205;
    public const uint StickerPack = 0x4ac0906e;
    public const uint StickerPackItems = 0xca4ad6f8;
    public const uint Group = 0xb0dd20cb;
    public const uint GroupLayouts = 0xc19c0de4;
    public const uint RootGroups = 0x3274d53f;
    private static readonly uint[] StickerColours = [0x9b5dcd73, 0xb5752ae0, 0x9e679616];

    public required IReadOnlyList<VehicleLivery> Liveries { get; init; }
    public required IReadOnlyDictionary<uint, Sticker> Stickers { get; init; }

    private static string K(uint h) => FieldNames.Of(h);
    private static string K(string name) => FieldNames.Of(FieldNames.Hash(name));
    private static uint U(JsonObject? o, uint h) => MetaJson.U(o?[K(h)]) ?? 0;
    private static uint U(JsonObject? o, string name) => MetaJson.U(o?[K(name)]) ?? 0;
    private static float F(JsonObject? o, string name, float fallback = 0) => MetaJson.F(o?[K(name)]) ?? fallback;

    private sealed class Records
    {
        public readonly ConcurrentBag<(JsonObject Variation, bool Pack, int Source)> Variations = [];
        public readonly ConcurrentDictionary<uint, uint[]> Parts = new();
        public readonly ConcurrentDictionary<uint, JsonObject> Entries = new();
        public readonly ConcurrentDictionary<uint, Sticker> Stickers = new();
        public readonly ConcurrentDictionary<uint, uint[]> Packs = new();
        public readonly ConcurrentDictionary<uint, ConcurrentDictionary<uint, StickerLayout>> Groups = new();
    }

    public static Sticker ReadSticker(JsonObject o) => new(U(o, "name"), MetaJson.U64Of(o[K(StickerTexture)]) ?? 0,
        [.. StickerColours.Select(h => U(o, h))], o[K(StickerMask)] is JsonValue v && v.TryGetValue<bool>(out var b) && b,
        F(o, "minRandomScale", 1f), F(o, "randomRotation"), (int)(MetaJson.Integer(o[K("layer")]) ?? 1));

    public static StickerLayout ReadLayout(JsonObject o) => new(U(o, "Name"), [.. MetaJson.Items(o[K("Indices")]).Select(MetaJson.U).OfType<uint>()],
        new Vector2(F(o, "TranslationX"), F(o, "TranslationY")), new Vector2(F(o, "ScaleX", 1), F(o, "ScaleY", 1)), F(o, "Rotation"),
        (int)U(o, "UVSet"), U(o, "Location"));

    private static void ReadResource(RageResource r, bool pack, int source, Records into)
    {
        var meta = new MetaReader(r);
        if (!meta.Has(Variation) && !meta.Has(Entry) && !meta.Has(StickerRecord) && !meta.Has(StickerPack) && !meta.Has(Part)) return;
        var json = new MetaJson(meta);
        foreach (var o in json.All(Variation)) into.Variations.Add((o, pack, source));
        foreach (var o in json.All(Part))
        {
            var list = MetaJson.Items(o[K(PartList)]).Select(MetaJson.U).OfType<uint>().ToArray();
            if (list.Length > 0) into.Parts.TryAdd(U(o, "name"), list);
        }
        foreach (var o in json.All(Entry)) into.Entries.TryAdd(U(o, "name"), o);
        foreach (var o in json.All(StickerRecord)) into.Stickers.TryAdd(U(o, "name"), ReadSticker(o));
        foreach (var o in json.All(StickerPack))
        {
            var items = MetaJson.Items(o[K(StickerPackItems)]).Select(MetaJson.U).OfType<uint>().ToArray();
            if (items.Length > 0) into.Packs.TryAdd(U(o, "name"), items);
        }
    }

    private static void ReadLayouts(PsoFile pso, Records into)
    {
        var json = new MetaJson(pso);
        foreach (var def in pso.Structs.Values.Where(d => MetaReader.Member(d, RootGroups) is not null))
            foreach (var root in json.All(def.Name))
                foreach (var g in MetaJson.Items(root[K(RootGroups)]).OfType<JsonObject>())
                {
                    var layouts = into.Groups.GetOrAdd(U(g, "Name"), _ => new());
                    foreach (var l in MetaJson.Items(g[K(GroupLayouts)]).OfType<JsonObject>())
                    {
                        var layout = ReadLayout(l);
                        layouts.TryAdd(layout.Name, layout);
                    }
                }
    }

    public static VehicleLiveries Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var records = new Records();
        var resources = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive is "packs.rpf" or "data.rpf").ToList();
        Parallel.For(0, resources.Count, i =>
        {
            var e = resources[i];
            try { ReadResource(e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false), e.Archive == "packs.rpf", i, records); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or FormatException) { }
        });
        byte[] marker = BitConverter.GetBytes(Group);
        Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Pso && e.Archive == "data.rpf"), e =>
        {
            try
            {
                var data = e.ReadAll(Path.Combine(gameRoot, e.Archive));
                if (data.AsSpan().IndexOf(marker) >= 0 && PsoFile.Parse(data) is { } pso && pso.Structs.ContainsKey(Group)) ReadLayouts(pso, records);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { }
        });
        return new VehicleLiveries { Liveries = Collect(records), Stickers = new Dictionary<uint, Sticker>(records.Stickers) };
    }

    private static List<VehicleLivery> Collect(Records records)
    {
        var variations = records.Variations.ToList();
        var byName = new Dictionary<uint, VehicleVariation>();
        foreach (var (o, _, _) in variations.OrderBy(v => v.Pack ? 0 : 1).ThenBy(v => v.Source))
        {
            var v = VehicleData.ReadVariation(o);
            byName.TryAdd(v.Name, v);
        }
        var result = new List<VehicleLivery>();
        var seen = new HashSet<(uint, uint)>();
        foreach (var (o, pack, _) in variations)
        {
            if (!pack) continue;
            var v = VehicleData.ReadVariation(o);
            if (v.Model == 0 || !seen.Add((v.Model, v.Name))) continue;
            var chain = new List<VehicleVariation>();
            var todo = new Stack<VehicleVariation>([v]);
            while (todo.Count > 0 && chain.Count < 16)
            {
                var x = todo.Pop();
                chain.Add(x);
                foreach (uint p in x.Parents)
                    if (byName.TryGetValue(p, out var parent)) todo.Push(parent);
            }
            var slots = new SortedDictionary<uint, IReadOnlyList<VehicleSlotOption>>();
            for (int i = chain.Count - 1; i >= 0; i--)
                foreach (var s in chain[i].Slots) slots[s.Slot] = s.Options;
            var placed = new List<PlacedSticker>();
            foreach (var (slot, options) in slots)
                for (int k = 0; k < options.Count; k++)
                {
                    if (!records.Parts.TryGetValue(options[k].Part, out var mods)) continue;
                    foreach (uint m in mods)
                    {
                        if (!records.Entries.TryGetValue(m, out var e)) continue;
                        var sticker = records.Stickers.GetValueOrDefault(U(e, "sticker"));
                        var layout = records.Groups.TryGetValue(U(e, EntryPreset), out var g) ? g.GetValueOrDefault(U(e, "layout")) : null;
                        placed.Add(new PlacedSticker(slot, options[k].Part, k, options.Count, options[k].Probability, sticker, layout, U(e, EntryStickerPack)));
                    }
                }
            if (placed.Count > 0) result.Add(new VehicleLivery(v.Name, v.Model, placed));
        }
        return result;
    }

    public IEnumerable<VehicleLivery> For(uint model) => Liveries.Where(l => l.Model == model);

    public static IReadOnlyList<(uint Slot, int Options)> Slots(VehicleLivery livery) =>
        [.. livery.Stickers.GroupBy(s => s.Slot).Select(g => (g.Key, g.Max(s => s.Options)))];

    public static List<DecodedMesh> Decals(IReadOnlyList<DecodedMesh> body, VehicleLivery livery, TextureCatalog catalog, IReadOnlyDictionary<uint, int>? options = null)
    {
        var result = new List<DecodedMesh>();
        int OptionOf(uint slot) => options is not null && options.TryGetValue(slot, out int o) ? o : 0;
        var chosen = livery.Stickers.GroupBy(s => s.Slot).SelectMany(g => g.Where(s => s.Option == OptionOf(g.Key))).Where(s => s.Sticker is { Texture: not 0 } && s.Layout is not null).OrderBy(s => s.Sticker!.Layer).ToList();
        int order = 0;
        foreach (var s in chosen)
        {
            if (Picture(s.Sticker!, catalog) is not { } picture) continue;
            var t = s.Transform();
            var zones = s.Layout!.Zones.ToHashSet();
            int uvIndex = Math.Max(0, s.Layout.UvSet - 1);
            order++;
            foreach (var m in body)
            {
                if (ZoneStream(m) is not { } stream || uvIndex >= m.Uvs.Count) continue;
                var uv = m.Uvs[uvIndex].Uv;
                if (uv.Count != m.Positions.Count) continue;
                if (Decal(m, uv, stream.Bytes, stream.Offset, zones, t, picture, 0.0015f * order) is { } decal) result.Add(decal);
            }
        }
        return result;
    }

    private const uint VehicleAlphaShader = 0x389206d1;
    private const uint VehicleGlassShader = 0xfa9cc069;

    public static bool ZoneInFirstColour(uint shader)
    {
        if (shader is VehicleAlphaShader or VehicleGlassShader) return true;
        return ShadingModels.Name(shader) is { } name && (name.StartsWith("standard_vehicle_glass", StringComparison.Ordinal) || name.StartsWith("standard_vehicle_alpha", StringComparison.Ordinal) || name == "standard_vehicle_iridescence_alpha");
    }

    public static (byte[] Bytes, int Offset)? ZoneStream(DecodedMesh m)
    {
        var (bytes, offset) = ZoneInFirstColour(m.Shader) ? (m.Colors, 0) : (m.Colors1, 3);
        return bytes is not null && bytes.Length == 4 * m.Positions.Count ? (bytes, offset) : null;
    }

    public static RageForge.Gta6.Ttpf.DecodedTexture? Picture(Sticker sticker, TextureCatalog catalog)
    {
        if (catalog.Decode(sticker.Texture) is not { } t || t.Rgba.Length < 4) return null;
        if (!sticker.Mask) return t;
        var rgba = new byte[t.Rgba.Length];
        for (int o = 0; o < rgba.Length; o += 4)
        {
            float r = t.Rgba[o] / 255f, g = t.Rgba[o + 1] / 255f, b = t.Rgba[o + 2] / 255f, sum = r + g + b;
            float cr = 0, cg = 0, cb = 0;
            for (int k = 0; k < 3; k++)
            {
                float w = k == 0 ? r : k == 1 ? g : b;
                uint c = sticker.Colours[k];
                cr += w * (c & 0xff);
                cg += w * ((c >> 8) & 0xff);
                cb += w * ((c >> 16) & 0xff);
            }
            float d = Math.Max(sum, 1e-4f);
            rgba[o] = (byte)Math.Clamp(cr / d, 0, 255);
            rgba[o + 1] = (byte)Math.Clamp(cg / d, 0, 255);
            rgba[o + 2] = (byte)Math.Clamp(cb / d, 0, 255);
            rgba[o + 3] = (byte)Math.Clamp(sum * 255, 0, 255);
        }
        return new RageForge.Gta6.Ttpf.DecodedTexture { Rgba = rgba, Width = t.Width, Height = t.Height, Mip = 0, Key = t.Key ^ 0x5717_c4e2_0000_0000UL ^ sticker.Name };
    }

    private readonly record struct Corner(Vector3 Position, Vector3 Normal, Vector2 Uv);

    private static List<Corner> Clip(List<Corner> polygon, int axis, float bound, bool keepBelow)
    {
        var output = new List<Corner>();
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            float da = (axis == 0 ? a.Uv.X : a.Uv.Y) - bound, db = (axis == 0 ? b.Uv.X : b.Uv.Y) - bound;
            if (keepBelow) { da = -da; db = -db; }
            bool ina = da >= 0, inb = db >= 0;
            if (ina) output.Add(a);
            if (ina != inb)
            {
                float f = da / (da - db);
                output.Add(new Corner(Vector3.Lerp(a.Position, b.Position, f), Vector3.Lerp(a.Normal, b.Normal, f), Vector2.Lerp(a.Uv, b.Uv, f)));
            }
        }
        return output;
    }

    private static DecodedMesh? Decal(DecodedMesh m, List<Vec2> uv, byte[] zone, int offset, HashSet<uint> zones, float[] t, RageForge.Gta6.Ttpf.DecodedTexture picture, float lift)
    {
        var positions = new List<Vec3>();
        var normals = new List<Vec3>();
        var coords = new List<Vec2>();
        var indices = new List<uint>();
        bool skinned = m.Joints is { } mj && mj.Length == 4 * m.Positions.Count && m.Weights is { } mw && mw.Length == 4 * m.Positions.Count;
        var joints = skinned ? new List<ushort>() : null;
        var weights = skinned ? new List<byte>() : null;
        Corner At(uint i)
        {
            var p = m.Positions[(int)i];
            var n = m.Normals is { } ns && i < ns.Count ? ns[(int)i] : new Vec3(0, 0, 0);
            var q = new Vector2(uv[(int)i].U * t[0] + uv[(int)i].V * t[1] + t[4], uv[(int)i].U * t[2] + uv[(int)i].V * t[3] + t[5]);
            return new Corner(new Vector3(p.X, p.Y, p.Z), new Vector3(n.X, n.Y, n.Z), q);
        }
        for (int k = 0; k + 2 < m.Indices.Count; k += 3)
        {
            uint a = m.Indices[k], b = m.Indices[k + 1], c = m.Indices[k + 2];
            if (!zones.Contains(zone[4 * a + offset])) continue;
            var polygon = new List<Corner> { At(a), At(b), At(c) };
            if (polygon.TrueForAll(x => x.Uv.X < 0) || polygon.TrueForAll(x => x.Uv.X > 1) || polygon.TrueForAll(x => x.Uv.Y < 0) || polygon.TrueForAll(x => x.Uv.Y > 1)) continue;
            polygon = Clip(Clip(Clip(Clip(polygon, 0, 0, false), 0, 1, true), 1, 0, false), 1, 1, true);
            if (polygon.Count < 3) continue;
            uint first = (uint)positions.Count;
            foreach (var x in polygon)
            {
                var n = x.Normal.LengthSquared() > 1e-12f ? Vector3.Normalize(x.Normal) : x.Normal;
                var p = x.Position + n * lift;
                positions.Add(new Vec3(p.X, p.Y, p.Z));
                normals.Add(new Vec3(n.X, n.Y, n.Z));
                coords.Add(new Vec2(x.Uv.X, x.Uv.Y));
                if (skinned)
                    for (int j = 0; j < 4; j++)
                    {
                        joints!.Add(m.Joints![4 * a + j]);
                        weights!.Add(m.Weights![4 * a + j]);
                    }
            }
            for (int i = 1; i + 1 < polygon.Count; i++)
            {
                indices.Add(first);
                indices.Add(first + (uint)i);
                indices.Add(first + (uint)i + 1);
            }
        }
        if (indices.Count == 0) return null;
        return new DecodedMesh
        {
            Positions = positions,
            Normals = normals,
            Uvs = [(0u, coords)],
            Indices = indices,
            Texture = picture,
            Pass = MaterialPass.Decal,
            AxisOrder = m.AxisOrder,
            Joints = joints?.ToArray(),
            Weights = weights?.ToArray(),
            BonePalette = skinned ? m.BonePalette : null,
        };
    }
}
