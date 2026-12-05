/* RAGEFORGE - Lighting Models */

#include "EnvTable.hlsli"

static float3 gWorld;
static float2 gUv;
static float2 gUv1;
static float4 gTint;
static float gVertexAlpha;
static float4 gPixel;
static float2 gDetailNormal;
static float3 gRamp;

Texture2D<float4> Tex2D(uint index)
{
    return ResourceDescriptorHeap[index];
}

Texture3D<float4> Tex3D(uint index)
{
    return ResourceDescriptorHeap[index];
}

float4 SampleTex(uint index, float2 uv)
{
    return Tex2D(index).Sample(AnisoWrap, uv);
}

float2 ShadowUv(float2 ndc)
{
    return float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
}

float ShadowTapAt(float2 uv, float z)
{
    Texture2D<float> map = ResourceDescriptorHeap[Bindings0.x];
    return map.SampleCmpLevelZero(ShadowCompare, uv, z);
}

float ModelTap(float3 world, bool wide)
{
    float4 c = mul(ShadowViewProj, float4(world, 1.0));
    float3 p = float3(ShadowUv(c.xy / c.w), c.z / c.w);
    if (min(p.x, p.y) <= 0.0 || max(p.x, p.y) >= 1.0 || p.z >= 1.0) return 1.0;
    float z = p.z - ShadowParams.y;
    if (!wide) return ShadowTapAt(p.xy, z);
    float t = ShadowParams.x;
    float lit = 0.0;
    [unroll] for (int x = -1; x <= 1; x++)
        [unroll] for (int y = -1; y <= 1; y++)
            lit += ShadowTapAt(p.xy + float2(x, y) * t, z);
    return lit / 9.0;
}

float ModelShadow(float3 world, float3 dx, float3 dy)
{
    if (ShadowParams.z < 0.5) return 1.0;
    float s = ModelTap(world, true);
    [unroll] for (int k = 0; k < 4; k++)
    {
        float a = float(k & 1) * 2.0 - 1.0;
        float b = float(k >> 1) * 2.0 - 1.0;
        s += ModelTap(world + dx * a + dy * b, false);
        float3 d = (k < 2 ? dx : dy) * a;
        s += ModelTap(world + d * 2.0, false) + ModelTap(world + d * 4.0, false);
    }
    return s / 13.0;
}

float3 Perturb(float3 n, float3 p, float2 uv)
{
    float2 xy = SampleTex(NormalTex, uv).xy * 2.0 - 1.0 + gDetailNormal;
    xy.y = -xy.y;
    float3 m = float3(xy * max(Bumpiness, 0.001), sqrt(abs(1.0 - dot(xy, xy))));
    float3 dp1 = ddx(p);
    float3 dp2 = ddy(p);
    float2 duv1 = ddx(uv);
    float2 duv2 = ddy(uv);
    float3 dp2perp = cross(dp2, n);
    float3 dp1perp = cross(n, dp1);
    float3 t = dp2perp * duv1.x + dp1perp * duv2.x;
    float3 b = dp2perp * duv1.y + dp1perp * duv2.y;
    float len = max(dot(t, t), dot(b, b));
    if (len < 1e-20) return n;
    float inv = rsqrt(len);
    return normalize(t * inv * m.x + b * inv * m.y + n * m.z);
}

float HairG(float b, float theta)
{
    return exp(-0.5 * theta * theta / (b * b)) / (2.5066283 * b);
}

float HairF(float c)
{
    return 0.046461 + (1.0 - 0.046461) * pow(1.0 - c, 5.0);
}

float3 HairT(float3 colour, float p)
{
    float3 lc = log(max(colour, 0.0001));
    return exp(-0.0478501 * lc * lc * p);
}

float3 HairLight(float3 colour, float3 t, float3 v, float3 l, float rough, float scatter)
{
    float vol = dot(v, l);
    float sinL = clamp(dot(t, l), -1.0, 1.0);
    float sinV = clamp(dot(t, v), -1.0, 1.0);
    float cosD = cos(0.5 * abs(asin(sinV) - asin(sinL)));
    float3 lp = l - sinL * t;
    float3 vp = v - sinV * t;
    float cosPhi = dot(lp, vp) * rsqrt(dot(lp, lp) * dot(vp, vp) + 0.0001);
    float cosHalf = sqrt(saturate(0.5 + 0.5 * cosPhi));
    float np = 1.19 / cosD + 0.36 * cosD;
    float shift = 0.035;
    float r2 = rough * rough;
    float3 s = HairG(r2 * 1.4142135 * cosHalf + 0.02, sinL + sinV + 2.0 * shift) * 0.25 * cosHalf * HairF(sqrt(saturate(0.5 + 0.5 * vol)));
    float a = 1.0 / np;
    float h = cosHalf * (1.0 + a * (0.6 - 0.8 * cosPhi));
    float fTT = HairF(cosD * sqrt(saturate(1.0 - h * h)));
    s += HairG(r2 * 0.5 + 0.02, sinL + sinV - shift) * exp(-3.65 * cosPhi - 3.98) * (1.0 - fTT) * (1.0 - fTT)
        * HairT(colour, 0.5 * sqrt(max(1.0 - h * h * a * a, 0.0)) / cosD * 2.0);
    float fTRT = HairF(cosD * 0.5);
    s += HairG(r2 * 2.0 + 0.02, sinL + sinV - 4.0 * shift) * exp(17.0 * cosPhi - 16.78) * (1.0 - fTRT) * (1.0 - fTRT) * fTRT
        * HairT(colour, 0.8 / cosD * 2.0);
    float kajiya = 1.0 - abs(sinL);
    float3 fakeN = normalize(v - t * sinV);
    float ndl = saturate((dot(fakeN, l) + 1.0) * 0.25);
    s += sqrt(colour) * (lerp(ndl, kajiya, 0.33) * scatter / 3.14159);
    return max(s, 0.0);
}

float4 HairFibre(float3 uvw) { return Tex3D(Bindings0.z).SampleLevel(LinearClamp, uvw, 0.0); }
float4 HairAzimuth(float3 uvw) { return Tex3D(Bindings0.w).SampleLevel(LinearClamp, uvw, 0.0); }
float4 HairReflectance(float2 uv) { return Tex2D(Bindings1.x).SampleLevel(LinearClamp, uv, 0.0); }
float HairColourTable(float3 uvw) { return Tex3D(Bindings1.y).SampleLevel(LinearClamp, uvw, 0.0).r; }

float3 HairGame(float3 colour, float3 t, float3 n, float3 root, float3 v, float3 l, float g0, float y, float e)
{
    float3 c = normalize(cross(n, t));
    float sinO = clamp(dot(v, t), -1.0, 1.0);
    float sinI = clamp(dot(l, t), -1.0, 1.0);
    float ln = dot(l, n);
    float lc = dot(l, c);
    float vn = dot(v, n);
    float vc = dot(v, c);
    float cosPhi = clamp((ln * vn + lc * vc) / sqrt(max((vn * vn + vc * vc) * (ln * ln + lc * lc), 0.000001)), -1.0, 1.0);
    float h = clamp(vc / sqrt(max(0.000001, 1.0 - sinO * sinO)), -1.0, 1.0);
    float4 a = HairReflectance(float2(saturate(sinO * sinO), 0.5));
    float f = a.r;
    float3 lcol = log(max(colour, 0.0000001));
    float3 tt0 = exp(-0.0478501 * lcol * lcol * a.a);
    float3 tt = (1.0 - f) * (1.0 - f) * tt0;
    float3 trt = (f * tt0) * tt;
    float3 res = (f * tt0) * trt / max(0.0001, 1.0 - f * tt0);
    float pz = 1.0 - g0;
    float3 pc = float3(HairColourTable(float3(colour.r, y, pz)), HairColourTable(float3(colour.g, y, pz)), HairColourTable(float3(colour.b, y, pz)));
    float z0 = 1.0 - g0;
    float zb = 0.375 + 0.25 * z0;
    float zc = 0.25 + 0.5 * z0;
    float2 muv = float2(0.5 + 0.5 * sinI, 0.5 + 0.5 * sinO);
    float4 m0 = HairFibre(float3(muv, z0));
    float4 mb = HairFibre(float3(muv, zb));
    float4 mc = HairFibre(float3(muv, zc));
    float tphi = 0.5 + 0.5 * cosPhi;
    float nx = saturate(abs(sinO) * abs(sinO) * abs(sinO));
    float3 n1 = HairAzimuth(float3(nx, 0.515873 + 0.484127 * tphi, 0.5 + 0.5 * h)).rgb;
    float3 n2 = HairAzimuth(float3(nx, 0.484127 * tphi, 0.5 + 0.5 * h)).rgb;
    float cosI = sqrt(saturate(1.0 - sinI * sinI));
    float nr = lerp(n1.r, cosI / 3.14159265, 0.333);
    float ntrt = lerp(n1.b, cosI, 0.25);
    float nr2 = lerp(n2.r, nr, 0.333);
    float ng2 = lerp(n2.g, n1.g, 0.333);
    float nb2 = lerp(n2.b, ntrt, 0.25);
    float3 q = tt * y;
    float inv2pi = 0.15915494;
    float3 s0 = tt * ng2 * m0.g + trt * nb2 * m0.b + res * m0.a * inv2pi;
    float3 sc = f * nr * mc.r + tt * n1.g * mc.g + trt * ntrt * mc.b + res * mc.a * inv2pi;
    float3 sb = q * q * cosI * inv2pi + (f * mb.r + tt * mb.g + trt * mb.b + res * mb.a) * inv2pi;
    float3 coloured = pc * (s0 + q * sc + q * q * sb);
    float w = (saturate(dot(root, l)) * saturate(1.0 + cosPhi) * (1.0 - e) + e) * (1.5 - 0.5 * e);
    return max(w * (coloured * colour / max(colour, 0.000001) + f * m0.r * nr2), 0.0);
}

float HairAmbient(float3 t, float3 v, float g0, float o)
{
    float sinO = clamp(dot(v, t), -1.0, 1.0);
    float cosO = sqrt(max(1.0 - sinO * sinO, 0.0));
    float f = HairReflectance(float2(saturate(sinO * sinO), 0.5)).r;
    return (0.31831 + 0.68169 * exp(-7.21348 * g0 * (1.0 - 0.5 * ((1.0 - f) + cosO)))) * (0.195 + 0.91 * o);
}

static const float3 ModelSkyTop = float3(0.25, 0.45, 0.85);
static const float3 ModelSkyHorizon = float3(0.75, 0.82, 0.9);
static const float3 ModelSun = float3(1.0, 0.95, 0.88);
static const float ModelAmbient = 0.9;
static const float ModelBounce = 0.5;
static const float GroundAlbedo = 0.15;

bool Studio() { return HasFlag(Bindings2.z, FLAG_STUDIO); }
bool SkyLightOn() { return HasFlag(Bindings2.z, FLAG_SKY_LIGHT); }

float3 NeutralColour(float3 c, float k)
{
    return lerp(c, dot(c, float3(0.2126, 0.7152, 0.0722)), k);
}

float3 ModelGround()
{
    float3 sunOnGround = ModelSun * (max(normalize(LightDir.xyz).y, 0.0) * 3.0 / 3.14159);
    float3 g = float3(0.185, 0.19, 0.20) * (sunOnGround + NeutralColour(ModelSkyTop, 0.8) * ModelAmbient);
    float3 w = float3(0.2126, 0.7152, 0.0722);
    return g * min(1.0, 0.6 * dot(ModelSkyHorizon, w) / max(dot(g, w), 0.00001));
}

float SunGlow(float s, float n, float amp, float a)
{
    float k = 1.0 / (1.0 + 0.5 * n * a * a);
    return amp * k * pow(s, n * k);
}

float3 ModelEnvironment(float3 d, float blur)
{
    float a = blur * blur;
    float y = clamp(d.y, -1.0, 1.0);
    float t = lerp(max(y, 0.0), 0.35, min(a * 1.5, 1.0));
    float3 c = lerp(ModelSkyHorizon, ModelSkyTop, pow(t, 0.6));
    float s = max(dot(d, normalize(LightDir.xyz)), 0.0);
    c += ModelSun * (SunGlow(s, 8.0, 0.15, a) + SunGlow(s, 160.0, 0.45, a));
    float3 g = lerp(ModelGround(), ModelSkyHorizon, 0.1 * exp(min(y, 0.0) * 12.0) * (1.0 - min(a * 1.5, 1.0)));
    float w = 0.006 + 1.5 * a;
    return lerp(g, c, smoothstep(-w, w, y));
}

float3 ModelSkyLight(float3 n)
{
    return lerp(NeutralColour(ModelSkyHorizon, 0.8) * 0.6, NeutralColour(ModelSkyTop, 0.8), n.y * 0.5 + 0.5) * ModelAmbient;
}

float3 ModelAmbientLight(float3 n)
{
    float3 l = normalize(LightDir.xyz);
    float3 sunOnGround = ModelSun * (3.0 * max(l.y, 0.0) / 3.14159);
    float3 ground = GroundAlbedo * (sunOnGround + ModelSkyLight(float3(0.0, 1.0, 0.0)));
    float below = 0.5 - 0.5 * clamp(n.y, -1.0, 1.0);
    float3 sky = ModelSkyLight(n) * (1.0 - 0.8 * smoothstep(0.0, 1.0, -n.y));
    return sky + ground * below + sunOnGround * (GroundAlbedo * ModelBounce);
}

float3 SkySh9(float3 d, float b1, float b2)
{
    float3 q = float3(d.x, d.z, d.y);
    float3 c = SkySh[0].rgb * 0.282095;
    c += (SkySh[1].rgb * q.y + SkySh[2].rgb * q.z + SkySh[3].rgb * q.x) * (0.488603 * b1);
    c += (SkySh[4].rgb * (1.092548 * q.x * q.y) + SkySh[5].rgb * (1.092548 * q.y * q.z) + SkySh[6].rgb * (0.315392 * (3.0 * q.z * q.z - 1.0))
        + SkySh[7].rgb * (1.092548 * q.x * q.z) + SkySh[8].rgb * (0.546274 * (q.x * q.x - q.y * q.y))) * b2;
    return max(c, 0.0);
}

float3 SkyIrradiance(float3 n)
{
    return SkySh9(normalize(n), 0.666667, 0.25);
}

float3 SkyRadiance(float3 d, float blur)
{
    float a = saturate(blur);
    float3 c = SkySh9(d, lerp(1.0, 0.666667, a), lerp(1.0, 0.25, a));
    float s = max(dot(d, SkySunDir.xyz), 0.0);
    return c + SkySunColour.rgb * (SunGlow(s, 8.0, 0.15, a * a) + SunGlow(s, 160.0, 0.45, a * a));
}

float3 SkyAround(float3 d)
{
    if (SkyLightOn()) return SkyIrradiance(d);
    if (Studio()) return ModelAmbientLight(d);
    return lerp(GroundAmbient.rgb, SkyAmbient.rgb, clamp(d.y, -1.0, 1.0) * 0.5 + 0.5);
}

float3 EnvironmentAround(float3 d, float blur)
{
    if (SkyLightOn()) return SkyRadiance(d, blur);
    if (Studio()) return ModelEnvironment(d, blur);
    return SkyAround(d);
}

float SceneDepthAt(int2 p)
{
    Texture2D<float> depth = ResourceDescriptorHeap[Bindings0.y];
    int2 lim = int2(ScreenSize.xy) - 1;
    return depth.Load(int3(clamp(p, 0, lim), 0));
}

float3 ScenePoint(float2 pixel, float depth)
{
    float2 ndc = float2(pixel.x / ScreenSize.x * 2.0 - 1.0, 1.0 - pixel.y / ScreenSize.y * 2.0);
    float4 w = mul(InvViewProj, float4(ndc, depth, 1.0));
    return w.xyz / w.w;
}

bool OcclusionOn() { return HasFlag(Bindings2.z, FLAG_OCCLUSION); }

float StrandOpenness()
{
    if (!OcclusionOn()) return 1.0;
    int2 p = int2(gPixel.xy);
    float z = gPixel.z + 1e-5;
    float open = 0.0;
    float total = 0.0;
    [unroll] for (int y = -2; y <= 2; y++)
    {
        [unroll] for (int x = -2; x <= 2; x++)
        {
            if (x == 0 || y == 0) continue;
            float w = 1.0 / float(abs(x) + abs(y));
            total += w;
            if (SceneDepthAt(p + int2(x, y)) <= z) open += w;
        }
    }
    return open / total;
}

float ScreenOcclusion(float3 n)
{
    if (!OcclusionOn()) return 1.0;
    float4 c = mul(ViewProj, float4(gWorld, 1.0));
    if (c.w <= 1e-4) return 1.0;
    float radius = clamp(ScreenSize.z / c.w, 2.0, 64.0);
    float noise = InterleavedNoise(gPixel.xy);
    float sum = 0.0;
    [loop] for (int i = 0; i < 6; i++)
    {
        float a = (float(i) + noise) * 1.0471976;
        float2 dir = float2(cos(a), sin(a));
        float best = 0.0;
        [unroll] for (int k = 0; k < 3; k++)
        {
            float t = (float(k) + 0.5 + 0.5 * noise) / 3.0;
            float2 q = floor(gPixel.xy + dir * radius * t) + 0.5;
            if (q.x < 0.0 || q.y < 0.0 || q.x >= ScreenSize.x || q.y >= ScreenSize.y) continue;
            float dep = SceneDepthAt(int2(q));
            if (dep <= 0.0) continue;
            float3 dv = ScenePoint(q, dep) - gWorld;
            float len = length(dv);
            if (len < 1e-5) continue;
            best = max(best, max(dot(n, dv / len) - 0.1, 0.0) * saturate(1.0 - len / Misc.z));
        }
        sum += best;
    }
    return saturate(1.0 - sum / 6.0);
}

float3 StrandLight(float3 colour, float3 t, float3 v, float3 l, float3 sun, float shadow)
{
    bool ramped = gRamp.x >= 0.0;
    float g0 = ramped ? saturate(gRamp.x) : 0.33;
    float e = ramped ? saturate(gRamp.y) : 0.5;
    float profile = ramped ? saturate(gRamp.z) : 1.0;
    if (!HasFlag(Bindings2.z, FLAG_HAIR_TABLES))
        return HairLight(colour, t, v, l, ramped ? clamp(1.0 - g0, 0.12, 0.85) : 0.33, ramped ? clamp(e, 0.15, 0.9) : 0.5) * sun * shadow
            + sqrt(colour) * 0.4 * SkyAmbient.rgb * (ramped ? 0.65 + 0.35 * profile : 1.0);
    float3 side = normalize(cross(t, v));
    float2 q = floor(gPixel.xy) + 5.58824 * fmod(float(Bindings2.w), 64.0);
    float u = 2.0 * frac(52.9829 * frac(0.0671106 * q.x + 0.00583715 * q.y)) - 1.0;
    float3 tube = normalize(side * u + cross(side, t) * sqrt(max(1.0 - u * u, 0.0)));
    float3 root = normalize(Mul3(ModelMatrix, Octahedral(gUv1)));
    float y = ramped ? 0.5 + 0.4 * profile : 0.6067;
    float3 sky = SkyAround(t);
    if (StrandPiece.y > 0.5)
    {
        float rs = clamp(g0, 0.05, 1.0);
        float3 f0s = 0.046461 * saturate(StrandPiece.z);
        float nls = max(dot(tube, l), 0.0);
        float nvs = max(dot(tube, v), 0.001);
        float3 hs = normalize(v + l);
        float nhs = max(dot(tube, hs), 0.0);
        float a2s = rs * rs * rs * rs;
        float dds = nhs * nhs * (a2s - 1.0) + 1.0;
        float ks = (rs + 1.0) * (rs + 1.0) / 8.0;
        float gs = (nls / (nls * (1.0 - ks) + ks)) * (nvs / (nvs * (1.0 - ks) + ks));
        float3 frs = f0s + (1.0 - f0s) * pow(1.0 - max(dot(hs, v), 0.0), 5.0);
        float3 specs = a2s / (3.14159 * dds * dds) * gs * frs / max(4.0 * nls * nvs, 0.001);
        float shade = HasFlag(Bindings2.z, FLAG_SHADOWS) ? shadow : smoothstep(-0.35, 0.35, dot(root, l));
        return ((1.0 - frs) * colour / 3.14159 + specs) * sun * nls * shade + sky * (colour + f0s);
    }
    float3 direct = HairGame(colour, t, tube, root, v, l, g0, y, e) * sun;
    float o = sqrt((ramped ? floor(15.0 * profile + 0.5) / 15.0 : 1.0) * StrandOpenness());
    float m = max(0.001, (1.0 - g0) * (1.0 - g0));
    float nv = max(abs(dot(v, tube)), 0.0001);
    float rg = 1.0 - g0;
    float2 env = EnvLookup(nv, 0.5 + 0.5 * rg);
    float eg = max(env.y, 0.001);
    float f0 = 0.046461 * (ramped ? max(0.5, StrandPiece.z) : 1.0);
    float fenv = saturate((0.3 + 1.4 * o) * lerp(0.55 + 0.65 * m, 1.4 + 0.16 * m, m) * (env.x * (1.0 - f0) + eg * f0));
    float3 spec = EnvironmentAround(reflect(-v, tube), saturate(rg)) * ModelAmbient * fenv * (1.0 + (1.0 / eg - 1.0) * f0);
    float3 ambient = sky * colour * HairAmbient(t, v, g0, o) * (1.0 - fenv) + spec;
    return direct * shadow + ambient;
}

float PaintHash(float3 p)
{
    return frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453);
}

float PaintValue(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = lerp(lerp(PaintHash(i), PaintHash(i + float3(1, 0, 0)), f.x), lerp(PaintHash(i + float3(0, 1, 0)), PaintHash(i + float3(1, 1, 0)), f.x), f.y);
    float b = lerp(lerp(PaintHash(i + float3(0, 0, 1)), PaintHash(i + float3(1, 0, 1)), f.x), lerp(PaintHash(i + float3(0, 1, 1)), PaintHash(i + float3(1, 1, 1)), f.x), f.y);
    return lerp(a, b, f.z);
}

float PaintWear(float3 n)
{
    if (PaintBase.w <= 0.0) return 0.0;
    float3 p = gWorld * 2.5;
    float m = 0.55 * PaintValue(p) + 0.3 * PaintValue(p * 3.7) + 0.15 * PaintValue(p * 11.0);
    float low = saturate(-n.y) * 0.35;
    float edge = 1.0 - PaintBase.w;
    return smoothstep(edge - 0.08, edge + 0.08, m * 0.85 + low);
}

float3 ClearCoatLayer(float3 color, float3 n, float3 v, float3 l, float sun, float coat, float roughness, float ao)
{
    float ndv = max(dot(n, v), 0.0001);
    float ndl = max(dot(n, l), 0.0);
    float3 h = normalize(l + v);
    float cr = clamp(roughness, 0.03, 1.0);
    float a2 = cr * cr * cr * cr;
    float ndh = max(dot(n, h), 0.0);
    float dd = ndh * ndh * (a2 - 1.0) + 1.0;
    float d = a2 / (3.14159 * dd * dd);
    float fh = 0.04 + 0.96 * pow(1.0 - max(dot(h, v), 0.0), 5.0);
    float fv = 0.04 + 0.96 * pow(1.0 - ndv, 5.0);
    float spec = d * fh / max(4.0 * ndv, 0.001);
    float3 env = EnvironmentAround(reflect(-v, n), cr) * (Studio() ? ModelAmbient : 1.0);
    return color * (1.0 - fv * coat) + coat * (LightColour.rgb * 3.0 * spec * ndl * sun + env * fv) * ao;
}

float3 PaintCoatColour(float3 color, float3 albedo, float3 n, float3 v, float3 l, float sun, float wear, float clearCoat, float pearl, float ao)
{
    float ndv = max(dot(n, v), 0.0001);
    float ndl = max(dot(n, l), 0.0);
    float3 h = normalize(l + v);
    if (PaintFilm.x > 0.0)
    {
        float ior = max(PaintFilm.y, 1.0);
        float ct = sqrt(max(1.0 - (1.0 - ndv * ndv) / (ior * ior), 0.0));
        float3 opd = (2.0 * ior * PaintFilm.x * 400.0 * ct) / float3(650.0, 550.0, 450.0);
        float3 film = 0.5 + 0.5 * cos(6.28318 * opd);
        color = lerp(color, color * film * 1.8, 0.25 + 0.55 * (1.0 - ndv));
    }
    if (PaintCoat.z > 0.0)
    {
        float size = lerp(0.0006, 0.004, saturate(PaintCoat.w / 0.104));
        float3 cell = floor(gWorld / size);
        float3 r = float3(PaintHash(cell), PaintHash(cell + 17.0), PaintHash(cell + 41.0));
        float3 fn = normalize(n + (r - 0.5) * (0.25 + 4.0 * PaintFilm.w));
        float lit = step(1.0 - 0.6 * PaintCoat.z, r.z);
        float glint = pow(max(dot(fn, h), 0.0), 500.0) * lit;
        color += (albedo + 0.25) * LightColour.rgb * glint * 4.0 * sun * ndl * (1.0 - wear) * ao;
    }
    float coat = clearCoat * (1.0 - wear);
    if (coat > 0.0) color = ClearCoatLayer(color, n, v, l, sun, coat, PaintCoat.y, ao);
    if (PaintFilm.z > 0.0)
        color += PaintFilm.z * pearl * pow(1.0 - ndv, 4.0) * 0.3 * SkyAround(n) * albedo;
    return color;
}

float WeaveGain(float g)
{
    return g < 0.5 ? 0.1 + 1.8 * g : 1.0 + 0.5 * (g - 0.5);
}

float CharlieL(float x, float r)
{
    float t = (1.0 - r) * (1.0 - r);
    float a = 25.3245 - 3.7772 * t;
    float b = 3.32435 + 0.50552 * t;
    float c = 0.16801 + 0.03022 * t;
    float d = -1.27393 - 0.70367 * t;
    float e = -4.85967 + 0.53913 * t;
    return a / (1.0 + b * pow(max(x, 0.0001), c)) + d * x + e;
}

float CharlieLambda(float c, float r)
{
    return c < 0.5 ? exp(CharlieL(c, r)) : exp(2.0 * CharlieL(0.5, r) - CharlieL(1.0 - c, r));
}

float3 FilmXyzToRgb(float3 xyz)
{
    return max(float3(
        2.37067 * xyz.x - 0.900041 * xyz.y - 0.470634 * xyz.z,
        -0.513885 * xyz.x + 1.4253 * xyz.y + 0.0885814 * xyz.z,
        0.0052982 * xyz.x - 0.0146949 * xyz.y + 1.0094 * xyz.z), 0.0);
}

float3 FilmInterference(float cosTheta, float microns, float filmIor, float outerIor, float3 f0)
{
    float nf = max(filmIor, 1.01);
    float sin2 = (outerIor / nf) * (outerIor / nf) * max(1.0 - cosTheta * cosTheta, 0.0);
    float cosT = sqrt(max(1.0 - sin2, 0.001));
    float opd = 2.0 * nf * microns * cosT;
    float r12 = (nf - outerIor) / (nf + outerIor);
    float phi = 6.2831853 * opd;
    float e1 = exp(-0.18 * opd * opd);
    float e2 = exp(-0.72 * opd * opd);
    float3 k = float3(1.75, 1.92, 2.25);
    float3 xyz = (1.0 + e1 * cos(phi * k) + 0.35 * e2 * cos(2.0 * phi * k)) * 0.5;
    float3 rgb = FilmXyzToRgb(xyz);
    float3 tint = rgb / max(dot(rgb, 0.333333), 0.1);
    return lerp(f0, f0 * tint, saturate(abs(r12) * 2.4));
}

float CharlieDistribution(float alpha, float ndh)
{
    float inv = 1.0 / max(alpha, 0.04);
    float sin2 = max(1.0 - ndh * ndh, 0.0078125);
    return (2.0 + inv) * pow(sin2, 0.5 * inv) / 6.2831853;
}

float HeightFogDepth(float h0, float h1, float len, float base, float falloff)
{
    float a = h0 - base;
    float b = h1 - base;
    if (a > b)
    {
        float t = a;
        a = b;
        b = t;
    }
    float below = 0.0;
    float above = 0.0;
    float span = b - a;
    if (span < 1e-3) return len * exp(-max(a, 0.0) / falloff);
    float k = len / span;
    if (a < 0.0) below = (min(b, 0.0) - a) * k;
    float lo = max(a, 0.0);
    if (b > lo) above = falloff * (exp(-lo / falloff) - exp(-b / falloff)) * k;
    return below + above;
}

float3 SceneFog(float3 c, float dist)
{
    if (FogShape.z < 0.5)
    {
        float f = 1.0 - exp(-pow(dist * FogColour.w, 2.0));
        return lerp(c, FogColour.rgb, saturate(f));
    }
    float depth = HeightFogDepth(EyePos.y, gWorld.y, dist, FogShape.x, max(FogShape.y, 1.0));
    float amount = 1.0 - exp(-FogColour.w * FogShape.w * depth);
    return lerp(c, FogColour.rgb, saturate(amount));
}

float3 LookTangent(float3 n)
{
    float3 dp1 = ddx(gWorld);
    float3 dp2 = ddy(gWorld);
    float2 du1 = ddx(gUv);
    float2 du2 = ddy(gUv);
    float3 t = dp1 * du2.y - dp2 * du1.y;
    t -= n * dot(n, t);
    float len = length(t);
    if (len < 1e-8)
    {
        t = abs(n.y) < 0.99 ? cross(n, float3(0.0, 1.0, 0.0)) : cross(n, float3(1.0, 0.0, 0.0));
        len = max(length(t), 1e-8);
    }
    return t / len;
}

float3 FilmReflectance(float cosI, float microns, float filmIor, float3 f0)
{
    float nf = max(filmIor, 1.01);
    float cosT = sqrt(max(1.0 - (1.0 - cosI * cosI) / (nf * nf), 0.0));
    float3 s = sqrt(clamp(f0, 0.0, 0.98));
    float3 nb = (1.0 + s) / max(1.0 - s, 0.02);
    float r12 = (1.0 - nf) / (1.0 + nf);
    float3 r23 = (nf - nb) / (nf + nb);
    float path = 2000.0 * nf * microns * cosT;
    float3 sum = 0.0;
    [unroll] for (int k = -1; k <= 1; k++)
    {
        float3 lambda = float3(640.0, 535.0, 455.0) + float(k) * float3(24.0, 20.0, 16.0);
        float3 c = cos(6.2831853 * path / lambda);
        float3 num = r12 * r12 + r23 * r23 + 2.0 * r12 * r23 * c;
        float3 den = 1.0 + r12 * r12 * r23 * r23 + 2.0 * r12 * r23 * c;
        sum += num / max(den, 1e-4);
    }
    return saturate(sum / 3.0);
}

float3 SpectrumColour(float w)
{
    if (w < 380.0 || w > 780.0) return 0.0;
    float r = exp(-pow((w - 605.0) / 52.0, 2.0)) + 0.25 * exp(-pow((w - 415.0) / 22.0, 2.0));
    float g = exp(-pow((w - 545.0) / 44.0, 2.0));
    float b = exp(-pow((w - 452.0) / 32.0, 2.0));
    return float3(r, g, b);
}

float SheenDistribution(float rough, float ndh)
{
    float inv = 1.0 / max(rough * rough, 0.0025);
    float s2 = max(1.0 - ndh * ndh, 1e-4);
    return (2.0 + inv) * pow(s2, 0.5 * inv) / 6.2831853;
}

float LookGgx(float rough, float ndh)
{
    float a2 = rough * rough * rough * rough;
    float dd = ndh * ndh * (a2 - 1.0) + 1.0;
    return a2 / (3.14159 * dd * dd);
}

float LookSmith(float rough, float ndl, float ndv)
{
    float k = (rough + 1.0) * (rough + 1.0) / 8.0;
    return (ndl / (ndl * (1.0 - k) + k)) * (ndv / (ndv * (1.0 - k) + k));
}

float4 SpecularSample()
{
    return HasFlag(DrawFlags, DRAW_SPECULAR) ? SampleTex(SpecularTex, gUv) : float4(0.0, 0.75, 1.0, 1.0);
}

float3 SurfaceColour(float3 albedo, float3 n, float3 v, float3 l, float sun)
{
    float4 sp = Shading == SHADING_METAL_ROUGH ? SpecularSample() : float4(0.0, 0.75, 1.0, 1.0);
    float rough = clamp(sp.g, 0.04, 1.0);
    float metal = Shading == SHADING_METAL_ROUGH ? sp.b : 0.0;
    if (LookSurface >= 1 && LookSurface <= 3) rough = min(rough, LookSurface == 3 ? 0.03 : 0.06);
    if (LookSurface == 4) rough = min(rough, 0.45);
    float wet = Misc.y * (0.35 + 0.65 * saturate(n.y));
    albedo *= 1.0 - 0.35 * wet * (1.0 - metal);
    rough = lerp(rough, 0.08, wet * 0.8);
    float3 light = LightColour.rgb * 3.0;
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
    float3 f0 = lerp(dielectric, albedo, metal);
    if (LookCoat.z > 0.0) f0 = FilmReflectance(ndv, LookCoat.z, LookCoat.w, f0);
    float3 fr = f0 + (1.0 - f0) * pow(1.0 - vdh, 5.0);
    float3 spec = dist * geo * fr / max(4.0 * ndl * ndv, 0.001);
    if (LookLobes.y > 0.0)
    {
        float u = abs(dot(tangent, l + v));
        float3 bands = SpectrumColour(1250.0 * u) + 0.5 * SpectrumColour(625.0 * u);
        spec += bands * (LookLobes.y * 0.35 * geo / max(4.0 * ndl * ndv, 0.05));
    }
    float3 kd = (1.0 - fr) * (1.0 - metal);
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
    float open = ScreenOcclusion(n);
    float specOcc = 1.0 + max(0.0, 1.0 - 2.0 * rough) * (open - 1.0);
    float3 diffuseLight = SkyAround(n) * open;
    float3 env = EnvironmentAround(reflect(-v, envNormal), rough) * 0.9;
    float3 colour = direct + kd * albedo * diffuseLight + env * reflectance * specOcc;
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
        float3 sheenAmbient = LookSheen.rgb * (0.2 + 0.8 * pow(1.0 - ndv, 3.0)) * diffuseLight * 0.5;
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
    return colour + albedo * Emissive * (LookGlow.rgb - 1.0);
}

float SurfaceAlpha(float alpha, float3 n, float3 v)
{
    if (LookSurface < 1 || LookSurface > 3) return alpha;
    float f = 0.04 + 0.96 * pow(1.0 - max(dot(n, v), 0.0), 5.0);
    float a = alpha + (1.0 - alpha) * f;
    return LookScatter.w > 0.0 ? lerp(a, max(a, 0.6), LookScatter.w) : a;
}

float3 DisplayValue(float3 c)
{
    return pow(clamp(c, 0.0, 0.98), 2.2);
}
