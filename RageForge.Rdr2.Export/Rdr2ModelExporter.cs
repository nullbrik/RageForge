/* RAGEFORGE - RDR2 Model Exporter */

using RageForge.Gta5.Writers;
using RageForge.Rdr2.Names;
using RageForge.Rdr2.Resources;

namespace RageForge.Rdr2.Export;

public sealed record Rdr2ExportResult(int Files, int Meshes, int Textured, int MissingTextures);

public static class Rdr2ModelExporter
{
    public static GltfAlpha AlphaOf(Rdr2Pass pass) => pass switch
    {
        Rdr2Pass.Cutout => GltfAlpha.Mask,
        Rdr2Pass.Alpha or Rdr2Pass.Decal or Rdr2Pass.Water => GltfAlpha.Blend,
        _ => GltfAlpha.Opaque,
    };

    public static Rdr2ExportResult Export(Rdr2TextureResolver resolver, Rdr2File file, string outDir, bool textures, Rdr2Names? names,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(outDir);
        var parts = Rdr2Models.Load(file.ReadResource(), file.Entry.Extension, file.Entry.Name, names);
        var stem = Rdr2TextureExporter.SafeName(Path.GetFileNameWithoutExtension(file.Entry.Name));
        var (glb, meshes, textured, missing, used) = BuildGlb(resolver, file, parts, names, ct);
        File.WriteAllBytes(Path.Combine(outDir, stem + ".glb"), glb);
        int files = 1;
        if (textures && used.Count > 0)
        {
            var (written, _) = Rdr2TextureExporter.Export(used, Path.Combine(outDir, stem + "_textures"), true, true);
            files += written;
        }
        progress?.Report($"Exported {stem}.glb ({meshes} meshes, {textured} textured{(missing > 0 ? $", {missing} textures not found" : "")}).");
        return new Rdr2ExportResult(files, meshes, textured, missing);
    }

    public static (byte[] Glb, int Meshes, int Textured, int Missing, List<Rdr2Texture> Used) BuildGlb(Rdr2TextureResolver resolver, Rdr2File file,
        IReadOnlyList<Rdr2Part> parts, Rdr2Names? names, CancellationToken ct = default)
    {
        var meshes = new List<GltfMesh>();
        var materials = new List<GltfMaterial>();
        var materialIndex = new Dictionary<(string?, string?, string?, GltfAlpha), int>();
        var found = new Dictionary<string, Rdr2Texture?>(StringComparer.OrdinalIgnoreCase);
        var pngs = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        int textured = 0, missing = 0;

        Rdr2Texture? Texture(string? name, Rdr2Part part)
        {
            if (name is null) return null;
            if (!found.TryGetValue(name, out var t))
                found[name] = t = resolver.Find(name, part.Drawable, file, [part.Name]);
            return t;
        }

        byte[]? Png(string? name, Rdr2Part part, Func<byte[], byte[]>? convert = null)
        {
            if (Texture(name, part) is not { Decodable: true } t) return null;
            string key = name + (convert is null ? "" : "#converted");
            if (pngs.TryGetValue(key, out var cached)) return cached;
            byte[]? png = null;
            try
            {
                var image = t.Decode();
                png = PngWriter.Write(convert is null ? image.Rgba : convert(image.Rgba), image.Width, image.Height);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
            {
            }
            pngs[key] = png;
            return png;
        }

        foreach (var part in parts)
        {
            int n = 0;
            var lod = part.Drawable.BestLod;
            foreach (var m in part.Drawable.MeshesAt(lod))
            {
                ct.ThrowIfCancellationRequested();
                if (m.IsLodWater) continue;
                var shader = part.Drawable.ShaderOf(m);
                var material = shader is null ? null : Rdr2Material.From(shader, names);
                var alpha = AlphaOf(material?.Pass ?? Rdr2Pass.Opaque);
                var key = (material?.Albedo, material?.Normal, material?.MaterialA, alpha);
                if (!materialIndex.TryGetValue(key, out int index))
                {
                    index = materials.Count;
                    materialIndex[key] = index;
                    bool hasUv = m.Uv0 is not null;
                    var albedo = hasUv ? Png(material?.Albedo, part) : null;
                    if (material?.Albedo is not null)
                    {
                        if (albedo is null) missing++;
                        else textured++;
                    }
                    var layout = material?.Layout ?? Rdr2MaterialLayout.Standard;
                    var metalRough = hasUv && layout != Rdr2MaterialLayout.Terrain
                        ? Png(material?.MaterialA, part, rgba => Rdr2Material.MaterialAToMetalRoughness(rgba, layout))
                        : null;
                    materials.Add(new GltfMaterial(material?.Albedo ?? material?.Shader ?? $"material_{index}",
                        albedo,
                        hasUv ? Png(material?.Normal, part) : null,
                        alpha,
                        metalRough is null ? null : new GltfPbr(metalRough, 1f, 1f)));
                }
                meshes.Add(new GltfMesh($"{part.Name}_{n++}", m.Positions, m.Normals, m.Uv0, m.Indices, index));
            }
        }
        if (meshes.Count == 0)
            throw new InvalidDataException("no geometry to export.");
        var used = found.Values.Where(t => t is not null).Select(t => t!).Distinct().ToList();
        return (GltfWriter.WriteGlb(meshes, materials), meshes.Count, textured, missing, used);
    }
}
