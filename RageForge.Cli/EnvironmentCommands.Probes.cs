/* RAGEFORGE - Interior Probe Commands */

using System.Numerics;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    public static int InteriorProbeData(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var set = InteriorProbes.Load(index, root);
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "interior_probes"))
            foreach (var p in set.Placed)
            {
                var (min, max) = p.Bounds();
                layer.Polygon([new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z)], w =>
                {
                    w.WriteString("kind", "interior_probe");
                    w.WriteString("interior", p.Interior.ToString("x8"));
                    w.WriteString("definition", p.DefinitionFile);
                    w.WriteNumber("instance", p.InstanceIndex);
                    w.WriteString("guid", p.Local.Guid.ToString("x16"));
                    w.WriteNumber("priority", p.Local.Priority);
                    WorldLayer.Vector(w, "centre", p.Centre);
                    WorldLayer.Vector(w, "half_extents", p.HalfExtents);
                    WorldLayer.Vector(w, "influence", p.Local.Influence);
                    WorldLayer.Number(w, "rotation_x", p.Rotation.X);
                    WorldLayer.Number(w, "rotation_y", p.Rotation.Y);
                    WorldLayer.Number(w, "rotation_z", p.Rotation.Z);
                    WorldLayer.Number(w, "rotation_w", p.Rotation.W);
                    WorldLayer.Number(w, "min_z", min.Z);
                    WorldLayer.Number(w, "max_z", max.Z);
                });
                meshes.Solid("interior_probe", (120, 200, 120), Matrix4x4.CreateFromQuaternion(p.Rotation) * Matrix4x4.CreateTranslation(p.Centre), -p.HalfExtents, p.HalfExtents);
            }
        meshes.Write(Path.Combine(output, "interior_probes.glb"));
        Console.WriteLine($"{set.Placed.Count:N0} interior probes placed from {set.Definitions:N0} interior definitions ({set.Placed.Select(p => (p.Interior, p.InstanceIndex)).Distinct().Count():N0} placed interiors), "
            + $"{set.UnplacedProbes:N0} probes of interiors never placed, {set.SharedFiles:N0} files with several interiors skipped -> {output}");
        return 0;
    }
}
