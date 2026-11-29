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

    private readonly Gta5ModelResolver _resolver;
    private readonly Dictionary<string, DecodedTexture?> _decoded = new(StringComparer.OrdinalIgnoreCase);

    public Gta5ModelLoader(Gta5ModelResolver resolver)
    {
        _resolver = resolver;
    }

    public (List<DecodedMesh> Meshes, string Info) Load(Gta5File file)
    {
        var (parts, total) = _resolver.Load(file);
        var meshes = new List<DecodedMesh>();
        int textured = 0, missing = 0;
        foreach (var part in parts)
        {
            var d = part.Drawable;
            foreach (var m in d.Meshes)
            {
                var shader = d.ShaderOf(m);
                if (shader?.IsHiddenHairLayer == true) continue;
                DecodedTexture? texture = null;
                if (shader?.Diffuse is { } name && m.Uv is not null)
                {
                    texture = FindTexture(name, part, file);
                    if (texture is null) missing++;
                    else textured++;
                }
                var normal = shader?.Normal is { } normalName && m.Uv is not null ? FindTexture(normalName, part, file) : null;
                meshes.Add(Convert(m, shader, texture, normal));
            }
        }
        long vertices = meshes.Sum(m => (long)m.Positions.Count);
        long triangles = meshes.Sum(m => (long)m.Indices.Count / 3);
        string names = parts.Count == 1 ? (parts[0].Drawable.Name == "drawable" ? Path.GetFileNameWithoutExtension(file.Entry.Name) : parts[0].Drawable.Name)
            : parts.Count == total ? $"{total} drawables" : $"{parts.Count} of {total} parts (first variant of each)";
        string info = $"{names}    {meshes.Count} meshes ({textured} textured{(missing > 0 ? $", {missing} textures not found" : string.Empty)})    {vertices:N0} vertices    {triangles:N0} triangles";
        return (meshes, info);
    }

    private DecodedTexture? FindTexture(string name, Gta5Part part, Gta5File root)
    {
        if (_decoded.TryGetValue(name, out var cached))
            return cached;
        DecodedTexture? decoded = null;
        if (_resolver.FindTexture(name, part, root) is { Decodable: true } texture)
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

    internal static DecodedMesh Convert(Gta5Mesh m, Gta5Shader? shader, DecodedTexture? texture, DecodedTexture? normal)
    {
        var pass = shader?.IsGrass == true ? MaterialPass.Cutout : shader?.Bucket switch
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
            Bumpiness = shader?.Bumpiness ?? 1f,
            Coverage = shader?.IsGrass == true,
            TextureName = shader?.Diffuse,
            TextureCutout = pass == MaterialPass.Cutout && shader?.IsGrass != true,
            Pass = pass,
            Emissive = (byte)(shader?.Emission ?? Gta5Emission.None),
        };
        if (shader is { IsTreeLod2: true } tree && m.Uv is { } corner && m.Uv1 is { } atlas && m.Uv2 is { } size)
        {
            mesh.Uvs.Add((0, atlas.Select(t => new Vec2(t.X, t.Y)).ToList()));
            var p = tree.TreeLod2Params;
            mesh.Billboard = [.. corner.Select((c, i) => new Vec2(p.X * (0.5f - c.X) * size[i].X, p.Y * (0.5f - c.Y) * size[i].Y))];
            mesh.BillboardUp = new Vec3(tree.TreeLod2Normal.X, tree.TreeLod2Normal.Y, tree.TreeLod2Normal.Z);
            mesh.NormalMap = null;
            mesh.TextureCutout = true;
        }
        else if (m.Uv is { } uv)
            mesh.Uvs.Add((0, uv.Select(t => new Vec2(t.X, t.Y)).ToList()));
        return mesh;
    }
}
