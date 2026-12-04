/* RAGEFORGE - Font Metrics */

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Ui;

public readonly record struct GlyphMetric(uint Codepoint, float X, float Y, float Width, float Height, float OffsetX, float OffsetY, float Advance);

public readonly record struct KerningPair(uint First, uint Second, float Amount);

public sealed record FontMetricTable(uint LineHeight, uint Baseline, uint AtlasWidth, uint AtlasHeight, IReadOnlyList<GlyphMetric> Glyphs, IReadOnlyList<KerningPair> Kernings)
{
    public uint CodepointMin => Glyphs.Count > 0 ? Glyphs.Min(g => g.Codepoint) : 0;
    public uint CodepointMax => Glyphs.Count > 0 ? Glyphs.Max(g => g.Codepoint) : 0;
}

public static class FontMetrics
{
    public const uint Root = 0x8731ec16;
    public const uint LineHeight = 0x4fdc5878;
    public const uint Baseline = 0x0ca84b94;
    public const uint AtlasWidth = 0x64610114;
    public const uint AtlasHeight = 0x81c53be8;
    public const uint Glyphs = 0x2315b01c;
    public const uint Kernings = 0x571dd624;
    public const uint Codepoint = 0xe30a73b2;
    public const uint GlyphX = 0x4aa61533;
    public const uint GlyphY = 0x38cf7186;
    public const uint GlyphWidth = 0x7bbecfe4;
    public const uint GlyphHeight = 0xf187b0d3;
    public const uint OffsetX = 0x8b7a3589;
    public const uint OffsetY = 0x217964e7;
    public const uint Advance = 0x36303cca;
    public const uint First = 0xa3b7a4fe;
    public const uint Second = 0xde1dab1e;
    public const uint Amount = 0x028675d8;

    private static JsonNode? Field(JsonNode? node, uint hash) => node?[FieldNames.Of(hash)];

    private static uint U(JsonNode? node, uint hash) => MetaJson.U(Field(node, hash)) ?? 0;

    private static float F(JsonNode? node, uint hash) => MetaJson.F(Field(node, hash)) ?? 0;

    public static FontMetricTable? Read(MetaJson meta)
    {
        int? at = meta.Objects(Root).Cast<int?>().FirstOrDefault();
        if (at is not { } o || meta.Object(Root, o) is not { } root) return null;
        var glyphs = MetaJson.Items(Field(root, Glyphs)).Select(g => new GlyphMetric(U(g, Codepoint), F(g, GlyphX), F(g, GlyphY), F(g, GlyphWidth), F(g, GlyphHeight), F(g, OffsetX), F(g, OffsetY), F(g, Advance))).ToList();
        var kernings = MetaJson.Items(Field(root, Kernings)).Select(k => new KerningPair(U(k, First), U(k, Second), F(k, Amount))).ToList();
        return new FontMetricTable(U(root, LineHeight), U(root, Baseline), U(root, AtlasWidth), U(root, AtlasHeight), glyphs, kernings);
    }

    public static string ToBmFont(FontMetricTable f, string face, string page)
    {
        var sb = new StringBuilder();
        string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        sb.Append(CultureInfo.InvariantCulture, $"info face=\"{face}\" size={f.LineHeight} bold=0 italic=0 charset=\"\" unicode=1 stretchH=100 smooth=1 aa=1 padding=0,0,0,0 spacing=0,0\n");
        sb.Append(CultureInfo.InvariantCulture, $"common lineHeight={f.LineHeight} base={f.Baseline} scaleW={f.AtlasWidth} scaleH={f.AtlasHeight} pages=1 packed=0\n");
        sb.Append(CultureInfo.InvariantCulture, $"page id=0 file=\"{page}\"\n");
        sb.Append(CultureInfo.InvariantCulture, $"chars count={f.Glyphs.Count}\n");
        foreach (var g in f.Glyphs)
            sb.Append(CultureInfo.InvariantCulture, $"char id={g.Codepoint} x={N(g.X)} y={N(g.Y)} width={N(g.Width)} height={N(g.Height)} xoffset={N(g.OffsetX)} yoffset={N(g.OffsetY)} xadvance={N(g.Advance)} page=0 chnl=15\n");
        if (f.Kernings.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"kernings count={f.Kernings.Count}\n");
            foreach (var k in f.Kernings)
                sb.Append(CultureInfo.InvariantCulture, $"kerning first={k.First} second={k.Second} amount={N(k.Amount)}\n");
        }
        return sb.ToString();
    }
}
