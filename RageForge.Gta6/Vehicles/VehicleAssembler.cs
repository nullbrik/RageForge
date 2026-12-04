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

    public const byte PaintedAlpha = 128;

    public static PaintFinish Finish(VehicleSurface? surface, VehicleCoat? coat)
    {
        float metal = surface is { } s ? 0.5f * (s.MetalLow + s.MetalHigh) : 0f;
        float rough = surface is { } t ? 0.5f * (t.RoughLow + t.RoughHigh) : 0.35f;
        if (coat is not { } c) return new PaintFinish { Metal = metal, Roughness = rough, Label = "plain" };
        return new PaintFinish
        {
            Metal = metal,
            Roughness = c.OverrideBaseRoughness ? c.BaseRoughness : rough,
            ClearCoat = c.UseClearCoat ? c.ClearCoatIntensity : 0f,
            ClearCoatRoughness = c.ClearCoatRoughness,
            FlakeCoverage = c.UseFlakes ? c.FlakeCoverage : 0f,
            FlakeSize = c.FlakeSize,
            FlakeOrientation = c.FlakeOrientation,
            FilmThickness = c.FilmThickness,
            FilmIor = c.FilmIor <= 0 ? 1f : c.FilmIor,
            Sheen = c.SheenIntensity,
            Label = c.Describe(),
        };
    }

    public static VehiclePart[]? PartsOf(string bodyName, VehicleData data, VehiclePaint paint) =>
        data.Links.TryGetValue(ModelOf(bodyName), out var candidates) ? paint.PartsFor(candidates) : null;

    public static int Paint(IReadOnlyList<DecodedMesh> body, string bodyName, VehicleData data, VehiclePaint paint, uint? bodyColourOverride = null, VehicleCoat? coatOverride = null)
    {
        uint model = ModelOf(bodyName);
        if (data.For(model) is not { } configuration || PartsOf(bodyName, data, paint) is not { } parts) return 0;
        uint bodyColour = (bodyColourOverride ?? configuration.BodyColour) | 0xff00_0000;
        var primary = parts.FirstOrDefault(p => p.Colour == VehiclePaint.PrimaryPaint);
        VehicleCoat? coat = coatOverride ?? (paint.Coats.TryGetValue(primary.Coat != 0 ? primary.Coat : VehiclePaint.DefaultCoat, out var own) ? own : null);
        var finish = Finish(paint.Surfaces.TryGetValue(primary.Surface, out var surface) ? surface : null, coat);
        int painted = 0;
        foreach (var m in body)
        {
            if (m.Colors is not { } colors || colors.Length != 4 * m.Positions.Count || !m.TextureParams.Any(p => p.Param == Drawable.PaletteSlot)) continue;
            var tint = new byte[colors.Length];
            bool any = false;
            for (int v = 0; v < m.Positions.Count; v++)
            {
                var part = parts[colors[4 * v + 3]];
                bool isPrimary = part.Colour == VehiclePaint.PrimaryPaint;
                uint colour = !isPrimary && paint.Colours.TryGetValue(part.Colour, out uint stored) && (stored & 0x00ff_ffff) != 0 ? stored | 0xff00_0000 : bodyColour;
                if (isPrimary)
                {
                    colour = (colour & 0x00ff_ffff) | (uint)PaintedAlpha << 24;
                    any = true;
                }
                BitConverter.TryWriteBytes(tint.AsSpan(4 * v, 4), colour);
            }
            m.VertexTint = tint;
            if (any) m.Paint = finish;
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
