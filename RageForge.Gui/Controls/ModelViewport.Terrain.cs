/* RAGEFORGE - Model Viewport Terrain Blend */

using System.Numerics;
using Avalonia.OpenGL;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport
{
    private const int TerrainMaterialUnit = 16;
    private const int TerrainTintUnit = 17;
    private const int TerrainExtraStride = SceneBatcher.TerrainExtraStride * sizeof(float);

    private const string TerrainDeclarations = """
        in vec2 vUv2;
        in vec4 vColour;
        uniform int uTerrainBlend;
        uniform int uTerrainParams;
        uniform int uLookupUvSet;
        uniform vec4 uUvSet;
        uniform vec4 uUvScaleBias;
        uniform vec4 uHeightScale;
        uniform vec4 uHeightBias;
        uniform vec4 uLayerPresent;
        uniform vec4 uMaterialPresent;
        uniform vec4 uTintIntensity;
        uniform vec4 uTintBlend;
        uniform sampler2D uMaterial3;
        vec4 terrainSurface(out float occlusion);

        """;

    private const string TerrainDefinitions = """

        vec2 terrainLayerUv(float set) {
            if (set == 2.0) return vUv1;
            if (set == 3.0) return vUv2;
            return vUv * uUvScaleBias.xy + uUvScaleBias.zw;
        }

        vec2 terrainLookupUv() {
            return uLookupUvSet == 2 ? vUv1 : uLookupUvSet == 3 ? vUv2 : vUv;
        }

        vec4 terrainWeights(vec4 masks, vec4 heights) {
            masks.a = clamp(1.0 - (masks.r + masks.g + masks.b), 0.0, 1.0);
            vec4 f = masks * (heights + uHeightBias) * uHeightScale * uLayerPresent;
            float top = max(max(f.r, f.g), max(f.b, f.a)) - 0.1;
            f = max(f - vec4(top), vec4(0.0)) * uLayerPresent;
            float sum = dot(f, vec4(1.0));
            return sum > 0.0 ? f / sum : vec4(0.0);
        }

        vec4 terrainMaterial(float present, vec4 sampled) {
            return present > 0.5 ? sampled : vec4(1.0, 0.75, 1.0, 0.0);
        }

        vec3 terrainTint() {
            return texture(uHairA, vUv).rgb;
        }

        vec3 terrainTinted(vec3 albedo, vec3 tint, float materialAlpha, float blend, float intensity) {
            return mix(albedo, tint * (intensity / (intensity + 1.0)), clamp(materialAlpha * blend, 0.0, 1.0));
        }

        vec4 terrainSurface(out float occlusion) {
            vec2 u0 = terrainLayerUv(uUvSet.x);
            vec2 u1 = terrainLayerUv(uUvSet.y);
            vec2 u2 = terrainLayerUv(uUvSet.z);
            vec2 u3 = terrainLayerUv(uUvSet.w);
            vec4 p0 = terrainMaterial(uMaterialPresent.x, texture(uTex, u0));
            vec4 p1 = terrainMaterial(uMaterialPresent.y, texture(uNormalTex, u1));
            vec4 p2 = terrainMaterial(uMaterialPresent.z, texture(uSpecTex, u2));
            vec4 p3 = terrainMaterial(uMaterialPresent.w, texture(uMaterial3, u3));
            vec3 lookup = texture(uMask, terrainLookupUv()).rgb;
            vec4 masks = vec4(mix(lookup, vColour.rgb, vColour.a), 0.0);
            vec4 w = terrainWeights(masks, vec4(p0.z, p1.z, p2.z, p3.z));
            vec3 a0 = texture(uLayer0, u0).rgb;
            vec3 a1 = texture(uLayer1, u1).rgb;
            vec3 a2 = texture(uLayer2, u2).rgb;
            vec3 a3 = texture(uLayer3, u3).rgb;
            if (any(greaterThan(uTintBlend, vec4(0.0)))) {
                vec3 tint = terrainTint();
                a0 = terrainTinted(a0, tint, p0.w, uTintBlend.x, uTintIntensity.x);
                a1 = terrainTinted(a1, tint, p1.w, uTintBlend.y, uTintIntensity.y);
                a2 = terrainTinted(a2, tint, p2.w, uTintBlend.z, uTintIntensity.z);
                a3 = terrainTinted(a3, tint, p3.w, uTintBlend.w, uTintIntensity.w);
            }
            vec3 a = a0 * w.x + a1 * w.y + a2 * w.z + a3 * w.w;
            vec4 p = p0 * w.x + p1 * w.y + p2 * w.z + p3 * w.w;
            occlusion = uTerrainParams != 0 ? clamp(p.r, 0.0, 1.0) : 1.0;
            return vec4(a, 1.0);
        }

        """;

    private int _uTerrainBlend, _uTerrainParams, _uLookupUvSet, _uUvSet, _uUvScaleBias, _uHeightScale, _uHeightBias, _uLayerPresent, _uMaterialPresent, _uMaterial3, _uTintIntensity, _uTintBlend;

    private void LocateTerrain(GlInterface gl)
    {
        _uTerrainBlend = gl.GetUniformLocationString(_program, "uTerrainBlend");
        _uTerrainParams = gl.GetUniformLocationString(_program, "uTerrainParams");
        _uLookupUvSet = gl.GetUniformLocationString(_program, "uLookupUvSet");
        _uUvSet = gl.GetUniformLocationString(_program, "uUvSet");
        _uUvScaleBias = gl.GetUniformLocationString(_program, "uUvScaleBias");
        _uHeightScale = gl.GetUniformLocationString(_program, "uHeightScale");
        _uHeightBias = gl.GetUniformLocationString(_program, "uHeightBias");
        _uLayerPresent = gl.GetUniformLocationString(_program, "uLayerPresent");
        _uMaterialPresent = gl.GetUniformLocationString(_program, "uMaterialPresent");
        _uMaterial3 = gl.GetUniformLocationString(_program, "uMaterial3");
        _uTintIntensity = gl.GetUniformLocationString(_program, "uTintIntensity");
        _uTintBlend = gl.GetUniformLocationString(_program, "uTintBlend");
    }

    private void PrepareTerrain(GlInterface gl)
    {
        gl.Uniform1i(_uMaterial3, TerrainMaterialUnit);
        gl.Uniform1i(_uTerrainBlend, 0);
    }

    private static unsafe int UploadTerrainExtra(GlInterface gl, float[] extra)
    {
        int vbo = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, vbo);
        fixed (float* pe = extra)
            gl.BufferData(GL_ARRAY_BUFFER, (IntPtr)((long)extra.Length * sizeof(float)), (IntPtr)pe, GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(10);
        gl.VertexAttribPointer(10, 2, GL_FLOAT, 0, TerrainExtraStride, IntPtr.Zero);
        gl.EnableVertexAttribArray(11);
        gl.VertexAttribPointer(11, 4, GL_UNSIGNED_BYTE, 1, TerrainExtraStride, (IntPtr)8);
        return vbo;
    }

    private void BindTerrain(GlInterface gl, GpuMesh m, ref DrawState s)
    {
        int blend = m.Terrain is not null ? 1 : 0;
        if (blend != s.Terrain)
        {
            gl.Uniform1i(_uTerrainBlend, blend);
            gl.Uniform1i(_uHairA, blend == 1 ? TerrainTintUnit : HairUnit + 2);
            s.Terrain = blend;
        }
        if (m.Terrain is not { } t) return;
        if (!ReferenceEquals(t, s.TerrainSet))
        {
            s.TerrainSet = t;
            gl.Uniform1i(_uTerrainParams, t.Params);
            gl.Uniform1i(_uLookupUvSet, t.LookupUvSet);
            SetVec4(_uUvSet, t.UvSet);
            SetVec4(_uUvScaleBias, t.UvScaleBias);
            SetVec4(_uHeightScale, t.HeightScale);
            SetVec4(_uHeightBias, t.HeightBias);
            SetVec4(_uLayerPresent, t.Present);
            SetVec4(_uMaterialPresent, new Vector4(Present(0), Present(1), Present(2), Present(3)));
            SetVec4(_uTintIntensity, t.TintIntensity);
            SetVec4(_uTintBlend, m.Tint is not null ? t.TintBlend : Vector4.Zero);
        }
        BindUnit(gl, 0, Material(0), ref s.Texture);
        BindUnit(gl, 1, Material(1), ref s.Normal);
        BindUnit(gl, SpecularUnit, Material(2), ref s.Specular);
        BindUnit(gl, TerrainMaterialUnit, Material(3), ref s.Material3);
        BindUnit(gl, TerrainTintUnit, m.Tint?.Name ?? 0, ref s.Tint);
        gl.ActiveTexture(GL_TEXTURE0);

        int Material(int i) => i < m.Materials.Length ? m.Materials[i]?.Name ?? 0 : 0;
        float Present(int i) => Material(i) != 0 ? 1f : 0f;
    }

    private GpuTexture?[] AcquireMaterials(GlInterface gl, Chunk chunk, TerrainBlend blend) =>
        [.. blend.Materials.Take(4).Select(t => t is { } texture ? AcquireTexture(gl, chunk, texture) : null)];
}
