/* RAGEFORGE - Render Mesh Adapter */

using System.Numerics;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Render;

namespace RageForge.Gui.Controls;

public static class RenderMeshAdapter
{
    public static readonly Matrix4x4 ZUpToYUp = new(
        1, 0, 0, 0,
        0, 0, -1, 0,
        0, 1, 0, 0,
        0, 0, 0, 1);

    public static RenderScene Build(IReadOnlyList<DecodedMesh> meshes, Vector3 center, float radius)
    {
        var textures = new Dictionary<object, RenderTexture>();
        var list = new List<RenderMesh>();
        foreach (var m in meshes)
            if (Convert(m, textures) is { } mesh)
                list.Add(mesh);
        return new RenderScene { Meshes = list, ModelToWorld = ZUpToYUp, Center = center, Radius = radius };
    }

    public static RenderVertex[] Vertices(DecodedMesh m, RenderVertex[]? into = null)
    {
        int vc = m.Positions.Count;
        var uv = UvOf(m);
        List<Vec2>? layerUv = uv is not null && m.Terrain is { LayerUv: { } terrainUv } && terrainUv.Count == vc ? terrainUv : null;
        if (layerUv is null && (m.Strands || m.Weave is not null) && m.Uvs.Count > 1 && m.Uvs[1].Uv.Count == vc) layerUv = m.Uvs[1].Uv;
        m.KeepVertexAlpha();
        m.KeepVertexTint();
        var alpha = m.VertexAlpha is { } va && va.Length == vc ? va : null;
        var tints = m.VertexTint is { } vt && vt.Length == 4 * vc ? vt : null;
        var normals = MeshNormals.Compute(m);
        var raw = m.Wear is not null && m.Colors is { } rc && rc.Length == 4 * vc ? rc : null;
        var vertices = into is not null && into.Length == vc ? into : new RenderVertex[vc];
        for (int i = 0; i < vc; i++)
        {
            var p = m.Positions[i];
            vertices[i] = new RenderVertex
            {
                Position = new Vector3(p.X, p.Y, p.Z),
                Normal = RenderVertex.PackNormal(i < normals.Length ? normals[i] : Vector3.UnitZ, alpha is null ? 1f : alpha[i] / 255f),
                Uv0 = uv is null ? Vector2.Zero : new Vector2(uv[i].U, uv[i].V),
                Uv1 = layerUv is null ? Vector2.Zero : new Vector2(layerUv[i].U, layerUv[i].V),
                Colour = tints is null ? 0xFFFF_FFFFu : BitConverter.ToUInt32(tints, 4 * i),
                Extra = raw is null ? -1f : BitConverter.UInt32BitsToSingle(BitConverter.ToUInt32(raw, 4 * i)),
            };
        }
        return vertices;
    }

    private static List<Vec2>? UvOf(DecodedMesh m) => m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == m.Positions.Count ? m.Uvs[0].Uv : null;

    private static RenderMesh? Convert(DecodedMesh m, Dictionary<object, RenderTexture> textures)
    {
        int vc = m.Positions.Count;
        if (vc == 0 || m.Indices.Count < 3) return null;
        var uv = UvOf(m);
        bool terrain = uv is not null && m.Terrain is { LayerUv: { } lu } && lu.Count == vc;
        if (m.Pass == MaterialPass.Decal && m.Texture is null && !terrain) return null;
        var tex = uv is not null && !terrain ? m.Texture : null;
        var nrm = uv is not null ? m.NormalMap : null;
        bool blend = tex is not null && !m.TextureCutout && m.Pass is MaterialPass.Alpha or MaterialPass.Decal;
        var spec = uv is null ? null : m.Skin || m.Cornea ? m.SpecularMap : m.MetalRoughness;
        var shading = m.Strands ? ShadingModel.Strand : m.Skin ? ShadingModel.Skin : m.Cornea ? ShadingModel.Cornea : spec is not null ? ShadingModel.MetalRough : ShadingModel.Default;
        var alpha = m.TextureCutout ? AlphaMode.Cutout : m.Coverage && tex is not null ? AlphaMode.Coverage : blend ? AlphaMode.Blend : AlphaMode.Opaque;
        bool detail = m.Skin && uv is not null && m.SkinDetail is not null && m.SkinDetailNormal is not null && m.SkinDetailControl is not null;
        bool weave = !m.Skin && tex is not null && m.Weave is not null && m.Uvs.Count > 1 && m.Uvs[1].Uv.Count == vc;
        var look = m.Look ?? ShadingModels.Classify(m.Shader, m.Constants);
        var material = new RenderMaterial
        {
            Albedo = Texture(tex, textures),
            Normal = Texture(nrm, textures),
            Specular = Texture(spec, textures),
            DetailRegion = detail ? Texture(m.SkinDetail, textures) : null,
            DetailNormal = detail ? Texture(m.SkinDetailNormal, textures) : null,
            DetailControl = detail ? Texture(m.SkinDetailControl, textures) : null,
            DetailSettings = detail ? m.SkinDetailSettings : Vector4.Zero,
            Weave = weave ? Texture(m.Weave, textures) : null,
            WeaveSettings = weave ? m.WeaveSettings : Vector4.Zero,
            Shading = shading,
            Alpha = alpha,
            Decal = blend && m.Pass == MaterialPass.Decal,
            Bumpiness = m.Bumpiness,
            SpecularIntensity = spec is null ? 0f : m.SpecularIntensity,
            Emissive = tex is not null && m.Emissive == 1 ? 0.25f : 0f,
            Sheen = m.SheenRoughness > 0 ? m.Sheen : Vector4.Zero,
            SheenRoughness = m.SheenRoughness > 0 ? m.SheenRoughness : 0f,
            Look = new SurfaceLook(look.Model, (int)look.Surface, look.Sheen, look.Coat, look.Lobes, look.Scatter, look.Glow),
            TextureGap = m.Texture is { } t ? (byte)(t.Mip > 0 ? 1 : 0) : m.TextureHashes.Count > 0 || m.TextureHash is not null ? (byte)2 : (byte)0,
            TerrainMask = terrain ? Texture(m.Terrain!.Mask, textures) : null,
            TerrainLayers = terrain ? [.. m.Terrain!.Layers.Select(l => Texture(l, textures))] : [],
            Paint = m.Paint is { } p ? new PaintLook(p.Metal, p.Roughness, p.ClearCoat, p.ClearCoatRoughness, p.FlakeCoverage, p.FlakeSize, p.FlakeOrientation, p.FilmThickness, p.FilmIor, p.Sheen, p.Wear) { Painted = p.Painted, Lamps = p.Lamps } : null,
            Strand = m.Strands ? Strand(m) : null,
            Wear = uv is not null && m.Wear is { } wear && Texture(wear.Table, textures) is { } table && m.Colors is { } colors && colors.Length == 4 * vc
                ? new PartWearLook(table, Texture(wear.Mask, textures), Texture(wear.Primer, textures), Texture(wear.Detail, textures), wear.Levels) { Dust = Texture(wear.Dust, textures), Material = Texture(wear.Material, textures) }
                : null,
        };
        return new RenderMesh { Vertices = Vertices(m), Indices = [.. m.Indices], Material = material, Source = m };
    }

    private static StrandLook Strand(DecodedMesh m)
    {
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        foreach (var p in m.Positions)
        {
            low = Vector3.Min(low, new Vector3(p.X, p.Y, p.Z));
            high = Vector3.Max(high, new Vector3(p.X, p.Y, p.Z));
        }
        var centre = m.Positions.Count == 0 ? Vector3.Zero : (low + high) * 0.5f;
        if (m.StrandPiece is not { } piece) return new StrandLook(false, false, 1f, centre, null);
        if (piece.Lod is not { } lod || piece.Strands <= 0) return new StrandLook(piece.Ramped, piece.StandardBsdf, piece.FresnelScale, centre, null);
        float tan = MathF.Tan(0.4f);
        return new StrandLook(piece.Ramped, piece.StandardBsdf, piece.FresnelScale, centre,
            (distance, count) => count % piece.Strands != 0 ? count : piece.Indices(count, lod.Share(distance, StrandLodRule.ReferenceLines, tan)))
        {
            ShadowIndices = (distance, count) => piece.ShadowIndices(count, distance, StrandLodRule.ReferenceLines, tan),
            DepthIndices = (distance, count) => piece.DepthIndices(count, distance, StrandLodRule.ReferenceLines, tan),
        };
    }

    public static PaintOverrideLook? Paint(PaintOverride? over)
    {
        if (over is null) return null;
        static float Linear(uint b) => MathF.Pow(b / 255f, 2.2f);
        var f = over.Finish;
        return new PaintOverrideLook(
            over.Colour is { } c ? new Vector3(Linear(c & 0xff), Linear((c >> 8) & 0xff), Linear((c >> 16) & 0xff)) : null,
            f is null ? null : new PaintLook(f.Metal, f.Roughness, f.ClearCoat, f.ClearCoatRoughness, f.FlakeCoverage, f.FlakeSize, f.FlakeOrientation, f.FilmThickness, f.FilmIor, f.Sheen, f.Wear),
            over.Wear)
        { Lights = over.Lights, ConfigWear = over.ConfigWear, Primer = over.Primer };
    }

    private static RenderTexture? Texture(DecodedTexture? texture, Dictionary<object, RenderTexture> cache)
    {
        if (texture is not { } t || t.Width == 0 || t.Height == 0) return null;
        object key = t.Key != 0 ? (t.Key, t.Width) : t.Rgba;
        if (cache.TryGetValue(key, out var existing)) return existing;
        RenderTexture? rgba = t.Rgba.Length >= (long)t.Width * t.Height * 4 ? RenderTexture.FromRgba(t.Rgba, t.Width, t.Height, key) : null;
        RenderTexture? result = rgba;
        if (t.Blocks is { } chain && Format(chain.Format) is { } format && chain.Levels.Length > 0)
            result = new RenderTexture { Format = format, Width = chain.Width, Height = chain.Height, Levels = chain.Levels, Fallback = rgba, Key = key };
        if (result is not null) cache[key] = result;
        return result;
    }

    private static TextureFormat? Format(TtpfFormat format) => format switch
    {
        TtpfFormat.Bc1 => TextureFormat.Bc1,
        TtpfFormat.Bc2 => TextureFormat.Bc2,
        TtpfFormat.Bc3 => TextureFormat.Bc3,
        TtpfFormat.Bc4 => TextureFormat.Bc4,
        TtpfFormat.Bc5 => TextureFormat.Bc5,
        TtpfFormat.Bc6U => TextureFormat.Bc6U,
        TtpfFormat.Bc6S => TextureFormat.Bc6S,
        TtpfFormat.Bc7 => TextureFormat.Bc7,
        TtpfFormat.Rgba8 => TextureFormat.Rgba8,
        TtpfFormat.Bgra8 => TextureFormat.Bgra8,
        TtpfFormat.R8 => TextureFormat.R8,
        TtpfFormat.Rg8 => TextureFormat.Rg8,
        TtpfFormat.R16F => TextureFormat.R16F,
        TtpfFormat.Rgba16F => TextureFormat.Rgba16F,
        TtpfFormat.Rgba16 => TextureFormat.Rgba16,
        _ => null,
    };

    public static HairTables? Hair(RageForge.Gta6.Peds.HairLighting? hair)
    {
        if (hair is null) return null;
        static RageForge.Render.HairTable Table(RageForge.Gta6.Peds.HairTable t) => new(t.Values, t.Channels, t.Width, t.Height, t.Depth);
        return new HairTables(Table(hair.Fibre), Table(hair.Azimuth), Table(hair.Reflectance), Table(hair.Colour));
    }
}
