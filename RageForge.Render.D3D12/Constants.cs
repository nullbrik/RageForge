/* RAGEFORGE - Shader Constants */

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RageForge.Render.D3D12;

[InlineArray(9)]
public struct ShArray
{
    private Vector4 _element;
}

[StructLayout(LayoutKind.Sequential)]
public struct UInt4(uint x, uint y, uint z, uint w)
{
    public uint X = x, Y = y, Z = z, W = w;
}

[Flags]
public enum FrameFlags : uint
{
    None = 0,
    Studio = 1,
    SkyLight = 2,
    HairTables = 4,
    Look = 8,
    Occlusion = 16,
    Shadows = 32,
    GradientSky = 64,
}

[Flags]
public enum DrawFlags : uint
{
    None = 0,
    Albedo = 1,
    Normal = 2,
    Specular = 4,
    SkinDetail = 8,
    Weave = 16,
    Decal = 32,
    Paint = 64,
    Terrain = 128,
    Lamps = 256,
    Wear = 512,
    WearMask = 1024,
    WearDetail = 2048,
    WearDust = 4096,
    WearMaterial = 8192,
}

[StructLayout(LayoutKind.Sequential)]
public struct FrameConstants
{
    public Matrix4x4 ViewProj;
    public Matrix4x4 InvViewProj;
    public Matrix4x4 ModelMatrix;
    public Matrix4x4 ShadowViewProj;
    public Matrix4x4 OcclusionViewProj;
    public Vector4 EyePos;
    public Vector4 EyeModel;
    public Vector4 LightDir;
    public Vector4 LightModel;
    public Vector4 LightColour;
    public Vector4 FillDir;
    public Vector4 SkyAmbient;
    public Vector4 GroundAmbient;
    public ShArray SkySh;
    public Vector4 SkySunDir;
    public Vector4 SkySunColour;
    public Vector4 FogColour;
    public Vector4 FogShape;
    public Vector4 ScreenSize;
    public Vector4 ShadowParams;
    public UInt4 Bindings0;
    public UInt4 Bindings1;
    public UInt4 Bindings2;
    public Vector4 Misc;
    public Vector4 Rayleigh;
    public Vector4 Mie;
    public Vector4 MieExtra;
    public Vector4 Ozone;
    public Vector4 OzoneShape;
    public Vector4 Planet;
    public Vector4 SunDirW;
    public Vector4 MoonDirW;
    public Vector4 SkyDraw;
    public Vector4 Background;
    public Vector4 ViewDirModel;
    public Vector4 GradientZenith;
    public Vector4 GradientHorizon;
    public Vector4 GradientSun;
    public Vector4 GradientSunColour;
    public Vector4 HairBlur;
    public Vector4 ExposureParams;
    public Vector4 PaintLampSettings;
    public LampColours PaintLamps;
}

[System.Runtime.CompilerServices.InlineArray(16)]
public struct LampColours
{
    private Vector4 _first;
}

[StructLayout(LayoutKind.Sequential)]
public struct DrawConstants
{
    public uint VertexBuffer;
    public uint AlbedoTex;
    public uint NormalTex;
    public uint SpecularTex;
    public uint DetailRegionTex;
    public uint DetailNormalTex;
    public uint DetailControlTex;
    public uint WeaveTex;
    public uint Shading;
    public uint AlphaMode;
    public DrawFlags Flags;
    public uint Gap;
    public float Bumpiness;
    public float SpecularIntensity;
    public float SheenRoughness;
    public float Emissive;
    public Vector4 DetailSettings;
    public Vector4 WeaveSettings;
    public Vector4 SheenColour;
    public int LookModel;
    public int LookSurface;
    public float AlphaReference;
    public float Pad;
    public Vector4 LookSheen;
    public Vector4 LookCoat;
    public Vector4 LookLobes;
    public Vector4 LookScatter;
    public Vector4 LookGlow;
    public Vector4 WireColour;
    public Vector4 StrandPiece;
    public Vector4 PaintBase;
    public Vector4 PaintCoat;
    public Vector4 PaintFilm;
    public Vector4 PaintColour;
    public UInt4 TerrainTex;
    public uint TerrainMaskTex;
    public uint TerrainLayerCount;
    public uint WearTableTex;
    public uint WearMaskTex;
    public uint WearPrimerTex;
    public uint WearDetailTex;
    public uint WearDustTex;
    public uint WearMaterialTex;
    public Vector4 WearSettings;
}
