/* RAGEFORGE - GTA VI Animation Exporter */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public sealed record CutsceneExport(string Name, int Written, int Clips, int Unresolved, int Peds, int Props);

public static class Gta6AnimationExporter
{
    public static ClipDictionary? FindDictionary(string root, IReadOnlyList<IndexEntry> index, string dictionary)
    {
        var candidates = index.Where(e => e.Archive == "anim.rpf" && e.Kind is ResourceKind.Resource or ResourceKind.RageObj).ToList();
        var match = new ConcurrentBag<(IndexEntry Entry, string Name)>();
        Parallel.ForEach(candidates, e =>
        {
            try
            {
                if (ClipDictionary.NameOf(e.Load(Path.Combine(root, e.Archive), withGfx: false)) is { } name && name.Contains(dictionary, StringComparison.OrdinalIgnoreCase))
                    match.Add((e, name));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
            }
        });
        if (match.OrderBy(m => m.Name.Equals(dictionary, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(m => m.Name.Length).FirstOrDefault() is { Entry: not null } found)
            return ClipDictionary.Parse(found.Entry.Load(Path.Combine(root, found.Entry.Archive), withGfx: true));
        return null;
    }

    public static List<string> MatchScenes(Cutscenes catalog, string scene) =>
        [.. catalog.Scenes.Where(n => n.Contains(scene, StringComparison.OrdinalIgnoreCase))];

    public static CutsceneExport? Cutscene(string root, IReadOnlyList<IndexEntry> index, Cutscenes catalog, string name, string output, Action<string> log, CancellationToken ct = default)
    {
        if (catalog.Open(name) is not { } clips) return null;
        int unresolved = clips.Clips.Sum(c => c.Pending.Count);
        string folder = Path.Combine(output, GltfWriter.SafeName(name));
        var objects = SceneCast.ObjectsOf(SceneCast.LoadFiles(root, index), SceneCast.SceneOf(name));
        var library = PedLibrary.Build(index);
        var wardrobes = ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir);
        int written = WriteClips(root, index, clips, folder, log, objects, library, wardrobes, ct);
        return new CutsceneExport(name, written, clips.Clips.Count, unresolved,
            objects.Count(o => o.Kind == SceneObjectKind.Ped), objects.Count(o => o.Kind == SceneObjectKind.Prop));
    }

    public static int WriteClips(string root, IReadOnlyList<IndexEntry> index, ClipDictionary clips, string output, Action<string> log,
        IReadOnlyList<SceneObject>? objects = null, IReadOnlyList<PedCharacter>? library = null, ModelWardrobes? wardrobes = null, CancellationToken ct = default)
    {
        TextureCatalog? textures = null;
        TextureCatalog Textures() => textures ??= TextureCatalog.Build(root, 1024);
        var skeletons = new List<(string Name, Skeleton Skeleton)>();
        foreach (var name in Gta6ModelExporter.BodyNames)
            if (index.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).MaxBy(e => e.Size) is { } body
                && Skeleton.Find(body.Load(Path.Combine(root, body.Archive), withGfx: false)) is { } skeleton)
                skeletons.Add((name, skeleton));
        var models = index.Where(e => e.Tag is "dr" or "ft").GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.MaxBy(e => e.Size)!, StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(output);
        int written = 0;
        foreach (var clip in clips.Clips)
        {
            ct.ThrowIfCancellationRequested();
            if (clip.Name.EndsWith("_face", StringComparison.OrdinalIgnoreCase)) continue;
            string handle = SceneCast.HandleOf(clip.Name);
            string path = Path.Combine(output, GltfWriter.SafeName(clip.Name) + ".glb");
            bool actor = skeletons.Count > 0 && skeletons.Max(s => ClipSampler.Coverage(clip, s.Skeleton)) >= 8;
            if (!actor && ClipSampler.IsCamera(clip))
            {
                var camera = new Skeleton { Bones = [new Bone(0, clip.Name, -1, 0, Quaternion.Identity, default, Vector3.One, Matrix4x4.Identity)] };
                var channels = ClipSampler.SampleCamera(clip);
                if (channels.Count == 0) continue;
                File.WriteAllBytes(path, Gta6Glb.Animated(clip.Name, [], camera, false, channels, null));
                written++;
                log($"{clip.Name}: {clip.Duration:F2} s, camera");
                continue;
            }
            if (actor)
            {
                var face = clips.Clips.FirstOrDefault(c => c.Name.Equals(handle + "_face", StringComparison.OrdinalIgnoreCase));
                CastMember? member = objects is not null && library is not null ? SceneCast.Resolve(handle, objects, library, wardrobes) : null;
                IReadOnlyList<DecodedMesh> meshes = [];
                Skeleton rig;
                string on;
                bool female = clip.Bindings.Any(b => b.Animation.Name.Contains("@female@", StringComparison.OrdinalIgnoreCase));
                var standIn = library?.Where(c => c.Kind == PedKind.World && c.Name.Contains(female ? "_fr" : "_mr", StringComparison.OrdinalIgnoreCase)).MaxBy(c => c.Pieces.Sum(p => (long)p.Entry.Size));
                if ((member?.Character ?? standIn) is { } character)
                {
                    var ped = PedAssembler.Assemble(root, character, Textures(), FacePresets.Empty);
                    rig = skeletons.Select(s => Skeleton.Compose(ped.Skeletons ?? [], s.Skeleton))
                        .MaxBy(r => ped.Meshes.Count(m => Anim.Poser.Skin(m, r) is not null))!;
                    meshes = ped.Meshes;
                    on = member?.Character is not null
                        ? $"{character.Name} ({member.Match switch { CastMatch.Wardrobe => $"scene model wardrobe, {character.Pieces.Count} parts", CastMatch.Model => "scene model", _ => "named by handle" }})"
                        : $"{character.Name} (stand-in {(female ? "female" : "male")} body, scene model unnamed)";
                }
                else
                {
                    var best = skeletons.MaxBy(s => ClipSampler.Coverage(clip, s.Skeleton));
                    rig = best.Skeleton;
                    on = $"{best.Name} skeleton, model unknown";
                }
                var sampled = ClipSampler.Sample(clip, rig);
                if (face is not null)
                    sampled.AddRange(ClipSampler.Sample(face, rig).Where(f => !sampled.Exists(c => c.Bone == f.Bone && c.Rotation == f.Rotation)));
                if (sampled.Count == 0) continue;
                File.WriteAllBytes(path, Gta6Glb.Animated(clip.Name, meshes, rig, false, sampled, clip));
                written++;
                log($"{clip.Name}: {clip.Duration:F2} s, {sampled.Count} channels on {on}{(face is null ? "" : ", with face")}");
                continue;
            }
            if (models.TryGetValue(handle, out var model))
            {
                var resource = model.Load(Path.Combine(root, model.Archive), withGfx: true);
                if (Skeleton.Find(resource) is not { } own || ClipSampler.Coverage(clip, own) == 0) continue;
                var meshes = Drawable.ExtractMeshes(resource, Textures());
                var sampled = ClipSampler.Sample(clip, own);
                File.WriteAllBytes(path, Gta6Glb.Animated(clip.Name, meshes, own, true, sampled, clip));
                written++;
                log($"{clip.Name}: {clip.Duration:F2} s, {sampled.Count} channels on prop {model.Name}");
            }
        }
        return written;
    }
}
