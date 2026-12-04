/* RAGEFORGE - GTA VI glTF Builder */

using System.Numerics;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public static class Gta6Glb
{
    public static string TextureName(DecodedMesh m, string suffix) =>
        GltfWriter.SafeName((m.TextureName ?? (m.TextureHash is { } h ? h.ToString("x16") : "texture")) + suffix);

    public static byte[] Model(IReadOnlyList<DecodedMesh> source, Skeleton? rig = null, IReadOnlyList<Skeleton>? own = null)
    {
        own ??= [];
        var builder = new Builder();
        foreach (var m in source)
            builder.Add(m, Skin(m, rig, own), TextureName(m, string.Empty));
        if (builder.Meshes.Count == 0) throw new InvalidDataException("no geometry to export.");
        var bones = builder.Meshes.Any(m => m.Joints is not null) && rig is not null ? Bones(rig) : null;
        return GltfWriter.WriteGlb(builder.Meshes, builder.Materials, bones: bones);
    }

    public static byte[] Ped(IReadOnlyList<DecodedMesh> source, Skeleton? rig)
    {
        var builder = new Builder();
        foreach (var m in source)
            builder.Add(m, rig is null ? null : Poser.Skin(m, rig), TextureName(m, string.Empty));
        if (builder.Meshes.Count == 0) throw new InvalidDataException("no geometry to export.");
        var bones = builder.Meshes.Any(m => m.Joints is not null) && rig is not null ? Bones(rig) : null;
        return GltfWriter.WriteGlb(builder.Meshes, builder.Materials, bones: bones);
    }

    public static Skeleton? PedRig(AssembledPed ped, IReadOnlyList<Skeleton> bodies)
    {
        var own = ped.Skeletons ?? [];
        var candidates = bodies.Select(b => Skeleton.Compose(own, b)).ToList();
        if (own.Count > 0) candidates.Add(Skeleton.Compose(own, null));
        Skeleton? best = null;
        int bestCount = 0;
        foreach (var rig in candidates.Where(r => r.Bones.Count > 0))
        {
            int count = ped.Meshes.Count(m => Poser.Skin(m, rig) is not null);
            if (count > bestCount) (best, bestCount) = (rig, count);
        }
        return best;
    }

    public static byte[] Animated(string name, IReadOnlyList<DecodedMesh> source, Skeleton rig, bool ownSkeleton, List<SampledChannel> channels, Clip? moverOf)
    {
        var builder = new Builder();
        foreach (var m in source)
            if (Poser.Skin(m, rig, ownSkeleton) is { } skin)
                builder.Add(m, skin, null);
        var bones = Bones(rig);
        var all = new List<SampledChannel>(channels);
        if (moverOf is not null && ClipSampler.SampleMover(moverOf, bones.Count) is { Count: > 0 } mover)
        {
            int at = bones.Count;
            bones = [.. bones.Select(b => b.Parent < 0 ? b with { Parent = at } : b)];
            bones.Add(new GltfBone("mover", -1, Matrix4x4.Identity));
            all.AddRange(mover);
        }
        var animation = new GltfAnimation(name, [.. all.Select(c => new GltfChannel(c.Bone, c.Rotation ? GltfPath.Rotation : GltfPath.Translation, c.Times, c.Values))]);
        return GltfWriter.WriteGlb(builder.Meshes, builder.Materials, bones: bones, animations: [animation]);
    }

    public static Skeleton? Rig(string name, IReadOnlyList<Skeleton> own, IReadOnlyList<DecodedMesh> meshes, Func<string, Skeleton?> reference)
    {
        var needed = meshes.Select(m => UsedHashes(m, own)).OfType<uint[]>().SelectMany(h => h).ToHashSet();
        if (needed.Count == 0) return null;
        needed.UnionWith(own.SelectMany(sk => sk.Bones).Where(bone => bone.Parent < 0 && bone.ParentHash != 0).Select(bone => bone.ParentHash));
        var local = Skeleton.Compose(own, null);
        if (local.Bones.Count > 0 && local.Resolves(needed)) return local;
        var candidates = new List<string>();
        for (int cut = name.LastIndexOf('_'); cut > 0; cut = name.LastIndexOf('_', cut - 1))
            candidates.Add(name[..cut]);
        candidates.Add("ambient_femalebody");
        candidates.Add("ambient_malebody");
        Skeleton? best = local.Bones.Count > 0 ? local : null;
        int bestCount = best is null ? -1 : needed.Count(h => local.IndexOf(h) is not null);
        foreach (var candidate in candidates)
        {
            if (reference(candidate) is not { } refSkeleton) continue;
            var composed = Skeleton.Compose(own, refSkeleton);
            int count = needed.Count(h => composed.IndexOf(h) is not null);
            if (count == needed.Count) return composed;
            if (count > bestCount) (best, bestCount) = (composed, count);
        }
        return best;
    }

    private static List<GltfBone> Bones(Skeleton rig) => [.. rig.Bones.Select(b => new GltfBone(b.Name, b.Parent, b.Bind))];

    private static uint[]? UsedHashes(DecodedMesh m, IReadOnlyList<Skeleton> own)
    {
        if (m.Joints is not { } joints || m.Weights is not { } weights) return null;
        var used = new HashSet<uint>();
        for (int i = 0; i < joints.Length; i++)
        {
            if (weights[i] == 0) continue;
            int j = joints[i];
            if (m.BonePalette is { } palette)
            {
                if (j >= palette.Length) return null;
                used.Add(palette[j]);
            }
            else
            {
                if (own.Count == 0 || j >= own[0].Bones.Count) return null;
                used.Add(own[0].Bones[j].NameHash);
            }
        }
        return [.. used];
    }

    private static (ushort[] Joints, float[] Weights)? Skin(DecodedMesh m, Skeleton? rig, IReadOnlyList<Skeleton> own)
    {
        if (rig is null || m.Joints is not { } joints || m.Weights is not { } weights || UsedHashes(m, own) is not { } used || !rig.Resolves(used)) return null;
        var outJoints = new ushort[joints.Length];
        var outWeights = new float[joints.Length];
        for (int v = 0; v < joints.Length / 4; v++)
        {
            int sum = weights[4 * v] + weights[4 * v + 1] + weights[4 * v + 2] + weights[4 * v + 3];
            for (int k = 0; k < 4; k++)
            {
                int i = 4 * v + k;
                if (weights[i] == 0 || sum == 0) continue;
                uint hash = m.BonePalette is { } palette ? palette[joints[i]] : own[0].Bones[joints[i]].NameHash;
                outJoints[i] = (ushort)rig.IndexOf(hash)!.Value;
                outWeights[i] = weights[i] / (float)sum;
            }
            if (sum == 0) outWeights[4 * v] = 1;
        }
        return (outJoints, outWeights);
    }

    private sealed class Builder
    {
        private readonly Dictionary<(object?, object?, GltfAlpha), int> _byTexture = [];

        public List<GltfMesh> Meshes { get; } = [];

        public List<GltfMaterial> Materials { get; } = [];

        public void Add(DecodedMesh m, (ushort[] Joints, float[] Weights)? skin, string? materialName)
        {
            if (m.Positions.Count == 0 || m.Indices.Count < 3) return;
            var uv = m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == m.Positions.Count ? m.Uvs[0].Uv : null;
            var alpha = m.TextureCutout ? GltfAlpha.Mask : m.IsTranslucent ? GltfAlpha.Blend : GltfAlpha.Opaque;
            var texture = uv is null ? null : m.Texture;
            var normal = uv is null ? null : m.NormalMap;
            var key = ((object?)texture?.Rgba, (object?)normal?.Rgba, alpha);
            if (!_byTexture.TryGetValue(key, out int material))
            {
                material = Materials.Count;
                _byTexture[key] = material;
                Materials.Add(new GltfMaterial(materialName ?? $"material_{material}",
                    texture is { Width: > 0 } t ? PngWriter.Write(t.Rgba, t.Width, t.Height) : null,
                    normal is { Width: > 0 } n ? PngWriter.Write(n.Rgba, n.Width, n.Height) : null, alpha));
            }
            Meshes.Add(new GltfMesh($"mesh_{Meshes.Count}",
                [.. m.Positions.Select(p => new Vector3(p.X, p.Y, p.Z))],
                m.Normals is { } normals && normals.Count == m.Positions.Count ? [.. normals.Select(p => new Vector3(p.X, p.Y, p.Z))] : null,
                uv is null ? null : [.. uv.Select(p => new Vector2(p.U, p.V))],
                [.. m.Indices], material, skin?.Joints, skin?.Weights));
        }
    }
}
