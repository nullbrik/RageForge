/* RAGEFORGE - Common Shader Definitions */

#define FLAG_STUDIO 1u
#define FLAG_SKY_LIGHT 2u
#define FLAG_HAIR_TABLES 4u
#define FLAG_LOOK 8u
#define FLAG_OCCLUSION 16u
#define FLAG_SHADOWS 32u
#define FLAG_GRADIENT_SKY 64u

#define DRAW_ALBEDO 1u
#define DRAW_NORMAL 2u
#define DRAW_SPECULAR 4u
#define DRAW_SKIN_DETAIL 8u
#define DRAW_WEAVE 16u
#define DRAW_DECAL 32u
#define DRAW_PAINT 64u
#define DRAW_TERRAIN 128u
#define DRAW_LAMPS 256u
#define DRAW_WEAR 512u
#define DRAW_WEAR_MASK 1024u
#define DRAW_WEAR_DETAIL 2048u
#define DRAW_WEAR_DUST 4096u
#define DRAW_WEAR_MATERIAL 8192u

#define SHADING_DEFAULT 0u
#define SHADING_METAL_ROUGH 1u
#define SHADING_SKIN 2u
#define SHADING_CORNEA 3u
#define SHADING_STRAND 4u

#define ALPHA_OPAQUE 0u
#define ALPHA_CUTOUT 1u
#define ALPHA_COVERAGE 2u
#define ALPHA_BLEND 3u

#define PI 3.14159265

cbuffer FrameConstants : register(b0)
{
    float4x4 ViewProj;
    float4x4 InvViewProj;
    float4x4 ModelMatrix;
    float4x4 ShadowViewProj;
    float4x4 OcclusionViewProj;
    float4 EyePos;
    float4 EyeModel;
    float4 LightDir;
    float4 LightModel;
    float4 LightColour;
    float4 FillDir;
    float4 SkyAmbient;
    float4 GroundAmbient;
    float4 SkySh[9];
    float4 SkySunDir;
    float4 SkySunColour;
    float4 FogColour;
    float4 FogShape;
    float4 ScreenSize;
    float4 ShadowParams;
    uint4 Bindings0;
    uint4 Bindings1;
    uint4 Bindings2;
    float4 Misc;
    float4 Rayleigh;
    float4 Mie;
    float4 MieExtra;
    float4 Ozone;
    float4 OzoneShape;
    float4 Planet;
    float4 SunDirW;
    float4 MoonDirW;
    float4 SkyDraw;
    float4 Background;
    float4 ViewDirModel;
    float4 GradientZenith;
    float4 GradientHorizon;
    float4 GradientSun;
    float4 GradientSunColour;
    float4 HairBlur;
    float4 ExposureParams;
    float4 PaintLampSettings;
    float4 PaintLamps[16];
};

cbuffer PassConstants : register(b1)
{
    uint4 Pass;
};

cbuffer DrawConstants : register(b2)
{
    uint VertexBuffer;
    uint AlbedoTex;
    uint NormalTex;
    uint SpecularTex;
    uint DetailRegionTex;
    uint DetailNormalTex;
    uint DetailControlTex;
    uint WeaveTex;
    uint Shading;
    uint AlphaModeId;
    uint DrawFlags;
    uint Gap;
    float Bumpiness;
    float SpecularIntensity;
    float SheenRoughness;
    float Emissive;
    float4 DetailSettings;
    float4 WeaveSettings;
    float4 SheenColour;
    int LookModel;
    int LookSurface;
    float DrawAlphaRef;
    float DrawPad;
    float4 LookSheen;
    float4 LookCoat;
    float4 LookLobes;
    float4 LookScatter;
    float4 LookGlow;
    float4 WireColour;
    float4 StrandPiece;
    float4 PaintBase;
    float4 PaintCoat;
    float4 PaintFilm;
    float4 PaintColour;
    uint4 TerrainTex;
    uint TerrainMaskTex;
    uint TerrainLayerCount;
    uint WearTableTex;
    uint WearMaskTex;
    uint WearPrimerTex;
    uint WearDetailTex;
    uint WearDustTex;
    uint WearMaterialTex;
    float4 WearSettings;
};

SamplerState AnisoWrap : register(s0);
SamplerState LinearClamp : register(s1);
SamplerState PointClamp : register(s2);
SamplerComparisonState ShadowCompare : register(s3);
SamplerState LinearWrap : register(s4);

struct Vertex
{
    float3 Position;
    uint Normal;
    float2 Uv0;
    float2 Uv1;
    uint Colour;
    float Extra;
};

float4 UnpackSnorm4(uint v)
{
    int4 s = asint(uint4(v << 24, v << 16, v << 8, v)) >> 24;
    return max(float4(s) / 127.0, -1.0);
}

float4 UnpackUnorm4(uint v)
{
    return float4(v & 0xff, (v >> 8) & 0xff, (v >> 16) & 0xff, v >> 24) / 255.0;
}

bool HasFlag(uint flags, uint bit)
{
    return (flags & bit) != 0;
}

float3 SrgbEncode(float3 c)
{
    return lerp(c * 12.92, 1.055 * pow(max(c, 0.0), 1.0 / 2.4) - 0.055, step(0.0031308, c));
}

float3 Mul3(float4x4 m, float3 v)
{
    return mul((float3x3)m, v);
}

float Hash13(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float InterleavedNoise(float2 p)
{
    return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
}

float3 Octahedral(float2 e)
{
    float3 n = float3(e, 1.0 - abs(e.x) - abs(e.y));
    if (n.z < 0.0) n.xy = (1.0 - abs(n.yx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return normalize(n);
}

struct FullscreenOut
{
    float4 Position : SV_Position;
    float2 Ndc : NDC;
};

FullscreenOut FullscreenTriangle(uint id, float depth)
{
    FullscreenOut o;
    float2 p = float2((id << 1) & 2, id & 2);
    o.Ndc = p * float2(2.0, 2.0) - 1.0;
    o.Position = float4(o.Ndc, depth, 1.0);
    return o;
}
