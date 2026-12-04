/* RAGEFORGE - GTA VI Model Exporter */

using RageForge.Gta5.Models;
using RageForge.Gta5.Writers;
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

    public static Gta5ExportResult Export(IndexEntry entry, string gameRoot, TextureCatalog catalog, Func<string, Skeleton?> reference, string outDir, Gta5ModelExport what,
        IProgress<string> progress, CancellationToken ct, MeshAttachments? attachments = null)
    {
        string archive = Path.Combine(gameRoot, entry.Archive);
        string stem = GltfWriter.SafeName(entry.Name);
        var sink = new Sink(Path.Combine(outDir, stem), ct);
        RageResource? resource = null;
        RageResource Resource() => resource ??= entry.Load(archive);
        List<DecodedMesh>? meshes = null;
        List<DecodedMesh> Meshes() => meshes ??= World.WorldShapes.Mesh(Resource()) is { } shape
            ? [shape]
            : WithAttachments(Drawable.ExtractMeshes(Resource(), catalog));
        List<DecodedMesh> WithAttachments(List<DecodedMesh> body)
        {
            if (attachments is not null) body.AddRange(attachments(entry, Resource(), catalog, body));
            return body;
        }
        if (what.HasFlag(Gta5ModelExport.Model))
        {
            progress.Report($"{stem}: model...");
            sink.Write(stem + ".glb", () => { var own = Skeleton.FindAll(Resource()); return Gta6Glb.Model(Meshes(), Gta6Glb.Rig(entry.Name, own, Meshes(), reference), own); });
        }
        if (what.HasFlag(Gta5ModelExport.Textures))
        {
            progress.Report($"{stem}: textures...");
            List<DecodedMesh> list;
            try { list = Meshes(); }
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
        IProgress<string> progress, CancellationToken ct)
    {
        string stem = GltfWriter.SafeName(ped.Character.Name);
        var sink = new Sink(Path.Combine(outDir, stem), ct);
        var rig = Gta6Glb.PedRig(ped, bodies);
        if (what.HasFlag(Gta5ModelExport.Model))
        {
            progress.Report($"{stem}: model...");
            sink.Write(stem + ".glb", () => Gta6Glb.Ped(ped.Meshes, rig));
        }
        if (what.HasFlag(Gta5ModelExport.Parts))
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ped.Pieces.Count && i < ped.Character.Pieces.Count; i++)
            {
                if (ped.Pieces[i].Count == 0) continue;
                string name = GltfWriter.SafeName(ped.Character.Pieces[i].Name);
                if (!names.Add(name)) name = $"{name}_{i:D2}";
                progress.Report($"{stem}: part {name}...");
                var piece = ped.Pieces[i];
                sink.Write(Path.Combine("parts", name + ".glb"), () => Gta6Glb.Ped(piece, rig));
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
        return sink.Result;
    }

    private static void WriteTextures(Sink sink, IReadOnlyList<DecodedMesh> meshes)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in meshes)
            foreach (var (texture, suffix) in new[] { (m.Texture, ""), (m.NormalMap, "_n"), (m.SpecularMap, "_s") })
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
