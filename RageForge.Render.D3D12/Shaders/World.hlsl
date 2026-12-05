/* RAGEFORGE - World Passes */

#include "Common.hlsli"
#include "Lighting.hlsli"

#define WORLD_BILLBOARD 2u
#define WORLD_ARRAY 4u
#define WORLD_BLEND 8u
#define WORLD_COVERAGE 16u
#define WORLD_CUTOUT 32u
#define WORLD_TEXTURE 64u
#define WORLD_NORMAL 128u
#define WORLD_SPECULAR 256u
#define WORLD_MASKED 512u

#define CASCADES 6

cbuffer WorldConstants : register(b3)
{
    float4x4 CascadeViewProj[CASCADES];
    float4 CascadeParams;
    float4 WorldSun;
    float4 WorldSunColour;
    float4 WorldZenith;
    float4 WorldHorizon;
    float4 WorldDeep;
    float4 DirAmbient;
    float4 ArtificialUp;
    float4 ArtificialDown;
    float4 WaterArea;
    float4 WorldMisc;
    float4 WaterHole0;
    float4 WaterHole1;
    float4 LightRight;
    float4 LightUp;
    uint4 WorldBindings;
    uint4 WorldBindings2;
};

cbuffer WorldDraw : register(b4)
{
    uint WorldFlags;
    uint MaskTex;
    uint LayerCount;
    uint ArrayTex;
    uint4 LayerTex;
    uint EmissiveKind;
    uint TerrainBlend;
    uint TerrainExtraBuffer;
    uint TerrainParams;
    uint4 MaterialTex;
    float4 UvSet;
    float4 UvScaleBias;
    float4 HeightScale;
    float4 HeightBias;
    float4 LayerPresent;
    uint LookupUvSet;
    uint TintTex;
    uint WorldDrawPad1;
    uint WorldDrawPad2;
    float4 TintIntensity;
    float4 TintBlend;
};

float WorldEmissive()
{
    return EmissiveKind == 1 ? WorldMisc.y : EmissiveKind == 2 ? WorldMisc.z : 0.0;
}

float MaskReference()
{
    return (WorldFlags & 16u) != 0 && (WorldFlags & 32u) == 0 ? 0.0714286 : WorldMisc.x;
}

struct WorldOut
{
    float4 Position : SV_Position;
    float3 World : WORLD;
    float3 Normal : NORMAL;
    float2 Uv : TEXCOORD0;
    float2 Uv1 : TEXCOORD1;
    float2 Uv2 : TEXCOORD2;
    float4 Tint : COLOR0;
    float4 Colour : COLOR1;
    float Alpha : ALPHA;
};

struct WorldDepthOut
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
    float Layer : LAYER;
};

struct WorldTargets
{
    float4 Colour : SV_Target0;
    float4 Albedo : SV_Target1;
    float4 Normal : SV_Target2;
    float4 Specular : SV_Target3;
};

bool WorldFlag(uint bit)
{
    return (WorldFlags & bit) != 0;
}

bool LodCulled(float lod)
{
    if (WorldBindings.y == 0 || lod < 0.0) return false;
    uint id = uint(lod + 0.5);
    Texture2D<float> visible = ResourceDescriptorHeap[WorldBindings.y];
    return visible.Load(int3(id % 4096u, id / 4096u, 0)) < 0.002;
}

struct WorldVertex
{
    float3 Local;
    float3 Normal;
    float4 Tint;
    float Alpha;
    float2 Uv;
    float2 Uv1;
    bool Culled;
};

WorldVertex LoadWorldVertex(uint id, uint instance)
{
    StructuredBuffer<Vertex> vertices = ResourceDescriptorHeap[VertexBuffer];
    Vertex v = vertices[id];
    float4 packedNormal = UnpackSnorm4(v.Normal);
    WorldVertex o;
    o.Local = v.Position;
    o.Normal = packedNormal.xyz;
    o.Tint = UnpackUnorm4(v.Colour);
    o.Alpha = packedNormal.w;
    o.Uv = v.Uv0;
    o.Uv1 = v.Uv1;
    float lod = v.Extra;
    if (Pass.w != 0)
    {
        StructuredBuffer<float4> rows = ResourceDescriptorHeap[Pass.z];
        float4 r0 = rows[instance * 4];
        float4 r1 = rows[instance * 4 + 1];
        float4 r2 = rows[instance * 4 + 2];
        float4 r3 = rows[instance * 4 + 3];
        if (r0.w < 0.0) lod = -r0.w - 1.0;
        o.Tint.rgb *= 1.0 - max(float3(r0.w, r1.w, r2.w), 0.0);
        o.Local = o.Local.x * r0.xyz + o.Local.y * r1.xyz + o.Local.z * r2.xyz + r3.xyz;
        float3 c0 = cross(r1.xyz, r2.xyz);
        float3 c1 = cross(r2.xyz, r0.xyz);
        float3 c2 = cross(r0.xyz, r1.xyz);
        float det = dot(r0.xyz, c0);
        o.Normal = (packedNormal.x * c0 + packedNormal.y * c1 + packedNormal.z * c2) * (det < 0.0 ? -1.0 : 1.0);
    }
    o.Culled = LodCulled(lod);
    return o;
}

WorldOut VSWorld(uint id : SV_VertexID, uint instance : SV_InstanceID)
{
    WorldVertex v = LoadWorldVertex(id, instance);
    WorldOut o;
    float3 local = v.Local;
    float3 n = v.Normal;
    if (WorldFlag(WORLD_BILLBOARD))
    {
        float3 up = normalize(v.Normal);
        float3 dir = normalize(local - EyeModel.xyz);
        float3 side = normalize(cross(dir, up));
        local += side * v.Uv1.x + up * v.Uv1.y;
        n = normalize(EyeModel.xyz - local);
    }
    o.World = mul(ModelMatrix, float4(local, 1.0)).xyz;
    o.Normal = Mul3(ModelMatrix, n);
    o.Uv = v.Uv;
    o.Uv1 = v.Uv1;
    o.Uv2 = v.Uv;
    o.Colour = 0.0;
    if (TerrainExtraBuffer != 0)
    {
        StructuredBuffer<float3> extra = ResourceDescriptorHeap[TerrainExtraBuffer];
        float3 e = extra[id];
        o.Uv2 = e.xy;
        o.Colour = UnpackUnorm4(asuint(e.z));
    }
    o.Tint = v.Tint;
    o.Alpha = v.Alpha;
    o.Position = v.Culled ? float4(2.0, 2.0, 2.0, 1.0) : mul(ViewProj, float4(o.World, 1.0));
    return o;
}

WorldDepthOut VSWorldDepth(uint id : SV_VertexID, uint instance : SV_InstanceID)
{
    WorldVertex v = LoadWorldVertex(id, instance);
    WorldDepthOut o;
    float4 world = mul(ModelMatrix, float4(v.Local, 1.0));
    o.Position = v.Culled ? float4(2.0, 2.0, 2.0, 1.0) : mul(CascadeViewProj[Pass.x], world);
    o.Uv = v.Uv;
    o.Layer = v.Uv1.x;
    return o;
}

float4 WorldBase(float2 uv, float2 uv1)
{
    if (!WorldFlag(WORLD_TEXTURE)) return float4(0.62, 0.64, 0.68, 1.0);
    if (WorldFlag(WORLD_ARRAY))
    {
        Texture2DArray<float4> layers = ResourceDescriptorHeap[ArrayTex];
        return layers.Sample(AnisoWrap, float3(uv, uv1.x));
    }
    return SampleTex(AlbedoTex, uv);
}

void PSWorldDepthMasked(WorldDepthOut i)
{
    if (WorldFlag(WORLD_MASKED) && WorldBase(i.Uv, float2(i.Layer, 0.0)).a <= MaskReference()) discard;
}

float2 CascadeUv(float2 ndc)
{
    return float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
}

float3 CascadeCoord(int c, float3 world)
{
    float4 p = mul(CascadeViewProj[c], float4(world, 1.0));
    return float3(CascadeUv(p.xy / p.w), p.z / p.w);
}

float CascadeLit(int c, float3 p)
{
    Texture2D<float> atlas = ResourceDescriptorHeap[WorldBindings.x];
    float z = p.z - CascadeParams.y;
    float tx = CascadeParams.x / CASCADES;
    float lit = 0.0;
    [unroll] for (int x = -1; x <= 1; x++)
        [unroll] for (int y = -1; y <= 1; y++)
            lit += atlas.SampleCmpLevelZero(ShadowCompare, float2((p.x + float(c)) / CASCADES + float(x) * tx, p.y + float(y) * CascadeParams.x), z);
    return lit / 9.0;
}

float WorldShadow(float3 world)
{
    if (CascadeParams.z < 0.5) return 1.0;
    float lo = CascadeParams.x, hi = 1.0 - CascadeParams.x;
    [loop] for (int c = 0; c < CASCADES; c++)
    {
        float3 p = CascadeCoord(c, world);
        if (min(p.x, p.y) <= lo || max(p.x, p.y) >= hi || p.z >= 1.0 || p.z <= 0.0) continue;
        float lit = CascadeLit(c, p);
        float band = min(min(p.x, p.y), min(1.0 - p.x, 1.0 - p.y));
        if (band < 0.05 && c < CASCADES - 1)
        {
            float3 q = CascadeCoord(c + 1, world);
            float next = min(q.x, q.y) > lo && max(q.x, q.y) < hi && q.z < 1.0 ? CascadeLit(c + 1, q) : 1.0;
            lit = lerp(next, lit, band / 0.05);
        }
        return lit;
    }
    return 1.0;
}

float2 TerrainLayerUv(float set, float2 uv0, float2 uv1, float2 uv2)
{
    if (set == 2.0) return uv1;
    if (set == 3.0) return uv2;
    return uv0 * UvScaleBias.xy + UvScaleBias.zw;
}

float2 TerrainLookupUv(float2 uv0, float2 uv1, float2 uv2)
{
    return LookupUvSet == 2 ? uv1 : LookupUvSet == 3 ? uv2 : uv0;
}

float4 TerrainWeights(float4 masks, float4 heights)
{
    masks.a = saturate(1.0 - (masks.r + masks.g + masks.b));
    float4 f = masks * (heights + HeightBias) * HeightScale * LayerPresent;
    float top = max(max(f.r, f.g), max(f.b, f.a)) - 0.1;
    f = max(f - top, 0.0) * LayerPresent;
    float sum = dot(f, 1.0);
    return sum > 0.0 ? f / sum : 0.0;
}

float4 TerrainMaterial(uint index, float2 uv)
{
    return index != 0 ? SampleTex(index, uv) : float4(1.0, 0.75, 1.0, 0.0);
}

struct TerrainSurface
{
    float4 Albedo;
    float Occlusion;
    float Roughness;
};

TerrainSurface BlendTerrain(float2 uv0, float2 uv1, float2 uv2, float4 vertex)
{
    float2 u0 = TerrainLayerUv(UvSet.x, uv0, uv1, uv2);
    float2 u1 = TerrainLayerUv(UvSet.y, uv0, uv1, uv2);
    float2 u2 = TerrainLayerUv(UvSet.z, uv0, uv1, uv2);
    float2 u3 = TerrainLayerUv(UvSet.w, uv0, uv1, uv2);
    float4 p0 = TerrainMaterial(MaterialTex.x, u0);
    float4 p1 = TerrainMaterial(MaterialTex.y, u1);
    float4 p2 = TerrainMaterial(MaterialTex.z, u2);
    float4 p3 = TerrainMaterial(MaterialTex.w, u3);
    float3 lookup = SampleTex(MaskTex, TerrainLookupUv(uv0, uv1, uv2)).rgb;
    float4 masks = float4(lerp(lookup, vertex.rgb, vertex.a), 0.0);
    float4 w = TerrainWeights(masks, float4(p0.z, p1.z, p2.z, p3.z));
    float4 a0 = SampleTex(LayerTex.x, u0);
    float4 a1 = SampleTex(LayerTex.y, u1);
    float4 a2 = SampleTex(LayerTex.z, u2);
    float4 a3 = SampleTex(LayerTex.w, u3);
    float4 a = a0 * w.x + a1 * w.y + a2 * w.z + a3 * w.w;
    if (TintTex != 0)
    {
        float3 tint = SampleTex(TintTex, uv0).rgb;
        float4 level = TintIntensity / (TintIntensity + 1.0);
        float4 f = saturate(float4(p0.w, p1.w, p2.w, p3.w) * TintBlend);
        float3 t0 = lerp(a0.rgb, tint * level.x, f.x);
        float3 t1 = lerp(a1.rgb, tint * level.y, f.y);
        float3 t2 = lerp(a2.rgb, tint * level.z, f.z);
        float3 t3 = lerp(a3.rgb, tint * level.w, f.w);
        a.rgb = t0 * w.x + t1 * w.y + t2 * w.z + t3 * w.w;
    }
    float4 p = p0 * w.x + p1 * w.y + p2 * w.z + p3 * w.w;
    TerrainSurface o;
    o.Albedo = float4(a.rgb, 1.0);
    o.Occlusion = TerrainParams != 0 ? saturate(p.r) : 1.0;
    o.Roughness = TerrainParams == 2 ? saturate(a.a) : saturate(p.g);
    return o;
}

float3 WorldViewMode(float3 colour, float4 base, float3 n, float2 uv, float rough)
{
    uint mode = Bindings2.y;
    if (mode == 1) return DisplayValue(base.rgb);
    if (mode == 2) return DisplayValue(n * 0.5 + 0.5);
    if (mode == 3)
    {
        float2 c = floor(uv * 8.0);
        float k = fmod(abs(c.x + c.y), 2.0) < 0.5 ? 0.9 : 0.35;
        return DisplayValue(lerp(k, float3(frac(uv), 1.0), 0.3));
    }
    if (mode == 4) return DisplayValue(lerp(base.rgb, float3(0.15, 0.75, 0.25), 0.6));
    if (mode == 6) return DisplayValue(rough);
    return colour;
}

float3 WorldSurface(float3 albedo, float3 n, float3 v, float3 l, float sun, float3 ambient, float natural)
{
    float rough = 0.75;
    if (LookSurface >= 1 && LookSurface <= 3) rough = min(rough, LookSurface == 3 ? 0.03 : 0.06);
    if (LookSurface == 4) rough = min(rough, 0.45);
    float3 light = LightColour.rgb * 3.14159;
    float3 h = normalize(l + v);
    float ndl = max(dot(n, l), 0.0);
    float ndv = max(dot(n, v), 1e-4);
    float ndh = max(dot(n, h), 0.0);
    float vdh = max(dot(v, h), 0.0);
    rough = clamp(rough * (1.0 + LookGlow.w * pow(1.0 - ndv, 10.0)), 0.04, 1.0);
    float aniso = clamp(LookScatter.z, 0.0, 0.95);
    float dist;
    float3 envNormal = n;
    float3 tangent = 0.0;
    if (aniso > 0.0 || LookLobes.y > 0.0) tangent = LookTangent(n);
    if (aniso > 0.0)
    {
        float3 b = cross(n, tangent);
        float a = rough * rough;
        float at = max(a * (1.0 + aniso), 0.002);
        float ab = max(a * (1.0 - aniso), 0.002);
        float th = dot(tangent, h) / at;
        float bh = dot(b, h) / ab;
        float dd = th * th + bh * bh + ndh * ndh;
        dist = 1.0 / (3.14159 * at * ab * dd * dd);
        float3 bent = cross(cross(b, v), b);
        envNormal = length(bent) > 1e-5 ? normalize(lerp(n, normalize(bent), aniso * 0.6)) : n;
    }
    else
    {
        dist = LookGgx(rough, ndh);
    }
    float geo = LookSmith(rough, ndl, ndv);
    float dielectric = LookLobes.z > 0.0 ? LookLobes.z : 0.04;
    float3 f0 = dielectric;
    if (LookCoat.z > 0.0) f0 = FilmReflectance(ndv, LookCoat.z, LookCoat.w, f0);
    float3 fr = f0 + (1.0 - f0) * pow(1.0 - vdh, 5.0);
    float3 spec = dist * geo * fr / max(4.0 * ndl * ndv, 0.001);
    if (LookLobes.y > 0.0)
    {
        float u = abs(dot(tangent, l + v));
        float3 bands = SpectrumColour(1250.0 * u) + 0.5 * SpectrumColour(625.0 * u);
        spec += bands * (LookLobes.y * 0.35 * geo / max(4.0 * ndl * ndv, 0.05));
    }
    float3 kd = 1.0 - fr;
    float trans = LookScatter.x;
    float3 direct = (kd * albedo * (1.0 - 0.6 * trans) / 3.14159 + spec) * light * ndl * sun;
    if (trans > 0.0)
    {
        float g = clamp(LookScatter.y, -0.95, 0.95);
        float c = dot(v, -l);
        float phase = (1.0 - g * g) / pow(max(1.0 + g * g - 2.0 * g * c, 1e-3), 1.5) / 12.566371;
        float back = max(dot(-n, l), 0.0);
        direct += kd * albedo * light * (trans * phase * (0.3 + 0.7 * back)) * lerp(1.0, sun, 0.5);
    }
    float2 et = EnvLookup(ndv, rough);
    float eg = max(et.y, 0.001);
    float3 reflectance = (et.x * (1.0 - f0) + et.y * f0) * (1.0 + (1.0 / eg - 1.0) * f0);
    float specOcc = natural;
    float3 env = EnvironmentAround(reflect(-v, envNormal), rough);
    float3 colour = direct + kd * albedo * ambient + env * reflectance * specOcc;
    if (LookLobes.x > 0.0)
    {
        float cone = pow(max(dot(v, l), 0.0), 12.0);
        colour += albedo * (LookLobes.x * 0.3 * cone * ndl) * light * sun;
    }
    if (LookSheen.w > 0.0)
    {
        float sd = SheenDistribution(LookSheen.w, ndh);
        float sv = 1.0 / (4.0 * (ndl + ndv - ndl * ndv) + 1e-4);
        float3 sheenDirect = LookSheen.rgb * (sd * sv * ndl) * light * sun;
        float3 sheenAmbient = LookSheen.rgb * (0.2 + 0.8 * pow(1.0 - ndv, 3.0)) * ambient * 0.5;
        float smax = max(LookSheen.r, max(LookSheen.g, LookSheen.b));
        colour = colour * (1.0 - 0.25 * saturate(smax)) + sheenDirect + sheenAmbient;
    }
    if (LookCoat.x > 0.0)
    {
        float cr = clamp(LookCoat.y, 0.03, 1.0);
        float cf = 0.04 + 0.96 * pow(1.0 - vdh, 5.0);
        float3 coatDirect = LookGgx(cr, ndh) * LookSmith(cr, ndl, ndv) * cf / max(4.0 * ndl * ndv, 0.001) * light * ndl * sun;
        float cfv = 0.04 + (max(1.0 - cr, 0.04) - 0.04) * pow(1.0 - ndv, 5.0);
        float3 coatEnv = EnvironmentAround(reflect(-v, n), cr) * cfv * specOcc;
        colour = colour * (1.0 - LookCoat.x * cfv) + LookCoat.x * (coatDirect + coatEnv);
    }
    return colour + albedo * WorldEmissive() * (LookGlow.rgb - 1.0);
}

WorldTargets PSWorld(WorldOut i)
{
    gWorld = i.World;
    gUv = i.Uv;
    gUv1 = i.Uv1;
    gTint = i.Tint;
    gVertexAlpha = i.Alpha;
    gPixel = i.Position;
    gDetailNormal = 0.0;
    float4 base = WorldBase(i.Uv, i.Uv1);
    bool layered = LayerCount > 0;
    float occlusion = 1.0;
    float rough = 0.75;
    if (layered && TerrainBlend != 0)
    {
        TerrainSurface ts = BlendTerrain(i.Uv, i.Uv1, i.Uv2, i.Colour);
        base = ts.Albedo;
        occlusion = ts.Occlusion;
        rough = ts.Roughness;
    }
    else if (layered)
    {
        float4 w = lerp(i.Tint, SampleTex(MaskTex, i.Uv), i.Tint.a);
        float3 l0 = SampleTex(LayerTex.x, i.Uv1).rgb;
        float3 l1 = LayerCount > 1 ? SampleTex(LayerTex.y, i.Uv1).rgb : l0;
        float3 l2 = LayerCount > 2 ? SampleTex(LayerTex.z, i.Uv1).rgb : l0;
        float3 l3 = LayerCount > 3 ? SampleTex(LayerTex.w, i.Uv1).rgb : l2;
        base = float4(lerp(lerp(l0, l1, w.b), lerp(l2, l3, w.b), w.g), 1.0);
    }
    else base.rgb *= i.Tint.rgb;
    bool blend = WorldFlag(WORLD_BLEND);
    bool coverage = WorldFlag(WORLD_COVERAGE);
    if (WorldFlag(WORLD_CUTOUT) && base.a <= (WorldFlag(WORLD_BILLBOARD) ? 0.25 : WorldMisc.x)) discard;
    if (coverage)
    {
        if (base.a <= 0.0) discard;
        base.a = saturate(base.a * 7.0) * i.Alpha;
    }
    if (blend)
    {
        if (base.a <= 0.0) discard;
        base.a *= i.Alpha;
    }
    bool cameraSpace = ArtificialUp.w > 0.5;
    float3 albedo = cameraSpace ? base.rgb : pow(max(base.rgb, 0.0), 2.2);

    float3 v = normalize(EyePos.xyz - i.World);
    float3 n = normalize(i.Normal);
    if (dot(n, v) < 0.0) n = -n;
    if (WorldFlag(WORLD_NORMAL)) n = Perturb(n, i.World - EyePos.xyz, i.Uv);

    float3 key = normalize(LightDir.xyz);
    float sun = WorldShadow(i.World);
    float shade = dot(n, key) > 0.0 ? sun : 1.0;
    float dKey = max(dot(n, key), 0.0) * shade;
    float dFill = max(dot(n, normalize(FillDir.xyz)), 0.0) * FillDir.w;
    float up = n.y * 0.5 + 0.5;
    float3 ambient = lerp(GroundAmbient.rgb, SkyAmbient.rgb, up);
    bool vertexAo = DirAmbient.w > 0.5;
    float natural = 1.0;
    if (vertexAo)
    {
        natural = layered ? 1.0 : i.Tint.a;
        float artificial = layered ? 0.0 : saturate(i.Uv1.y);
        ambient = ambient * natural + DirAmbient.rgb + lerp(ArtificialDown.rgb, ArtificialUp.rgb, up) * artificial;
    }
    ambient *= occlusion;
    float3 h = normalize(key + v);
    float spec = pow(max(dot(n, h), 0.0), 48.0) * 0.22 * step(0.0, dKey);
    float specMask = 0.0;
    if (vertexAo)
    {
        float sx = WorldFlag(WORLD_SPECULAR) ? SampleTex(SpecularTex, i.Uv).x : 0.1;
        specMask = sx * sx * SpecularIntensity;
        float specb = saturate(dot(reflect(-v, n), key));
        spec = 0.00006 * max(exp(specb * 10.0) - 1.0, 0.0) * sx * sx * SpecularIntensity;
    }
    float rim = pow(1.0 - max(dot(n, v), 0.0), 3.0) * 0.12 * (vertexAo ? 0.0 : 1.0);
    float3 colour = albedo * (ambient + LightColour.rgb * dKey + float3(0.55, 0.65, 0.8) * dFill) + LightColour.rgb * spec * shade + ambient * rim;
    if (HasFlag(Bindings2.z, FLAG_LOOK) && LookModel >= 0)
    {
        colour = WorldSurface(albedo, n, v, key, sun, ambient, vertexAo && !layered ? i.Tint.a : 1.0);
        base.a = SurfaceAlpha(base.a, n, v);
    }
    colour += albedo * WorldEmissive();
    colour = SceneFog(colour, length(EyePos.xyz - i.World));
    colour = WorldViewMode(colour, base, n, i.Uv, rough);
    float outAlpha = blend || coverage ? base.a : 1.0;
    WorldTargets o;
    o.Colour = float4(colour, outAlpha);
    o.Albedo = float4(base.rgb, outAlpha);
    o.Normal = float4(n * 0.5 + 0.5, outAlpha);
    o.Specular = float4(saturate(specMask), 0.0, 0.0, outAlpha);
    return o;
}

FullscreenOut VSWorldSky(uint id : SV_VertexID)
{
    return FullscreenTriangle(id, 0.0);
}

WorldTargets PSWorldSky(FullscreenOut i)
{
    float4 near = mul(InvViewProj, float4(i.Ndc, 1.0, 1.0));
    float3 dir = normalize(near.xyz / near.w - EyePos.xyz);
    float h = dir.y;
    float3 sky = lerp(WorldHorizon.rgb, WorldZenith.rgb, pow(saturate(h), 0.45));
    if (h < 0.0) sky = lerp(WorldHorizon.rgb, WorldHorizon.rgb * 0.45, saturate(-h * 4.0));
    float3 sunDir = normalize(WorldSun.xyz);
    float s = max(dot(dir, sunDir), 0.0);
    sky += WorldSunColour.rgb * (pow(s, 900.0) * 24.0 + pow(s, 12.0) * 0.22 + pow(s, 3.0) * 0.08);
    float m = max(dot(dir, -sunDir), 0.0);
    float night = WorldSun.w;
    float cloudCover = WorldSunColour.w;
    sky += float3(0.75, 0.8, 0.9) * pow(m, 1400.0) * 6.0 * night;
    if (cloudCover > 0.001 && h > 0.01)
    {
        float t = WorldZenith.w;
        float2 p = dir.xz / h * 0.6 + float2(t * 0.004, t * 0.0015);
        float cn = 0.0;
        float cw = 0.5;
        float2 q = p;
        [unroll] for (int k = 0; k < 5; k++)
        {
            float2 ci = floor(q);
            float2 cf = frac(q);
            cf = cf * cf * (3.0 - 2.0 * cf);
            cn += cw * lerp(lerp(Hash13(float3(ci, 1.0)), Hash13(float3(ci + float2(1.0, 0.0), 1.0)), cf.x),
                lerp(Hash13(float3(ci + float2(0.0, 1.0), 1.0)), Hash13(float3(ci + float2(1.0, 1.0), 1.0)), cf.x), cf.y);
            q = q * 2.03 + float2(17.1, 9.2);
            cw *= 0.5;
        }
        float cover = saturate(cloudCover);
        float density = smoothstep(1.0 - cover * 0.85, 1.15 - cover * 0.7, cn) * smoothstep(0.01, 0.18, h);
        float lit = saturate(0.55 + 0.45 * dot(normalize(float3(sunDir.x, max(sunDir.y, 0.05), sunDir.z)), float3(0.0, 1.0, 0.0)));
        float3 cbase = lerp(WorldHorizon.rgb, dot(WorldHorizon.rgb, 0.333), 0.5);
        float3 cloud = cbase * (0.55 + 0.35 * cover) + WorldSunColour.rgb * 0.35 * lit * (1.0 - 0.6 * cover);
        cloud = lerp(cloud, cloud * 0.55, smoothstep(0.6, 1.0, cover) * smoothstep(0.5, 0.9, cn));
        sky = lerp(sky, cloud, density * (1.0 - 0.7 * night));
    }
    if (h > 0.0)
    {
        float3 cell = floor(dir * 900.0);
        float star = step(0.9985, Hash13(cell));
        sky += star * smoothstep(0.6, 1.0, night) * smoothstep(0.05, 0.3, h) * (0.2 + 0.5 * Hash13(cell + 7.0));
    }
    WorldTargets o;
    o.Colour = float4(sky, 1.0);
    o.Albedo = 0.0;
    o.Normal = 0.0;
    o.Specular = 0.0;
    return o;
}

struct WaterOut
{
    float4 Position : SV_Position;
    float3 World : WORLD;
    uint Mesh : MESH;
};

WaterOut VSWater(uint id : SV_VertexID)
{
    WaterOut o;
    o.Mesh = Pass.y;
    if (Pass.y == 1)
    {
        StructuredBuffer<float3> points = ResourceDescriptorHeap[Pass.x];
        o.World = points[id];
    }
    else
    {
        static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
        float2 c = Corners[id % 6];
        o.World = float3(WaterArea.x + c.x * WaterArea.w, WaterArea.y, WaterArea.z + c.y * WaterArea.w);
    }
    o.Position = mul(ViewProj, float4(o.World, 1.0));
    return o;
}

bool InsideHole(float2 g, float4 hole)
{
    return all(g > hole.xy) && all(g < hole.zw);
}

WorldTargets WaterSurface(float3 world)
{
    float2 p = world.xz;
    float3 n = normalize(float3(
        sin(p.x * 0.21 + p.y * 0.13) * 0.035 + sin(p.x * 0.83 - p.y * 0.57) * 0.018 + sin(p.x * 2.7 + p.y * 1.9) * 0.008,
        1.0,
        cos(p.y * 0.19 - p.x * 0.11) * 0.035 + cos(p.y * 0.77 + p.x * 0.49) * 0.018 + cos(p.y * 2.3 - p.x * 2.1) * 0.008));
    float3 v = normalize(EyePos.xyz - world);
    float f = 0.02 + 0.98 * pow(1.0 - max(dot(n, v), 0.0), 5.0);
    float3 r = reflect(-v, n);
    float3 sky = lerp(WorldHorizon.rgb, WorldZenith.rgb, pow(saturate(r.y), 0.45));
    float3 spec = LightColour.rgb * pow(max(dot(r, normalize(LightDir.xyz)), 0.0), 350.0) * 5.0;
    float3 colour = lerp(WorldDeep.rgb, sky, f) + spec;
    float fog = 1.0 - exp(-pow(length(EyePos.xyz - world) * WorldHorizon.w, 2.0));
    colour = lerp(colour, WorldHorizon.rgb, saturate(fog));
    WorldTargets o;
    o.Colour = float4(colour, lerp(0.82, 1.0, f));
    o.Albedo = 0.0;
    o.Normal = 0.0;
    o.Specular = 0.0;
    return o;
}

WorldTargets PSWater(WaterOut i)
{
    float2 g = float2(i.World.x, -i.World.z);
    if (i.Mesh == 0 && (InsideHole(g, WaterHole0) || InsideHole(g, WaterHole1))) discard;
    return WaterSurface(i.World);
}

WorldTargets PSWorldWater(WorldOut i)
{
    return WaterSurface(i.World);
}

struct SpriteOut
{
    float4 Position : SV_Position;
    float2 Corner : CORNER;
    float3 Colour : COLOR0;
};

SpriteOut VSLightSprite(uint id : SV_VertexID, uint instance : SV_InstanceID)
{
    static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
    StructuredBuffer<float4> sprites = ResourceDescriptorHeap[Pass.x];
    float4 s = sprites[instance];
    float4 colour = UnpackUnorm4(asuint(s.w));
    float2 c = Corners[id % 6];
    float d = length(s.xyz - EyePos.xyz);
    float size = max(min(colour.a * min(d, 50.0) * 0.1, 3.0), d * WorldMisc.w * 2.5);
    float3 p = s.xyz + (LightRight.xyz * c.x + LightUp.xyz * c.y) * size;
    SpriteOut o;
    o.Corner = c;
    o.Colour = colour.rgb * saturate(WorldSun.w) * clamp(colour.a * 4.0, 0.35, 1.0);
    o.Position = mul(ViewProj, float4(p, 1.0));
    return o;
}

WorldTargets PSLightSprite(SpriteOut i)
{
    float r = dot(i.Corner, i.Corner);
    if (r > 1.0) discard;
    float glow = exp(-r * 5.0) + (1.0 - r) * 0.15;
    WorldTargets o;
    o.Colour = float4(i.Colour * glow, 1.0);
    o.Albedo = 0.0;
    o.Normal = 0.0;
    o.Specular = 0.0;
    return o;
}

struct VolumeOut
{
    float4 Position : SV_Position;
    nointerpolation float4 PosFalloff : LIGHT0;
    nointerpolation float4 DirType : LIGHT1;
    nointerpolation float4 Colour : LIGHT2;
    nointerpolation float4 Params : LIGHT3;
};

float3 Perpendicular(float3 n)
{
    float3 a = abs(n);
    if (a.x < a.y && a.x < a.z) return cross(n, float3(1.0, 0.0, 0.0));
    if (a.y < a.z) return cross(n, float3(0.0, 1.0, 0.0));
    return cross(n, float3(0.0, 0.0, 1.0));
}

VolumeOut VSLightVolume(uint id : SV_VertexID, uint instance : SV_InstanceID)
{
    StructuredBuffer<float3> shape = ResourceDescriptorHeap[Pass.x];
    StructuredBuffer<float4> lights = ResourceDescriptorHeap[Pass.z];
    float3 a = shape[id];
    VolumeOut o;
    o.PosFalloff = lights[instance * 4];
    o.DirType = lights[instance * 4 + 1];
    o.Colour = lights[instance * 4 + 2];
    o.Params = lights[instance * 4 + 3];
    float3 p;
    if (Pass.y == 1)
    {
        float3 d = normalize(o.DirType.xyz);
        float3 tx = normalize(Perpendicular(d));
        float3 ty = cross(d, tx);
        float r = o.PosFalloff.w * tan(o.Params.z);
        p = o.PosFalloff.xyz + (tx * a.x + ty * a.y) * r + d * (a.z * o.PosFalloff.w);
    }
    else p = o.PosFalloff.xyz + a * o.Params.w;
    o.Position = mul(ViewProj, float4(p, 1.0));
    return o;
}

float4 PSLightVolume(VolumeOut i) : SV_Target
{
    int2 px = int2(i.Position.xy);
    Texture2DMS<float> depthMap = ResourceDescriptorHeap[WorldBindings2.y];
    float depth = depthMap.Load(px, 0);
    if (depth <= 0.0) discard;
    float2 ndc = float2(i.Position.x / ScreenSize.x * 2.0 - 1.0, 1.0 - i.Position.y / ScreenSize.y * 2.0);
    float4 wp = mul(InvViewProj, float4(ndc, depth, 1.0));
    float3 p = wp.xyz / wp.w;
    Texture2DMS<float4> albedoMap = ResourceDescriptorHeap[WorldBindings.z];
    Texture2DMS<float4> normalMap = ResourceDescriptorHeap[WorldBindings.w];
    Texture2DMS<float4> specularMap = ResourceDescriptorHeap[WorldBindings2.x];
    float3 norm = normalize(normalMap.Load(px, 0).xyz * 2.0 - 1.0);
    float3 diffuse = albedoMap.Load(px, 0).rgb;
    if (ArtificialUp.w < 0.5) diffuse = pow(max(diffuse, 0.0), 2.2);
    float specular = specularMap.Load(px, 0).r;
    float3 srpos = i.PosFalloff.xyz - p;
    float falloff = i.PosFalloff.w;
    int type = int(i.DirType.w + 0.5);
    if (type == 4)
    {
        float3 ext = i.DirType.xyz * i.Params.z;
        float3 ab = -2.0 * ext;
        float3 av = srpos - ext;
        float hh = saturate(dot(av, ab) / max(dot(ab, ab), 1e-6));
        srpos = av - ab * hh;
    }
    float ldist = length(srpos);
    if (ldist > falloff || ldist <= 0.0) discard;
    float3 ldir = srpos / ldist;
    float pclit = saturate(dot(ldir, norm));
    float d = ldist / falloff;
    float lamt = saturate((1.0 - d) / (1.0 + d * d * i.Params.x));
    if (type == 2)
    {
        float ang = acos(clamp(-dot(ldir, i.DirType.xyz), -1.0, 1.0));
        if (ang > i.Params.z) discard;
        lamt *= saturate(1.0 - (ang - i.Params.y) / max(i.Params.z - i.Params.y, 1e-4));
    }
    pclit *= lamt;
    if (pclit <= 0.0) discard;
    float3 refl = reflect(normalize(p - EyePos.xyz), norm);
    float specp = max(exp(saturate(dot(refl, ldir)) * 10.0) - 1.0, 0.0);
    float3 lcol = i.Colour.rgb;
    float3 spec = lcol * (0.00006 * specp * specular * lamt);
    return float4((lcol * diffuse * pclit + spec) * ArtificialDown.w, 1.0);
}
