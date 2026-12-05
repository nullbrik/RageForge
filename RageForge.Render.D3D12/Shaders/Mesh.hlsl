/* RAGEFORGE - Mesh Passes */

#include "Common.hlsli"
#include "Lighting.hlsli"
#include "Wear.hlsli"

struct MeshOut
{
    float4 Position : SV_Position;
    float3 World : WORLD;
    float3 Normal : NORMAL;
    float2 Uv : TEXCOORD0;
    float2 Uv1 : TEXCOORD1;
    float4 Tint : COLOR0;
    float Alpha : ALPHA;
    float Cover : COVER;
    float3 Ramp : RAMP;
    float4 Raw : RAW;
};

struct MainTargets
{
    float4 Colour : SV_Target0;
    float Strand : SV_Target1;
};

struct DepthOut
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
};

Vertex FetchVertex(uint id)
{
    StructuredBuffer<Vertex> vertices = ResourceDescriptorHeap[VertexBuffer];
    return vertices[id];
}

MeshOut VSMain(uint id : SV_VertexID)
{
    Vertex v = FetchVertex(id);
    float4 packedNormal = UnpackSnorm4(v.Normal);
    float4 tint = UnpackUnorm4(v.Colour);
    float3 local = v.Position;
    float3 n = packedNormal.xyz;
    float cover = 1.0;
    float3 ramp = -1.0;
    float2 uv = v.Uv0;
    if (Shading == SHADING_STRAND)
    {
        float3 t = normalize(packedNormal.xyz);
        float3 toEye = EyeModel.xyz - local;
        float dist = max(length(toEye), 1e-6);
        float3 side = cross(t, toEye / dist);
        float sl = length(side);
        side = sl > 1e-5 ? side / sl : 0.0;
        float own = tint.a * 0.001 * max(StrandPiece.x, 1.0);
        float hw = min(max(own, dist * EyeModel.w), 0.005);
        cover = saturate(own / max(hw, 1e-9));
        local += side * hw * (v.Uv0.x * 2.0 - 1.0);
        if (v.Uv0.y < 0.0)
        {
            float packed = -v.Uv0.y - 1.0;
            float pz = floor(packed / 65536.0);
            float rest = packed - pz * 65536.0;
            float py = floor(rest / 256.0);
            ramp = float3((rest - py * 256.0) / 255.0, py / 255.0, pz / 254.0);
        }
        uv = float2(v.Uv0.x, 0.5);
    }
    MeshOut o;
    o.World = mul(ModelMatrix, float4(local, 1.0)).xyz;
    o.Normal = Mul3(ModelMatrix, n);
    o.Uv = uv;
    o.Uv1 = v.Uv1;
    o.Alpha = packedNormal.w;
    o.Tint = tint;
    o.Cover = cover;
    o.Ramp = ramp;
    o.Raw = HasFlag(DrawFlags, DRAW_WEAR) ? UnpackUnorm4(asuint(v.Extra)) : 0.0;
    o.Position = mul(ViewProj, float4(o.World, 1.0));
    return o;
}

DepthOut VSDepthOnly(uint id : SV_VertexID)
{
    Vertex v = FetchVertex(id);
    float4 packedNormal = UnpackSnorm4(v.Normal);
    float3 local = v.Position;
    bool shadow = Pass.x == 0;
    if (Shading == SHADING_STRAND)
    {
        float3 toward = shadow ? LightModel.xyz : ViewDirModel.xyz;
        float3 side = cross(normalize(packedNormal.xyz), toward);
        float sl = length(side);
        side = sl > 1e-5 ? side / sl : 0.0;
        local += side * (UnpackUnorm4(v.Colour).a * 0.001) * (v.Uv0.x * 2.0 - 1.0);
    }
    float4 world = mul(ModelMatrix, float4(local, 1.0));
    DepthOut o;
    o.Position = mul(shadow ? ShadowViewProj : OcclusionViewProj, world);
    o.Uv = v.Uv0;
    return o;
}

void PSDepthMasked(DepthOut i)
{
    if (SampleTex(AlbedoTex, i.Uv).a <= DrawAlphaRef) discard;
}

void PSPrepassMasked(MeshOut i)
{
    float4 base = SampleTex(AlbedoTex, i.Uv);
    if (base.a <= DrawAlphaRef) discard;
}

uint StrandMask(float cover, float2 pixel, float2 uv1)
{
    if (cover >= 0.999) return 0xF;
    float seed = floor(frac(sin(dot(uv1, float2(12.9898, 78.233))) * 43758.5453) * 64.0);
    float shift = 5.588238 * fmod(seed + float(Bindings2.w) + 37.0, 64.0);
    uint mask = 0;
    [unroll] for (uint s = 0; s < 4; s++)
    {
        float2 q = pixel + float2(shift + float(s) * 5.588, shift + float(s) * 9.123);
        if (cover >= InterleavedNoise(q)) mask |= 1u << s;
    }
    return mask;
}

float3 ViewModeColour(float3 colour, float4 base, float3 n, float rough)
{
    uint mode = Bindings2.y;
    if (mode == 1) return DisplayValue(base.rgb);
    if (mode == 2) return DisplayValue(n * 0.5 + 0.5);
    if (mode == 3)
    {
        float2 c = floor(gUv * 8.0);
        float k = fmod(abs(c.x + c.y), 2.0) < 0.5 ? 0.9 : 0.35;
        return DisplayValue(lerp(k, float3(frac(gUv), 1.0), 0.3));
    }
    if (mode == 4)
    {
        float3 g = Gap == 2 ? float3(0.95, 0.08, 0.05) : Gap == 1 ? float3(0.95, 0.75, 0.05) : float3(0.15, 0.75, 0.25);
        return DisplayValue(lerp(base.rgb, g, 0.6));
    }
    if (mode == 6) return DisplayValue(rough);
    return colour;
}

float4 ShadeSurface(MeshOut i, float4 pixel, out float outAlpha)
{
    gWorld = i.World;
    gUv = i.Uv;
    gUv1 = i.Uv1;
    gTint = i.Tint;
    gVertexAlpha = i.Alpha;
    gPixel = pixel;
    gDetailNormal = 0.0;
    gRamp = i.Ramp;
    bool strandMesh = Shading == SHADING_STRAND;
    bool skin = Shading == SHADING_SKIN;
    bool cornea = Shading == SHADING_CORNEA;
    bool metalRough = Shading == SHADING_METAL_ROUGH;
    bool hasAlbedo = HasFlag(DrawFlags, DRAW_ALBEDO);
    bool hasSpec = HasFlag(DrawFlags, DRAW_SPECULAR);
    float4 base = hasAlbedo ? SampleTex(AlbedoTex, i.Uv) : float4(0.62, 0.64, 0.68, 1.0);
    bool terrain = HasFlag(DrawFlags, DRAW_TERRAIN) && TerrainLayerCount > 0;
    if (terrain)
    {
        float4 w = lerp(i.Tint, SampleTex(TerrainMaskTex, i.Uv), i.Tint.a);
        float3 l0 = SampleTex(TerrainTex.x, i.Uv1).rgb;
        float3 l1 = TerrainLayerCount > 1 ? SampleTex(TerrainTex.y, i.Uv1).rgb : l0;
        float3 l2 = TerrainLayerCount > 2 ? SampleTex(TerrainTex.z, i.Uv1).rgb : l0;
        float3 l3 = TerrainLayerCount > 3 ? SampleTex(TerrainTex.w, i.Uv1).rgb : l2;
        base = float4(lerp(lerp(l0, l1, w.b), lerp(l2, l3, w.b), w.g), 1.0);
    }
    if (cornea && hasAlbedo && base.a > 0.05)
    {
        float3 cv = normalize(EyePos.xyz - i.World);
        float3 cn = normalize(i.Normal);
        float3 cp2 = cross(ddy(i.World), cn);
        float3 cp1 = cross(cn, ddx(i.World));
        float2 cu1 = ddx(i.Uv);
        float2 cu2 = ddy(i.Uv);
        float3 ct = cp2 * cu1.x + cp1 * cu2.x;
        float3 cb = cp2 * cu1.y + cp1 * cu2.y;
        float clen = max(dot(ct, ct), dot(cb, cb));
        if (clen > 1e-20)
        {
            float cinv = rsqrt(clen);
            float3 vt = float3(dot(cv, ct * cinv), dot(cv, cb * cinv), max(dot(cv, cn), 0.05));
            float eta = 0.7518797;
            float sin2 = eta * eta * max(1.0 - vt.z * vt.z, 0.0);
            float cosT = sqrt(max(1.0 - sin2, 0.05));
            float2 bend = -(eta * vt.xy) / cosT;
            float height = saturate((base.a - 0.05) * 1.05263);
            float4 iris = SampleTex(AlbedoTex, i.Uv + bend * (0.045 * height));
            base.rgb = lerp(base.rgb, iris.rgb, saturate(base.a * 2.0));
        }
    }
    if (cornea) base.a = 1.0;
    if (!terrain) base.rgb *= i.Tint.rgb;
    if (AlphaModeId == ALPHA_CUTOUT && base.a <= DrawAlphaRef) discard;
    if (AlphaModeId == ALPHA_COVERAGE && !strandMesh)
    {
        if (base.a <= 0.0) discard;
        base.a = saturate(base.a * 7.0) * i.Alpha;
    }
    if (AlphaModeId == ALPHA_BLEND)
    {
        if (base.a <= 0.0) discard;
        base.a *= i.Alpha;
    }
    float3 albedo = pow(max(base.rgb, 0.0), 2.2);
    if (HasFlag(DrawFlags, DRAW_WEAVE) && WeaveSettings.w > 0.5)
    {
        float wc = cos(WeaveSettings.y), ws = sin(WeaveSettings.y);
        float2 wp = i.Uv1 * WeaveSettings.x;
        float wg = SampleTex(WeaveTex, float2(wp.x * wc - wp.y * ws, wp.x * ws + wp.y * wc)).g;
        albedo *= lerp(1.0, WeaveGain(wg) / WeaveGain(WeaveSettings.z), base.a);
        base.a = 1.0;
    }
    if (HasFlag(DrawFlags, DRAW_SKIN_DETAIL))
    {
        Texture2D<float4> region = Tex2D(DetailRegionTex);
        float2 tiling = DetailSettings.zw;
        float2 p = i.Uv * tiling;
        float2 gx = ddx(p), gy = ddy(p);
        uint sw, sh;
        region.GetDimensions(sw, sh);
        int2 size = int2(sw, sh);
        float2 at = i.Uv * float2(size) - 0.5;
        int2 a0 = clamp(int2(floor(at)), 0, size - 1);
        int2 a1 = clamp(a0 + 1, 0, size - 1);
        float4 g = float4(region.Load(int3(a0, 0)).g, region.Load(int3(a1.x, a0.y, 0)).g, region.Load(int3(a0.x, a1.y, 0)).g, region.Load(int3(a1, 0)).g);
        int r0 = min(int(min(min(g.x, g.y), min(g.z, g.w)) * 255.0 + 0.5) >> 4, 15);
        int r1 = min(int(max(max(g.x, g.y), max(g.z, g.w)) * 255.0 + 0.5) >> 4, 15);
        float lod = clamp(log2(max(max(length(gx), length(gy)) * 256.0, 1e-6)), 0.0, 8.0);
        float hh = 0.5 * exp2(ceil(lod)) / 256.0;
        float2 f = clamp(frac(p), hh, 1.0 - hh);
        float2 q0 = (float2(float(r0 & 3), float(r0 >> 2)) + f) * 0.25;
        float2 q1 = (float2(float(r1 & 3), float(r1 >> 2)) + f) * 0.25;
        Texture2D<float4> detailNormal = Tex2D(DetailNormalTex);
        Texture2D<float4> detailControl = Tex2D(DetailControlTex);
        float2 nn = detailNormal.SampleLevel(LinearWrap, q0, lod).rg;
        float cc = detailControl.SampleLevel(LinearWrap, q0, lod).r;
        if (r1 != r0)
        {
            nn = 0.5 * (nn + detailNormal.SampleLevel(LinearWrap, q1, lod).rg);
            cc = 0.5 * (cc + detailControl.SampleLevel(LinearWrap, q1, lod).r);
        }
        float mask = region.Sample(AnisoWrap, i.Uv).r;
        gDetailNormal = DetailSettings.y * mask * (nn * 2.0 - 1.0);
        albedo *= saturate(1.0 + DetailSettings.x * mask * (cc * 2.0 - 1.0));
    }

    float3 v = normalize(EyePos.xyz - i.World);
    float3 n = normalize(i.Normal);
    float3 strand = n;
    if (strandMesh) n = normalize(v - strand * dot(strand, v));
    if (dot(n, v) < 0.0) n = -n;
    if (HasFlag(DrawFlags, DRAW_NORMAL)) n = Perturb(n, i.World - EyePos.xyz, i.Uv);

    WearLayers wear = (WearLayers)0;
    if (HasFlag(DrawFlags, DRAW_WEAR)) wear = PartWear(i.Uv, i.Raw, i.World, n);
    bool studioShade = skin || Studio() && !strandMesh;
    if (!studioShade) albedo = WearAlbedo(albedo, wear);

    float3 key = normalize(LightDir.xyz);
    float reach = strandMesh ? 3.0 : 1.0;
    float sun = ModelShadow(i.World, ddx(i.World) * reach, ddy(i.World) * reach);
    float shade = dot(n, key) > 0.0 || strandMesh ? sun : 1.0;
    float dKey = max(dot(n, key), 0.0) * shade;
    float dFill = max(dot(n, normalize(FillDir.xyz)), 0.0) * FillDir.w;
    float up = n.y * 0.5 + 0.5;
    float3 ambient = lerp(GroundAmbient.rgb, SkyAmbient.rgb, up);
    float3 h = normalize(key + v);
    float spec = pow(max(dot(n, h), 0.0), 48.0) * 0.22 * step(0.0, dKey);
    float rim = pow(1.0 - max(dot(n, v), 0.0), 3.0) * 0.12;
    float3 color = albedo * (ambient + LightColour.rgb * dKey + float3(0.55, 0.65, 0.8) * dFill) + LightColour.rgb * spec * shade + ambient * rim;
    float rough = 0.75;
    bool painted = HasFlag(DrawFlags, DRAW_PAINT) && PaintBase.x > 0.5 && i.Tint.a < 0.75;
    float paintWorn = 0.0;
    bool lookOn = HasFlag(Bindings2.z, FLAG_LOOK) && LookModel >= 0 && !skin && !strandMesh;
    bool partLit = studioShade && HasFlag(DrawFlags, DRAW_WEAR) && !painted && (LookSurface == 0 || LookSurface == 4) && LookLobes.x <= 0.0 && LookLobes.y <= 0.0 && LookScatter.x <= 0.0;
    if (studioShade)
    {
        float4 sp = (skin || cornea || metalRough) && hasSpec ? SampleTex(SpecularTex, i.Uv) : float4(0.0, 0.75, 1.0, 1.0);
        rough = clamp(sp.g, 0.04, 1.0);
        float metal = metalRough ? sp.b : 0.0;
        if (painted)
        {
            if (PaintColour.a > 0.5) albedo = PaintColour.rgb;
            metal = PaintBase.y;
            rough = clamp(PaintBase.z, 0.04, 1.0);
            paintWorn = HasFlag(DrawFlags, DRAW_WEAR) ? 0.0 : PaintWear(n);
            albedo = lerp(albedo, float3(0.16, 0.13, 0.10), paintWorn);
            rough = lerp(rough, 0.9, paintWorn);
            metal *= 1.0 - paintWorn;
        }
        bool partWear = HasFlag(DrawFlags, DRAW_WEAR);
        float ao = partWear ? wear.Occlusion : 1.0;
        if (partWear && !painted && i.Tint.a * 255.0 > 191.5)
        {
            float code = floor(i.Tint.a * 255.0 + 0.5) - 192.0;
            metal = floor(code / 16.0) / 3.0;
            rough = clamp((code - floor(code / 16.0) * 16.0) / 15.0, 0.04, 1.0);
            if (wear.Surface)
            {
                metal = wear.SurfaceMetal;
                rough = wear.SurfaceRough;
            }
        }
        bool partFinish = partWear && !painted;
        bool partLook = partFinish && lookOn;
        albedo = WearAlbedo(albedo, wear);
        rough = WearRough(rough, wear);
        metal = WearMetal(metal, wear);
        float3 nb = n;
        if (partFinish && wear.PartFlakes > 0.0)
        {
            float3 fp = i.World / (0.0006 + 0.02 * wear.PartFlakeSize);
            float seen = saturate(1.5 - max(length(ddx(fp)), length(ddy(fp))));
            float3 fc = floor(fp);
            float3 fq = frac(sin(float3(dot(fc, float3(127.1, 311.7, 74.7)), dot(fc, float3(269.5, 183.3, 246.1)), dot(fc, float3(113.5, 271.9, 124.6)))) * 43758.5453) - 0.5;
            float spread = wear.PartFlakes * 6.0;
            float3 bent = n + fq * (2.0 * spread * seen);
            nb = dot(bent, bent) > 1e-12 ? normalize(bent) : n;
            rough = clamp(sqrt(rough * rough + spread * spread * (1.0 - seen)), 0.04, 1.0);
        }
        float3 hv = normalize(key + v);
        float ndl = max(dot(n, key), 0.0);
        float ndv = max(dot(n, v), 0.0001);
        float ndh = max(dot(nb, hv), 0.0);
        float a2 = rough * rough * rough * rough;
        float dd = ndh * ndh * (a2 - 1.0) + 1.0;
        float distribution = a2 / (3.14159 * dd * dd);
        float3 envNormal = n;
        float aniso = partFinish ? clamp(max(wear.PartAniso, partLook ? LookScatter.z : 0.0), 0.0, 0.95) : 0.0;
        if (aniso > 0.0)
        {
            float3 at3 = LookTangent(nb);
            float3 ab3 = cross(nb, at3);
            float ar = rough * rough;
            float at = max(ar * (1.0 + aniso), 0.002);
            float ab = max(ar * (1.0 - aniso), 0.002);
            float th = dot(at3, hv) / at;
            float bh = dot(ab3, hv) / ab;
            float ad = th * th + bh * bh + ndh * ndh;
            distribution = 1.0 / (3.14159 * at * ab * ad * ad);
            float3 bentEnv = lerp(n, cross(cross(ab3, v), ab3), aniso);
            envNormal = dot(bentEnv, bentEnv) > 1e-12 ? normalize(bentEnv) : n;
        }
        float kk = (rough + 1.0) * (rough + 1.0) / 8.0;
        float geometry = (ndl / (ndl * (1.0 - kk) + kk)) * (ndv / (ndv * (1.0 - kk) + kk));
        float amax = max(albedo.r, max(albedo.g, albedo.b));
        float f0s = cornea ? 0.02504 : skin ? 0.04 * (hasSpec ? SpecularIntensity : 1.0) * saturate((amax - 0.0015176) / (0.0069954 - 0.0015176)) : partLook && LookLobes.z > 0.0 ? LookLobes.z : 0.04;
        float3 f0 = lerp(f0s, albedo, metal);
        float film = partFinish ? (wear.PartFilm > 0.0 ? wear.PartFilm : partLook ? LookCoat.z : 0.0) : 0.0;
        float filmIor = wear.PartFilm > 0.0 ? wear.PartFilmIor : LookCoat.w;
        if (film > 0.0)
            f0 = FilmInterference(ndv, film, max(filmIor, 1.05), lerp(1.0, 1.33, saturate(Misc.y)), f0);
        float3 fresnel = f0 + (1.0 - f0) * pow(1.0 - max(dot(hv, v), 0.0), 5.0);
        float3 specular = distribution * geometry * fresnel / max(4.0 * ndl * ndv, 0.001);
        float3 kd = (1.0 - fresnel) * (1.0 - metal);
        float3 direct = (kd * albedo / 3.14159 + specular) * LightColour.rgb * 3.0 * ndl * sun;
        float2 et = EnvLookup(ndv, rough);
        float eg = max(et.y, 0.001);
        float3 reflectance = (et.x * (1.0 - f0) + et.y * f0) * (1.0 + (1.0 / eg - 1.0) * f0);
        color = (direct + kd * albedo * SkyAround(n) + EnvironmentAround(reflect(-v, envNormal), rough) * (Studio() ? ModelAmbient : 1.0) * reflectance) * ao;
        bool partSheen = partFinish && wear.PartSheen > 0.0;
        bool lookSheen = !partSheen && partLook && LookSheen.w > 0.0;
        if (partSheen || lookSheen || SheenRoughness > 0.0)
        {
            float3 sheen = partSheen ? wear.PartSheen : lookSheen ? LookSheen.rgb : lerp(sqrt(max(albedo, 0.0)), SheenColour.rgb, SheenColour.w);
            float sr = clamp(partSheen ? 1.0 - 0.7 * wear.PartSheenFade : lookSheen ? LookSheen.w : SheenRoughness, 0.08, 1.0);
            float sndh = max(dot(n, hv), 0.0);
            float visible = 1.0 / (1.0 + CharlieLambda(ndl, sr) + CharlieLambda(ndv, sr));
            float3 sheenDirect = sheen * (CharlieDistribution(sr * sr, sndh) * visible / max(4.0 * ndl * ndv, 0.02)) * LightColour.rgb * 3.0 * ndl * sun;
            float3 sheenAmbient = sheen * (0.2 + 0.8 * pow(1.0 - ndv, 3.0)) * SkyAround(n) * 0.5;
            color = color * (1.0 - 0.25 * saturate(max(sheen.r, max(sheen.g, sheen.b)))) + (sheenDirect + sheenAmbient) * ao;
        }
        if (painted) color = PaintCoatColour(color, albedo, n, v, key, sun, paintWorn, WearCoat(PaintCoat.x, wear), wear.On ? wear.Base : 1.0, ao);
        else if (partFinish)
        {
            float partCoat = WearCoat(wear.PartCoat, wear);
            float partCoatRough = wear.PartCoatRough;
            bool lookClearCoat = LookModel == 1 || LookModel == 13 || LookModel == 14 || LookModel == 16 || LookModel == 17;
            if (partCoat <= 0.0 && partLook && lookClearCoat && LookCoat.x > 0.0)
            {
                partCoat = LookCoat.x;
                partCoatRough = LookCoat.y;
            }
            if (partCoat > 0.0) color = ClearCoatLayer(color, n, v, key, sun, partCoat, partCoatRough, ao);
        }
    }
    if (HasFlag(DrawFlags, DRAW_LAMPS) && PaintLampSettings.x > 0.5 && (AlphaModeId == ALPHA_OPAQUE || AlphaModeId == ALPHA_CUTOUT))
    {
        float paintCode = floor(i.Alpha * 127.0 + 0.5);
        if (paintCode >= 80.0 && paintCode < 96.0)
        {
            float3 lampRgb = PaintLamps[int(paintCode) - 80].rgb;
            float lampLevel = max(lampRgb.r, max(lampRgb.g, lampRgb.b));
            if (Emissive > 0.0) color += albedo * Emissive * (min(lampLevel, 1.5) - 1.0);
            else color += lampRgb;
        }
    }
    if (lookOn && !painted && !partLit)
    {
        color = SurfaceColour(albedo, n, v, key, sun);
        base.a = SurfaceAlpha(base.a, n, v);
    }
    color += albedo * Emissive;
    if (strandMesh) color = StrandLight(base.rgb, strand, v, key, LightColour.rgb * 3.0, sun);
    color = SceneFog(color, length(EyePos.xyz - i.World));
    color = ViewModeColour(color, base, n, rough);
    outAlpha = AlphaModeId == ALPHA_BLEND || AlphaModeId == ALPHA_COVERAGE && !strandMesh ? base.a : 1.0;
    return float4(color, outAlpha);
}

float4 PSForward(MeshOut i) : SV_Target
{
    float alpha;
    return ShadeSurface(i, i.Position, alpha);
}

MainTargets PSStrand(MeshOut i, out uint coverage : SV_Coverage)
{
    coverage = StrandMask(i.Cover, i.Position.xy, i.Uv1);
    if (coverage == 0) discard;
    float alpha;
    float4 c = ShadeSurface(i, i.Position, alpha);
    MainTargets o;
    o.Colour = float4(c.rgb, 1.0);
    o.Strand = 1.0;
    return o;
}

float4 PSOverdraw(MeshOut i) : SV_Target
{
    return float4(0.06, 0.03, 0.01, 1.0);
}

float4 VSWire(uint id : SV_VertexID) : SV_Position
{
    Vertex v = FetchVertex(id);
    return mul(ViewProj, mul(ModelMatrix, float4(v.Position, 1.0)));
}

float4 PSWire(float4 position : SV_Position) : SV_Target
{
    return WireColour;
}

float4 VSGrid(uint id : SV_VertexID) : SV_Position
{
    StructuredBuffer<float3> points = ResourceDescriptorHeap[Pass.y];
    return mul(ViewProj, float4(points[id], 1.0));
}

float4 PSGrid(float4 position : SV_Position) : SV_Target
{
    return float4(0.42, 0.42, 0.46, 1.0);
}
