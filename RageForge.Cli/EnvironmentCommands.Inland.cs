/* RAGEFORGE - Inland Water Commands */

using System.Numerics;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    public static int InlandWaterData(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var tiles = InlandWater.Load(index, root);
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "inland_water"))
            foreach (var t in tiles)
            {
                var q = t.Rotation.LengthSquared() > 1e-8f ? Quaternion.Normalize(t.Rotation) : Quaternion.Identity;
                var lo = t.BoundsMin is { } bmin ? bmin * new Vector3(t.ScaleXY, t.ScaleXY, t.ScaleZ) : new Vector3(-InlandWater.TileSize / 2, -InlandWater.TileSize / 2, 0);
                var hi = t.BoundsMax is { } bmax ? bmax * new Vector3(t.ScaleXY, t.ScaleXY, t.ScaleZ) : new Vector3(InlandWater.TileSize / 2, InlandWater.TileSize / 2, 0);
                var ring = new[] { new Vector3(lo.X, lo.Y, 0), new Vector3(hi.X, lo.Y, 0), new Vector3(hi.X, hi.Y, 0), new Vector3(lo.X, hi.Y, 0) }
                    .Select(v => Vector3.Transform(v, q) + t.Position).ToArray();
                string kind = InlandWater.Kinds.FirstOrDefault(k => k.Code == t.Kind).Kind ?? t.Kind;
                layer.Polygon(ring, w =>
                {
                    w.WriteString("kind", "inland_water");
                    w.WriteString("name", t.Name);
                    w.WriteString("water", kind);
                    w.WriteString("map_file", t.MapFile);
                    WorldLayer.Vector(w, "position", t.Position);
                    WorldLayer.Number(w, "rotation_x", t.Rotation.X);
                    WorldLayer.Number(w, "rotation_y", t.Rotation.Y);
                    WorldLayer.Number(w, "rotation_z", t.Rotation.Z);
                    WorldLayer.Number(w, "rotation_w", t.Rotation.W);
                    WorldLayer.Number(w, "scale_xy", t.ScaleXY);
                    WorldLayer.Number(w, "scale_z", t.ScaleZ);
                    if (t.BoundsMin is { } a) WorldLayer.Vector(w, "bounds_min", a);
                    if (t.BoundsMax is { } b) WorldLayer.Vector(w, "bounds_max", b);
                    WorldLayer.Number(w, "height_scale", t.HeightScale);
                    w.WriteBoolean("sloped", t.Sloped);
                    w.WriteString("height_texture", "z = position z + (2 v - 1) * height_scale, v from the tile's waterheighttexture (0 = no water), UV0 = (x / 64, -y / 64) on surface vertices");
                });
                meshes.Polygon(t.Sloped ? "inland_sloped" : "inland_flat", t.Sloped ? ((byte)230, (byte)140, (byte)60) : ((byte)60, (byte)190, (byte)210), ring);
            }
        meshes.Write(Path.Combine(output, "inland_water.glb"));
        var kinds = tiles.GroupBy(t => t.Kind).OrderByDescending(g => g.Count()).Select(g => $"{InlandWater.Kinds.FirstOrDefault(k => k.Code == g.Key).Kind ?? g.Key} {g.Count()}");
        Console.WriteLine($"{tiles.Count:N0} inland water tiles placed ({tiles.Select(t => t.Name).Distinct().Count():N0} drawables; {string.Join(", ", kinds)}), {tiles.Count(t => t.Sloped):N0} sloped, "
            + $"{tiles.Count(t => t.BoundsMax is null):N0} without bounds -> {output}");
        return 0;
    }
}
