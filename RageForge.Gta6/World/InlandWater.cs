/* RAGEFORGE - Inland Water Tiles */

using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed record InlandWaterTile(string Name, string Kind, string MapFile, IndexEntry Drawable, Vector3 Position, Quaternion Rotation, float ScaleXY, float ScaleZ, Vector3? BoundsMin, Vector3? BoundsMax)
{
    public float HeightScale => BoundsMax is { } max && float.IsFinite(max.Z) && max.Z * ScaleZ > -0.01f ? MathF.Max(max.Z * ScaleZ, 0f) : 0f;

    public bool Sloped => HeightScale > InlandWater.FlatThreshold;

    public float SurfaceHeight(float v) => Position.Z + (2f * v - 1f) * HeightScale;
}

public static class InlandWater
{
    public const float TileSize = 64f;
    public const float FlatThreshold = 0.05f;
    public const string HeightTextureParameter = "waterheighttexture";
    public const string FlowTextureParameter = "flowtexture";
    public const string SurfaceTextureParameter = "watersurfacemaptexture";

    public static readonly IReadOnlyList<(string Code, string Kind)> Kinds =
    [
        ("rvr", "river"), ("cnl", "canal"), ("crk", "creek"), ("rsr", "reservoir"), ("glf", "golf course pond"), ("stm", "stream"), ("dtc", "ditch"), ("mill", "mill pond"),
        ("drn", "drain"), ("nuc", "power plant water"),
    ];

    public static string? KindOf(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.Contains("lod", StringComparison.Ordinal)) return null;
        int at = n.IndexOf("_water_", StringComparison.Ordinal);
        if (at < 0) return null;
        var parts = n[(at + 7)..].Split('_');
        if (parts.Length < 3 || parts[0].Length is < 2 or > 3 || !parts[0].All(char.IsAsciiLetterLower)) return null;
        return Kinds.FirstOrDefault(k => k.Code == parts[1]).Code;
    }

    public static (Vector3 Min, Vector3 Max)? Bounds(RageResource r)
    {
        if (r.Sys.Length < 0x4c) return null;
        var min = new Vector3(r.F32(0x30), r.F32(0x34), r.F32(0x38));
        var max = new Vector3(r.F32(0x40), r.F32(0x44), r.F32(0x48));
        static bool Sane(float v) => float.IsFinite(v) && MathF.Abs(v) < 1e5f && (v == 0 || MathF.Abs(v) > 1e-20f);
        if (!Sane(min.X) || !Sane(min.Y) || !Sane(min.Z) || !Sane(max.X) || !Sane(max.Y) || !Sane(max.Z)) return null;
        if (max.X < min.X || max.Y < min.Y || max.Z < min.Z) return null;
        return max.X - min.X > 1e-3f || max.Y - min.Y > 1e-3f || max.Z - min.Z > 1e-3f ? (min, max) : null;
    }

    public static List<InlandWaterTile> Load(IReadOnlyList<IndexEntry> index, string gameRoot, string archive = "levels.rpf")
    {
        var drawables = new Dictionary<uint, (string Name, string Kind, IndexEntry Entry)>();
        foreach (var e in index)
            if (e.Tag == "dr" && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && KindOf(e.Name) is { } kind)
                drawables.TryAdd(Joaat.Hash(e.Name), (e.Name, kind, e));
        string path = Path.Combine(gameRoot, archive);
        var placed = new System.Collections.Concurrent.ConcurrentBag<(uint Archetype, MapEntity Entity, string File)>();
        var metas = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)).ToList();
        Parallel.ForEach(metas, () => RageResource.OpenShared(path), (e, _, f) =>
        {
            try
            {
                if (MapPlacement.Parse(e.Load(f, false)) is not { IsInterior: false } map) return f;
                var inside = map.Interiors.SelectMany(i => i.Entities).ToHashSet();
                for (int i = 0; i < map.Entities.Count; i++)
                    if (!inside.Contains(i) && drawables.ContainsKey(map.Entities[i].Archetype)) placed.Add((map.Entities[i].Archetype, map.Entities[i], e.Display));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            return f;
        }, f => f.Dispose());
        var bounds = new System.Collections.Concurrent.ConcurrentDictionary<uint, (Vector3, Vector3)?>();
        Parallel.ForEach(placed.Select(p => p.Archetype).Distinct(), () => RageResource.OpenShared(path), (a, _, f) =>
        {
            try { bounds[a] = Bounds(drawables[a].Entry.Load(f, false)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { bounds[a] = null; }
            return f;
        }, f => f.Dispose());
        return [.. placed.Select(p =>
        {
            var (name, kind, entry) = drawables[p.Archetype];
            var b = bounds.GetValueOrDefault(p.Archetype);
            return new InlandWaterTile(name, kind, p.File, entry, p.Entity.Position, p.Entity.Rotation, p.Entity.ScaleXY, p.Entity.ScaleZ, b?.Item1, b?.Item2);
        }).OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.Position.X)];
    }
}
