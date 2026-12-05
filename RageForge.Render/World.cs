/* RAGEFORGE - World Contract */

using System.Numerics;

namespace RageForge.Render;

public sealed class WorldTexture
{
    public required RenderTexture Texture { get; init; }
    public object Key => Texture.Key ?? Texture;
    public ulong StreamHash { get; init; }
}

public sealed class WorldTerrainBlend
{
    public IReadOnlyList<WorldTexture?> Materials { get; init; } = [];
    public Vector4 UvSet { get; init; } = Vector4.One;
    public int LookupUvSet { get; init; } = 1;
    public Vector4 UvScaleBias { get; init; } = new(1f, 1f, 0f, 0f);
    public Vector4 HeightScale { get; init; } = Vector4.One;
    public Vector4 HeightBias { get; init; }
    public Vector4 Present { get; init; } = Vector4.One;
    public int Params { get; init; }
    public WorldTexture? Tint { get; init; }
    public Vector4 TintIntensity { get; init; }
    public Vector4 TintBlend { get; init; }
}

public sealed class WorldMaterial
{
    public WorldTexture? Albedo { get; init; }
    public IReadOnlyList<RenderTexture>? AlbedoArray { get; init; }
    public object? ArrayKey { get; init; }
    public WorldTexture? Normal { get; init; }
    public WorldTexture? Specular { get; init; }
    public WorldTexture? Mask { get; init; }
    public IReadOnlyList<WorldTexture> Layers { get; init; } = [];
    public WorldTerrainBlend? Terrain { get; init; }
    public bool Cutout { get; init; }
    public bool Blend { get; init; }
    public bool Decal { get; init; }
    public bool Water { get; init; }
    public bool Coverage { get; init; }
    public bool Billboard { get; init; }
    public byte Emissive { get; init; }
    public float Bumpiness { get; init; } = 1f;
    public float SpecularIntensity { get; init; }
    public SurfaceLook Look { get; init; } = SurfaceLook.None;
}

public sealed class WorldMesh
{
    public const int Stride = RenderVertex.Size / sizeof(float);

    public required float[] Vertices { get; init; }
    public required uint[] Indices { get; init; }
    public float[]? TerrainExtra { get; init; }
    public required WorldMaterial Material { get; init; }
}

public sealed class WorldBatch
{
    public required WorldMesh Mesh { get; init; }
    public Vector3 Center { get; init; }
    public float Radius { get; init; } = float.PositiveInfinity;
    public bool Small { get; init; }
    public int[] LodIds { get; init; } = [];
    public int Triangles { get; init; }
}

public sealed class WorldGroup
{
    public required object ModelKey { get; init; }
    public IReadOnlyList<WorldMesh>? Meshes { get; init; }
    public required Matrix4x4[] Transforms { get; init; }
    public Vector3 Center { get; init; }
    public float Radius { get; init; }
    public bool Small { get; init; }
    public float MaxDistance { get; init; } = float.PositiveInfinity;
    public int[] LodIds { get; init; } = [];
}

public sealed class WorldChunk
{
    public required IReadOnlyList<WorldBatch> Batches { get; init; }
    public IReadOnlyList<WorldGroup> Groups { get; init; } = [];
    public Action? Uploaded { get; init; }
}

public readonly record struct WorldLightVolume(Vector3 Position, float Falloff, Vector3 Direction, float Type, Vector3 Colour, float FalloffExponent, float Inner, float Outer, float Radius, bool Cone);

public sealed class WorldVisibility
{
    public required byte[] Visible { get; init; }
    public required int Rows { get; init; }
    public required int Width { get; init; }
    public (int FirstRow, int Rows)? Dirty { get; init; }
    public required int Version { get; init; }
    public required Func<int[], bool> AnyVisible { get; init; }
    public required object Identity { get; init; }
}

public sealed record WorldFrame
{
    public Matrix4x4 ModelToWorld { get; init; } = Matrix4x4.Identity;
    public Vector3 Sun { get; init; } = Vector3.UnitY;
    public Vector3 SunColour { get; init; } = Vector3.One;
    public Vector3 Zenith { get; init; }
    public Vector3 Horizon { get; init; }
    public Vector3 WaterDeep { get; init; }
    public float Night { get; init; }
    public float CloudCover { get; init; }
    public Vector3 DirectionalAmbient { get; init; }
    public Vector3 ArtificialUp { get; init; }
    public Vector3 ArtificialDown { get; init; }
    public float LightScale { get; init; }
    public float EmissiveAlways { get; init; } = 0.25f;
    public float EmissiveNight { get; init; }
    public bool VertexOcclusion { get; init; }
    public bool CameraSpaceAlbedo { get; init; }
    public bool Shadows { get; init; }
    public bool Water { get; init; }
    public float WaterLevel { get; init; }
    public float WaterFog { get; init; }
    public float Far { get; init; } = 10000f;
    public float SmallDistance { get; init; } = 120f;
    public float ShadowDistance { get; init; } = 3000f;
    public WorldVisibility? Visibility { get; init; }
}
