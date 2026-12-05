/* RAGEFORGE - Vehicle Plates */

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record PlateFont(float[] Box, int Columns, int Rows, uint Fill, uint Outline, bool OutlineOn, float[] Thresholds, IReadOnlyList<(byte Low, byte High)> Ranges);

public sealed record PlateDefinition(uint Name, ulong Albedo, ulong Normal, ulong FontAtlas, ulong FontNormal, int DigitStart, int LetterStart, int GlyphCount, int AtlasRows)
{
    public int BlankGlyph { get; init; } = 36;
    public PlateFont? Font { get; init; }
}

public sealed record ComposedPlate(uint Plate, string Text, RageForge.Gta6.Ttpf.DecodedTexture Albedo, RageForge.Gta6.Ttpf.DecodedTexture Normal);

public sealed record WindowTint(uint Name, uint Colour);

public sealed class VehiclePlates
{
    public const uint PlateStruct = 0xaf8b78f0;
    public const uint WindowTintStruct = 0xef71c095;
    public const uint Background = 0x48d0ceca;
    public const uint Fonts = 0x2b002c56;
    public const uint TextureAlbedo = 0x5d97c6ec;
    public const uint TextureNormal = 0xaa94cf1f;
    public const uint DigitStart = 0xff7488b5;
    public const uint LetterStart = 0x3e9dae19;
    public const uint GlyphCount = 0xaefc30ed;
    public const uint AtlasRows = 0xd5eb6c2a;
    public const uint TintColour = 0x5bdc13e3;
    public const ulong Placeholder = 0x5d7a3a87cc19967dUL;
    public const uint DefaultPlate = 0xe4df46d5;
    public const uint LayoutStruct = 0x47cb0e95;
    public const uint FormatStruct = 0x085e175b;
    public const uint PresetStruct = 0x27118382;
    public const uint BlankGlyph = 0x4e5a41f5;
    public const uint FontLayout = 0x8ed43d97;
    public const uint FontFormat = 0xacb5f505;
    public const uint TextBox = 0x3c152d7a;
    public const uint TextGrid = 0x4a624f27;
    public const uint TextFill = 0x65c55be6;
    public const uint TextOutline = 0x8e393a79;
    public const uint TextOutlineOn = 0xd72eb171;
    public const uint TextThresholds = 0x4a655433;
    public const uint CharRanges = 0x3e815469;
    public const uint PresetData = 0xa89914e5;
    public static readonly float[] DefaultBox = [0.073f, 0.288f, 0.927f, 0.696f];

    public required IReadOnlyList<PlateDefinition> Plates { get; init; }
    public required IReadOnlyList<WindowTint> WindowTints { get; init; }

    private static string K(uint h) => FieldNames.Of(h);
    private static string K(string name) => FieldNames.Of(FieldNames.Hash(name));

    public IReadOnlyDictionary<uint, uint> Presets { get; init; } = new Dictionary<uint, uint>();

    private sealed class Raw
    {
        public readonly ConcurrentDictionary<uint, JsonObject> Plates = new();
        public readonly ConcurrentDictionary<uint, JsonObject> Layouts = new();
        public readonly ConcurrentDictionary<uint, JsonObject> Formats = new();
        public readonly ConcurrentDictionary<uint, uint> Presets = new();
    }

    private static float[] Floats(JsonNode? n) => [.. MetaJson.Items(n).Select(MetaJson.F).OfType<float>()];

    private static PlateFont? FontOf(JsonObject? font, Raw raw)
    {
        if (font is null || (MetaJson.U64Of(font[K(TextureAlbedo)]) ?? 0) == 0) return null;
        uint Rgb(uint argb) => (argb >> 16 & 0xff) | (argb & 0xff00) | (argb & 0xff) << 16;
        var ranges = raw.Formats.TryGetValue(MetaJson.U(font[K(FontFormat)]) ?? 0, out var f)
            ? MetaJson.Items(f[K(CharRanges)]).Select(x => Floats(x)).Where(a => a.Length >= 2).Select(a => ((byte)a[0], (byte)Math.Max(a[0], a[1]))).ToList()
            : [];
        if (!raw.Layouts.TryGetValue(MetaJson.U(font[K(FontLayout)]) ?? 0, out var l))
            return new PlateFont(DefaultBox, 8, 1, 0x9e0000, 0xffffff, false, [0, 0], ranges);
        var box = Floats(l[K(TextBox)]);
        var grid = Floats(l[K(TextGrid)]);
        var th = Floats(l[K(TextThresholds)]);
        return new PlateFont(box.Length >= 4 ? box[..4] : DefaultBox, grid.Length >= 2 ? (int)Math.Clamp(grid[0], 1, 16) : 8, grid.Length >= 2 ? (int)Math.Clamp(grid[1], 1, 4) : 1,
            Rgb(MetaJson.U(l[K(TextFill)]) ?? 0), Rgb(MetaJson.U(l[K(TextOutline)]) ?? 0), l[K(TextOutlineOn)] is JsonValue v && v.TryGetValue<bool>(out var on) && on,
            th.Length >= 2 ? th[..2] : [0.48f, 0.51f], ranges);
    }

    private static void Read(MetaJson json, Raw raw, ConcurrentDictionary<uint, WindowTint> tints)
    {
        foreach (var p in json.All(PlateStruct))
            if (MetaJson.U(p[K("name")]) is { } n and not 0) raw.Plates.TryAdd(n, p);
        foreach (var p in json.All(LayoutStruct))
            if (MetaJson.U(p[K("name")]) is { } n and not 0) raw.Layouts.TryAdd(n, p);
        foreach (var p in json.All(FormatStruct))
            if (MetaJson.U(p[K("name")]) is { } n and not 0) raw.Formats.TryAdd(n, p);
        foreach (var p in json.All(PresetStruct))
            if (MetaJson.U(p[K("name")]) is { } n and not 0 && MetaJson.U(p[K(PresetData)]) is { } d) raw.Presets.TryAdd(n, d);
        foreach (var w in json.All(WindowTintStruct))
            if (MetaJson.U(w[K("name")]) is { } name and not 0)
                tints.TryAdd(name, new WindowTint(name, MetaJson.U(w[K(TintColour)]) ?? 0));
    }

    private static void Build(Raw raw, ConcurrentDictionary<uint, PlateDefinition> plates)
    {
        foreach (var p in raw.Plates.Values)
        {
            uint name = MetaJson.U(p[K("name")]) ?? 0;
            if (name == 0 || p[K(Background)] is not JsonObject bg || (MetaJson.U64Of(bg[K(TextureAlbedo)]) ?? 0) is not (> 0 and var albedo)) continue;
            var font = MetaJson.Items(p[K(Fonts)]).FirstOrDefault() as JsonObject;
            int I(uint h) => (int)(MetaJson.Integer(p[K(h)]) ?? 0);
            plates.TryAdd(name, new PlateDefinition(name, albedo, MetaJson.U64Of(bg[K(TextureNormal)]) ?? 0,
                MetaJson.U64Of(font?[K(TextureAlbedo)]) ?? 0, MetaJson.U64Of(font?[K(TextureNormal)]) ?? 0,
                I(DigitStart), Math.Max(10, I(LetterStart)), Math.Max(36, I(GlyphCount)), Math.Clamp(I(AtlasRows), 1, 8))
            { BlankGlyph = Math.Clamp(I(BlankGlyph), 36, 63), Font = FontOf(font, raw) });
        }
    }

    public static VehiclePlates Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var plates = new ConcurrentDictionary<uint, PlateDefinition>();
        var tints = new ConcurrentDictionary<uint, WindowTint>();
        var raw = new Raw();
        byte[] a = BitConverter.GetBytes(PlateStruct), b = BitConverter.GetBytes(WindowTintStruct);
        Parallel.ForEach(index.Where(e => e.Archive is "data.rpf" or "packs.rpf" && (e.Kind == ResourceKind.Pso || e.Kind == ResourceKind.Resource && e.Sub == "7a")), e =>
        {
            try
            {
                if (e.Kind == ResourceKind.Pso)
                {
                    var data = e.ReadAll(Path.Combine(gameRoot, e.Archive));
                    if ((data.AsSpan().IndexOf(a) >= 0 || data.AsSpan().IndexOf(b) >= 0) && PsoFile.Parse(data) is { } pso) Read(new MetaJson(pso), raw, tints);
                }
                else
                {
                    var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                    if (r.Sys.AsSpan().IndexOf(a) >= 0 || r.Sys.AsSpan().IndexOf(b) >= 0) Read(new MetaJson(new MetaReader(r)), raw, tints);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or FormatException) { }
        });
        Build(raw, plates);
        return new VehiclePlates
        {
            Presets = new Dictionary<uint, uint>(raw.Presets),
            Plates = [.. plates.Values.OrderBy(p => p.Name == DefaultPlate ? 0 : 1).ThenBy(p => p.Name)],
            WindowTints = [.. tints.Values.OrderBy(t => t.Name)],
        };
    }

    public static int Apply(IEnumerable<DecodedMesh> meshes, PlateDefinition plate, TextureCatalog catalog)
    {
        if (catalog.Decode(plate.Albedo) is not { } albedo) return 0;
        var normal = plate.Normal != 0 ? catalog.Decode(plate.Normal) : null;
        int n = 0;
        foreach (var m in meshes)
        {
            if (!IsPlate(m)) continue;
            m.Texture = albedo;
            m.TextureFallback = false;
            if (normal is not null) m.NormalMap = normal;
            n++;
        }
        return n;
    }

    public static readonly uint PlateShader = RageForge.Core.Hashing.Joaat.Hash("standard_vehicle_2lyr_licenseplate");

    public static bool IsPlate(DecodedMesh m) => m.TextureHash == Placeholder || m.TextureParams.Any(p => p.Hash == Placeholder) || m.Shader == PlateShader || m.TextureHashes is [Placeholder, ..];

    public PlateDefinition? Find(string query)
    {
        string q = query.Trim();
        if (q.Length == 0) return Plates.FirstOrDefault();
        uint id = uint.TryParse(q.Replace("0x", "", StringComparison.OrdinalIgnoreCase), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : 0;
        return Plates.FirstOrDefault(p => p.Name == id)
            ?? (Presets.TryGetValue(id, out var target) ? Plates.FirstOrDefault(p => p.Name == target) : null)
            ?? Plates.FirstOrDefault(p => p.Name == FieldNames.Hash(q.ToLowerInvariant()));
    }

    public static string SampleText(PlateFont font, uint seed)
    {
        int cells = Math.Clamp(font.Columns * font.Rows, 1, 16);
        if (font.Ranges.Count == 0) return "VI  2026".PadRight(cells)[..cells];
        uint state = seed * 0x9e3779b9u ^ 0x85ebca6bu;
        var chars = new char[cells];
        for (int i = 0; i < cells; i++)
        {
            if (i >= font.Ranges.Count) { chars[i] = ' '; continue; }
            var (low, high) = font.Ranges[i];
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            chars[i] = low >= high ? (char)low : (char)(low + state % (uint)(high - low + 1));
        }
        return new string(chars);
    }

    public static string FormatText(string text, PlateFont font)
    {
        int cells = Math.Clamp(font.Columns * font.Rows, 1, 16);
        var clean = text.ToUpperInvariant().Select(c => char.IsAsciiLetterOrDigit(c) || c == ' ' ? c : ' ').Take(cells).ToArray();
        if (clean.Length >= cells) return new string(clean);
        var result = Enumerable.Repeat(' ', cells).ToArray();
        int pad = (cells - clean.Length) / 2;
        for (int i = 0; i < clean.Length; i++) result[pad + i] = clean[i];
        return new string(result);
    }

    private static float Linear(byte b)
    {
        float x = b / 255f;
        return x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
    }

    private static byte Srgb(float x)
    {
        x = Math.Clamp(x, 0, 1);
        float y = x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1 / 2.4f) - 0.055f;
        return (byte)(y * 255 + 0.5f);
    }

    private static float Step(float a, float b, float x)
    {
        if (MathF.Abs(b - a) < 1e-6f) return x >= b ? 1 : 0;
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static float[] Sample(byte[] rgba, int w, int h, float u, float v)
    {
        float fx = Math.Clamp(Math.Clamp(u, 0, 1) * w - 0.5f, 0, w - 1), fy = Math.Clamp(Math.Clamp(v, 0, 1) * h - 0.5f, 0, h - 1);
        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        float tx = fx - x0, ty = fy - y0;
        var result = new float[4];
        for (int k = 0; k < 4; k++)
        {
            float a = rgba[4 * (y0 * w + x0) + k] + (rgba[4 * (y0 * w + x1) + k] - rgba[4 * (y0 * w + x0) + k]) * tx;
            float b = rgba[4 * (y1 * w + x0) + k] + (rgba[4 * (y1 * w + x1) + k] - rgba[4 * (y1 * w + x0) + k]) * tx;
            result[k] = (a + (b - a) * ty) / 255f;
        }
        return result;
    }

    public static (byte[] Albedo, byte[] Normal, string Text) Composite(PlateDefinition plate, byte[] background, byte[]? backgroundNormal, int w, int h,
        (byte[] Rgba, int W, int H)? sdf, (byte[] Rgba, int W, int H)? fontNormal, string? text, uint seed)
    {
        int bytes = 4 * w * h;
        var albedo = background[..bytes];
        var normal = backgroundNormal is { } bn && bn.Length >= bytes ? bn[..bytes] : Enumerable.Range(0, w * h).SelectMany(_ => new byte[] { 128, 128, 255, 255 }).ToArray();
        if (plate.Font is not { } font || sdf is not { } atlas) return (albedo, normal, "");
        string chars = text is { } t && t.Trim().Length > 0 ? FormatText(t, font) : SampleText(font, seed);
        int cols = Math.Max(1, font.Columns), rows = Math.Max(1, font.Rows);
        var glyphs = new int[cols * rows];
        for (int i = 0; i < glyphs.Length; i++)
        {
            char c = i < chars.Length ? chars[i] : ' ';
            glyphs[i] = c is >= '0' and <= '9' ? plate.DigitStart + (c - '0') : c is >= 'A' and <= 'Z' ? plate.LetterStart + (c - 'A') : plate.BlankGlyph;
        }
        float minU = font.Box[0], minV = font.Box[1], boxW = Math.Max(font.Box[2] - minU, 1e-4f), boxH = Math.Max(font.Box[3] - minV, 1e-4f);
        float atlasRows = Math.Max(1, plate.AtlasRows), scaleU = 1f / 16, scaleV = 1f / atlasRows * 0.96f;
        float[] fill = [Linear((byte)font.Fill), Linear((byte)(font.Fill >> 8)), Linear((byte)(font.Fill >> 16))];
        float[] outline = [Linear((byte)font.Outline), Linear((byte)(font.Outline >> 8)), Linear((byte)(font.Outline >> 16))];
        float aa = Math.Clamp(1.5f / Math.Max(boxW * w / cols, 8f), 0.012f, 0.06f);
        int x0 = Math.Clamp((int)MathF.Floor(minU * w), 0, w), x1 = Math.Clamp((int)MathF.Ceiling(font.Box[2] * w), 0, w);
        int y0 = Math.Clamp((int)MathF.Floor(minV * h), 0, h), y1 = Math.Clamp((int)MathF.Ceiling(font.Box[3] * h), 0, h);
        for (int py = y0; py < y1; py++)
        {
            float vn = ((py + 0.5f) / h - minV) / boxH;
            if (vn is < 0 or >= 1) continue;
            int gr = Math.Min((int)(vn * rows), rows - 1);
            float lv = vn * rows - MathF.Floor(vn * rows);
            for (int px = x0; px < x1; px++)
            {
                float un = ((px + 0.5f) / w - minU) / boxW;
                if (un is < 0 or >= 1) continue;
                int gc = Math.Min((int)(un * cols), cols - 1);
                int glyph = glyphs[gr * cols + gc];
                if (glyph >= plate.GlyphCount) continue;
                float lu = un * cols - MathF.Floor(un * cols);
                float gu = glyph % 16 / 16f + lu * scaleU, gv = glyph / 16 / atlasRows + lv * scaleV;
                float d = Sample(atlas.Rgba, atlas.W, atlas.H, gu, gv)[0];
                float mask;
                float[] colour;
                if (font.OutlineOn)
                {
                    float lo = MathF.Min(font.Thresholds[0], font.Thresholds[1]), hi = MathF.Max(font.Thresholds[0], font.Thresholds[1]);
                    mask = Step(lo - aa, lo + aa, d);
                    float f = Step(hi - aa, hi + aa, d);
                    colour = [outline[0] + (fill[0] - outline[0]) * f, outline[1] + (fill[1] - outline[1]) * f, outline[2] + (fill[2] - outline[2]) * f];
                }
                else
                {
                    mask = Step(0.5f - aa, 0.5f + aa, d);
                    colour = fill;
                }
                if (mask <= 1e-4f) continue;
                int o = 4 * (py * w + px);
                for (int k = 0; k < 3; k++)
                {
                    float bg = Linear(albedo[o + k]);
                    albedo[o + k] = Srgb(bg + (colour[k] - bg) * mask);
                }
                if (fontNormal is { } fnm)
                {
                    var s = Sample(fnm.Rgba, fnm.W, fnm.H, gu, gv);
                    float nx = Math.Clamp(normal[o] / 255f * 2 - 1 + (s[0] * 2 - 1) * mask, -0.98f, 0.98f);
                    float ny = Math.Clamp(normal[o + 1] / 255f * 2 - 1 + (s[1] * 2 - 1) * mask, -0.98f, 0.98f);
                    float nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
                    float len = MathF.Max(MathF.Sqrt(nx * nx + ny * ny + nz * nz), 1e-5f);
                    normal[o] = (byte)((nx / len * 0.5f + 0.5f) * 255 + 0.5f);
                    normal[o + 1] = (byte)((ny / len * 0.5f + 0.5f) * 255 + 0.5f);
                    normal[o + 2] = (byte)((nz / len * 0.5f + 0.5f) * 255 + 0.5f);
                }
            }
        }
        return (albedo, normal, chars);
    }

    public static ComposedPlate? Compose(PlateDefinition plate, TextureCatalog catalog, string? text, uint seed)
    {
        if (catalog.Decode(plate.Albedo) is not { } bg) return null;
        var bn = plate.Normal != 0 ? catalog.Decode(plate.Normal) : null;
        var sdf = plate.FontAtlas != 0 ? catalog.Decode(plate.FontAtlas) : null;
        var fn = plate.FontNormal != 0 ? catalog.Decode(plate.FontNormal) : null;
        int w = (int)bg.Width, h = (int)bg.Height;
        var (albedo, normal, chars) = Composite(plate, bg.Rgba, bn is { } n && n.Width == bg.Width && n.Height == bg.Height ? n.Rgba : null, w, h,
            sdf is { } s ? (s.Rgba, (int)s.Width, (int)s.Height) : null, fn is { } f ? (f.Rgba, (int)f.Width, (int)f.Height) : null, text, seed);
        ulong key = plate.Albedo ^ 0x7a7e_0000_0000_0000UL ^ (ulong)RageForge.Core.Hashing.Joaat.Hash(chars);
        return new ComposedPlate(plate.Name, chars,
            new RageForge.Gta6.Ttpf.DecodedTexture { Rgba = albedo, Width = bg.Width, Height = bg.Height, Mip = 0, Key = key },
            new RageForge.Gta6.Ttpf.DecodedTexture { Rgba = normal, Width = bg.Width, Height = bg.Height, Mip = 0, Key = key ^ 1 });
    }

    public static int Apply(IEnumerable<DecodedMesh> meshes, ComposedPlate plate)
    {
        int n = 0;
        foreach (var m in meshes)
        {
            if (!IsPlate(m)) continue;
            m.Texture = plate.Albedo;
            m.TextureFallback = false;
            m.NormalMap = plate.Normal;
            m.VertexTint = null;
            n++;
        }
        return n;
    }
}
