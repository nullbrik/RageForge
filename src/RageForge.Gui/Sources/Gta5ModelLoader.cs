/* RAGEFORGE - GTA V Model Loader */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using RageForge.Gta5;
using RageForge.Gta5.Resources;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gui.Sources;

public sealed class Gta5ModelLoader
{
    private const uint MaxTextureSize = 1024;
    private const int MaxNeighbourDictionaries = 12;

    private readonly Gta5FileSystem _fs;
    private readonly ILookup<string, Gta5File> _dictionaries;
    private readonly Dictionary<string, List<Gta5Texture>?> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DecodedTexture?> _decoded = new(StringComparer.OrdinalIgnoreCase);

    public Gta5ModelLoader(Gta5FileSystem fs, ILookup<string, Gta5File> dictionaries)
    {
        _fs = fs;
        _dictionaries = dictionaries;
    }

    public static ILookup<string, Gta5File> IndexDictionaries(IEnumerable<Gta5File> files) =>
        files.Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd")
            .ToLookup(f => Path.GetFileNameWithoutExtension(f.Entry.Name), StringComparer.OrdinalIgnoreCase);

    public (List<DecodedMesh> Meshes, string Info) Load(Gta5File file)
    {
        var (parts, total) = Parts(file);
        var drawables = parts.Select(p => p.Drawable).ToList();
        var sources = Sources(file).ToList();
        var meshes = new List<DecodedMesh>();
        int textured = 0, missing = 0;
        foreach (var (d, from) in parts)
        {
            string folder = Folder(from);
            foreach (var m in d.Meshes)
            {
                var shader = d.ShaderOf(m);
                if (shader?.IsHiddenHairLayer == true) continue;
                DecodedTexture? texture = null;
                if (shader?.Diffuse is { } name && m.Uv is not null)
                {
                    texture = FindTexture(name, d.Textures, sources, folder);
                    if (texture is null) missing++;
                    else textured++;
                }
                var normal = shader?.Normal is { } normalName && m.Uv is not null ? FindTexture(normalName, d.Textures, sources, folder) : null;
                meshes.Add(Convert(m, shader, texture, normal));
            }
        }
        long vertices = meshes.Sum(m => (long)m.Positions.Count);
        long triangles = meshes.Sum(m => (long)m.Indices.Count / 3);
        string names = drawables.Count == 1 ? (drawables[0].Name == "drawable" ? Path.GetFileNameWithoutExtension(file.Entry.Name) : drawables[0].Name)
            : drawables.Count == total ? $"{total} drawables" : $"{drawables.Count} of {total} parts (first variant of each)";
        string info = $"{names}    {meshes.Count} meshes ({textured} textured{(missing > 0 ? $", {missing} textures not found" : string.Empty)})    {vertices:N0} vertices    {triangles:N0} triangles";
        return (meshes, info);
    }

    private static string Folder(Gta5File file) => file.Path[..file.Path.LastIndexOf('\\')];

    private List<(Gta5Drawable Drawable, Gta5File From)> Read(Gta5File file) =>
        Gta5Drawables.Read(Rsc7Resource.FromEntry(file.Archive, file.Entry), file.Entry.Extension).Select(d => (d, file)).ToList();

    private (List<(Gta5Drawable Drawable, Gta5File From)> Parts, int Total) Parts(Gta5File file)
    {
        if (file.Entry.Extension == ".yft" && Gta5Categorizer.IsPedModel(file.Path))
        {
            string stem = Path.GetFileNameWithoutExtension(file.Entry.Name);
            string folder = Folder(file) + "\\" + stem;
            var components = _fs.Under(folder)
                .Where(f => f.Entry.IsResource && f.Entry.Extension == ".ydd" && Folder(f).Equals(folder, StringComparison.OrdinalIgnoreCase))
                .Select(f => (File: f, Part: Gta5PedComponents.Parse(Path.GetFileNameWithoutExtension(f.Entry.Name))))
                .Where(c => c.Part is not null)
                .ToList();
            if (components.Count > 0)
            {
                var chosen = components.GroupBy(c => c.Part!.Value.Slot)
                    .Select(g => g.OrderBy(c => c.Part!.Value.Variant).ThenBy(c => c.File.Entry.Name.Length).First().File);
                return (chosen.SelectMany(Read).ToList(), components.Count);
            }
            if (_fs.Find(Folder(file) + "\\" + stem + ".ydd") is { } ydd)
            {
                var all = Read(ydd);
                return (DefaultOutfit(all), all.Count);
            }
        }
        var drawables = Read(file);
        return (DefaultOutfit(drawables), drawables.Count);
    }

    private static List<(Gta5Drawable Drawable, Gta5File From)> DefaultOutfit(List<(Gta5Drawable Drawable, Gta5File From)> drawables)
    {
        var parsed = drawables.Select(d => (Item: d, Part: Gta5PedComponents.Parse(d.Drawable.Name))).ToList();
        if (parsed.Count < 2 || parsed.Any(p => p.Part is null))
            return drawables;
        return parsed.GroupBy(p => p.Part!.Value.Slot)
            .Select(g => g.MinBy(p => p.Part!.Value.Variant).Item)
            .ToList();
    }

    private IEnumerable<Gta5File> Sources(Gta5File file)
    {
        string stem = Path.GetFileNameWithoutExtension(file.Entry.Name);
        string baseName = stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase) ? stem[..^3] : stem;
        foreach (var name in new[] { stem, baseName, stem + "+hi", baseName + "+hi" }.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var f in _dictionaries[name])
                yield return f;

        string folder = file.Path[..file.Path.LastIndexOf('\\')];
        foreach (var f in _fs.Under(folder).Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd" && f.Path.LastIndexOf('\\') == folder.Length).Take(MaxNeighbourDictionaries))
            yield return f;

        if (Gta5Categorizer.Of(file.Path) == Gta5Category.Vehicles)
            foreach (var f in _dictionaries["vehshare"])
                yield return f;
    }

    private DecodedTexture? FindTexture(string name, List<Gta5Texture> embedded, List<Gta5File> sources, string folder)
    {
        if (_decoded.TryGetValue(name, out var cached))
            return cached;
        var texture = embedded.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? Lookup(_dictionaries[name].Where(f => Folder(f).Equals(folder, StringComparison.OrdinalIgnoreCase)), name)
            ?? Lookup(sources, name)
            ?? Lookup(_dictionaries[name], name);
        DecodedTexture? decoded = null;
        if (texture is { Decodable: true })
        {
            try
            {
                var image = texture.Decode(MaxTextureSize);
                decoded = new DecodedTexture { Rgba = image.Rgba, Width = image.Width, Height = image.Height, Mip = 0 };
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
            {
            }
        }
        _decoded[name] = decoded;
        return decoded;
    }

    private Gta5Texture? Lookup(IEnumerable<Gta5File> dictionaries, string name)
    {
        foreach (var file in dictionaries)
        {
            if (!_loaded.TryGetValue(file.Path, out var textures))
            {
                try
                {
                    textures = Gta5TextureDictionary.Read(Rsc7Resource.FromEntry(file.Archive, file.Entry));
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException)
                {
                    textures = null;
                }
                _loaded[file.Path] = textures;
            }
            if (textures?.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit)
                return hit;
        }
        return null;
    }

    private static DecodedMesh Convert(Gta5Mesh m, Gta5Shader? shader, DecodedTexture? texture, DecodedTexture? normal)
    {
        var pass = shader?.Bucket switch
        {
            Gta5RenderBucket.Alpha => MaterialPass.Alpha,
            Gta5RenderBucket.Decal => MaterialPass.Decal,
            Gta5RenderBucket.Cutout => MaterialPass.Cutout,
            _ => MaterialPass.Opaque,
        };
        var mesh = new DecodedMesh
        {
            Positions = m.Positions.Select(p => new Vec3(p.X, p.Y, p.Z)).ToList(),
            Normals = m.Normals?.Select(n => new Vec3(n.X, n.Y, n.Z)).ToList(),
            Indices = [.. m.Indices],
            Texture = texture,
            NormalMap = normal,
            TextureName = shader?.Diffuse,
            TextureCutout = pass == MaterialPass.Cutout,
            Pass = pass,
        };
        if (m.Uv is { } uv)
            mesh.Uvs.Add((0, uv.Select(t => new Vec2(t.X, t.Y)).ToList()));
        return mesh;
    }
}
