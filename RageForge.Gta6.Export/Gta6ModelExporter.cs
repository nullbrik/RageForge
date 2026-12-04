/* RAGEFORGE - GTA VI Model Exporter */

using System.Text;
using RageForge.Gta5.Models;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public delegate IReadOnlyList<DecodedMesh> MeshAttachments(IndexEntry entry, RageResource body, TextureCatalog catalog, IReadOnlyList<DecodedMesh> meshes);

public static class Gta6ModelExporter
{
    public static readonly string[] BodyNames = ["ambient_malebody", "ambient_femalebody"];

    public static string FileName(IndexEntry e)
    {
        string ext = e.Kind switch
        {
            ResourceKind.Xml => "xml",
            ResourceKind.Pso => "pso",
            ResourceKind.Rbf => "rbf",
            ResourceKind.Gfx => "gfx",
            ResourceKind.Dds => "dds",
            ResourceKind.Png => "png",
            ResourceKind.Text => "txt",
            ResourceKind.Audio => "awc",
            ResourceKind.Video => "bk2",
            ResourceKind.Shader => "psocache",
            ResourceKind.Resource or ResourceKind.RageObj => e.Tag is { } tag ? $"{tag}.rsc" : "rsc",
            _ => "bin",
        };
        return $"{GltfWriter.SafeName(e.Name)}.{ext}";
    }

    public static bool IsWardrobe(IndexEntry e) => e is { Archive: "packs.rpf", Kind: ResourceKind.Resource, Sub: "7a" };

    public static Func<string, Skeleton?> SkeletonReference(string root, IReadOnlyList<IndexEntry> all, IndexEntry entry)
    {
        var fragments = all.Where(e => e.Tag == "ft").GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MaxBy(e => e.Size)!, StringComparer.OrdinalIgnoreCase);
        return name =>
        {
            if (!fragments.TryGetValue(name, out var f) || f == entry) return null;
            try { return Skeleton.Find(f.Load(Path.Combine(root, f.Archive))); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or NotSupportedException) { return null; }
        };
    }

    public static List<Skeleton> Bodies(string root, IReadOnlyList<IndexEntry> index)
    {
        var result = new List<Skeleton>();
        foreach (var name in BodyNames)
        {
            if (index.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).MaxBy(e => e.Size) is not { } body) continue;
            try
            {
                if (Skeleton.Find(body.Load(Path.Combine(root, body.Archive), withGfx: false)) is { } skeleton) result.Add(skeleton);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or NotSupportedException)
            {
            }
        }
        return result;
    }

    public static IReadOnlyList<int> Lods(IndexEntry entry, string gameRoot)
    {
        try { return Drawable.LodSlots(entry.Load(Path.Combine(gameRoot, entry.Archive))); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or NotSupportedException) { return []; }
    }

    public static Gta5ExportResult Export(IndexEntry entry, string gameRoot, TextureCatalog catalog, Func<string, Skeleton?> reference, string outDir, Gta5ModelExport what,
        IProgress<string> progress, CancellationToken ct, MeshAttachments? attachments = null, Gta6ExportOptions? options = null)
    {
        options ??= Gta6ExportOptions.Default;
        string archive = Path.Combine(gameRoot, entry.Archive);
        string stem = GltfWriter.SafeName(entry.Name);
        var sink = new Sink(Path.Combine(outDir, stem), ct);
        RageResource? resource = null;
        RageResource Resource() => resource ??= entry.Load(archive);
        var byLod = new Dictionary<int, List<DecodedMesh>>();
        List<DecodedMesh> Meshes(int lod)
        {
            if (byLod.TryGetValue(lod, out var known)) return known;
            var list = World.WorldShapes.Mesh(Resource()) is { } shape ? [shape] : WithAttachments(Drawable.ExtractMeshes(Resource(), catalog, lod: lod));
            byLod[lod] = list;
            return list;
        }
        List<DecodedMesh> WithAttachments(List<DecodedMesh> body)
        {
            if (attachments is not null) body.AddRange(attachments(entry, Resource(), catalog, body));
            return body;
        }
        if (what.HasFlag(Gta5ModelExport.Model))
        {
            IReadOnlyList<int> levels = options.AllLods ? Drawable.LodSlots(Resource()) : options.Lods ?? [0];
            if (levels.Count == 0) levels = [0];
            foreach (int lod in levels)
            {
                string name = levels.Count > 1 || options.Lods is not null && lod != 0 ? $"{stem}_lod{lod}" : stem;
                progress.Report($"{name}: model...");
                Gta6Scene? scene = null;
                var own = new List<Skeleton>();
                Skeleton? rig = null;
                Gta6Scene Scene()
                {
                    if (scene is not null) return scene;
                    own = Skeleton.FindAll(Resource());
                    rig = Gta6Glb.Rig(entry.Name, own, Meshes(lod), reference);
                    return scene = Gta6Glb.ModelScene(Meshes(lod), rig, own, catalog, options.TintRow, options.Layers);
                }
                if (!options.ObjOnly)
                    sink.Write(name + ".glb", () => Scene().Glb(Gta6Glb.Bones(rig)));
                if (options.Obj || options.ObjOnly)
                    WriteObj(sink, name, () => Scene().Obj(name));
            }
        }
        if (what.HasFlag(Gta5ModelExport.Textures))
        {
            progress.Report($"{stem}: textures...");
            List<DecodedMesh> list;
            try { list = Meshes(options.Lods?.FirstOrDefault() ?? 0); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException) { sink.Fail(); list = []; }
            WriteTextures(sink, list);
        }
        if (what.HasFlag(Gta5ModelExport.Raw))
        {
            progress.Report($"{stem}: raw files...");
            sink.Write(Path.Combine("raw", FileName(entry)), () => entry.ReadAll(archive));
        }
        return sink.Result;
    }

    public static Gta5ExportResult ExportPed(AssembledPed ped, string gameRoot, IReadOnlyList<Skeleton> bodies, string outDir, Gta5ModelExport what,
        IProgress<string> progress, CancellationToken ct, Gta6ExportOptions? options = null, Gta6PedKit? kit = null, TextureCatalog? catalog = null, string suffix = "")
    {
        options ??= Gta6ExportOptions.Default;
        string folder = GltfWriter.SafeName(ped.Character.Name);
        string stem = folder + suffix;
        var sink = new Sink(Path.Combine(outDir, folder), ct);
        var rig = Gta6Glb.PedRig(ped, bodies);
        var materials = new Gta6Materials(catalog);
        if (kit is not null && options.HeadSkin != 0 && Gta6PedLook.ApplyHeadSkin(ped, kit, materials, options.HeadSkin) is { } skinNote)
            progress.Report($"{stem}: {skinNote}");
        var look = kit is null ? new PedLook { Rig = rig } : Gta6PedLook.Prepare(ped, rig, bodies, kit, options);
        foreach (var note in look.Notes) progress.Report($"{stem}: {note}");
        var bones = Gta6Glb.Bones(rig, look.Pose);
        var animations = new List<GltfAnimation>();
        if (kit is not null && rig is not null && bones is not null && options.Clips.Count > 0)
            animations = Clips(kit, rig, bones, options, progress);
        if (what.HasFlag(Gta5ModelExport.Model) && !options.ObjOnly)
        {
            progress.Report($"{stem}: model...");
            sink.Write(stem + ".glb", () =>
            {
                var scene = Gta6Glb.PedScene(options.AnimOnly ? [] : ped.Meshes, rig, catalog, options.TintRow, look.Morphs, requireMeshes: !options.AnimOnly);
                return scene.Glb(bones, animations);
            });
        }
        if (what.HasFlag(Gta5ModelExport.Parts) && !options.AnimOnly)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ped.Pieces.Count && i < ped.Character.Pieces.Count; i++)
            {
                if (ped.Pieces[i].Count == 0) continue;
                string name = GltfWriter.SafeName(ped.Character.Pieces[i].Name);
                if (!names.Add(name)) name = $"{name}_{i:D2}";
                progress.Report($"{stem}: part {name}...");
                var piece = ped.Pieces[i];
                sink.Write(Path.Combine("parts", name + suffix + ".glb"), () => Gta6Glb.PedScene(piece, rig, catalog, options.TintRow, look.Morphs).Glb(bones));
            }
        }
        if (what.HasFlag(Gta5ModelExport.Textures))
        {
            progress.Report($"{stem}: textures...");
            WriteTextures(sink, ped.Meshes);
        }
        if (what.HasFlag(Gta5ModelExport.Raw))
        {
            progress.Report($"{stem}: raw files...");
            foreach (var piece in ped.Character.Pieces.DistinctBy(p => p.Entry))
            {
                var e = piece.Entry;
                sink.Write(Path.Combine("raw", FileName(e)), () => e.ReadAll(Path.Combine(gameRoot, e.Archive)));
            }
        }
        if ((options.Obj || options.ObjOnly) && what.HasFlag(Gta5ModelExport.Model) && !options.AnimOnly)
        {
            progress.Report($"{stem}: obj...");
            WriteObj(sink, stem, () =>
            {
                Gta6PedLook.Bake(ped, look, options.Expressions);
                return Gta6Glb.PedScene(ped.Meshes, null, catalog, options.TintRow).Obj(stem);
            });
        }
        return sink.Result;
    }

    private static List<GltfAnimation> Clips(Gta6PedKit kit, Skeleton rig, List<GltfBone> bones, Gta6ExportOptions options, IProgress<string> progress)
    {
        var result = new List<GltfAnimation>();
        var dictionaries = new Dictionary<string, ClipDictionary?>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in options.Clips)
        {
            int cut = spec.LastIndexOf('/');
            if (cut <= 0 || cut == spec.Length - 1)
            {
                progress.Report($"clip '{spec}': expected <dictionary>/<clip>");
                continue;
            }
            string dictName = spec[..cut], clipName = spec[(cut + 1)..];
            if (!dictionaries.TryGetValue(dictName, out var dict))
                dictionaries[dictName] = dict = Gta6AnimationExporter.FindDictionary(kit.Root, kit.Index, dictName);
            if (dict is null)
            {
                progress.Report($"clip '{spec}': no clip dictionary named '{dictName}'");
                continue;
            }
            var clip = dict.Clips.FirstOrDefault(c => c.Name.Equals(clipName, StringComparison.OrdinalIgnoreCase))
                ?? dict.Clips.FirstOrDefault(c => c.Name.EndsWith(clipName, StringComparison.OrdinalIgnoreCase))
                ?? dict.Clips.FirstOrDefault(c => c.Name.Contains(clipName, StringComparison.OrdinalIgnoreCase));
            if (clip is null)
            {
                progress.Report($"clip '{spec}': not in the dictionary ({string.Join(", ", dict.Clips.Take(12).Select(c => c.Name))}{(dict.Clips.Count > 12 ? ", ..." : "")})");
                continue;
            }
            var channels = ClipSampler.Sample(clip, rig);
            if (channels.Count == 0)
            {
                progress.Report($"clip '{spec}': no track matches the skeleton");
                continue;
            }
            result.Add(Gta6Glb.Animation($"{dictName}/{clip.Name}", bones, channels, options.InPlace ? null : clip));
            progress.Report($"clip {clip.Name}: {clip.Duration:F2} s, {channels.Count} channels{(options.InPlace ? ", in place" : "")}");
        }
        return result;
    }

    private static void WriteObj(Sink sink, string name, Func<ObjExport> build)
    {
        ObjExport? obj = null;
        ObjExport Obj() => obj ??= build();
        sink.Write(name + ".obj", () => Encoding.UTF8.GetBytes(Obj().Obj));
        sink.Write(name + ".mtl", () => Encoding.UTF8.GetBytes(Obj().Mtl));
        if (obj is null) return;
        foreach (var (file, png) in obj.Textures)
            sink.Write(file, () => png);
    }

    private static void WriteTextures(Sink sink, IReadOnlyList<DecodedMesh> meshes)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in meshes)
            foreach (var (texture, suffix) in new[] { (m.Texture, ""), (m.NormalMap, "_n"), (m.SpecularMap, "_s"), (m.MetalRoughness, "_mr") })
                if (texture is { } t && t.Width > 0 && seen.Add(Gta6Glb.TextureName(m, suffix)))
                    sink.Write(Path.Combine("textures", Gta6Glb.TextureName(m, suffix) + ".png"), () => PngWriter.Write(t.Rgba, t.Width, t.Height));
    }

    private sealed class Sink(string root, CancellationToken ct)
    {
        private int _files;
        private int _failed;

        public Gta5ExportResult Result => new(_files, _failed);

        public void Fail() => _failed++;

        public void Write(string relative, Func<byte[]> build)
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(root, relative);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, build());
                _files++;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                _failed++;
            }
        }
    }
}
