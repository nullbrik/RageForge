/* RAGEFORGE - GTA V Ped Exporter */

using RageForge.Gta5.Resources;
using RageForge.Gta5.Writers;

namespace RageForge.Gta5.Peds;

[Flags]
public enum Gta5PedExport
{
    None = 0,
    Textures = 1,
    Model = 2,
    Parts = 4,
    Raw = 8,
}

public sealed record Gta5PedExportResult(int Files, int Failed);

public static class Gta5PedExporter
{
    public static Gta5PedExportResult Export(Gta5ModelResolver resolver, Gta5File ped, string outDir, Gta5PedExport what,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        string stem = Path.GetFileNameWithoutExtension(ped.Entry.Name);
        string root = Path.Combine(outDir, GltfWriter.SafeName(stem));
        Directory.CreateDirectory(root);
        int files = 0, failed = 0;

        void Write(string path, Func<byte[]> content)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var bytes = content();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
                files++;
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException)
            {
                failed++;
                progress?.Report($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        if (what.HasFlag(Gta5PedExport.Model))
        {
            progress?.Report($"{stem}: full model...");
            var (parts, _) = resolver.Load(ped);
            Write(Path.Combine(root, stem + ".glb"), () => BuildGlb(resolver, ped, parts));
        }

        if (what.HasFlag(Gta5PedExport.Parts))
        {
            var parts = resolver.AllParts(ped);
            int i = 0;
            foreach (var group in parts.GroupBy(p => PartName(p)).Where(g => g.Any(HasVisibleGeometry)))
            {
                progress?.Report($"{stem}: part {++i} ({group.Key})...");
                var list = group.ToList();
                Write(Path.Combine(root, "parts", GltfWriter.SafeName(group.Key) + ".glb"), () => BuildGlb(resolver, ped, list));
            }
        }

        var raw = what.HasFlag(Gta5PedExport.Raw) || what.HasFlag(Gta5PedExport.Textures) ? resolver.PedFiles(ped) : [];

        if (what.HasFlag(Gta5PedExport.Textures))
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ytd in raw.Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd"))
            {
                progress?.Report($"{stem}: textures {ytd.Entry.Name}...");
                foreach (var t in resolver.Dictionary(ytd).Where(t => t.Decodable && seen.Add(t.Name)))
                    Write(Path.Combine(root, "textures", GltfWriter.SafeName(t.Name) + ".png"), () =>
                    {
                        var image = t.Decode();
                        return PngWriter.Write(image.Rgba, image.Width, image.Height);
                    });
            }
        }

        if (what.HasFlag(Gta5PedExport.Raw))
        {
            string baseFolder = Gta5ModelResolver.FolderOf(ped);
            foreach (var f in raw)
            {
                string rel = f.Path.StartsWith(baseFolder + "\\", StringComparison.OrdinalIgnoreCase)
                    ? f.Path[(baseFolder.Length + 1)..]
                    : Path.Combine("pedprops", f.Entry.Name);
                progress?.Report($"{stem}: {rel}");
                Write(Path.Combine(root, "raw", rel), () => f.Archive.ReadFile(f.Entry));
            }
        }

        return new Gta5PedExportResult(files, failed);
    }

    private static bool HasVisibleGeometry(Gta5Part p) =>
        p.Drawable.Meshes.Any(m => p.Drawable.ShaderOf(m)?.IsHiddenHairLayer != true);

    private static string PartName(Gta5Part p)
    {
        var fileStem = Path.GetFileNameWithoutExtension(p.From.Entry.Name);
        return p.From.Entry.Extension == ".ydd" && Gta5PedComponents.Parse(fileStem) is not null ? fileStem : p.Drawable.Name;
    }

    public static byte[] BuildGlb(Gta5ModelResolver resolver, Gta5File root, IReadOnlyList<Gta5Part> parts)
    {
        var meshes = new List<GltfMesh>();
        var materials = new List<GltfMaterial>();
        var materialIndex = new Dictionary<(string?, string?, GltfAlpha), int>();
        var pngs = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);

        byte[]? Png(string? name, Gta5Part part)
        {
            if (name is null) return null;
            if (pngs.TryGetValue(name, out var cached)) return cached;
            byte[]? png = null;
            if (resolver.FindTexture(name, part, root) is { Decodable: true } t)
            {
                try
                {
                    var image = t.Decode();
                    png = PngWriter.Write(image.Rgba, image.Width, image.Height);
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
                {
                }
            }
            pngs[name] = png;
            return png;
        }

        foreach (var part in parts)
        {
            int n = 0;
            foreach (var m in part.Drawable.Meshes)
            {
                var shader = part.Drawable.ShaderOf(m);
                if (shader?.IsHiddenHairLayer == true) continue;
                var alpha = shader?.Bucket switch
                {
                    Gta5RenderBucket.Cutout => GltfAlpha.Mask,
                    Gta5RenderBucket.Alpha or Gta5RenderBucket.Decal => GltfAlpha.Blend,
                    _ => GltfAlpha.Opaque,
                };
                var key = (shader?.Diffuse, shader?.Normal, alpha);
                if (!materialIndex.TryGetValue(key, out int material))
                {
                    material = materials.Count;
                    materialIndex[key] = material;
                    materials.Add(new GltfMaterial(shader?.Diffuse ?? $"material_{material}",
                        m.Uv is not null ? Png(shader?.Diffuse, part) : null,
                        m.Uv is not null ? Png(shader?.Normal, part) : null, alpha));
                }
                meshes.Add(new GltfMesh($"{PartName(part)}_{n++}", m.Positions, m.Normals, m.Uv, m.Indices, material));
            }
        }
        if (meshes.Count == 0)
            throw new InvalidDataException("no geometry to export.");
        return GltfWriter.WriteGlb(meshes, materials);
    }
}
