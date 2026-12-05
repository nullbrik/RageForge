/* RAGEFORGE - RDR2 Model Loader */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Rdr2;
using RageForge.Rdr2.Names;
using RageForge.Rdr2.Resources;

namespace RageForge.Gui.Sources;

public sealed class Rdr2ModelLoader
{
    private const uint MaxTextureSize = 1024;

    private readonly Rdr2TextureResolver _resolver;
    private readonly Rdr2Names _names;
    private readonly Dictionary<string, DecodedTexture?> _decoded = new(StringComparer.OrdinalIgnoreCase);

    public Rdr2ModelLoader(Rdr2TextureResolver resolver, Rdr2Names names)
    {
        _resolver = resolver;
        _names = names;
    }

    public (List<DecodedMesh> Meshes, string Info) Load(Rdr2File file)
    {
        var parts = Rdr2Models.Load(file.ReadResource(), file.Entry.Extension, file.Entry.Name, _names);
        var meshes = new List<DecodedMesh>();
        int textured = 0, missing = 0;
        foreach (var part in parts)
        {
            var d = part.Drawable;
            foreach (var m in d.MeshesAt(d.BestLod))
            {
                if (m.IsLodWater) continue;
                var shader = d.ShaderOf(m);
                var material = shader is null ? null : Rdr2Material.From(shader, _names);
                DecodedTexture? albedo = null, normal = null, surface = null;
                if (m.Uv0 is not null && material is not null)
                {
                    if ((material.Albedo ?? material.WaterFog) is { } a)
                    {
                        albedo = Find(a, part, file, null);
                        if (albedo is null) missing++;
                        else textured++;
                    }
                    if (material.Normal is { } n)
                        normal = Find(n, part, file, null);
                    if (material.MaterialA is { } s && material.Layout != Rdr2MaterialLayout.Terrain)
                        surface = Find(s, part, file, material.Layout);
                }
                meshes.Add(Convert(m, material, albedo, normal, surface));
            }
        }
        long vertices = meshes.Sum(m => (long)m.Positions.Count);
        long triangles = meshes.Sum(m => (long)m.Indices.Count / 3);
        string names = parts.Count == 1 ? parts[0].Name : $"{parts.Count} drawables";
        string info = $"{names}    {meshes.Count} meshes ({textured} textured{(missing > 0 ? $", {missing} textures not found" : string.Empty)})    {vertices:N0} vertices    {triangles:N0} triangles";
        return (meshes, info);
    }

    private DecodedTexture? Find(string name, Rdr2Part part, Rdr2File file, Rdr2MaterialLayout? surfaceLayout)
    {
        string key = surfaceLayout is { } l ? $"{name}#{l}" : name;
        if (_decoded.TryGetValue(key, out var cached))
            return cached;
        DecodedTexture? decoded = null;
        if (_resolver.Find(name, part.Drawable, file, [part.Name]) is { Decodable: true } texture)
        {
            try
            {
                var image = texture.Decode(MaxTextureSize);
                var rgba = surfaceLayout is { } layout ? Rdr2Material.MaterialAToMetalRoughness(image.Rgba, layout) : image.Rgba;
                decoded = new DecodedTexture { Rgba = rgba, Width = image.Width, Height = image.Height, Mip = 0 };
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
            {
            }
        }
        _decoded[key] = decoded;
        return decoded;
    }

    internal static DecodedMesh Convert(Rdr2Mesh m, Rdr2Material? material, DecodedTexture? albedo, DecodedTexture? normal, DecodedTexture? surface)
    {
        var pass = material?.Pass switch
        {
            Rdr2Pass.Alpha or Rdr2Pass.Water => MaterialPass.Alpha,
            Rdr2Pass.Decal => MaterialPass.Decal,
            Rdr2Pass.Cutout => MaterialPass.Cutout,
            _ => MaterialPass.Opaque,
        };
        var mesh = new DecodedMesh
        {
            Positions = m.Positions.Select(p => new Vec3(p.X, p.Y, p.Z)).ToList(),
            Normals = m.Normals?.Select(n => new Vec3(n.X, n.Y, n.Z)).ToList(),
            Indices = [.. m.Indices],
            Texture = albedo,
            NormalMap = normal,
            MetalRoughness = surface,
            Bumpiness = material?.Bumpiness ?? 1f,
            TextureName = material?.Albedo,
            TextureCutout = pass == MaterialPass.Cutout,
            Pass = pass,
            Look = material?.Pass == Rdr2Pass.Water ? ShadingModels.WaterLook : null,
        };
        if (m.Uv0 is { } uv)
            mesh.Uvs.Add((0, uv.Select(t => new Vec2(t.X, t.Y)).ToList()));
        return mesh;
    }
}
