/* RAGEFORGE - Cloth Skinning */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Physics;

public static class ClothSkinning
{
    public static Dictionary<uint, Matrix4x4> Deltas(Skeleton rig, IReadOnlyList<Matrix4x4> world)
    {
        var map = new Dictionary<uint, Matrix4x4>(rig.Bones.Count);
        foreach (var b in rig.Bones)
        {
            if (b.Index >= world.Count) continue;
            var delta = Matrix4x4.Invert(b.Bind, out var inv) ? inv * world[b.Index] : Matrix4x4.Identity;
            if (IsFinite(delta)) map[b.NameHash] = delta;
        }
        return map;
    }

    public static Dictionary<uint, Matrix4x4> WorldByHash(Skeleton rig, IReadOnlyList<Matrix4x4>? world = null)
    {
        var map = new Dictionary<uint, Matrix4x4>(rig.Bones.Count);
        foreach (var b in rig.Bones)
            map[b.NameHash] = world is not null && b.Index < world.Count ? world[b.Index] : b.Bind;
        return map;
    }

    public static Vector3[] Skin(ClothLod lod, IReadOnlyDictionary<uint, Matrix4x4> deltas)
    {
        var result = new Vector3[lod.Count];
        for (int i = 0; i < lod.Count; i++)
        {
            var p = lod.Position(i);
            var m = (i < lod.GarmentSkin.Length ? Blend(lod.GarmentSkin[i], deltas) : null)
                ?? (i < lod.BodySkin.Length ? Blend(lod.BodySkin[i], deltas) : null);
            result[i] = m is { } x ? Vector3.Transform(p, x) : p;
        }
        return result;
    }

    public static Matrix4x4? Blend(ClothSkin skin, IReadOnlyDictionary<uint, Matrix4x4> deltas)
    {
        var acc = new Matrix4x4();
        float sum = 0;
        foreach (var (bone, weight) in skin.Influences())
        {
            if (!deltas.TryGetValue(bone, out var m)) continue;
            acc += m * weight;
            sum += weight;
        }
        return sum > 0 ? acc * (1 / sum) : null;
    }

    private static bool IsFinite(Matrix4x4 m) =>
        float.IsFinite(m.M11 + m.M12 + m.M13 + m.M14 + m.M21 + m.M22 + m.M23 + m.M24 + m.M31 + m.M32 + m.M33 + m.M34 + m.M41 + m.M42 + m.M43 + m.M44);
}
