/* RAGEFORGE - Vehicle Wear Layers */

#define WEAR_TILING 5.0
#define WEAR_ROWS 768.0
#define WEAR_PRIMER_ROWS 256
#define WEAR_PARAM_ROWS 512

#define WP_AMOUNT 0
#define WP_SCALE 1
#define WP_BIAS 4
#define WP_GAMMA 7
#define WP_START 10
#define WP_WIDTH 13
#define WP_PRIMER_SCALE 16
#define WP_PRIMER_BIAS 19
#define WP_PRIMER_GAMMA 22
#define WP_PRIMER_CROSS 25
#define WP_PRIMER_START 26
#define WP_PRIMER_WIDTH 27
#define WP_PRIMER_ON_MASK 28
#define WP_PRIMER_GRADIENT_START 29
#define WP_PRIMER_GRADIENT_WIDTH 30
#define WP_D4_SCALE 31
#define WP_D4_START 32
#define WP_D4_WIDTH 33
#define WP_W2_START 34
#define WP_W2_WIDTH 38
#define WP_W2_DIVISOR 42
#define WP_EDGE_INTENSITY 46
#define WP_EDGE_START 47
#define WP_EDGE_END 48
#define WP_COAT_LOSS 49
#define WP_TINT 50
#define WP_TINT_ROW 53
#define WP_WEAR_METAL 54
#define WP_PRIMER_SURFACE 55
#define WP_TONE 59
#define WP_OWN_ROW 65
#define WP_DUST 66
#define WP_PART_COAT 82
#define WP_PART_COAT_ROUGH 83
#define WP_PART_FLAKES 84
#define WP_PART_FLAKE_SIZE 85
#define WP_PART_ANISO 87
#define WP_PART_SHEEN 88
#define WP_PART_SHEEN_FADE 89
#define WP_PART_FILM_IOR 91
#define WP_PART_FILM 92
#define WP_PART_SURFACE 93

struct WearLayers
{
    bool On;
    float Base;
    float First;
    float Primer;
    float PaletteWeight;
    float3 FirstColour;
    float FirstRough;
    float FirstMetal;
    float3 PrimerColour;
    float PrimerRough;
    float PrimerMetal;
    float CoatLoss;
    bool Tone;
    float ToneGreen;
    float3 ToneAmount;
    float DustRough;
    float DustCoat;
    float DustSign;
    float PartCoat;
    float PartCoatRough;
    float PartFlakes;
    float PartFlakeSize;
    float PartAniso;
    float PartSheen;
    float PartSheenFade;
    float PartFilm;
    float PartFilmIor;
    float Occlusion;
    bool Surface;
    float SurfaceMetal;
    float SurfaceRough;
};

float WearParam(int id, int column)
{
    return Tex2D(WearTableTex).Load(int3(column, WEAR_PARAM_ROWS + id, 0)).r;
}

float4 WearRow(float u, float row)
{
    float4 c = Tex2D(WearTableTex).SampleLevel(LinearClamp, float2(u, (row + 0.5) / WEAR_ROWS), 0.0);
    return float4(pow(max(c.rgb, 0.0), 2.2), c.a);
}

float WearGamma(float l, float g)
{
    return pow(l, 100.0 / max(0.001, 100.0 * g * g));
}

float WearW2Term(float x, float st, float wd, float dv)
{
    float y = x - st;
    if (y <= 0.0) return 0.0;
    if (wd <= 0.0 || dv <= 0.0) return 1.0;
    return saturate(y / (wd * dv));
}

float WearLevelSum(float3 m, float3 col, int id)
{
    float s = 0.0;
    [unroll] for (int c = 0; c < 3; c++)
        s += WearGamma(saturate(col[c] * (m[c] * WearParam(id, WP_SCALE + c) + WearParam(id, WP_BIAS + c))), WearParam(id, WP_GAMMA + c));
    return s;
}

float WearEdge(float x, int id)
{
    float es = WearParam(id, WP_EDGE_START);
    float d = WearParam(id, WP_EDGE_END) - es;
    if (d <= 0.0) return x > es ? 1.0 : 0.0;
    return saturate((x - es) / d);
}

uint WearByte(int id, int column)
{
    return uint(WearParam(id, column) * 255.0 + 0.5);
}

float WearThreshold(float a)
{
    float c = 0.45 * a * a;
    if (c < 0.05) return lerp(1.01, 0.98, c / 0.05);
    if (c < 0.1) return lerp(0.98, 0.81, (c - 0.05) / 0.05);
    if (c < 0.2) return lerp(0.81, 0.58, (c - 0.1) / 0.1);
    if (c < 0.3) return lerp(0.58, 0.43, (c - 0.2) / 0.1);
    if (c < 0.4) return lerp(0.43, 0.32, (c - 0.3) / 0.1);
    return lerp(0.32, 0.27, min((c - 0.4) / 0.1, 1.0));
}

float3 WearRgbToHsv(float3 c)
{
    float mx = max(c.r, max(c.g, c.b));
    float mn = min(c.r, min(c.g, c.b));
    float d = mx - mn;
    float h = 0.0;
    if (d > 0.0)
    {
        if (mx == c.r) h = (c.g - c.b) / d;
        else if (mx == c.g) h = 2.0 + (c.b - c.r) / d;
        else h = 4.0 + (c.r - c.g) / d;
        h = frac(h / 6.0 + 1.0);
    }
    return float3(h, d / (mx + 1.0e-10), mx);
}

float3 WearHsvToRgb(float3 c)
{
    float3 k = saturate(abs(frac(c.x + float3(1.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
    return c.z * lerp(1.0, k, c.y);
}

WearLayers PartWear(float2 uv, float4 raw, float3 world, inout float3 n)
{
    WearLayers o = (WearLayers)0;
    o.Base = 1.0;
    float2 wearUv = uv * WEAR_TILING;
    float2 wearDx = ddx(wearUv);
    float2 wearDy = ddy(wearUv);
    float2 uvDx = ddx(uv);
    float2 uvDy = ddy(uv);
    float3 dp1 = ddx(world);
    float3 dp2 = ddy(world);
    bool hasMask = HasFlag(DrawFlags, DRAW_WEAR_MASK);
    bool hasDetail = HasFlag(DrawFlags, DRAW_WEAR_DETAIL);
    bool fromParts = WearSettings.x < 0.0;
    int id = int(floor(raw.a * 255.0 + 0.5));
    o.PartCoat = WearParam(id, WP_PART_COAT);
    o.PartCoatRough = WearParam(id, WP_PART_COAT_ROUGH);
    o.PartFlakes = WearParam(id, WP_PART_FLAKES) * 0.25;
    o.PartFlakeSize = WearParam(id, WP_PART_FLAKE_SIZE) * 0.25;
    o.PartAniso = WearParam(id, WP_PART_ANISO);
    o.PartSheen = WearParam(id, WP_PART_SHEEN);
    o.PartSheenFade = WearParam(id, WP_PART_SHEEN_FADE);
    o.PartFilmIor = WearParam(id, WP_PART_FILM_IOR) * 4.0;
    o.PartFilm = WearParam(id, WP_PART_FILM);
    o.Occlusion = 1.0;
    float2 matBlend = 0.5;
    if (HasFlag(DrawFlags, DRAW_WEAR_MATERIAL))
    {
        float3 mm = Tex2D(WearMaterialTex).SampleGrad(AnisoWrap, uv, uvDx, uvDy).rgb;
        matBlend = mm.rg;
        o.Occlusion = mm.b;
        o.Surface = true;
        o.SurfaceMetal = saturate(lerp(WearParam(id, WP_PART_SURFACE), WearParam(id, WP_PART_SURFACE + 1), matBlend.x));
        o.SurfaceRough = clamp(lerp(WearParam(id, WP_PART_SURFACE + 2), WearParam(id, WP_PART_SURFACE + 3), matBlend.y), 0.04, 1.0);
    }
    float amount = WearSettings.x;
    if (amount < 0.0) amount = WearParam(id, WP_AMOUNT);
    if (amount <= 0.0) return o;
    o.On = true;
    float u = 0.5;
    float k = 0.0;
    float4 dt = 0.0;
    if (hasDetail)
    {
        dt = Tex2D(WearDetailTex).SampleGrad(AnisoWrap, uv, uvDx, uvDy);
        u = clamp(dt.r, 0.004, 0.996);
        k = saturate(dt.b * amount * 2.0);
    }
    float w2 = 1.0;
    float3 tint = 0.0;
    float w3 = 0.0;
    float3 primerColour = 0.2;
    float primerRough = 0.6;
    float primerMetal = 0.0;
    float3 dustGain = 0.0;
    if (hasMask)
    {
        float3 m = Tex2D(WearMaskTex).SampleGrad(AnisoWrap, wearUv, wearDx, wearDy).rgb;
        float3 pm = Tex2D(WearPrimerTex).SampleGrad(AnisoWrap, wearUv, wearDx, wearDy).rgb;
        if (fromParts)
        {
            float s = 0.0;
            float3 ml = 0.0;
            [unroll] for (int c = 0; c < 3; c++)
            {
                float sc = WearParam(id, WP_SCALE + c);
                float st = WearParam(id, WP_START + c);
                float wd = max(WearParam(id, WP_WIDTH + c), 1.0 / 255.0);
                float bi = WearParam(id, WP_BIAS + c);
                float lv = WearGamma(saturate(raw[c] * (m[c] * sc + bi)), WearParam(id, WP_GAMMA + c));
                ml[c] = lv;
                s += saturate((lv - st) / wd);
            }
            float d4 = WearParam(id, WP_D4_SCALE) * dt.b;
            float d4w = max(WearParam(id, WP_D4_WIDTH), 1.0 / 255.0);
            s += saturate((d4 - WearParam(id, WP_D4_START)) / d4w);
            k = saturate(s);
            float w2s = 0.0;
            [unroll] for (int c2 = 0; c2 < 3; c2++)
                w2s += WearW2Term(ml[c2], WearParam(id, WP_W2_START + c2), WearParam(id, WP_W2_WIDTH + c2), WearParam(id, WP_W2_DIVISOR + c2));
            float w2d = WearW2Term(d4, WearParam(id, WP_W2_START + 3), WearParam(id, WP_W2_WIDTH + 3), WearParam(id, WP_W2_DIVISOR + 3));
            w2 = WearParam(id, WP_TINT_ROW) > 0.5 ? max(saturate(w2s), w2d) : 0.0;
            float ei = WearParam(id, WP_EDGE_INTENSITY);
            float3 st0 = cross(dp2, n) * uvDx.x + cross(n, dp1) * uvDy.x;
            float3 sb0 = cross(dp2, n) * uvDx.y + cross(n, dp1) * uvDy.y;
            float3 sto = st0 - n * dot(n, st0);
            if (ei > 0.0 && ml.x + ml.y + ml.z > 0.0 && dot(sto, sto) > 1e-20)
            {
                float fl = max(length(wearDx), length(wearDy));
                float3 mx = Tex2D(WearMaskTex).SampleGrad(AnisoWrap, wearUv + float2(fl, 0.0), wearDx, wearDy).rgb;
                float3 my = Tex2D(WearMaskTex).SampleGrad(AnisoWrap, wearUv + float2(0.0, fl), wearDx, wearDy).rgb;
                float e0 = WearEdge(saturate(ml.x + ml.y + ml.z), id);
                float ex = WearEdge(saturate(WearLevelSum(mx, raw.rgb, id)), id);
                float ey = WearEdge(saturate(WearLevelSum(my, raw.rgb, id)), id);
                float2 g = 0.01 * float2(ex - e0, ey - e0) / (fl + 1.0e-4) * ei;
                float3 et = normalize(sto);
                float3 eb = cross(n, et);
                if (dot(eb, sb0) < 0.0) eb = -eb;
                n = normalize(n + et * g.x + eb * g.y);
            }
            tint = pow(float3(WearParam(id, WP_TINT), WearParam(id, WP_TINT + 1), WearParam(id, WP_TINT + 2)), 2.2);
            float3 t = WearParam(id, WP_PRIMER_ON_MASK) > 0.5 ? m : pm;
            float cross = WearParam(id, WP_PRIMER_CROSS);
            float3 pl = float3(saturate(raw.r - (raw.g + raw.b) * cross), raw.g, raw.b);
            float3 lv3 = 0.0;
            [unroll] for (int c3 = 0; c3 < 3; c3++)
                lv3[c3] = WearGamma(saturate(pl[c3] * (WearParam(id, WP_PRIMER_SCALE + c3) * t[c3] + WearParam(id, WP_PRIMER_BIAS + c3))), WearParam(id, WP_PRIMER_GAMMA + c3));
            float levels = lv3.x + lv3.y + lv3.z;
            float primerAmount = saturate(-WearSettings.x - 1.0);
            float pb = saturate(levels * primerAmount);
            float ps = WearParam(id, WP_PRIMER_START);
            float pw = max(WearParam(id, WP_PRIMER_WIDTH), 1.0 / 255.0);
            w3 = primerAmount > 0.0 ? (1.0 - k) * saturate((pb - ps) / pw) : 0.0;
            float gs = WearParam(id, WP_PRIMER_GRADIENT_START);
            float gw = max(WearParam(id, WP_PRIMER_GRADIENT_WIDTH), 1.0 / 255.0);
            float pu = clamp((saturate(levels) - gs) / gw, 0.004, 0.996);
            primerColour = WearRow(pu, WEAR_PRIMER_ROWS + id).rgb;
            primerMetal = lerp(WearParam(id, WP_PRIMER_SURFACE), WearParam(id, WP_PRIMER_SURFACE + 1), matBlend.x);
            primerRough = lerp(WearParam(id, WP_PRIMER_SURFACE + 2), WearParam(id, WP_PRIMER_SURFACE + 3), matBlend.y);
            o.CoatLoss = (k + w3) * 10.0 * WearParam(id, WP_COAT_LOSS);
            if (HasFlag(DrawFlags, DRAW_WEAR_DUST))
            {
                float til = WearParam(id, WP_DUST) * 50.0;
                float dk = til / WEAR_TILING;
                float3 dm = Tex2D(WearDustTex).SampleGrad(AnisoWrap, uv * til, wearDx * dk, wearDy * dk).rgb;
                float dr = dm.r * WearParam(id, WP_DUST + 1);
                float db = dm.b * WearParam(id, WP_DUST + 2);
                float dg = saturate((WearParam(id, WP_DUST + 5) * raw.g + WearParam(id, WP_DUST + 6)) * dm.g);
                uint lo = WearByte(id, WP_DUST + 14);
                uint hi = WearByte(id, WP_DUST + 15);
                o.DustCoat = saturate(float(lo & 1u) * dr + float((lo >> 3u) & 1u) * db + dg) * 10.0 * WearParam(id, WP_DUST + 10);
                o.DustRough = saturate(float((lo >> 2u) & 1u) * dr + float((lo >> 5u) & 1u) * db + float((hi >> 2u) & 1u) * dg);
                dustGain = float3(WearParam(id, WP_DUST + 7), WearParam(id, WP_DUST + 8), WearParam(id, WP_DUST + 9));
                float ga = (WearParam(id, WP_DUST + 3) * raw.g + WearParam(id, WP_DUST + 4)) * dm.g;
                o.DustSign = clamp((2.0 * WearParam(id, WP_DUST + 11) - 1.0) * dr + ga + (2.0 * WearParam(id, WP_DUST + 13) - 1.0) * db, -1.0, 1.0);
            }
            o.Tone = hasDetail;
        }
        else
        {
            float threshold = WearThreshold(amount);
            k = smoothstep(threshold, threshold + 0.08, m.g);
        }
    }
    float4 w1 = WearRow(u, id);
    o.First = k;
    o.Primer = w3;
    o.Base = 1.0 - k - w3;
    o.FirstColour = lerp(tint, w1.rgb, w2);
    o.FirstRough = w1.a;
    o.FirstMetal = WearParam(id, WP_WEAR_METAL);
    o.PrimerColour = primerColour;
    o.PrimerRough = primerRough;
    o.PrimerMetal = primerMetal;
    float layered = dot(dustGain, float3(o.Base, w3, k));
    o.DustRough *= layered;
    o.DustCoat *= o.Base * dustGain.x;
    o.DustSign *= layered;
    if (o.Tone)
    {
        float3 a0 = float3(WearParam(id, WP_TONE), WearParam(id, WP_TONE + 1), WearParam(id, WP_TONE + 2));
        float3 a2 = float3(WearParam(id, WP_TONE + 3), WearParam(id, WP_TONE + 4), WearParam(id, WP_TONE + 5));
        o.ToneAmount = a2 * k + a0 * (w3 + o.Base);
        o.PaletteWeight = saturate(k * w2 + w3 + o.Base * WearParam(id, WP_OWN_ROW));
        o.ToneGreen = dt.g;
    }
    return o;
}

float3 WearAlbedo(float3 albedo, WearLayers w)
{
    if (!w.On) return albedo;
    float3 a = albedo * w.Base + w.FirstColour * w.First + w.PrimerColour * w.Primer;
    if (w.Tone)
    {
        float gr = (1.0 - w.PaletteWeight) * 2.0 * (w.ToneGreen - 0.5);
        float3 hsv = WearRgbToHsv(max(a, 0.0));
        if (gr < 0.0)
        {
            float f = 1.0 + gr * w.ToneAmount.y;
            hsv.z *= f;
            hsv.y = 1.0 - f * (1.0 - hsv.y);
        }
        else if (gr > 0.0)
        {
            float f = 1.0 - gr * w.ToneAmount.z;
            hsv.z = 1.0 - (1.0 - hsv.z) * f;
            hsv.y *= f;
        }
        if (w.DustSign != 0.0)
        {
            float q = w.DustSign * w.ToneAmount.x;
            hsv.z = 1.0 - (1.0 - q) * (1.0 - hsv.z);
            hsv.y *= 1.0 - q;
        }
        a = WearHsvToRgb(saturate(hsv));
    }
    return a;
}

float WearRough(float rough, WearLayers w)
{
    if (!w.On) return rough;
    rough = clamp(rough * w.Base + w.FirstRough * w.First + w.PrimerRough * w.Primer, 0.04, 1.0);
    return clamp(rough + w.DustRough, 0.04, 1.0);
}

float WearCoat(float coat, WearLayers w)
{
    if (!w.On) return coat;
    return saturate(max(coat - w.CoatLoss, 0.0) - w.DustCoat);
}

float WearMetal(float metal, WearLayers w)
{
    return w.On ? metal * w.Base + w.FirstMetal * w.First + w.PrimerMetal * w.Primer : metal;
}
