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

[numthreads(8, 8, 1)]
void CSHairBlur(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= (uint)ScreenSize.x || id.y >= (uint)ScreenSize.y) return;
    Texture2D<float4> source = ResourceDescriptorHeap[Pass.x];
    Texture2D<float> mask = ResourceDescriptorHeap[Pass.y];
    Texture2DMS<float> depthMs = ResourceDescriptorHeap[Pass.z];
    RWTexture2D<float4> target = ResourceDescriptorHeap[Pass.w];
    int2 c = int2(id.xy);
    int2 hi = int2(ScreenSize.xy) - 1;
    float4 centre = source.Load(int3(c, 0));
    int best = 3;
    float depth = 0.0;
    [unroll] for (int y = -1; y <= 1; y++)
    {
        [unroll] for (int x = -1; x <= 1; x++)
        {
            int d = abs(x) + abs(y);
            if (d < best)
            {
                int2 p = clamp(c + int2(x, y), 0, hi);
                if (mask.Load(int3(p, 0)) >= 0.5)
                {
                    best = d;
                    depth = depthMs.Load(p, 0);
                }
            }
        }
    }
    if (best > 2)
    {
        target[c] = centre;
        return;
    }
    float z = HairBlur.x / max(depth, 1e-9);
    float s = lerp(HairBlur.y, HairBlur.z, saturate(0.0002 * HairBlur.w / max(z, 1e-6)));
    float k = 1.0 / max(s * s, 1e-6);
    float we = exp(-0.5 * k);
    float wc = exp(-k);
    float3 sum = centre.rgb;
    [unroll] for (int y2 = -1; y2 <= 1; y2++)
    {
        [unroll] for (int x2 = -1; x2 <= 1; x2++)
        {
            if (x2 == 0 && y2 == 0) continue;
            sum += source.Load(int3(clamp(c + int2(x2, y2), 0, hi), 0)).rgb * (x2 != 0 && y2 != 0 ? wc : we);
        }
    }
    target[c] = float4(sum / (1.0 + 4.0 * we + 4.0 * wc), centre.a);
}

#define LUM_BINS 128
#define LUM_MIN -14.0
#define LUM_RANGE 22.0

groupshared uint gBins[LUM_BINS];

[numthreads(16, 16, 1)]
void CSLumHistogram(uint3 id : SV_DispatchThreadID, uint index : SV_GroupIndex)
{
    if (index < LUM_BINS) gBins[index] = 0;
    GroupMemoryBarrierWithGroupSync();
    uint2 p = id.xy * 2;
    if (p.x < (uint)ScreenSize.x && p.y < (uint)ScreenSize.y)
    {
        Texture2D<float4> scene = ResourceDescriptorHeap[Pass.x];
        float lum = dot(scene.Load(int3(p, 0)).rgb, float3(0.299, 0.587, 0.114));
        float t = saturate((log2(max(lum, 1e-6)) - LUM_MIN) / LUM_RANGE);
        InterlockedAdd(gBins[min(uint(t * LUM_BINS), LUM_BINS - 1)], 1);
    }
    GroupMemoryBarrierWithGroupSync();
    if (index < LUM_BINS && gBins[index] > 0)
    {
        RWByteAddressBuffer bins = ResourceDescriptorHeap[Pass.y];
        bins.InterlockedAdd(index * 4, gBins[index]);
    }
}

groupshared float gSum[LUM_BINS];
groupshared float gCount[LUM_BINS];

[numthreads(LUM_BINS, 1, 1)]
void CSLumAdapt(uint index : SV_GroupIndex)
{
    RWByteAddressBuffer bins = ResourceDescriptorHeap[Pass.y];
    uint count = bins.Load(index * 4);
    float centre = LUM_MIN + (index + 0.5) * (LUM_RANGE / LUM_BINS);
    gSum[index] = count * exp2(centre);
    gCount[index] = count;
    bins.Store(index * 4, 0);
    GroupMemoryBarrierWithGroupSync();
    [unroll] for (uint stride = LUM_BINS / 2; stride > 0; stride >>= 1)
    {
        if (index < stride)
        {
            gSum[index] += gSum[index + stride];
            gCount[index] += gCount[index + stride];
        }
        GroupMemoryBarrierWithGroupSync();
    }
    if (index == 0)
    {
        RWByteAddressBuffer adapted = ResourceDescriptorHeap[Pass.z];
        float target = gCount[0] > 0.0 ? gSum[0] / gCount[0] : 0.0;
        float previous = max(asfloat(adapted.Load(0)), 0.0);
        float blend = ExposureParams.x;
        adapted.Store(0, asuint(previous + (target - previous) * blend));
    }
}

float AdaptedLuminance(uint buffer)
{
    ByteAddressBuffer adapted = ResourceDescriptorHeap[buffer];
    return asfloat(adapted.Load(0));
}

[numthreads(8, 8, 1)]
void CSBloomPrefilter(uint3 id : SV_DispatchThreadID)
{
    RWTexture2D<float4> target = ResourceDescriptorHeap[Pass.y];
    uint w, h;
    target.GetDimensions(w, h);
    if (id.x >= w || id.y >= h) return;
    Texture2D<float4> scene = ResourceDescriptorHeap[Pass.x];
    int2 size = int2(ScreenSize.xy);
    float lum = max(AdaptedLuminance(Pass.z), 0.75);
    float3 c = 0.0;
    [unroll] for (int k = 0; k < 4; k++)
    {
        int2 at = clamp(int2(id.xy) * 8 + int2(2 + (k & 1) * 4, 1 + (k >> 1) * 4), 0, size - 1);
        float3 s = max(scene.Load(int3(at, 0)).rgb - ExposureParams.w, 0.0);
        s *= 0.72 / (lum + 0.001);
        s *= 1.0 + s / 1.5;
        s /= 1.0 + s;
        c += s * 0.25;
    }
    target[id.xy] = float4(c, 1.0);
}

[numthreads(8, 8, 1)]
void CSBloomDown(uint3 id : SV_DispatchThreadID)
{
    RWTexture2D<float4> target = ResourceDescriptorHeap[Pass.y];
    uint w, h;
    target.GetDimensions(w, h);
    if (id.x >= w || id.y >= h) return;
    Texture2D<float4> source = ResourceDescriptorHeap[Pass.x];
    uint sw, sh;
    source.GetDimensions(sw, sh);
    float2 texel = 1.0 / float2(sw, sh);
    float2 uv = (float2(id.xy) + 0.5) / float2(w, h);
    float3 a = source.SampleLevel(LinearClamp, uv + texel * float2(-1, -1), 0).rgb;
    float3 b = source.SampleLevel(LinearClamp, uv + texel * float2(1, -1), 0).rgb;
    float3 c = source.SampleLevel(LinearClamp, uv + texel * float2(-1, 1), 0).rgb;
    float3 d = source.SampleLevel(LinearClamp, uv + texel * float2(1, 1), 0).rgb;
    float3 e = source.SampleLevel(LinearClamp, uv, 0).rgb;
    target[id.xy] = float4((a + b + c + d) * 0.125 + e * 0.5, 1.0);
}

[numthreads(8, 8, 1)]
void CSBloomUp(uint3 id : SV_DispatchThreadID)
{
    RWTexture2D<float4> target = ResourceDescriptorHeap[Pass.y];
    uint w, h;
    target.GetDimensions(w, h);
    if (id.x >= w || id.y >= h) return;
    Texture2D<float4> source = ResourceDescriptorHeap[Pass.x];
    uint sw, sh;
    source.GetDimensions(sw, sh);
    float2 texel = 1.0 / float2(sw, sh);
    float2 uv = (float2(id.xy) + 0.5) / float2(w, h);
    float3 sum = source.SampleLevel(LinearClamp, uv, 0).rgb * 4.0;
    sum += (source.SampleLevel(LinearClamp, uv + texel * float2(1, 0), 0).rgb + source.SampleLevel(LinearClamp, uv - texel * float2(1, 0), 0).rgb
        + source.SampleLevel(LinearClamp, uv + texel * float2(0, 1), 0).rgb + source.SampleLevel(LinearClamp, uv - texel * float2(0, 1), 0).rgb) * 2.0;
    sum += source.SampleLevel(LinearClamp, uv + texel, 0).rgb + source.SampleLevel(LinearClamp, uv - texel, 0).rgb
        + source.SampleLevel(LinearClamp, uv + texel * float2(1, -1), 0).rgb + source.SampleLevel(LinearClamp, uv + texel * float2(-1, 1), 0).rgb;
    float weight = asfloat(Pass.z);
    target[id.xy] = float4(target[id.xy].rgb + sum / 16.0 * weight, 1.0);
}

float4 PSExposure(FullscreenOut i) : SV_Target
{
    Texture2D<float4> scene = ResourceDescriptorHeap[Pass.x];
    Texture2D<float4> bloom = ResourceDescriptorHeap[Pass.y];
    float3 c = scene.Load(int3(i.Position.xy, 0)).rgb;
    float lum = min(max(AdaptedLuminance(Pass.z), 0.2), 10.0);
    float3 glow = bloom.SampleLevel(LinearClamp, i.Position.xy / ScreenSize.xy, 0).rgb * ExposureParams.z;
    c *= 0.72 / (lum + 0.001);
    c *= 1.0 + c / 1.5;
    c /= 1.0 + c;
    c += 0.6 * glow;
    if (Pass.w != 0) c = SrgbEncode(max(c, 0.0));
    c += (InterleavedNoise(i.Position.xy) - 0.5) / 255.0;
    return float4(c, 1.0);
}

static const float2 OverlayCorners[6] = { float2(0, 0), float2(1, 0), float2(0, 1), float2(0, 1), float2(1, 0), float2(1, 1) };

float4 VSOverlay(uint id : SV_VertexID) : SV_Position
{
    float2 origin = float2(Pass.y & 0xffff, Pass.y >> 16);
    float2 size = float2(Pass.z & 0xffff, Pass.z >> 16);
    float2 screen = float2(Pass.w & 0xffff, Pass.w >> 16);
    float2 p = (origin + OverlayCorners[id] * size) / screen;
    return float4(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 0.0, 1.0);
}

float4 PSOverlay(float4 position : SV_Position) : SV_Target
{
    Texture2D<float4> layer = ResourceDescriptorHeap[Pass.x];
    int2 origin = int2(Pass.y & 0xffff, Pass.y >> 16);
    return layer.Load(int3(int2(position.xy) - origin, 0));
}
