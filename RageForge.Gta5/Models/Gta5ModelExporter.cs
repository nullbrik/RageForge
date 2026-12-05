/* RAGEFORGE - GTA V Model Exporter */

using RageForge.Gta5.Resources;
using RageForge.Gta5.Writers;

namespace RageForge.Gta5.Models;

[Flags]
public enum Gta5ModelExport
{
    None = 0,
    Textures = 1,
    Model = 2,
    Parts = 4,
    Raw = 8,
}

public sealed record Gta5ExportResult(int Files, int Failed);

public static class Gta5ModelExporter
{
    public static bool HasParts(Gta5ModelResolver resolver, Gta5File file) =>
        Gta5ModelResolver.IsPed(file) || (file.Entry.Extension == ".ydd" && resolver.AllParts(file).Count > 1);

    public static Gta5ExportResult Export(Gta5ModelResolver resolver, Gta5File file, string outDir, Gta5ModelExport what,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        bool ped = Gta5ModelResolver.IsPed(file);
        string stem = Path.GetFileNameWithoutExtension(file.Entry.Name);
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

        var (defaultParts, _) = resolver.Load(file);

        if (what.HasFlag(Gta5ModelExport.Model))
        {
            progress?.Report($"{stem}: model...");
            Write(Path.Combine(root, stem + ".glb"), () => BuildGlb(resolver, file, defaultParts));
        }

        if (what.HasFlag(Gta5ModelExport.Parts))
        {
            var groups = resolver.AllParts(file).GroupBy(PartName).Where(g => g.Any(HasVisibleGeometry)).ToList();
            int i = 0;
            foreach (var group in groups)
            {
                progress?.Report($"{stem}: part {++i}/{groups.Count} ({group.Key})...");
                var list = group.ToList();
                Write(Path.Combine(root, "parts", GltfWriter.SafeName(group.Key) + ".glb"), () => BuildGlb(resolver, file, list));
            }
        }

        if (what.HasFlag(Gta5ModelExport.Textures))
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in Textures(resolver, file, ped, defaultParts).Where(t => t.Decodable && seen.Add(t.Name)))
            {
                progress?.Report($"{stem}: texture {t.Name}");
                Write(Path.Combine(root, "textures", GltfWriter.SafeName(t.Name) + ".png"), () =>
                {
                    var image = t.Decode();
                    return PngWriter.Write(image.Rgba, image.Width, image.Height);
                });
            }
        }

        if (what.HasFlag(Gta5ModelExport.Raw))
        {
            string baseFolder = Gta5ModelResolver.FolderOf(file);
            var raw = ped ? resolver.PedFiles(file) : RawFiles(resolver, file, defaultParts);
            foreach (var f in raw.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            {
                string rel = f.Path.StartsWith(baseFolder + "\\", StringComparison.OrdinalIgnoreCase)
                    ? f.Path[(baseFolder.Length + 1)..]
                    : Path.Combine(ped ? "pedprops" : "shared", f.Entry.Name);
                progress?.Report($"{stem}: {rel}");
                Write(Path.Combine(root, "raw", rel), () => f.Read());
            }
        }

        return new Gta5ExportResult(files, failed);
    }

    private static IEnumerable<Gta5Texture> Textures(Gta5ModelResolver resolver, Gta5File file, bool ped, List<Gta5Part> parts)
    {
        if (ped)
        {
            foreach (var ytd in resolver.PedFiles(file).Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd"))
                foreach (var t in resolver.Dictionary(ytd))
                    yield return t;
            yield break;
        }
        foreach (var part in parts)
        {
            foreach (var t in part.Drawable.Textures)
                yield return t;
            foreach (var name in UsedTextures(part))
                if (resolver.FindTextureSource(name, part, file).Texture is { } t)
                    yield return t;
        }
        foreach (var ytd in Siblings(resolver, file).Where(f => f.Entry.Extension == ".ytd"))
            foreach (var t in resolver.Dictionary(ytd))
                yield return t;
    }

    private static List<Gta5File> RawFiles(Gta5ModelResolver resolver, Gta5File file, List<Gta5Part> parts)
    {
        var raw = new List<Gta5File> { file };
        raw.AddRange(Siblings(resolver, file));
        foreach (var part in parts)
            foreach (var name in UsedTextures(part))
                if (resolver.FindTextureSource(name, part, file).Dictionary is { } ytd)
                    raw.Add(ytd);
        return raw;
    }

    private static IEnumerable<Gta5File> Siblings(Gta5ModelResolver resolver, Gta5File file)
    {
        string stem = Path.GetFileNameWithoutExtension(file.Entry.Name);
        string baseName = stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase) ? stem[..^3] : stem;
        var names = new HashSet<string>([stem, baseName, baseName + "_hi", stem + "+hi", baseName + "+hi"], StringComparer.OrdinalIgnoreCase);
        return resolver.FilesIn(Gta5ModelResolver.FolderOf(file))
            .Where(f => f.Path != file.Path && names.Contains(Path.GetFileNameWithoutExtension(f.Entry.Name)));
    }

    private static IEnumerable<string> UsedTextures(Gta5Part part) =>
        part.Drawable.Shaders.SelectMany(s => new[] { s.Diffuse, s.Normal }).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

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
        var materialIndex = new Dictionary<(string?, string?, GltfAlpha, bool), int>();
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
                var key = (shader?.Diffuse, shader?.Normal, alpha, m.Uv is not null);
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
