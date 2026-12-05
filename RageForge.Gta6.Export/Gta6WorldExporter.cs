/* RAGEFORGE - GTA VI World Exporter */

using System.Numerics;
using RageForge.Gta5.Writers;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Export;

public static class Gta6WorldExporter
{
    private static readonly (float Speed, byte R, byte G, byte B)[] SpeedClasses =
        [(6f, 120, 120, 120), (12f, 70, 160, 220), (16f, 90, 200, 90), (20f, 240, 200, 60), (float.MaxValue, 230, 80, 60)];

    public static byte[] HeightMapPng(HeightMap map)
    {
        var rgba = new byte[map.Width * map.Height * 4];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                byte v = map.Sample(x, y);
                int o = ((map.Height - 1 - y) * map.Width + x) * 4;
                rgba[o] = rgba[o + 1] = rgba[o + 2] = v;
                rgba[o + 3] = 255;
            }
        return PngWriter.Write(rgba, (uint)map.Width, (uint)map.Height);
    }

    public static string Describe(HeightMap map) =>
        $"{map.Width} x {map.Height} samples, {map.CellSize:F2} m each, X {map.Min.X}..{map.Max.X}, Y {map.Min.Y}..{map.Max.Y}, height {map.Min.Z}..{map.Max.Z} m (step {(map.Max.Z - map.Min.Z) / 255f:F2} m), sea value {map.Fill}, north up";

    public static (byte[] Glb, int Segments) RoadsGlb(RoadNetwork roads)
    {
        var meshes = new List<GltfMesh>();
        var materials = new List<GltfMaterial>();
        var parts = SpeedClasses.Select(_ => (Positions: new List<Vector3>(), Indices: new List<uint>())).ToArray();
        int segments = 0;
        foreach (var (from, to, link) in roads.Segments())
        {
            var along = to.Position - from.Position;
            if (along.LengthSquared() < 1e-4f) continue;
            var across = Vector3.Cross(along, Vector3.UnitZ);
            if (across.LengthSquared() < 1e-8f) continue;
            var side = Vector3.Normalize(across) * MathF.Max(1.5f, 1.75f * (link.LanesTo + link.LanesFrom));
            float speed = MathF.Max(from.SpeedLimit, to.SpeedLimit);
            int k = Array.FindIndex(SpeedClasses, c => speed <= c.Speed);
            if (k < 0) k = SpeedClasses.Length - 1;
            var (positions, indices) = parts[k];
            uint start = (uint)positions.Count;
            positions.AddRange([from.Position - side, from.Position + side, to.Position + side, to.Position - side]);
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
            segments++;
        }
        for (int k = 0; k < SpeedClasses.Length; k++)
        {
            if (parts[k].Indices.Count == 0) continue;
            var c = SpeedClasses[k];
            materials.Add(new GltfMaterial($"speed_up_to_{(c.Speed == float.MaxValue ? "max" : c.Speed.ToString("0"))}_ms",
                PngWriter.Write([c.R, c.G, c.B, 255], 1, 1), null, GltfAlpha.Opaque));
            var uv = new Vector2[parts[k].Positions.Count];
            meshes.Add(new GltfMesh(materials[^1].Name, [.. parts[k].Positions], null, uv, [.. parts[k].Indices], materials.Count - 1));
        }
        return (GltfWriter.WriteGlb(meshes, materials), segments);
    }
}
