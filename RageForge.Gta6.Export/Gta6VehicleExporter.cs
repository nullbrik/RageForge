/* RAGEFORGE - GTA VI Vehicle Exporter */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Vehicles;

namespace RageForge.Gta6.Export;

public sealed record VehicleExportResult(string Glb, int Meshes, int Materials, int Joints, IReadOnlyList<string> Report);

public static class Gta6VehicleExporter
{
    public static AssembledVehicle Build(VehicleLibrary library, VehicleModelIndex models, TextureCatalog catalog, string modelName, VehicleBuildOptions options, out IndexEntry entry)
    {
        entry = models.Find(modelName) ?? throw new InvalidDataException($"no model named {modelName}");
        var body = entry.Load(Path.Combine(library.GameRoot, entry.Archive));
        var meshes = Drawable.ExtractMeshes(body, catalog);
        return VehicleBuild.Assemble(body, entry.Name, meshes, library, models, catalog, options);
    }

    public static VehicleExportResult Write(AssembledVehicle vehicle, string path, IReadOnlyDictionary<string, object?>? extras = null)
    {
        var rig = vehicle.Skeleton;
        var byTag = new Dictionary<uint, int>();
        if (rig is not null)
            foreach (var b in rig.Bones) byTag.TryAdd(b.NameHash, b.Index);
        var meshes = new List<GltfMesh>();
        var materials = new List<GltfMaterial>();
        var materialIndex = new Dictionary<(object?, object?, uint, GltfAlpha, int, int), int>();
        int Material(DecodedMesh m, uint tint, bool hasTint)
        {
            var alpha = m.TextureCutout ? GltfAlpha.Mask : m.IsTranslucent ? GltfAlpha.Blend : GltfAlpha.Opaque;
            float metal = 0, rough = 0.5f;
            byte code = (byte)(tint >> 24);
            if (hasTint && code == VehicleBuild.PaintedAlpha && m.Paint is { } f) (metal, rough) = (f.Metal, f.Roughness >= 0 ? f.Roughness : 0.35f);
            else if (hasTint && code >= VehicleBuild.SurfaceAlpha) (metal, rough) = VehicleBuild.FromCode(code);
            var texture = hasTint ? null : m.Texture;
            var key = ((object?)texture?.Rgba, (object?)m.NormalMap?.Rgba, hasTint ? tint & 0x00ff_ffff : 0xffff_ffffu, alpha, (int)(metal * 100), (int)(rough * 100));
            if (materialIndex.TryGetValue(key, out int index)) return index;
            index = materials.Count;
            materialIndex[key] = index;
            byte[]? png = texture is { Width: > 0 } t ? PngWriter.Write(t.Rgba, t.Width, t.Height)
                : hasTint ? PngWriter.Write([(byte)tint, (byte)(tint >> 8), (byte)(tint >> 16), 255], 1, 1) : null;
            materials.Add(new GltfMaterial($"{vehicle.Model}_{index}", png, m.NormalMap is { Width: > 0 } n ? PngWriter.Write(n.Rgba, n.Width, n.Height) : null, alpha,
                hasTint ? new GltfPbr(Metallic: metal, Roughness: rough) : null));
            return index;
        }
        (ushort[], float[])? Skin(DecodedMesh m)
        {
            if (rig is null || m.Joints is not { } joints || m.Weights is not { } weights || joints.Length != 4 * m.Positions.Count) return null;
            var outJ = new ushort[joints.Length];
            var outW = new float[joints.Length];
            for (int v = 0; v < m.Positions.Count; v++)
            {
                int sum = 0;
                for (int k = 0; k < 4; k++) sum += weights[4 * v + k];
                for (int k = 0; k < 4; k++)
                {
                    int i = 4 * v + k;
                    if (weights[i] == 0 || sum == 0) continue;
                    uint? tag = m.BonePalette is { } p ? joints[i] < p.Length ? p[joints[i]] : null : joints[i] < rig.Bones.Count ? rig.Bones[joints[i]].NameHash : null;
                    if (tag is not { } t || !byTag.TryGetValue(t, out int bone)) return null;
                    outJ[i] = (ushort)bone;
                    outW[i] = weights[i] / (float)sum;
                }
                if (sum == 0) outW[4 * v] = 1;
            }
            return (outJ, outW);
        }
        void Add(string name, DecodedMesh m, List<uint> indices, int material, (ushort[] J, float[] W)? skin)
        {
            if (indices.Count < 3) return;
            var map = new Dictionary<uint, uint>();
            var order = new List<int>();
            var remapped = new uint[indices.Count];
            for (int i = 0; i < indices.Count; i++)
            {
                if (!map.TryGetValue(indices[i], out var n)) { n = (uint)order.Count; map[indices[i]] = n; order.Add((int)indices[i]); }
                remapped[i] = n;
            }
            var uv = m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == m.Positions.Count ? m.Uvs[0].Uv : null;
            ushort[]? j = null;
            float[]? w = null;
            if (skin is { } s)
            {
                j = new ushort[4 * order.Count];
                w = new float[4 * order.Count];
                for (int k = 0; k < order.Count; k++)
                {
                    Array.Copy(s.J, 4 * order[k], j, 4 * k, 4);
                    Array.Copy(s.W, 4 * order[k], w, 4 * k, 4);
                }
            }
            meshes.Add(new GltfMesh(name,
                [.. order.Select(i => new Vector3(m.Positions[i].X, m.Positions[i].Y, m.Positions[i].Z))],
                m.Normals is { } normals && normals.Count == m.Positions.Count ? [.. order.Select(i => new Vector3(normals[i].X, normals[i].Y, normals[i].Z))] : null,
                uv is null ? null : [.. order.Select(i => new Vector2(uv[i].U, uv[i].V))],
                remapped, material, j, w));
        }
        void Emit(string name, DecodedMesh m)
        {
            if (m.Positions.Count == 0 || m.Indices.Count < 3) return;
            var skin = Skin(m);
            if (m.VertexTint is { } tint && tint.Length == 4 * m.Positions.Count)
            {
                var groups = new Dictionary<uint, List<uint>>();
                for (int k = 0; k + 2 < m.Indices.Count; k += 3)
                {
                    uint c = BitConverter.ToUInt32(tint, 4 * (int)m.Indices[k]);
                    if (!groups.TryGetValue(c, out var list)) groups[c] = list = [];
                    list.Add(m.Indices[k]);
                    list.Add(m.Indices[k + 1]);
                    list.Add(m.Indices[k + 2]);
                }
                foreach (var (c, list) in groups) Add(name, m, list, Material(m, c, true), skin);
            }
            else Add(name, m, m.Indices, Material(m, 0, false), skin);
        }
        foreach (var m in vehicle.Body) Emit(vehicle.Model, m);
        foreach (var p in vehicle.Pieces)
            foreach (var m in p.Meshes) Emit(GltfWriter.SafeName(p.Name), m);
        if (meshes.Count == 0) throw new InvalidDataException("no geometry to export.");
        var bones = rig is not null && meshes.Any(m => m.Joints is not null) ? rig.Bones.Select(b => new GltfBone(b.Name, b.Parent, b.Bind)).ToList() : null;
        var glb = GltfWriter.WriteGlb(meshes, materials, bones: bones);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, glb);
        var report = new Dictionary<string, object?>
        {
            ["vehicle"] = vehicle.Model,
            ["configuration"] = vehicle.Configuration?.Parts.Length,
            ["pieces"] = vehicle.Pieces.Select(p => new { p.Name, p.Kind, Bone = p.Bone.ToString("x8", System.Globalization.CultureInfo.InvariantCulture), Meshes = p.Meshes.Count }).ToList(),
            ["rig"] = vehicle.Rig.Select(r => new { r.Bone, r.Kind, Pivot = new[] { r.Pivot.X, r.Pivot.Y, r.Pivot.Z } }).ToList(),
            ["notes"] = vehicle.Report,
        };
        if (extras is not null)
            foreach (var (k, v) in extras) report[k] = v;
        File.WriteAllText(Path.ChangeExtension(path, ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return new VehicleExportResult(path, meshes.Count, materials.Count, bones?.Count ?? 0, vehicle.Report);
    }
}
