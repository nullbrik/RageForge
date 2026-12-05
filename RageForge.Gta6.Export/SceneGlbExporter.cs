/* RAGEFORGE - Scene glTF Exporter */

using System.Numerics;
using RageForge.Gta5.Writers;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Export;

public sealed record SceneGlb(byte[] Glb, int Models, int Instances, int Meshes);

public static class SceneGlbExporter
{
    public const uint TextureSize = 1024;

    public const float DefaultRadius = 100f;

    public static SceneGlb Write(IReadOnlyList<SceneModel> models, IEnumerable<SceneInstance> instances, CancellationToken ct = default)
    {
        var scene = new Gta6Scene();
        var ranges = new (int First, int Count)?[models.Count];
        var nodes = new List<GltfNode>();
        int placed = 0;
        foreach (var instance in instances)
        {
            ct.ThrowIfCancellationRequested();
            if (instance.Model < 0 || instance.Model >= models.Count) continue;
            var model = models[instance.Model];
            if (ranges[instance.Model] is not { } range)
            {
                int first = scene.Meshes.Count;
                foreach (var mesh in model.Meshes)
                    scene.Add(mesh, null, Gta6Glb.TextureName(mesh, string.Empty));
                range = (first, scene.Meshes.Count - first);
                ranges[instance.Model] = range;
            }
            if (range.Count == 0) continue;
            string name = GltfWriter.SafeName(model.Name);
            for (int i = 0; i < range.Count; i++)
                nodes.Add(new GltfNode(name, range.First + i, instance.Transform));
            placed++;
        }
        if (nodes.Count == 0)
            throw new InvalidDataException("no geometry to export in this area.");
        var glb = GltfWriter.WriteGlb(scene.Meshes, scene.Materials.Materials, nodes: nodes);
        return new SceneGlb(glb, ranges.Count(r => r is { Count: > 0 }), placed, scene.Meshes.Count);
    }

    public static bool Within(Vector3 position, Vector2 center, float radius) =>
        Vector2.DistanceSquared(new Vector2(position.X, position.Y), center) <= radius * radius;
}
