/* RAGEFORGE - Surface Inference */

using System.Numerics;

namespace RageForge.Gta6.World;

public sealed class SurfaceGeometry
{
    public double Area;
    public double Up;
    public double Vertical;
    public double HeightSum;
    public double Low;
    public double RoadOn;
    public double RoadTotal;
    public int Files;

    public double MeanZ => Area > 0 ? HeightSum / Area : 0;
    public double UpShare => Area > 0 ? Up / Area : 0;
    public double VerticalShare => Area > 0 ? Vertical / Area : 0;
    public double LowShare => Area > 0 ? Low / Area : 0;
    public double? RoadShare => RoadTotal > 3000 ? RoadOn / RoadTotal : null;

    public void Merge(SurfaceGeometry o)
    {
        Area += o.Area; Up += o.Up; Vertical += o.Vertical; HeightSum += o.HeightSum; Low += o.Low; RoadOn += o.RoadOn; RoadTotal += o.RoadTotal; Files += o.Files;
    }
}

public sealed record SurfaceCategory(ushort Id, string Category, string Confidence, int Round, double AreaShare, SurfaceGeometry Geometry,
    IReadOnlyDictionary<string, double> Plants, int PlantSamples, IReadOnlyDictionary<string, double> Props, int PropSamples, int LinkSamples, double LinkRatio, double TrackShare);

public sealed class RoadRaster
{
    public const float TileSize = 128f;
    public const int Pixels = 256;
    private readonly Dictionary<(int, int), ulong[]> _tiles = [];

    public int Tiles => _tiles.Count;

    private static (int, int, int) Locate(float x, float y)
    {
        int tx = (int)MathF.Floor(x / TileSize), ty = (int)MathF.Floor(y / TileSize);
        int u = Math.Clamp((int)((x - tx * TileSize) / TileSize * Pixels), 0, Pixels - 1);
        int v = Math.Clamp((int)((y - ty * TileSize) / TileSize * Pixels), 0, Pixels - 1);
        return (tx, ty, v * Pixels + u);
    }

    public void Set(float x, float y)
    {
        var (tx, ty, i) = Locate(x, y);
        if (!_tiles.TryGetValue((tx, ty), out var tile)) _tiles[(tx, ty)] = tile = new ulong[Pixels * Pixels / 64];
        tile[i >> 6] |= 1UL << (i & 63);
    }

    public bool Get(float x, float y)
    {
        var (tx, ty, i) = Locate(x, y);
        return _tiles.TryGetValue((tx, ty), out var tile) && (tile[i >> 6] >> (i & 63) & 1) != 0;
    }

    public void Fill(IReadOnlyList<Vector3> polygon)
    {
        float step = TileSize / Pixels;
        for (int k = 1; k + 1 < polygon.Count; k++)
        {
            Vector3 a = polygon[0], b = polygon[k], c = polygon[k + 1];
            float x0 = MathF.Min(a.X, MathF.Min(b.X, c.X)), x1 = MathF.Max(a.X, MathF.Max(b.X, c.X));
            float y0 = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), y1 = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
            if (x1 - x0 > 500 || y1 - y0 > 500) continue;
            for (float y = MathF.Floor(y0 / step) * step + step / 2; y <= y1; y += step)
                for (float x = MathF.Floor(x0 / step) * step + step / 2; x <= x1; x += step)
                    if (SurfaceInference.HeightAt(a, b, c, x, y, 1e-6) is not null) Set(x, y);
        }
    }
}

public static class SurfaceInference
{
    public static double? HeightAt(Vector3 a, Vector3 b, Vector3 c, double x, double y, double eps)
    {
        double d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
        if (Math.Abs(d) < 1e-12) return null;
        double l0 = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) / d;
        double l1 = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) / d;
        double l2 = 1 - l0 - l1;
        if (l0 < -eps || l1 < -eps || l2 < -eps) return null;
        return l0 * a.Z + l1 * b.Z + l2 * c.Z;
    }

    public static bool IsLocal(Vector3 min, Vector3 max) =>
        MathF.Abs(min.X) < 400 && MathF.Abs(min.Y) < 400 && MathF.Abs(max.X) < 400 && MathF.Abs(max.Y) < 400;

    public static void AddTriangle(Dictionary<ushort, SurfaceGeometry> stats, ushort id, Vector3 a, Vector3 b, Vector3 c, RoadRaster? roads)
    {
        var n = Vector3.Cross(b - a, c - a);
        double area = n.Length() / 2.0;
        if (area < 1e-4) return;
        if (!stats.TryGetValue(id, out var s)) stats[id] = s = new SurfaceGeometry();
        double nz = Math.Abs(n.Z) / (2 * area);
        double z = (a.Z + b.Z + c.Z) / 3.0;
        s.Area += area;
        s.HeightSum += area * z;
        if (nz > 0.8) s.Up += area;
        if (nz < 0.3) s.Vertical += area;
        if (z < 4) s.Low += area;
        double flat = Math.Abs(n.Z) / 2.0;
        if (roads is not null && flat >= 1e-3)
        {
            s.RoadTotal += flat;
            if (roads.Get((a.X + b.X + c.X) / 3f, (a.Y + b.Y + c.Y) / 3f)) s.RoadOn += flat;
        }
    }

    private static readonly (string Key, string Family)[] PlantFamilies =
    [
        ("_water", "wet"), ("duckweed", "wet"), ("reed", "wet"), ("marsh", "wet"), ("mangrove", "wet"),
        ("ocean", "seabed"), ("seagrass", "seabed"), ("barnacle", "seabed"), ("_uw", "seabed"), ("algae", "seabed"), ("coral", "seabed"),
        ("beach", "sand"), ("sand", "sand"), ("dune", "sand"), ("crack", "paved"), ("litter", "paved"), ("asphalt", "paved"),
        ("mulch", "forest"), ("leaves", "forest"), ("fern", "forest"), ("needle", "forest"), ("twig", "forest"), ("stick", "forest"),
        ("debris", "debris"), ("grass", "grass"), ("weed", "grass"), ("flower", "grass"),
        ("rock", "rock"), ("pebble", "rock"), ("stone", "rock"), ("bush", "shrub"), ("shrub", "shrub"),
    ];

    private static readonly (string Key, string Family)[] PropFamilies =
    [
        ("reflector", "road-edge"), ("bollard", "sidewalk"), ("barrier", "barrier"), ("fence", "fence"), ("inwater", "water"), ("rail", "rail"),
        ("rock", "rock"), ("tree", "tree"), ("palm", "tree"), ("veg_", "veg"), ("bush", "veg"),
    ];

    public static string PlantFamily(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var (key, family) in PlantFamilies)
            if (n.Contains(key)) return family;
        return "other";
    }

    public static string PropFamily(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var (key, family) in PropFamilies)
            if (n.Contains(key)) return family;
        return "other";
    }

    public static (int Total, Dictionary<string, double> Shares) Shares(IReadOnlyDictionary<string, int>? counts, Func<string, string> family)
    {
        var shares = new Dictionary<string, double>();
        if (counts is null) return (0, shares);
        int total = counts.Values.Sum();
        foreach (var (name, n) in counts)
            shares[family(name)] = shares.GetValueOrDefault(family(name)) + n;
        if (total > 0)
            foreach (var k in shares.Keys.ToList()) shares[k] /= total;
        return (total, shares);
    }

    public static List<SurfaceCategory> Infer(
        IReadOnlyDictionary<ushort, SurfaceGeometry> geometry,
        IReadOnlyDictionary<ushort, Dictionary<string, int>> plants,
        IReadOnlyDictionary<ushort, Dictionary<string, int>> props,
        IReadOnlyDictionary<ushort, (int Links, int Track)> links,
        ushort? generic = null)
    {
        double totalArea = geometry.Values.Sum(g => g.Area);
        int totalLinks = links.Values.Sum(l => l.Links);
        double Share(ushort id) => totalArea > 0 && geometry.TryGetValue(id, out var g) ? g.Area / totalArea : 0;
        var empty = new SurfaceGeometry();
        var result = new Dictionary<ushort, SurfaceCategory>();
        double P(Dictionary<string, double> m, string k) => m.GetValueOrDefault(k);

        SurfaceCategory Make(ushort id, string category, string confidence, int round)
        {
            var (pt, pf) = Shares(plants.GetValueOrDefault(id), PlantFamily);
            var (rt, rf) = Shares(props.GetValueOrDefault(id), PropFamily);
            var (nl, track) = links.GetValueOrDefault(id);
            double sh = Share(id);
            double ratio = sh > 0 && totalLinks > 0 ? (double)nl / totalLinks / sh : 0;
            return new SurfaceCategory(id, category, confidence, round, sh, geometry.GetValueOrDefault(id) ?? empty, pf, pt, rf, rt, nl, ratio, nl > 0 ? (double)track / nl : 0);
        }

        foreach (var (id, g) in geometry.OrderByDescending(p => p.Value.Area))
        {
            double up = g.UpShare, vert = g.VerticalShare, z = g.MeanZ, low = g.LowShare;
            var road = g.RoadShare;
            string? category =
                id == generic ? "generic / default surface (open ground, flat roofs, seabed)"
                : road >= 0.45 && up >= 0.9 ? "road surface (carriageway)"
                : road >= 0.3 ? "hard surface: road edges, kerbs and walls"
                : z < -20 && low > 0.95 ? "seabed / underwater ground"
                : vert >= 0.6 ? "walls / vertical building surface"
                : low > 0.9 && Math.Abs(z) < 6 && up > 0.9 ? "shore level ground (beach, shallows, quays)"
                : null;
            if (category is not null) result[id] = Make(id, category, road >= 0.5 ? "high" : "medium", 1);
        }

        foreach (var id in plants.Keys.Order())
        {
            var (total, sh) = Shares(plants[id], PlantFamily);
            if (total < 30) continue;
            double meanZ = geometry.TryGetValue(id, out var g) ? g.MeanZ : 0;
            double veg = P(sh, "grass") + P(sh, "shrub"), forest = P(sh, "forest") + P(sh, "shrub"), hard = P(sh, "paved") + P(sh, "debris");
            string? category =
                P(sh, "seabed") >= 0.45 && meanZ < 0 ? "seabed / underwater ground"
                : P(sh, "sand") >= 0.4 ? "sand / beach"
                : P(sh, "grass") >= 0.55 ? "grass / vegetated soil"
                : forest >= 0.5 ? "forest floor / undergrowth soil"
                : veg >= 0.5 ? "grass / vegetated soil"
                : hard >= 0.5 ? "paved or hard ground"
                : P(sh, "rock") >= 0.35 ? "rocky ground"
                : null;
            if (category is null) continue;
            bool strong = sh.Values.DefaultIfEmpty(0).Max() >= 0.55;
            if (result.TryGetValue(id, out var known))
            {
                if (known.Category.StartsWith("generic", StringComparison.Ordinal))
                    result[id] = known with { Category = $"{known.Category}; most common plant cover: {category.Split(" /")[0]}" };
                continue;
            }
            result[id] = Make(id, category, strong ? "high" : "medium", 2);
        }

        foreach (var (id, g) in geometry)
        {
            if (result.ContainsKey(id)) continue;
            double sh = Share(id);
            var (nl, track) = links.GetValueOrDefault(id);
            double ratio = sh > 0 && totalLinks > 0 ? (double)nl / totalLinks / sh : 0;
            double trackShare = nl > 0 ? (double)track / nl : 0;
            var (pt, pf) = Shares(props.GetValueOrDefault(id), PropFamily);
            var (gt, gf) = Shares(plants.GetValueOrDefault(id), PlantFamily);
            double up = g.UpShare, vert = g.VerticalShare, z = g.MeanZ, low = g.LowShare;
            double gmax = gf.Values.DefaultIfEmpty(0).Max();
            (string, string)? pick = null;
            if (nl >= 20 && ratio >= 3)
                pick = trackShare >= 0.4 ? ("dirt track / unpaved road (off-road path links run on it)", "medium")
                    : ("road / drivable surface (path links run on it)", ratio >= 6 || P(pf, "road-edge") >= 0.2 ? "medium" : "low");
            else if (vert >= 0.5 && ratio < 0.3) pick = ("walls / vertical structure", vert >= 0.55 ? "medium" : "low");
            else if (z < -3 && low >= 0.85 && up >= 0.85)
                pick = (Math.Max(P(gf, "rock"), P(pf, "rock")) >= 0.3 ? "rocky seabed / coastal shallows" : "seabed / underwater ground",
                    P(gf, "seabed") + P(gf, "rock") >= 0.5 && gt >= 30 ? "medium" : "low");
            else if (gt >= 10 && P(gf, "wet") >= 0.3 && z < 8) pick = ("wetland / swamp ground", "low");
            else if (gt >= 15 && gmax >= 0.35)
            {
                string top = gf.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).First().Key;
                string? c = top switch
                {
                    "grass" or "shrub" => "grass / vegetated soil",
                    "forest" or "debris" => "forest floor / leaf litter",
                    "rock" => "rocky ground",
                    "paved" => "paved or hard ground",
                    "seabed" => "seabed / underwater ground",
                    "sand" => "sand / beach",
                    "wet" => "wetland / swamp ground",
                    _ => null,
                };
                if (c is not null) pick = (c, "low");
            }
            else if (pt >= 15 && P(pf, "rock") >= 0.5) pick = ("rocky ground", "low");
            else if (pt >= 15 && P(pf, "tree") + P(pf, "veg") >= 0.6) pick = ("vegetated ground (trees and plants stand on it)", "low");
            else if (z is >= -2 and <= 3 && low >= 0.8 && up >= 0.9) pick = ("shoreline / water-edge ground", "low");
            else if (vert is >= 0.25 and < 0.5) pick = ("mixed structure (steps, ledges, walls)", "low");
            else if (up >= 0.95 && z > 2 && gt + pt + nl < 10) pick = ("flat hard surface (floors, roofs, platforms)", "low");
            if (pick is { } p) result[id] = Make(id, p.Item1, p.Item2, 3);
        }
        return [.. result.Values.OrderByDescending(c => c.AreaShare)];
    }
}
