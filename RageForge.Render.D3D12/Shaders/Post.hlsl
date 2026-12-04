/* RAGEFORGE - Post Processing */

#include "Common.hlsli"

[numthreads(8, 8, 1)]
void CSAccumulate(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= (uint)ScreenSize.x || id.y >= (uint)ScreenSize.y) return;
    Texture2D<float4> frame = ResourceDescriptorHeap[Pass.x];
    RWTexture2D<float4> history = ResourceDescriptorHeap[Pass.y];
    float weight = asfloat(Pass.z);
    float4 current = frame.Load(int3(id.xy, 0));
    history[id.xy] = weight >= 1.0 ? current : lerp(history[id.xy], current, weight);
}

[numthreads(8, 8, 1)]
void CSMips(uint3 id : SV_DispatchThreadID)
{
    uint width = Pass.z & 0xffff, height = Pass.z >> 16;
    if (id.x >= width || id.y >= height) return;
    Texture2D<float4> source = ResourceDescriptorHeap[Pass.x];
    RWTexture2D<unorm float4> target = ResourceDescriptorHeap[Pass.y];
    uint level = Pass.w;
    uint sw, sh, count;
    source.GetDimensions(level, sw, sh, count);
    int2 p = int2(id.xy) * 2;
    int2 lim = int2(sw, sh) - 1;
    float4 sum = source.Load(int3(min(p, lim), level)) + source.Load(int3(min(p + int2(1, 0), lim), level))
        + source.Load(int3(min(p + int2(0, 1), lim), level)) + source.Load(int3(min(p + int2(1, 1), lim), level));
    target[id.xy] = sum * 0.25;
}

FullscreenOut VSFullscreen(uint id : SV_VertexID)
{
    return FullscreenTriangle(id, 0.0);
}

float GamutCompress(float d, float lim, float thr, float pwr)
{
    if (d <= thr) return d;
    float s = (lim - thr) / pow(max(pow((1.0 - thr) / (lim - thr), -pwr) - 1.0, 1e-4), 1.0 / pwr);
    float nd = (d - thr) / max(s, 1e-4);
    return thr + s * nd / pow(1.0 + pow(max(nd, 0.0), pwr), 1.0 / pwr);
}

float3 Aces(float3 x)
{
    float3 c = max(x, 0.0);
    float3 ap1 = float3(
        0.59719 * c.r + 0.35458 * c.g + 0.04823 * c.b,
        0.07600 * c.r + 0.90834 * c.g + 0.01566 * c.b,
        0.02840 * c.r + 0.13383 * c.g + 0.83777 * c.b);
    float ach = max(ap1.r, max(ap1.g, ap1.b));
    if (ach > 1e-5)
    {
        float inv = 1.0 / ach;
        float dr = GamutCompress((ach - ap1.r) * inv, 1.147, 0.815, 1.2);
        float dg = GamutCompress((ach - ap1.g) * inv, 1.264, 0.803, 1.2);
        float db = GamutCompress((ach - ap1.b) * inv, 1.312, 0.880, 1.2);
        ap1 = float3(ach - dr * ach, ach - dg * ach, ach - db * ach);
    }
    float3 v = ap1 * 1.65;
    float3 a = v * (v + 0.0245786) - 0.000090537;
    float3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
    float3 o = a / b;
    float3 rgb = float3(
        1.60475 * o.r - 0.53108 * o.g - 0.07367 * o.b,
        -0.10208 * o.r + 1.10813 * o.g - 0.00605 * o.b,
        -0.00327 * o.r - 0.07276 * o.g + 1.07602 * o.b);
    return saturate(rgb);
}

float4 PSTonemap(FullscreenOut i) : SV_Target
{
    Texture2D<float4> scene = ResourceDescriptorHeap[Pass.x];
    float3 c = scene.Load(int3(i.Position.xy, 0)).rgb * asfloat(Pass.y);
    return float4(SrgbEncode(Aces(c)), 1.0);
}
