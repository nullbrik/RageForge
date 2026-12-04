/* RAGEFORGE - Texture Gap Census */

namespace RageForge.Gta6.Ttpf;

public readonly record struct MaterialClass(string Class, string Source);

public static class TextureGapCensus
{
    private static bool Has(string n, params string[] keys) => keys.Any(n.Contains);

    public static string ShaderClass(string shaderName)
    {
        string n = shaderName.ToLowerInvariant();
        if (Has(n, "water", "ocean", "river")) return "water";
        if (Has(n, "vehicle_paint", "car_paint", "carpaint")) return "car_paint";
        if (Has(n, "vehicle_glass", "window")) return "window";
        if (Has(n, "terrain") && Has(n, "blend", "layer", "multi")) return "terrain_multilayer";
        if (Has(n, "decal")) return "decal";
        if (Has(n, "glass")) return "glass";
        if (Has(n, "emissive")) return "emissive";
        if (Has(n, "cutout", "alpha_test", "foliage", "leaves", "grass")) return "cutout";
        return "default";
    }

    public static MaterialClass Classify(string modelName, string shaderClass, string archive)
    {
        string n = modelName.ToLowerInvariant();
        string a = archive.ToLowerInvariant();
        bool interior = n.StartsWith("int_", StringComparison.Ordinal) || Has(n, "_int_", "interior");
        if (shaderClass == "water") return new("water", "shader");
        if (a.Contains("vehicle") || shaderClass is "car_paint" or "window") return new("vehicle", "shader / archive");
        if (a.Contains("ped")) return new("ped", "archive");
        if (interior) return new("interior", "name");
        if (shaderClass == "terrain_multilayer") return new("terrain", "shader (multilayer blend)");
        if (Has(n, "water", "river", "_lake", "ocean", "_pond", "_sea_")) return new("water", "name");
        if (Has(n, "terrain", "_trn", "seabed", "beach", "cliff", "_grnd", "ground")) return new("terrain", "name");
        if (n.StartsWith("veg_", StringComparison.Ordinal) || Has(n, "tree", "bush", "hedge", "grass", "plant", "foliage", "leaf", "leaves", "palm", "shrub", "flower", "_ivy", "weed", "cactus", "reed"))
            return new("foliage", "name");
        if (shaderClass == "cutout") return new("foliage", "shader (cutout)");
        if (Has(n, "road", "_rd_", "_rd0", "_rds", "street", "hwy", "freeway", "highway", "junc", "_jn_", "pavement", "sidewalk", "kerb", "curb", "crossing", "parking", "carpark", "rail", "track", "bridge", "tunnel", "lane"))
            return new("road", "name");
        if (Has(n, "verge", "embank", "dirt", "sand", "_hill", "rock", "slope", "_mud", "gravel", "dune", "_land", "field", "meadow", "mound"))
            return new("terrain", "name");
        if (Has(n, "bld", "build", "house", "shell", "facade", "roof", "wall", "apart", "tower", "store", "shop", "garage", "hotel", "motel", "office", "church", "station", "warehouse", "_hse", "_hs_", "mall", "factory", "hangar", "barn", "shed", "block", "condo", "_res_", "_dtl"))
            return new("building", "name");
        return shaderClass switch
        {
            "emissive" => new("prop", "default (emissive shader)"),
            "glass" => new("building", "shader (glass)"),
            "decal" => new("decal", "shader"),
            _ => new("prop", "default"),
        };
    }

    public static string SlotRole(uint param, uint dxgi, string shaderClass) => param switch
    {
        0xc8e8c282 => "base_colour",
        0x1e77bf4c or 0x84c69350 or 0x58b6e707 => "normal",
        0x4d56d7fe or 0x2bb2ede8 => "normal_atlas",
        0x739e3d0d => "packed_roughness_metal_ao",
        0xc6f46e79 => "detail_normal_or_mask",
        0x0df47048 => "detail_colour",
        0x7485dafb => "colour_with_alpha",
        0xf151c063 => "decal",
        0xd37026cb or 0x640111c6 => "dirt_mask",
        0xb9f4bdac => "grime",
        0x84d22f74 => "scratches",
        0xfb03ae36 => "mask_pack",
        0xde84c011 or 0x4c759bf1 or 0x27dbd2be or 0x7e1f7f44 or 0x1a016c7e => "normal (layer / detail, inferred)",
        0xc075f9b6 => "layer_blend_mask (inferred)",
        _ when dxgi is 29 or 72 or 75 or 78 or 91 or 99 => shaderClass == "emissive" ? "emissive" : "colour (sRGB, unnamed slot)",
        _ when dxgi == 83 => "normal",
        _ => "data (linear, unnamed slot)",
    };

    public static bool IsColourRole(string role) =>
        role is "base_colour" or "detail_colour" or "colour_with_alpha" or "emissive" or "colour (sRGB, unnamed slot)";

    public static string ColourSurface(float r255, float g255, float b255)
    {
        float r = r255 / 255f, g = g255 / 255f, b = b255 / 255f;
        float mx = MathF.Max(r, MathF.Max(g, b)), mn = MathF.Min(r, MathF.Min(g, b));
        float s = mx > 0 ? (mx - mn) / mx : 0;
        if (s < 0.13f || mx - mn < 0.04f)
            return mx < 0.30f ? "asphalt (dark grey)" : mx < 0.62f ? "concrete / rock (grey)" : "concrete / pale stone (light grey)";
        float d = mx - mn;
        float hue = mx == r ? 60f * ((g - b) / d) : mx == g ? 60f * ((b - r) / d + 2f) : 60f * ((r - g) / d + 4f);
        if (hue < 0) hue += 360f;
        return hue switch
        {
            >= 70f and < 170f => "grass / vegetation",
            >= 45f and < 70f => mx > 0.55f ? "dry grass / sand" : "dirt / dry grass",
            >= 15f and < 45f => mx > 0.62f && s < 0.45f ? "sand" : "dirt / soil",
            < 15f or >= 330f => "red soil / brick",
            >= 170f and < 260f => "water / blue-grey",
            _ => "other",
        };
    }

    private static readonly (string[] Keys, string Surface)[] NameSurfaces =
    [
        (["sand", "beach", "dune"], "sand"),
        (["grass", "lawn", "meadow", "field", "verge"], "grass"),
        (["mud", "swamp", "marsh"], "mud"),
        (["dirt", "soil", "track"], "dirt"),
        (["gravel", "ballast", "rail"], "gravel"),
        (["rock", "cliff", "stone", "boulder"], "rock"),
        (["asphalt", "tarmac", "road", "_rd_", "hwy", "freeway", "street", "parking", "carpark"], "asphalt"),
        (["concrete", "pavement", "sidewalk", "kerb", "curb", "plaza"], "concrete"),
        (["snow"], "snow"),
        (["water", "river", "lake"], "water"),
    ];

    public static string? NameSurface(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var (keys, surface) in NameSurfaces)
            if (Has(n, keys))
                return surface;
        return null;
    }

    public static GapStatus Worst(IEnumerable<GapStatus> statuses)
    {
        var all = statuses.ToList();
        if (all.Contains(GapStatus.Flat)) return GapStatus.Flat;
        if (all.Contains(GapStatus.LowMip)) return GapStatus.LowMip;
        return GapStatus.Ok;
    }

    public static float[]? MeanColour(TtpfStore store, TtpfTexture t, uint minDim = 16)
    {
        if (t.Layout is not { } l || store.BestMip(t) is not { } best) return null;
        uint m = best;
        while (m + 1 < l.Mips.Length && Math.Min(t.Width >> (int)(m + 1), t.Height >> (int)(m + 1)) >= minDim) m++;
        try
        {
            var (data, _) = store.ReadTexture(t, !l.SliceMajor && l.Slices == 1 ? l.MipSpan((int)m).End : t.Size);
            var image = TtpfDecoder.DecodeSlice(t, data, m, 0);
            var sum = new double[4];
            for (int i = 0; i + 3 < image.Rgba.Length; i += 4)
                for (int k = 0; k < 4; k++)
                    sum[k] += image.Rgba[i + k];
            double n = Math.Max(image.Rgba.Length / 4, 1);
            return [.. sum.Select(v => (float)Math.Round(v / n))];
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException)
        {
            return null;
        }
    }
}
