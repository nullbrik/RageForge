/* RAGEFORGE - Vehicle Assembler */

using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Vehicles;

public static class VehicleAssembler
{
    private const float WheelModelScale = 0.5f;
    private static readonly string[] WheelBones = ["wheel_lf", "wheel_rf", "wheel_lr", "wheel_rr"];
    private static readonly string[] DetailSuffixes = ["_hi", "_mid", "_lo", "_frag_hi", "_frag"];

    public static uint ModelOf(string name)
    {
        foreach (var suffix in DetailSuffixes)
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return Joaat.Hash(name[..^suffix.Length]);
        return Joaat.Hash(name);
    }

    public static List<DecodedMesh> Wheels(RageResource body, string bodyName, VehicleData data, ModelLookup models, string gameRoot, TextureCatalog? catalog)
    {
        var result = new List<DecodedMesh>();
        if (data.For(ModelOf(bodyName)) is not { } configuration || Skeleton.Find(body) is not { } skeleton) return result;
        var parts = configuration.Parts.Where(models.Models.ContainsKey).Select(h => models.Models[h]).ToList();
        var wheel = parts.Where(p => p.Entry.Name.StartsWith("rim_", StringComparison.OrdinalIgnoreCase) || p.Entry.Name.StartsWith("tyre_", StringComparison.OrdinalIgnoreCase)).ToList();
        if (wheel.Count == 0) return result;
        foreach (var boneName in WheelBones)
        {
            if (skeleton.Bones.FirstOrDefault(b => b.Name.Equals(boneName, StringComparison.OrdinalIgnoreCase)) is not { } bone) continue;
            bool right = boneName[^2] == 'r';
            var place = Matrix4x4.CreateScale(WheelModelScale) * (right ? Matrix4x4.CreateRotationZ(MathF.PI) * bone.Bind : bone.Bind);
            foreach (var part in wheel)
            {
                List<DecodedMesh> meshes;
                try { meshes = Drawable.ExtractMeshes(part.Entry.Load(Path.Combine(gameRoot, part.Entry.Archive)), catalog, part.Drawable); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
                foreach (var m in meshes)
                {
                    Transform(m, place);
                    result.Add(m);
                }
            }
        }
        return result;
    }

    public static int Paint(IReadOnlyList<DecodedMesh> body, string bodyName, VehicleData data, VehiclePaint paint)
    {
        uint model = ModelOf(bodyName);
        if (data.For(model) is not { } configuration || !data.Links.TryGetValue(model, out var candidates)) return 0;
        uint[]? set = null;
        foreach (ulong c in candidates)
            if (paint.PartSets.TryGetValue(c, out set)) break;
        if (set is null) return 0;
        uint bodyColour = configuration.BodyColour | 0xff00_0000;
        int painted = 0;
        foreach (var m in body)
        {
            if (m.Colors is not { } colors || colors.Length != 4 * m.Positions.Count || !m.TextureParams.Any(p => p.Param == Drawable.PaletteSlot)) continue;
            var tint = new byte[colors.Length];
            for (int v = 0; v < m.Positions.Count; v++)
            {
                uint record = set[colors[4 * v + 3]];
                uint colour = paint.Colours.TryGetValue(record, out uint own) && (own & 0x00ff_ffff) != 0 ? own | 0xff00_0000 : bodyColour;
                BitConverter.TryWriteBytes(tint.AsSpan(4 * v, 4), colour);
            }
            m.VertexTint = tint;
            painted++;
        }
        return painted;
    }

    private static void Transform(DecodedMesh m, Matrix4x4 t)
    {
        for (int i = 0; i < m.Positions.Count; i++)
        {
            var p = Vector3.Transform(new Vector3(m.Positions[i].X, m.Positions[i].Y, m.Positions[i].Z), t);
            m.Positions[i] = new Vec3(p.X, p.Y, p.Z);
        }
        if (m.Normals is { } normals)
            for (int i = 0; i < normals.Count; i++)
            {
                var n = Vector3.TransformNormal(new Vector3(normals[i].X, normals[i].Y, normals[i].Z), t);
                n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : n;
                normals[i] = new Vec3(n.X, n.Y, n.Z);
            }
    }
}
