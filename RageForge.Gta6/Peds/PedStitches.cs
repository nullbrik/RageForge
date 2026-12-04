/* RAGEFORGE - Ped Stitches */

using System.Globalization;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public sealed class PedStitches
{
    private const string Archive = "textures.rpf";
    private const string CacheName = "ped_stitches.txt";

    public required DecodedTexture Colour { get; init; }
    public required DecodedTexture Surface { get; init; }
    public required DecodedTexture Normal { get; init; }

    public static PedStitches? Load(string root, IReadOnlyList<IndexEntry> index, string cacheDir)
    {
        string cache = Path.Combine(cacheDir, CacheName);
        ulong? known = null;
        try
        {
            if (File.Exists(cache) && ulong.TryParse(File.ReadAllText(cache).Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var offset)) known = offset;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        var dictionaries = index.Where(e => e.Archive == Archive && e.Category == AssetCategory.TextureDicts).OrderBy(e => e.Offset == known ? 0 : 1).ToList();
        foreach (var e in dictionaries)
        {
            try
            {
                var textures = TextureDictionary.Read(e.Load(Path.Combine(root, e.Archive))).Values.ToList();
                DecodedTexture? Named(string name) => textures.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Decode();
                if (Named("ped_stitches_d") is not { } colour) continue;
                if (Named("ped_stitches_ma") is not { } surface || Named("ped_stitches_n") is not { } normal) return null;
                if (surface.Width != colour.Width || surface.Height != colour.Height || normal.Width != colour.Width || normal.Height != colour.Height) return null;
                try
                {
                    Directory.CreateDirectory(cacheDir);
                    File.WriteAllText(cache, e.Offset.ToString("x", CultureInfo.InvariantCulture));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
                return new PedStitches { Colour = colour, Surface = surface, Normal = normal };
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        return null;
    }

    public static System.Numerics.Vector4 Sample(DecodedTexture t, float u, float v)
    {
        int w = (int)t.Width, h = (int)t.Height;
        float x = Math.Clamp(u, 0f, 1f) * w - 0.5f, y = v * h - 0.5f;
        if (!float.IsFinite(y)) return default;
        float x0 = MathF.Floor(x), y0 = MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        var a = Texel(t, (int)x0, (int)y0, w, h);
        var b = Texel(t, (int)x0 + 1, (int)y0, w, h);
        var c = Texel(t, (int)x0, (int)y0 + 1, w, h);
        var d = Texel(t, (int)x0 + 1, (int)y0 + 1, w, h);
        return System.Numerics.Vector4.Lerp(System.Numerics.Vector4.Lerp(a, b, fx), System.Numerics.Vector4.Lerp(c, d, fx), fy);
    }

    private static System.Numerics.Vector4 Texel(DecodedTexture t, int x, int y, int w, int h)
    {
        int o = 4 * (((y % h) + h) % h * w + Math.Clamp(x, 0, w - 1));
        return new System.Numerics.Vector4(t.Rgba[o], t.Rgba[o + 1], t.Rgba[o + 2], t.Rgba[o + 3]) / 255f;
    }
}
