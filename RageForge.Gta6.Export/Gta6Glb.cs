/* RAGEFORGE - GTA VI glTF Builder */

using System.Numerics;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public sealed class Gta6Scene(TextureCatalog? catalog = null, int tintRow = 0, bool layers = true)
{
    public Gta6Materials Materials { get; } = new(catalog);

    public List<GltfMesh> Meshes { get; } = [];

    public int Overlays { get; private set; }

    public void Add(DecodedMesh m, (ushort[] Joints, float[] Weights)? skin, string? materialName, IReadOnlyList<GltfMorphTarget>? morphs = null)
    {
        if (m.Positions.Count == 0 || m.Indices.Count < 3) return;
        int n = m.Positions.Count;
        var uv = Gta6Layers.UvSet(m, 0);
        var positions = m.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray();
        uint[] indices = [.. m.Indices];
        var normals = m.Normals is { } nr && nr.Count == n ? nr.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray() : null;
        var tint = Tint(m, tintRow);
        var plan = layers && uv is not null ? Gta6Layers.Plan(m, Materials) : null;
        string name = materialName ?? $"material_{Materials.Materials.Count}";
        int material;
        Vector2[]? baseUv = uv;
        if (plan is not null)
        {
            var basePng = Materials.Png(plan.Base);
            material = Materials.Of(m, name, true, $"{plan.Family}:{plan.BaseKey:x16}", g => g with
            {
                BaseColorPng = basePng,
                Pbr = (g.Pbr ?? new GltfPbr()) with { Extras = Merge(g.Pbr?.Extras, plan.Extras) },
            });
            baseUv = plan.BaseUv;
        }
        else
        {
            material = Materials.Of(m, name, uv is not null);
        }
        Meshes.Add(new GltfMesh($"mesh_{Meshes.Count}", positions, normals, baseUv, indices, material, skin?.Joints, skin?.Weights, morphs, Colors: tint));
        if (plan is null) return;
        foreach (var o in plan.Overlays)
        {
            if (!o.Alpha.Any(a => a > 0.004f)) continue;
            var png = o.KeepTextureAlpha ? Materials.Png(o.Texture) : Materials.Derived(o.Texture, "opaque", t => Gta6Materials.Channels(t, (r, g, b, _) => (r, g, b, 255)));
            int overlay = Materials.Of(m, $"{name}_layer_{o.Key:x16}", true, $"overlay:{o.Key:x16}:{o.KeepTextureAlpha}", g => g with
            {
                BaseColorPng = png,
                Alpha = GltfAlpha.Blend,
                Pbr = (g.Pbr ?? new GltfPbr()) with { DiffuseTransmission = null, DiffuseTransmissionPng = null, OcclusionPng = null },
            });
            var colours = new Vector4[n];
            for (int v = 0; v < n; v++)
            {
                var t = tint is null ? Vector4.One : tint[v];
                colours[v] = new Vector4(t.X, t.Y, t.Z, o.Alpha[v]);
            }
            Meshes.Add(new GltfMesh($"mesh_{Meshes.Count}_layer", positions, normals, o.Uv, indices, overlay, skin?.Joints, skin?.Weights, morphs, Colors: colours));
            Overlays++;
        }
    }

    private static string Merge(string? a, string b)
    {
        if (string.IsNullOrEmpty(a)) return $"{{\"layers\":{b}}}";
        string head = a.TrimEnd();
        int end = head.LastIndexOf('}');
        return (end < 0 ? head : head[..end]) + $",\"layers\":{b}}}";
    }

    public static Vector4[]? Tint(DecodedMesh m, int row)
    {
        int n = m.Positions.Count;
        if (m.TintColour(row, 0) is null) return null;
        var colours = new Vector4[n];
        bool any = false;
        for (int v = 0; v < n; v++)
        {
            uint c = m.TintColour(row, v) ?? 0xffff_ffffu;
            colours[v] = new Vector4(Gta6Materials.Linear((byte)c), Gta6Materials.Linear((byte)(c >> 8)), Gta6Materials.Linear((byte)(c >> 16)), 1f);
            any |= (c & 0xffffff) != 0xffffff;
        }
        return any ? colours : null;
    }

    public byte[] Glb(IReadOnlyList<GltfBone>? bones = null, IReadOnlyList<GltfAnimation>? animations = null) =>
        GltfWriter.WriteGlb(Meshes, Materials.Materials, bones: Meshes.Any(m => m.Joints is not null) || animations is { Count: > 0 } ? bones : null, animations: animations);

    public ObjExport Obj(string name) => ObjWriter.Write(Meshes, Materials.Materials, name);
}

public static class Gta6Glb
{
    public static string TextureName(DecodedMesh m, string suffix) =>
        GltfWriter.SafeName((m.TextureName ?? (m.TextureHash is { } h ? h.ToString("x16") : "texture")) + suffix);

    public static byte[] Model(IReadOnlyList<DecodedMesh> source, Skeleton? rig = null, IReadOnlyList<Skeleton>? own = null, TextureCatalog? catalog = null) =>
        ModelScene(source, rig, own, catalog).Glb(Bones(rig));

    public static Gta6Scene ModelScene(IReadOnlyList<DecodedMesh> source, Skeleton? rig = null, IReadOnlyList<Skeleton>? own = null, TextureCatalog? catalog = null, int tintRow = 0, bool layers = true)
    {
        own ??= [];
        var scene = new Gta6Scene(catalog, tintRow, layers);
        foreach (var m in source)
            scene.Add(m, Skin(m, rig, own), TextureName(m, string.Empty));
        if (scene.Meshes.Count == 0) throw new InvalidDataException("no geometry to export.");
        return scene;
    }

    public static byte[] Ped(IReadOnlyList<DecodedMesh> source, Skeleton? rig) => PedScene(source, rig).Glb(Bones(rig));

    public static Gta6Scene PedScene(IReadOnlyList<DecodedMesh> source, Skeleton? rig, TextureCatalog? catalog = null, int tintRow = 0,
        IReadOnlyDictionary<DecodedMesh, List<GltfMorphTarget>>? morphs = null, bool requireMeshes = true)
    {
        var scene = new Gta6Scene(catalog, tintRow, false);
        foreach (var m in source)
            scene.Add(m, rig is null ? null : Poser.Skin(m, rig), TextureName(m, string.Empty), morphs is not null && morphs.TryGetValue(m, out var list) ? list : null);
        if (requireMeshes && scene.Meshes.Count == 0) throw new InvalidDataException("no geometry to export.");
        return scene;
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
        var scene = new Gta6Scene(layers: false);
        foreach (var m in source)
            if (Poser.Skin(m, rig, ownSkeleton) is { } skin)
                scene.Add(m, skin, null);
        var bones = Bones(rig)!;
        var animation = Animation(name, bones, channels, moverOf);
        return GltfWriter.WriteGlb(scene.Meshes, scene.Materials.Materials, bones: bones, animations: [animation]);
    }

    public static GltfAnimation Animation(string name, List<GltfBone> bones, List<SampledChannel> channels, Clip? moverOf)
    {
        var all = new List<SampledChannel>(channels);
        if (moverOf is not null && ClipSampler.SampleMover(moverOf, bones.Count) is { Count: > 0 } mover)
        {
            if (bones.FindIndex(b => b.Name == "mover") < 0)
            {
                int at = bones.Count;
                for (int i = 0; i < at; i++)
                    if (bones[i].Parent < 0) bones[i] = bones[i] with { Parent = at };
                bones.Add(new GltfBone("mover", -1, Matrix4x4.Identity));
            }
            int moverIndex = bones.FindIndex(b => b.Name == "mover");
            all.AddRange(mover.Select(c => c with { Bone = moverIndex }));
        }
        return new GltfAnimation(name, [.. all.Select(c => new GltfChannel(c.Bone, c.Rotation ? GltfPath.Rotation : GltfPath.Translation, c.Times, c.Values))]);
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

    public static List<GltfBone>? Bones(Skeleton? rig, IReadOnlyList<Matrix4x4>? pose = null) =>
        rig is null ? null : [.. rig.Bones.Select((b, i) => new GltfBone(b.Name, b.Parent, b.Bind, pose is not null && i < pose.Count ? pose[i] : null))];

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
}
