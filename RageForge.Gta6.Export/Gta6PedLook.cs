/* RAGEFORGE - GTA VI Ped Look */

using System.Globalization;
using System.Numerics;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public sealed class PedLook
{
    public Skeleton? Rig { get; init; }
    public IReadOnlyDictionary<int, BoneLocal>? Shape { get; init; }
    public IReadOnlyDictionary<int, Quaternion>? Turns { get; init; }
    public Matrix4x4[]? Pose { get; init; }
    public ExpressionRig? Expressions { get; init; }
    public Dictionary<DecodedMesh, List<GltfMorphTarget>> Morphs { get; } = new(ReferenceEqualityComparer.Instance);
    public List<string> Notes { get; } = [];
}

public static class Gta6PedLook
{
    public static PedPose? ParsePose(string text)
    {
        if (PedPose.Preset(text) is { } preset) return preset;
        var pose = new PedPose();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            if (eq < 0 && PedPose.Preset(part) is { } basePose) { pose = basePose; continue; }
            if (eq <= 0) return null;
            var fields = part[(eq + 1)..].Split('/');
            var v = new float[fields.Length];
            for (int i = 0; i < fields.Length; i++)
                if (!float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]))
                    return null;
            float A(int i) => i < v.Length ? v[i] : 0f;
            pose = part[..eq].Trim().ToLowerInvariant() switch
            {
                "arm_l" => pose with { LeftArm = (A(0), A(1)) },
                "arm_r" => pose with { RightArm = (A(0), A(1)) },
                "elbow_l" => pose with { LeftElbow = A(0) },
                "elbow_r" => pose with { RightElbow = A(0) },
                "leg_l" => pose with { LeftLeg = (A(0), A(1)) },
                "leg_r" => pose with { RightLeg = (A(0), A(1)) },
                "knee_l" => pose with { LeftKnee = A(0) },
                "knee_r" => pose with { RightKnee = A(0) },
                "spine" => pose with { Spine = new Vector3(A(0), A(1), A(2)) },
                "head" => pose with { Head = new Vector3(A(0), A(1), A(2)) },
                _ => throw new InvalidOperationException($"unknown pose part '{part[..eq]}' (arm_l, arm_r, elbow_l, elbow_r, leg_l, leg_r, knee_l, knee_r, spine, head)"),
            };
        }
        return pose;
    }

    public static BodyPreset? Preset(PedBodyRigs rigs, string name) =>
        rigs.Presets.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Label.Equals(name, StringComparison.OrdinalIgnoreCase)
            || p.Key.Equals(BodyShapes.PresetPrefix + name, StringComparison.OrdinalIgnoreCase));

    public static Matrix4x4[] World(Skeleton rig, IReadOnlyDictionary<int, BoneLocal>? shape, IReadOnlyDictionary<int, Quaternion>? turns)
    {
        int n = rig.Bones.Count;
        var world = new Matrix4x4[n];
        var done = new bool[n];
        Matrix4x4 Of(int i)
        {
            if (done[i]) return world[i];
            var b = rig.Bones[i];
            BoneLocal? s = shape is not null && shape.TryGetValue(i, out var sv) ? sv : null;
            var rotation = s?.Rotation ?? b.Rotation;
            if (turns is not null && turns.TryGetValue(i, out var t)) rotation = Quaternion.Normalize(RigProgram.Mul(rotation, t));
            var local = Matrix4x4.CreateScale(s?.Scale ?? b.Scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(s?.Translation ?? b.Translation);
            done[i] = true;
            world[i] = b.Parent >= 0 && b.Parent < n && b.Parent != i ? local * Of(b.Parent) : local;
            return world[i];
        }
        for (int i = 0; i < n; i++) Of(i);
        return world;
    }

    public static PedLook Prepare(AssembledPed ped, Skeleton? rig, IReadOnlyList<Skeleton> bodies, Gta6PedKit? kit, Gta6ExportOptions o)
    {
        if (rig is null || kit is null) return new PedLook { Rig = rig };
        var notes = new List<string>();
        IReadOnlyDictionary<int, BoneLocal>? shape = null;
        IReadOnlyDictionary<int, Quaternion>? turns = null;
        if (ped.Character.Kind != PedKind.Animal && kit.BodyRigs is { } rigs && (rigs.FemaleBody is not null || rigs.MaleBody is not null))
        {
            bool female = !ped.Character.Body.StartsWith('m');
            var values = BodyShapes.Controls.ToDictionary(c => c.Name, _ => 0f, StringComparer.OrdinalIgnoreCase);
            string source = "neutral";
            if (o.BodyPreset is { } presetName && !presetName.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                if (Preset(rigs, presetName) is not { } preset) throw new InvalidOperationException($"no body-shape preset '{presetName}' (try --body-shape-preset list)");
                foreach (var (c, v) in preset.Controls) values[c] = v;
                source = $"preset {preset.Label}";
            }
            else if (o.BodyPreset is null && ped.Character.WardrobeId != 0 && kit.Wardrobes is { } w && rigs.Xml is { } xml)
            {
                foreach (uint tag in w.VariationTags(ped.Character.WardrobeId, BodyShapes.ProfileTag))
                    if (BodyShapes.ForProfile(xml, tag) is { } preset)
                    {
                        foreach (var (c, v) in preset.Controls) values[c] = v;
                        source = $"wardrobe preset {preset.Label}";
                        break;
                    }
            }
            if (o.BodyShape is { } spec)
            {
                foreach (var (c, v) in Gta6ExportOptions.Weights(spec))
                {
                    if (BodyShapes.Control(c) is not { } control) throw new InvalidOperationException($"unknown body-shape control '{c}'");
                    values[control.Name] = v;
                }
                source += " with overrides";
            }
            if (values.Values.Any(v => v != 0))
            {
                var programs = new[] { female ? rigs.FemaleBody : rigs.MaleBody, female ? rigs.FemaleGarment : rigs.MaleGarment }.OfType<RigProgram>().ToList();
                shape = BodyShapes.Shape(rig, programs, BodyShapes.Inputs(values.Select(kv => (kv.Key, kv.Value))));
                notes.Add($"body shape: {source}");
            }
        }
        if (o.Pose is { } poseText)
        {
            var pose = ParsePose(poseText) ?? throw new InvalidOperationException($"bad pose '{poseText}'");
            turns = pose.Turns(rig);
            notes.Add($"pose: {poseText} ({turns.Count} bones)");
        }
        var world = shape is not null || turns is not null ? World(rig, shape, turns) : null;
        var look = new PedLook { Rig = rig, Shape = shape, Turns = turns, Pose = world, Expressions = Expressions(ped, rig, bodies, kit, o) };
        look.Notes.AddRange(notes);
        if (look.Expressions is { } er && o.Morphs)
        {
            var names = er.Controls.Concat(er.PoseControls).ToList();
            var rest = new Dictionary<DecodedMesh, Vector3[]>(ReferenceEqualityComparer.Instance);
            foreach (var t in er.Targets) rest[t.Mesh] = t.Rest;
            foreach (var name in names)
            {
                float weight = o.Expressions.TryGetValue(name, out var wv) ? wv : 0f;
                foreach (var (mesh, positions) in er.Evaluate(new Dictionary<string, float> { [name] = 1f }))
                {
                    if (mesh.Strands || !rest.TryGetValue(mesh, out var r) || r.Length != positions.Length) continue;
                    var deltas = new Vector3[positions.Length];
                    bool any = false;
                    for (int v = 0; v < deltas.Length; v++)
                    {
                        deltas[v] = new Vector3(positions[v].X, positions[v].Y, positions[v].Z) - r[v];
                        any |= deltas[v].LengthSquared() > 1e-12f;
                    }
                    if (!any) continue;
                    if (!look.Morphs.TryGetValue(mesh, out var list)) look.Morphs[mesh] = list = [];
                    list.Add(new GltfMorphTarget(name, deltas, null, weight));
                }
            }
            look.Notes.Add($"{names.Count} expression controls as morph targets on {look.Morphs.Count} meshes");
        }
        var unknown = o.Expressions.Keys.Where(k => look.Expressions is null || !look.Expressions.Controls.Concat(look.Expressions.PoseControls).Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
        if (unknown.Count > 0) look.Notes.Add($"unknown expression controls: {string.Join(", ", unknown)}");
        return look;
    }

    private static ExpressionRig? Expressions(AssembledPed ped, Skeleton rig, IReadOnlyList<Skeleton> bodies, Gta6PedKit kit, Gta6ExportOptions o)
    {
        if (!o.Morphs && o.Expressions.Count == 0) return null;
        if (ped.Character.Head is null || kit.FaceNetworks is not { } store) return null;
        try
        {
            var candidates = new List<Skeleton> { rig };
            candidates.AddRange(bodies.Select(b => Skeleton.Compose(ped.Skeletons ?? [], b)));
            var withJaw = candidates.Where(r => r.Bones.Any(b => b.Name.Equals(ExpressionRig.JawBone, StringComparison.OrdinalIgnoreCase))).ToList();
            int headIndex = ped.Character.Pieces.ToList().IndexOf(ped.Character.Head);
            var head = headIndex >= 0 && headIndex < ped.Pieces.Count ? ped.Pieces[headIndex].MaxBy(m => m.Positions.Count) : null;
            var skeleton = withJaw.FirstOrDefault(r => head is not null && Poser.Skin(head, r) is not null) ?? withJaw.FirstOrDefault();
            return ExpressionRig.Build(ped, store, skeleton);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public static string? ApplyHeadSkin(AssembledPed ped, Gta6PedKit kit, Gta6Materials materials, int variant)
    {
        if (variant == 0 || ped.Character.Head is not { } head) return null;
        var skins = kit.HeadSkins(head.Name);
        if (skins.Count == 0) return $"head skin: no face linked to {head.Name}";
        var (name, textures) = skins[((variant % skins.Count) + skins.Count) % skins.Count];
        var (current, _) = kit.Faces.For(head.Name);
        if (materials.Decode(textures.Albedo) is not { } albedo) return $"head skin: face {name} did not decode";
        var normal = textures.Normal != 0 ? materials.Decode(textures.Normal) : null;
        int index = ped.Character.Pieces.ToList().IndexOf(head);
        if (index < 0 || index >= ped.Pieces.Count) return "head skin: no head meshes";
        int changed = 0;
        foreach (var m in ped.Pieces[index])
        {
            if (m.Strands || !m.Skin && current is { } c && m.TextureHash != c.Albedo) continue;
            m.Texture = albedo;
            m.TextureHash = textures.Albedo;
            m.TextureCutout = false;
            if (normal is not null) m.NormalMap = normal;
            changed++;
        }
        return changed > 0 ? $"head skin {variant % skins.Count} of {skins.Count}: {name}" : "head skin: no head mesh takes the face";
    }

    public static void Bake(AssembledPed ped, PedLook look, IReadOnlyDictionary<string, float> expressions)
    {
        Poser? poser = look.Rig is { } rig ? Poser.Create(ped.Meshes, [rig]) : null;
        if (look.Expressions is { } er && expressions.Count > 0)
            foreach (var (mesh, positions) in er.Evaluate(expressions))
            {
                if (poser?.Rebase(mesh, positions) == true) continue;
                for (int v = 0; v < positions.Length && v < mesh.Positions.Count; v++) mesh.Positions[v] = positions[v];
            }
        if (poser is null) return;
        if (look.Shape is { } shape) poser.Shape(shape);
        if (look.Turns is { } turns) poser.Turn(turns);
        if (look.Shape is not null || look.Turns is not null || expressions.Count > 0) poser.Apply(-1);
    }
}
