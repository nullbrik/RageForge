/* RAGEFORGE - World Data Commands */

using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static class WorldDataCommands
{
    public static int HeightMap(string root, string output)
    {
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0)
        {
            Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
            return 1;
        }
        if (RageForge.Gta6.World.HeightMap.Load(index, root) is not { } map)
        {
            Console.Error.WriteLine("No world height map found in common.rpf.");
            return 1;
        }
        var rgba = new byte[map.Width * map.Height * 4];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                byte v = map.Sample(x, y);
                int o = ((map.Height - 1 - y) * map.Width + x) * 4;
                rgba[o] = rgba[o + 1] = rgba[o + 2] = v;
                rgba[o + 3] = 255;
            }
        File.WriteAllBytes(output, RageForge.Gta5.Writers.PngWriter.Write(rgba, (uint)map.Width, (uint)map.Height));
        Console.WriteLine($"{map.Width} x {map.Height} samples, {map.CellSize:F2} m each, X {map.Min.X}..{map.Max.X}, Y {map.Min.Y}..{map.Max.Y}, height {map.Min.Z}..{map.Max.Z} m (step {(map.Max.Z - map.Min.Z) / 255f:F2} m), sea value {map.Fill}, north up -> {output}");
        return 0;
    }

    public static int Roads(string root, string output)
    {
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (RoadNetwork.Load(index, root) is not { } roads)
        {
            Console.Error.WriteLine("No road network found.");
            return 1;
        }
        var classes = new (float Speed, byte R, byte G, byte B)[] { (6f, 120, 120, 120), (12f, 70, 160, 220), (16f, 90, 200, 90), (20f, 240, 200, 60), (float.MaxValue, 230, 80, 60) };
        var meshes = new List<RageForge.Gta5.Writers.GltfMesh>();
        var materials = new List<RageForge.Gta5.Writers.GltfMaterial>();
        var parts = classes.Select(_ => (Positions: new List<System.Numerics.Vector3>(), Indices: new List<uint>())).ToArray();
        int segments = 0;
        foreach (var (from, to, link) in roads.Segments())
        {
            var along = to.Position - from.Position;
            if (along.LengthSquared() < 1e-4f) continue;
            var side = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(along, System.Numerics.Vector3.UnitZ)) * MathF.Max(1.5f, 1.75f * (link.LanesTo + link.LanesFrom));
            float speed = MathF.Max(from.SpeedLimit, to.SpeedLimit);
            int k = Array.FindIndex(classes, c => speed <= c.Speed);
            var (positions, indices) = parts[k];
            uint start = (uint)positions.Count;
            positions.AddRange([from.Position - side, from.Position + side, to.Position + side, to.Position - side]);
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
            segments++;
        }
        for (int k = 0; k < classes.Length; k++)
        {
            if (parts[k].Indices.Count == 0) continue;
            var c = classes[k];
            materials.Add(new RageForge.Gta5.Writers.GltfMaterial($"speed_up_to_{(c.Speed == float.MaxValue ? "max" : c.Speed.ToString("0"))}_ms",
                RageForge.Gta5.Writers.PngWriter.Write([c.R, c.G, c.B, 255], 1, 1), null, RageForge.Gta5.Writers.GltfAlpha.Opaque));
            var uv = new System.Numerics.Vector2[parts[k].Positions.Count];
            meshes.Add(new RageForge.Gta5.Writers.GltfMesh(materials[^1].Name, [.. parts[k].Positions], null, uv, [.. parts[k].Indices], materials.Count - 1));
        }
        File.WriteAllBytes(output, RageForge.Gta5.Writers.GltfWriter.WriteGlb(meshes, materials));
        Console.WriteLine($"{roads.Nodes.Count:N0} nodes, {roads.Links.Count:N0} links, {segments:N0} road segments -> {output}");
        return 0;
    }

    public static int Animations(string root, string dictionary, string output)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        RageForge.Gta6.Anim.ClipDictionary? clips = null;
        var candidates = index.Where(e => e.Archive == "anim.rpf" && e.Kind is RageForge.Gta6.Carve.ResourceKind.Resource or RageForge.Gta6.Carve.ResourceKind.RageObj).ToList();
        var match = new System.Collections.Concurrent.ConcurrentBag<(IndexEntry Entry, string Name)>();
        Parallel.ForEach(candidates, e =>
        {
            try
            {
                if (RageForge.Gta6.Anim.ClipDictionary.NameOf(e.Load(Path.Combine(root, e.Archive), withGfx: false)) is { } name && name.Contains(dictionary, StringComparison.OrdinalIgnoreCase))
                    match.Add((e, name));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
            }
        });
        if (match.OrderBy(m => m.Name.Equals(dictionary, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(m => m.Name.Length).FirstOrDefault() is { Entry: not null } found)
            clips = RageForge.Gta6.Anim.ClipDictionary.Parse(found.Entry.Load(Path.Combine(root, found.Entry.Archive), withGfx: true));
        if (clips is null)
        {
            Console.Error.WriteLine($"No clip dictionary named '{dictionary}' in anim.rpf.");
            return 1;
        }
        int written = WriteClips(root, index, clips, output);
        Console.WriteLine($"{written} of {clips.Clips.Count} clips of {clips.Name} -> {output}");
        RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        return 0;
    }

    public static int Cutscene(string root, string scene, string output)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        var catalog = RageForge.Gta6.Anim.Cutscenes.Load(root, index, GameIndexer.DefaultIndexDir);
        var names = catalog.Scenes.Where(n => n.Contains(scene, StringComparison.OrdinalIgnoreCase)).ToList();
        if (names.Count != 1 && !names.Contains(scene, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"{names.Count} scenes match '{scene}' ({catalog.Scenes.Count()} in all):");
            foreach (var n in names.Take(40)) Console.WriteLine("  " + n);
            RageForge.Gta6.Rpf9.TocCipher.Shutdown();
            return names.Count == 0 ? 1 : 0;
        }
        string name = names.FirstOrDefault(n => n.Equals(scene, StringComparison.OrdinalIgnoreCase)) ?? names[0];
        var clips = catalog.Open(name)!;
        int unresolved = clips.Clips.Sum(c => c.Pending.Count);
        string folder = Path.Combine(output, RageForge.Gta5.Writers.GltfWriter.SafeName(name));
        var objects = RageForge.Gta6.Anim.SceneCast.ObjectsOf(RageForge.Gta6.Anim.SceneCast.LoadFiles(root, index), RageForge.Gta6.Anim.SceneCast.SceneOf(name));
        var library = RageForge.Gta6.Peds.PedLibrary.Build(index);
        var wardrobes = RageForge.Gta6.Peds.ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir);
        int written = WriteClips(root, index, clips, folder, objects, library, wardrobes);
        Console.WriteLine($"{name}: {written} of {clips.Clips.Count} clips written, {unresolved} windows without animation, {objects.Count(o => o.Kind == RageForge.Gta6.Anim.SceneObjectKind.Ped)} peds and {objects.Count(o => o.Kind == RageForge.Gta6.Anim.SceneObjectKind.Prop)} props in the scene files");
        RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        return 0;
    }

    private static int WriteClips(string root, IReadOnlyList<IndexEntry> index, RageForge.Gta6.Anim.ClipDictionary clips, string output,
        IReadOnlyList<RageForge.Gta6.Anim.SceneObject>? objects = null, IReadOnlyList<RageForge.Gta6.Peds.PedCharacter>? library = null,
        RageForge.Gta6.Peds.ModelWardrobes? wardrobes = null)
    {
        RageForge.Gta6.Model.TextureCatalog? textures = null;
        RageForge.Gta6.Model.TextureCatalog Textures() => textures ??= RageForge.Gta6.Model.TextureCatalog.Build(root, 1024);
        var skeletons = new List<(string Name, RageForge.Gta6.Model.Skeleton Skeleton)>();
        foreach (var name in new[] { "ambient_malebody", "ambient_femalebody" })
            if (index.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).MaxBy(e => e.Size) is { } body
                && RageForge.Gta6.Model.Skeleton.Find(body.Load(Path.Combine(root, body.Archive), withGfx: false)) is { } skeleton)
                skeletons.Add((name, skeleton));
        var models = index.Where(e => e.Tag is "dr" or "ft").GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.MaxBy(e => e.Size)!, StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(output);
        int written = 0;
        foreach (var clip in clips.Clips)
        {
            if (clip.Name.EndsWith("_face", StringComparison.OrdinalIgnoreCase)) continue;
            string handle = RageForge.Gta6.Anim.SceneCast.HandleOf(clip.Name);
            string path = Path.Combine(output, RageForge.Gta5.Writers.GltfWriter.SafeName(clip.Name) + ".glb");
            bool actor = skeletons.Count > 0 && skeletons.Max(s => RageForge.Gta6.Anim.ClipSampler.Coverage(clip, s.Skeleton)) >= 8;
            if (!actor && RageForge.Gta6.Anim.ClipSampler.IsCamera(clip))
            {
                var camera = new RageForge.Gta6.Model.Skeleton { Bones = [new RageForge.Gta6.Model.Bone(0, clip.Name, -1, 0, System.Numerics.Quaternion.Identity, default, System.Numerics.Vector3.One, System.Numerics.Matrix4x4.Identity)] };
                var channels = RageForge.Gta6.Anim.ClipSampler.SampleCamera(clip);
                if (channels.Count == 0) continue;
                File.WriteAllBytes(path, AnimatedGlb(clip.Name, [], camera, false, channels, null));
                written++;
                Console.WriteLine($"{clip.Name}: {clip.Duration:F2} s, camera");
                continue;
            }
            if (actor)
            {
                var face = clips.Clips.FirstOrDefault(c => c.Name.Equals(handle + "_face", StringComparison.OrdinalIgnoreCase));
                RageForge.Gta6.Anim.CastMember? member = objects is not null && library is not null ? RageForge.Gta6.Anim.SceneCast.Resolve(handle, objects, library, wardrobes) : null;
                IReadOnlyList<RageForge.Gta6.Model.DecodedMesh> meshes = [];
                RageForge.Gta6.Model.Skeleton rig;
                string on;
                bool female = clip.Bindings.Any(b => b.Animation.Name.Contains("@female@", StringComparison.OrdinalIgnoreCase));
                var standIn = library?.Where(c => c.Kind == RageForge.Gta6.Peds.PedKind.World && c.Name.Contains(female ? "_fr" : "_mr", StringComparison.OrdinalIgnoreCase)).MaxBy(c => c.Pieces.Sum(p => (long)p.Entry.Size));
                if ((member?.Character ?? standIn) is { } character)
                {
                    var ped = RageForge.Gta6.Peds.PedAssembler.Assemble(root, character, Textures(), RageForge.Gta6.Peds.FacePresets.Empty);
                    rig = skeletons.Select(s => RageForge.Gta6.Model.Skeleton.Compose(ped.Skeletons ?? [], s.Skeleton))
                        .MaxBy(r => ped.Meshes.Count(m => RageForge.Gta6.Anim.Poser.Skin(m, r) is not null))!;
                    meshes = ped.Meshes;
                    on = member?.Character is not null
                        ? $"{character.Name} ({member.Match switch { RageForge.Gta6.Anim.CastMatch.Wardrobe => $"scene model wardrobe, {character.Pieces.Count} parts", RageForge.Gta6.Anim.CastMatch.Model => "scene model", _ => "named by handle" }})"
                        : $"{character.Name} (stand-in {(female ? "female" : "male")} body, scene model unnamed)";
                }
                else
                {
                    var best = skeletons.MaxBy(s => RageForge.Gta6.Anim.ClipSampler.Coverage(clip, s.Skeleton));
                    rig = best.Skeleton;
                    on = $"{best.Name} skeleton, model unknown";
                }
                var sampled = RageForge.Gta6.Anim.ClipSampler.Sample(clip, rig);
                if (face is not null)
                    sampled.AddRange(RageForge.Gta6.Anim.ClipSampler.Sample(face, rig).Where(f => !sampled.Exists(c => c.Bone == f.Bone && c.Rotation == f.Rotation)));
                if (sampled.Count == 0) continue;
                File.WriteAllBytes(path, AnimatedGlb(clip.Name, meshes, rig, false, sampled, clip));
                written++;
                Console.WriteLine($"{clip.Name}: {clip.Duration:F2} s, {sampled.Count} channels on {on}{(face is null ? "" : ", with face")}");
                continue;
            }
            if (models.TryGetValue(handle, out var model))
            {
                var resource = model.Load(Path.Combine(root, model.Archive), withGfx: true);
                if (RageForge.Gta6.Model.Skeleton.Find(resource) is not { } own || RageForge.Gta6.Anim.ClipSampler.Coverage(clip, own) == 0) continue;
                var meshes = RageForge.Gta6.Model.Drawable.ExtractMeshes(resource, Textures());
                var sampled = RageForge.Gta6.Anim.ClipSampler.Sample(clip, own);
                File.WriteAllBytes(path, AnimatedGlb(clip.Name, meshes, own, true, sampled, clip));
                written++;
                Console.WriteLine($"{clip.Name}: {clip.Duration:F2} s, {sampled.Count} channels on prop {model.Name}");
            }
        }
        return written;
    }

    private static byte[] AnimatedGlb(string name, IReadOnlyList<RageForge.Gta6.Model.DecodedMesh> source, RageForge.Gta6.Model.Skeleton rig, bool ownSkeleton,
        List<RageForge.Gta6.Anim.SampledChannel> channels, RageForge.Gta6.Anim.Clip? moverOf)
    {
        var meshes = new List<RageForge.Gta5.Writers.GltfMesh>();
        var materials = new List<RageForge.Gta5.Writers.GltfMaterial>();
        var byTexture = new Dictionary<(object?, object?, RageForge.Gta5.Writers.GltfAlpha), int>();
        foreach (var m in source)
        {
            if (m.Positions.Count == 0 || m.Indices.Count < 3 || RageForge.Gta6.Anim.Poser.Skin(m, rig, ownSkeleton) is not { } skin) continue;
            var uv = m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == m.Positions.Count ? m.Uvs[0].Uv : null;
            var alpha = m.TextureCutout ? RageForge.Gta5.Writers.GltfAlpha.Mask : m.IsTranslucent ? RageForge.Gta5.Writers.GltfAlpha.Blend : RageForge.Gta5.Writers.GltfAlpha.Opaque;
            var texture = uv is null ? null : m.Texture;
            var normal = uv is null ? null : m.NormalMap;
            var key = ((object?)texture?.Rgba, (object?)normal?.Rgba, alpha);
            if (!byTexture.TryGetValue(key, out int material))
            {
                byTexture[key] = material = materials.Count;
                materials.Add(new RageForge.Gta5.Writers.GltfMaterial($"material_{material}",
                    texture is { Width: > 0 } t ? RageForge.Gta5.Writers.PngWriter.Write(t.Rgba, t.Width, t.Height) : null,
                    normal is { Width: > 0 } n ? RageForge.Gta5.Writers.PngWriter.Write(n.Rgba, n.Width, n.Height) : null, alpha));
            }
            meshes.Add(new RageForge.Gta5.Writers.GltfMesh($"mesh_{meshes.Count}",
                [.. m.Positions.Select(p => new System.Numerics.Vector3(p.X, p.Y, p.Z))],
                m.Normals is { } normals && normals.Count == m.Positions.Count ? [.. normals.Select(p => new System.Numerics.Vector3(p.X, p.Y, p.Z))] : null,
                uv is null ? null : [.. uv.Select(p => new System.Numerics.Vector2(p.U, p.V))],
                [.. m.Indices], material, skin.Joints, skin.Weights));
        }
        var bones = rig.Bones.Select(b => new RageForge.Gta5.Writers.GltfBone(b.Name, b.Parent, b.Bind)).ToList();
        var all = new List<RageForge.Gta6.Anim.SampledChannel>(channels);
        if (moverOf is not null && RageForge.Gta6.Anim.ClipSampler.SampleMover(moverOf, bones.Count) is { Count: > 0 } mover)
        {
            int at = bones.Count;
            bones = [.. bones.Select(b => b.Parent < 0 ? b with { Parent = at } : b)];
            bones.Add(new RageForge.Gta5.Writers.GltfBone("mover", -1, System.Numerics.Matrix4x4.Identity));
            all.AddRange(mover);
        }
        var animation = new RageForge.Gta5.Writers.GltfAnimation(name, [.. all.Select(c => new RageForge.Gta5.Writers.GltfChannel(c.Bone,
            c.Rotation ? RageForge.Gta5.Writers.GltfPath.Rotation : RageForge.Gta5.Writers.GltfPath.Translation, c.Times, c.Values))]);
        return RageForge.Gta5.Writers.GltfWriter.WriteGlb(meshes, materials, bones: bones, animations: [animation]);
    }
}
