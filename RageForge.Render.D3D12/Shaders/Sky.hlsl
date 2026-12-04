/* RAGEFORGE - Physical Sky */

#include "Common.hlsli"

void Medium(float h, out float3 sr, out float3 sm, out float3 ext)
{
    h = max(h, 0.0);
    float dr = exp(-h / Rayleigh.w);
    float dm = exp(-h / Mie.w);
    float dz = saturate(h < Ozone.w ? OzoneShape.x * h + OzoneShape.y : OzoneShape.z * h + OzoneShape.w);
    sr = Rayleigh.rgb * dr;
    sm = Mie.rgb * dm;
    ext = sr + sm + MieExtra.rgb * dm + Ozone.rgb * dz;
}

float ExitTop(float r, float mu)
{
    float d = r * r * (mu * mu - 1.0) + Planet.y * Planet.y;
    return d < 0.0 ? 0.0 : max(-r * mu + sqrt(d), 0.0);
}

float GroundHit(float r, float mu)
{
    float d = r * r * (mu * mu - 1.0) + Planet.x * Planet.x;
    if (mu >= 0.0 || d < 0.0) return -1.0;
    float t = -r * mu - sqrt(d);
    return t > 0.0 ? t : -1.0;
}

float3 Transmittance(float r, float mu)
{
    if (GroundHit(r, mu) > 0.0) return 0.0;
    float u = 0.5 + 0.5 * sign(mu) * sqrt(abs(mu));
    float v = sqrt(saturate((r - Planet.x) / (Planet.y - Planet.x)));
    Texture2D<float4> lut = ResourceDescriptorHeap[Bindings1.w];
    return lut.SampleLevel(LinearClamp, float2(u, v), 0.0).rgb;
}

float3 MultiScatter(float r, float muS)
{
    Texture2D<float4> lut = ResourceDescriptorHeap[Bindings2.x];
    float v = saturate((r - Planet.x) / (Planet.y - Planet.x));
    return lut.SampleLevel(LinearClamp, float2(muS * 0.5 + 0.5, v), 0.0).rgb;
}

float RayleighPhase(float c)
{
    return 0.0596831 * (1.0 + c * c);
}

float MiePhase(float c, float g)
{
    float g2 = g * g;
    return 0.1193662 * (1.0 - g2) / (2.0 + g2) * (1.0 + c * c) / pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5);
}

float2 SkyViewUv(float3 d)
{
    float el = asin(clamp(d.y, -1.0, 1.0));
    float v = 0.5 + 0.5 * sign(el) * sqrt(abs(el) / 1.5707963);
    return float2(atan2(d.z, d.x) / 6.2831853 + 0.5, v);
}

[numthreads(8, 8, 1)]
void CSSkyView(uint3 id : SV_DispatchThreadID)
{
    uint width = Pass.y, height = Pass.z;
    if (id.x >= width || id.y >= height) return;
    float2 uv = (float2(id.xy) + 0.5) / float2(width, height);

    float phi = uv.x * 6.2831853 - 3.14159265;
    float e = uv.y * 2.0 - 1.0;
    float el = sign(e) * e * e * 1.5707963;
    float3 d = float3(cos(el) * cos(phi), sin(el), cos(el) * sin(phi));
    float r = Planet.z;
    float ground = GroundHit(r, d.y);
    float len = ground > 0.0 ? ground : ExitTop(r, d.y);
    float cs = dot(d, SunDirW.xyz);
    float cm = dot(d, MoonDirW.xyz);
    float g = MieExtra.w;
    float3 throughput = 1.0;
    float3 sum = 0.0;
    float previous = 0.0;
    const int Steps = 30;
    for (int i = 0; i < Steps; i++)
    {
        float f = (float(i) + 1.0) / float(Steps);
        float t = len * f * f;
        float ds = t - previous;
        float s = previous + 0.5 * ds;
        previous = t;
        float3 p = float3(0.0, r, 0.0) + d * s;
        float rs = length(p);
        float3 up = p / rs;
        float3 sr, sm, ext;
        Medium(rs - Planet.x, sr, sm, ext);
        float3 stepT = exp(-ext * ds);
        float3 integral = (1.0 - stepT) / max(ext, 1e-7);
        float ms = dot(up, SunDirW.xyz);
        float mm = dot(up, MoonDirW.xyz);
        float3 light = (sr * RayleighPhase(cs) + sm * MiePhase(cs, g)) * Transmittance(rs, ms) * SunDirW.w
            + (sr * RayleighPhase(cm) + sm * MiePhase(cm, g)) * Transmittance(rs, mm) * MoonDirW.w
            + (sr + sm) * (MultiScatter(rs, ms) * SunDirW.w + MultiScatter(rs, mm) * MoonDirW.w);
        sum += throughput * light * integral;
        throughput *= stepT;
    }
    if (ground > 0.0)
    {
        float3 p = float3(0.0, r, 0.0) + d * ground;
        float3 up = normalize(p);
        float ms = dot(up, SunDirW.xyz);
        float mm = dot(up, MoonDirW.xyz);
        float3 lit = Transmittance(Planet.x, ms) * max(ms, 0.0) * SunDirW.w + Transmittance(Planet.x, mm) * max(mm, 0.0) * MoonDirW.w;
        sum += throughput * lit * (Planet.w / 3.14159265);
    }
    RWTexture2D<float4> target = ResourceDescriptorHeap[Pass.x];
    target[id.xy] = float4(sum, 1.0);
}

FullscreenOut VSSky(uint id : SV_VertexID)
{
    return FullscreenTriangle(id, 0.0);
}

float SkyNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash13(float3(i, 1.0)), Hash13(float3(i + float2(1.0, 0.0), 1.0)), f.x),
        lerp(Hash13(float3(i + float2(0.0, 1.0), 1.0)), Hash13(float3(i + float2(1.0, 1.0), 1.0)), f.x), f.y);
}

float SkyClouds(float2 p)
{
    float v = 0.0;
    float w = 0.5;
    [unroll] for (int k = 0; k < 5; k++)
    {
        v += w * SkyNoise(p);
        p = p * 2.03 + float2(17.1, 9.2);
        w *= 0.5;
    }
    return v;
}

float4 PSSky(FullscreenOut i) : SV_Target
{
    float4 far = mul(InvViewProj, float4(i.Ndc, 1.0, 1.0));
    float3 d = normalize(far.xyz / far.w - EyePos.xyz);
    Texture2D<float4> view = ResourceDescriptorHeap[Bindings1.z];
    float3 sky = view.SampleLevel(LinearClamp, SkyViewUv(d), 0.0).rgb * SkyDraw.x;
    float3 transmit = Transmittance(Planet.z, d.y);
    float s = dot(d, SunDirW.xyz);
    float disc = smoothstep(0.999955, 0.999975, s);
    sky += transmit * disc * SkyDraw.x * 400.0 * SunDirW.w;
    float m = max(dot(d, MoonDirW.xyz), 0.0);
    sky += float3(0.75, 0.8, 0.9) * pow(m, 1400.0) * 6.0 * SkyDraw.y;
    float h = d.y;
    if (SkyDraw.z > 0.001 && h > 0.01)
    {
        float2 p = d.xz / h * 0.6 + float2(SkyDraw.w * 0.004, SkyDraw.w * 0.0015);
        float n = SkyClouds(p);
        float cover = saturate(SkyDraw.z);
        float density = smoothstep(1.0 - cover * 0.85, 1.15 - cover * 0.7, n) * smoothstep(0.01, 0.18, h);
        float3 horizon = view.SampleLevel(LinearClamp, SkyViewUv(normalize(float3(d.x, 0.02, d.z))), 0.0).rgb * SkyDraw.x;
        float3 sunLight = Transmittance(Planet.z, max(SunDirW.y, 0.0)) * SkyDraw.x * 0.06 * SunDirW.w;
        float3 cloud = dot(horizon, 0.333) * (0.9 + 0.3 * cover) + sunLight * (1.0 - 0.6 * cover);
        cloud = lerp(cloud, cloud * 0.55, smoothstep(0.6, 1.0, cover) * smoothstep(0.5, 0.9, n));
        sky = lerp(sky, cloud, density * (1.0 - 0.7 * SkyDraw.y));
    }
    if (h > 0.0)
    {
        float3 cell = floor(d * 900.0);
        float star = step(0.9985, Hash13(cell));
        sky += star * smoothstep(0.6, 1.0, SkyDraw.y) * smoothstep(0.05, 0.3, h) * (0.2 + 0.5 * Hash13(cell + 7.0));
    }
    return float4(sky, 1.0);
}

float4 PSGradientSky(FullscreenOut i) : SV_Target
{
    float4 far = mul(InvViewProj, float4(i.Ndc, 1.0, 1.0));
    float3 d = normalize(far.xyz / far.w - EyePos.xyz);
    float night = GradientZenith.w;
    float cover = saturate(GradientHorizon.w);
    float time = GradientSun.w;
    float3 horizon = GradientHorizon.rgb;
    float3 sunColour = GradientSunColour.rgb;
    float h = d.y;
    float3 sky = lerp(horizon, GradientZenith.rgb, pow(saturate(h), 0.45));
    if (h < 0.0) sky = lerp(horizon, horizon * 0.45, saturate(-h * 4.0));
    float3 sun = normalize(GradientSun.xyz);
    float s = max(dot(d, sun), 0.0);
    sky += sunColour * (pow(s, 900.0) * 24.0 + pow(s, 12.0) * 0.22 + pow(s, 3.0) * 0.08);
    float m = max(dot(d, -sun), 0.0);
    sky += float3(0.75, 0.8, 0.9) * pow(m, 1400.0) * 6.0 * night;
    if (cover > 0.001 && h > 0.01)
    {
        float2 p = d.xz / h * 0.6 + float2(time * 0.004, time * 0.0015);
        float n = SkyClouds(p);
        float density = smoothstep(1.0 - cover * 0.85, 1.15 - cover * 0.7, n) * smoothstep(0.01, 0.18, h);
        float lit = saturate(0.55 + 0.45 * dot(normalize(float3(sun.x, max(sun.y, 0.05), sun.z)), float3(0.0, 1.0, 0.0)));
        float3 base = lerp(horizon, dot(horizon, 0.333), 0.5);
        float3 cloud = base * (0.55 + 0.35 * cover) + sunColour * 0.35 * lit * (1.0 - 0.6 * cover);
        cloud = lerp(cloud, cloud * 0.55, smoothstep(0.6, 1.0, cover) * smoothstep(0.5, 0.9, n));
        sky = lerp(sky, cloud, density * (1.0 - 0.7 * night));
    }
    if (h > 0.0)
    {
        float3 cell = floor(d * 900.0);
        float star = step(0.9985, Hash13(cell));
        sky += star * smoothstep(0.6, 1.0, night) * smoothstep(0.05, 0.3, h) * (0.2 + 0.5 * Hash13(cell + 7.0));
    }
    return float4(sky, 1.0);
}
