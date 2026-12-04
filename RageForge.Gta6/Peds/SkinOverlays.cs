/* RAGEFORGE - Skin Overlays */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed record OverlayLayer(byte Mode, float Opacity, float LayerOpacity, ulong Mask, ulong Tile, Vector2 Scale, Vector2 Offset, float Rotation, float MaskScale, float TileScale,
    float Bias, float Exponent, Vector3 Shift, bool Gradient, uint Tint, float TintAmount, uint[] Inks, float DarkRange, float BrightRange)
{
    public ulong Normal { get; init; }
    public float NormalStrength { get; init; }
}

public sealed class SkinAlbedoLut(int width, int height, int depth, Vector3[] values)
{
    public Vector3 Sample(float u, float v, float w)
    {
        static (int, int, float) Axis(float t, int n)
        {
            float c = Math.Clamp(Math.Clamp(t, 0f, 1f) * n - 0.5f, 0f, n - 1);
            int i0 = (int)MathF.Floor(c);
            return (i0, Math.Min(i0 + 1, n - 1), c - i0);
        }
        var (x0, x1, fx) = Axis(u, width);
        var (y0, y1, fy) = Axis(v, height);
        var (z0, z1, fz) = Axis(w, depth);
        Vector3 At(int x, int y, int z) => values[(z * height + y) * width + x];
        var a = Vector3.Lerp(Vector3.Lerp(At(x0, y0, z0), At(x1, y0, z0), fx), Vector3.Lerp(At(x0, y1, z0), At(x1, y1, z0), fx), fy);
        var b = Vector3.Lerp(Vector3.Lerp(At(x0, y0, z1), At(x1, y0, z1), fx), Vector3.Lerp(At(x0, y1, z1), At(x1, y1, z1), fx), fy);
        return Vector3.Lerp(a, b, fz);
    }

    public Vector3 Of(Vector3 chromophore) => Sample(2f * chromophore.X, chromophore.Y, chromophore.Z);
}

public sealed class SkinOverlays
{
    public const uint PresetTag = 0x37192355;
    public const uint OpacityKey = 0xae947435;
    public const uint SkinToneTag = 0x0d6de047;
    public const uint DefaultTone = 0xac2315da;
    public const uint PresetStruct = 0x8a641355;
    public const uint GroupStruct = 0xf2cbcb23;
    public const uint LayerStruct = 0xaa690696;
    public const uint MaterialStruct = 0x18a74dd2;
    public const uint BaseStruct = 0x24526cbf;
    public const uint ToneStruct = 0x27a7a4ef;
    public const uint EntryStruct = 0x9b5a0392;
    public const uint GroupItemStruct = 0x402f65af;
    public const string LutName = "skinalbedolut";
    private const uint Name = 0xe6e17f14;
    private const uint Transform = 0x2cbc60a7;
    private const uint Saturation = 0x19ce1201;
    private const uint ModeField = 0xe05dc473;
    private const uint Opacity = 0xd9394f28;
    private const uint Tint = 0xeb4744c3;
    private const uint InkField = 0x9e20257c;
    private const uint TileNormal = 0xee3ef19c;
    private const uint TileNormalStrength = 0x9c9664f5;
    private const float DefaultTintAmount = 0.5f;
    private const int LutFormat = 10;
    private const int Block = 8;
    public static readonly Vector3 DefaultChromophore = new(0.134f, 0.5f, 0.102f);

    private readonly Dictionary<uint, (byte Zone, OverlayLayer[] Layers)> _presets = [];
    private readonly Dictionary<uint, (uint Preset, float Opacity)[]> _groups = [];
    private readonly Dictionary<uint, Vector3> _tones = [];

    public SkinAlbedoLut? Lut { get; private set; }

    public int Presets => _presets.Count;

    public static SkinOverlays Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var table = new SkinOverlays();
        foreach (var e in index.Where(e => e.Archive == "data.rpf" && e.Kind == ResourceKind.Pso))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            if (data.AsSpan().IndexOf(BitConverter.GetBytes(PresetStruct)) < 0 || PsoFile.Parse(data) is not { } pso || !pso.Structs.ContainsKey(PresetStruct)) continue;
            table.Read(pso);
        }
        table.Lut = LoadLut(root, index);
        return table;
    }

    private static int Off(SchemaStruct def, uint member) => MetaReader.Member(def, member)?.Offset ?? -1;

    private void Read(PsoFile pso)
    {
        float F(SchemaStruct def, int o, uint member, float fallback) => Off(def, member) is >= 0 and var at ? pso.F32(o + at) : fallback;
        uint U(SchemaStruct def, int o, uint member) => Off(def, member) is >= 0 and var at ? pso.U32(o + at) : 0;
        byte B(SchemaStruct def, int o, uint member) => Off(def, member) is >= 0 and var at ? pso.Data[o + at] : (byte)0;
        (Vector2 Scale, Vector2 Offset, float Rotation) Uv(SchemaStruct def, int o)
        {
            if (MetaReader.Member(def, Transform) is not { } m || !pso.Structs.TryGetValue(m.Reference, out var t)) return (Vector2.One, Vector2.Zero, 0f);
            int at = o + m.Offset;
            Vector2 Pair(uint member, float fallback) => Off(t, member) is >= 0 and var p ? new(pso.F32(at + p), pso.F32(at + p + 4)) : new(fallback);
            return (Pair(0x50032cdc, 1f), Pair(0xa13c79ef, 0f), F(t, at, 0x77dd4010, 0f));
        }
        static bool Identity((Vector2 Scale, Vector2 Offset, float Rotation) x) =>
            MathF.Abs(x.Scale.X - 1) < 1e-6f && MathF.Abs(x.Scale.Y - 1) < 1e-6f && MathF.Abs(x.Offset.X) < 1e-6f && MathF.Abs(x.Offset.Y) < 1e-6f && MathF.Abs(x.Rotation) < 1e-6f;
        (uint[] Inks, float Dark, float Bright) Inks(SchemaStruct owner, int o, uint member)
        {
            if (MetaReader.Member(owner, member) is not { } m || !pso.Structs.TryGetValue(m.Reference, out var d)) return ([0, 0, 0], 0.1f, 0.55f);
            int at = o + m.Offset;
            return ([U(d, at, 0x368c8ac3), U(d, at, 0xb69e0ae8), U(d, at, 0xec69767e)], F(d, at, 0x258c2905, 0.1f), F(d, at, 0xb748aa61, 0.55f));
        }

        if (pso.Structs.TryGetValue(BaseStruct, out var baseDef) && pso.Structs.TryGetValue(ToneStruct, out var toneDef))
        {
            var bases = new Dictionary<uint, Vector3>();
            Vector3 Triple(SchemaStruct def, int o, uint member) => MetaReader.Member(def, member) is { } m ? new(pso.F32(o + m.Offset), pso.F32(o + m.Offset + 4), pso.F32(o + m.Offset + 8)) : Vector3.Zero;
            foreach (int o in pso.Objects(BaseStruct)) bases.TryAdd(U(baseDef, o, Name), Triple(baseDef, o, 0xd3b0dc1f));
            foreach (int o in pso.Objects(ToneStruct))
            {
                var start = bases.TryGetValue(U(toneDef, o, 0xec99182d), out var b) ? b : DefaultChromophore;
                _tones.TryAdd(U(toneDef, o, Name), Vector3.Clamp(start + Triple(toneDef, o, 0xd29361d0), Vector3.Zero, Vector3.One));
            }
        }

        if (!pso.Structs.TryGetValue(PresetStruct, out var presetDef) || !pso.Structs.TryGetValue(LayerStruct, out var layerDef) || !pso.Structs.TryGetValue(MaterialStruct, out var matDef)) return;
        var layers = new Dictionary<uint, int>();
        foreach (int o in pso.Objects(LayerStruct)) layers.TryAdd(U(layerDef, o, Name), o);
        var materials = new Dictionary<uint, int>();
        foreach (int o in pso.Objects(MaterialStruct)) materials.TryAdd(U(matDef, o, Name), o);
        if (MetaReader.Member(presetDef, 0x0bcbf2cf) is not { } list || !pso.Structs.TryGetValue(EntryStruct, out var entryDef)) return;
        foreach (int p in pso.Objects(PresetStruct))
        {
            int count = (int)pso.U32(p + list.Offset);
            if (count is <= 0 or > 64 || pso.Resolve(pso.U64(p + list.Offset + 8)) is not { } at) continue;
            var result = new List<OverlayLayer>();
            for (int k = 0; k < count; k++)
            {
                int r = at + k * entryDef.Size;
                if (B(entryDef, r, ClothingLibrary.Enable) == 0) continue;
                if (!layers.TryGetValue(U(entryDef, r, Name), out int la) || !materials.TryGetValue(U(layerDef, la, 0xd0d034f7), out int ma)) continue;
                byte mode = B(layerDef, la, ModeField);
                ulong mask = ClothingLibrary.TextureRef(pso, entryDef, r, 0xa5690cb7);
                if (mask == 0) mask = ClothingLibrary.TextureRef(pso, layerDef, la, 0xfaf8f32f);
                var uv = Uv(matDef, ma);
                if (Identity(uv) && Uv(layerDef, la) is var layerUv && !Identity(layerUv)) uv = layerUv;
                if (Uv(entryDef, r) is var own && !Identity(own)) uv = (uv.Scale * own.Scale, uv.Offset + own.Offset, uv.Rotation + own.Rotation);
                uint tint = B(entryDef, r, 0xf60ed35e) != 0 ? U(entryDef, r, 0x4ea8ce5c) : U(matDef, ma, Tint);
                var inks = B(entryDef, r, 0xf468dd2b) != 0 ? Inks(entryDef, r, 0xe6d0ea38) : Inks(matDef, ma, 0xf052b3d4);
                result.Add(new OverlayLayer(mode, F(entryDef, r, Opacity, 1f), F(matDef, ma, 0x1b4c7b84, 1f), mask, ClothingLibrary.TextureRef(pso, matDef, ma, 0x4fb2f346),
                    uv.Scale, uv.Offset, uv.Rotation, F(layerDef, la, Saturation, 1f), F(matDef, ma, Saturation, 1f), F(layerDef, la, 0x8ee22d6b, 0f), F(layerDef, la, 0x9a39b1a3, 1f),
                    new Vector3(F(matDef, ma, 0xc4aa266e, 0f), F(matDef, ma, 0xa26a90a6, 0f), F(matDef, ma, 0xec8428de, 0f)), B(matDef, ma, 0x02e58abf) != 0, tint, DefaultTintAmount,
                    inks.Inks, inks.Dark, inks.Bright)
                {
                    Normal = ClothingLibrary.TextureRef(pso, matDef, ma, TileNormal),
                    NormalStrength = F(matDef, ma, TileNormalStrength, 0f),
                });
            }
            if (result.Count > 0) _presets.TryAdd(U(presetDef, p, Name), (B(presetDef, p, ClothingLibrary.Zone), [.. result]));
        }
        if (pso.Structs.TryGetValue(GroupStruct, out var groupDef) && MetaReader.Member(groupDef, 0xaf0c4d1c) is { } items && pso.Structs.TryGetValue(GroupItemStruct, out var itemDef))
            foreach (int g in pso.Objects(GroupStruct))
            {
                int n = pso.U16(g + items.Offset + 8);
                if (n is <= 0 or > 64 || pso.Resolve(pso.U64(g + items.Offset)) is not { } at) continue;
                _groups.TryAdd(U(groupDef, g, Name), [.. Enumerable.Range(0, n).Select(k => (U(itemDef, at + k * itemDef.Size, 0xb13f2c2f), F(itemDef, at + k * itemDef.Size, Opacity, 1f)))]);
            }
    }

    public IEnumerable<(byte Zone, OverlayLayer Layer)> Resolve(uint name, float opacity)
    {
        if (_presets.TryGetValue(name, out var preset))
        {
            foreach (var l in preset.Layers) yield return (preset.Zone, l with { Opacity = l.Opacity * opacity });
            yield break;
        }
        if (!_groups.TryGetValue(name, out var group)) yield break;
        foreach (var (member, weight) in group)
            if (_presets.TryGetValue(member, out var p))
                foreach (var l in p.Layers) yield return (p.Zone, l with { Opacity = l.Opacity * weight * opacity });
    }

    public Vector3 Chromophore(uint tone) =>
        _tones.TryGetValue(tone, out var c) ? c : _tones.TryGetValue(DefaultTone, out var d) ? d : DefaultChromophore;

    private static SkinAlbedoLut? LoadLut(string root, IReadOnlyList<IndexEntry> index)
    {
        foreach (var e in index.Where(e => e.Archive == "textures.rpf" && e.Category == AssetCategory.TextureDicts))
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive));
                foreach (var (tp, t) in TextureDictionary.Read(r))
                    if (t.Name.Equals(LutName, StringComparison.OrdinalIgnoreCase) && DecodeLut(r, tp) is { } lut) return lut;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        return null;
    }

    private static SkinAlbedoLut? DecodeLut(RageResource r, int tp)
    {
        int w = r.U16(tp + 0x38), h = r.U16(tp + 0x3a), d = r.U16(tp + 0x3c);
        if (r.Sys[tp + 0x3f] != LutFormat || w % Block != 0 || h % Block != 0 || d % Block != 0 || r.GfxOff(r.U64(tp + 0x18)) is not { } g || g + 8L * w * h * d > r.Gfx.Length) return null;
        int bx = w / Block, by = h / Block;
        var values = new Vector3[w * h * d];
        for (int z = 0; z < d; z++)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int inner = 0;
                    for (int k = 0; k < 3; k++)
                        inner |= ((x >> k) & 1) << (3 * k) | ((z >> k) & 1) << (3 * k + 1) | ((y >> k) & 1) << (3 * k + 2);
                    int element = (((z / Block) * by + y / Block) * bx + x / Block) * Block * Block * Block + inner;
                    int o = g + 8 * element;
                    float C(int c) => (float)BitConverter.UInt16BitsToHalf(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(r.Gfx.AsSpan(o + 2 * c)));
                    values[(z * h + y) * w + x] = new Vector3(C(0), C(1), C(2));
                }
        return new SkinAlbedoLut(w, h, d, values);
    }
}
