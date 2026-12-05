/* RAGEFORGE - World GPU Resources */

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D12;

namespace RageForge.Render.D3D12;

[InlineArray(6)]
public struct CascadeArray
{
    private Matrix4x4 _element;
}

[Flags]
public enum WorldDrawFlags : uint
{
    None = 0,
    Billboard = 2,
    Array = 4,
    Blend = 8,
    Coverage = 16,
    Cutout = 32,
    Texture = 64,
    Normal = 128,
    Specular = 256,
    Masked = 512,
}

[StructLayout(LayoutKind.Sequential)]
public struct WorldConstants
{
    public CascadeArray CascadeViewProj;
    public Vector4 CascadeParams;
    public Vector4 Sun;
    public Vector4 SunColour;
    public Vector4 Zenith;
    public Vector4 Horizon;
    public Vector4 Deep;
    public Vector4 DirAmbient;
    public Vector4 ArtificialUp;
    public Vector4 ArtificialDown;
    public Vector4 WaterArea;
    public Vector4 Misc;
    public Vector4 WaterHole0;
    public Vector4 WaterHole1;
    public Vector4 LightRight;
    public Vector4 LightUp;
    public UInt4 Bindings;
    public UInt4 Bindings2;
}

[StructLayout(LayoutKind.Sequential)]
public struct WorldDrawConstants
{
    public WorldDrawFlags Flags;
    public uint MaskTex;
    public uint LayerCount;
    public uint ArrayTex;
    public UInt4 LayerTex;
    public uint EmissiveKind;
    public uint TerrainBlend;
    public uint TerrainExtraBuffer;
    public uint TerrainParams;
    public UInt4 MaterialTex;
    public Vector4 UvSet;
    public Vector4 UvScaleBias;
    public Vector4 HeightScale;
    public Vector4 HeightBias;
    public Vector4 LayerPresent;
    public uint LookupUvSet;
    public uint TintTex;
    public uint Pad1, Pad2;
    public Vector4 TintIntensity;
    public Vector4 TintBlend;
}

public sealed unsafe class ConstantPool : IDisposable
{
    public const int BlockSize = 512;
    private const int PageBlocks = 8192;

    private readonly GraphicsDevice _device;
    private readonly List<(ID3D12Resource Resource, nint Cpu, ulong Gpu)> _pages = [];
    private readonly Stack<(int Page, int Block)> _free = new();
    private int _next = PageBlocks;

    public ConstantPool(GraphicsDevice device) => _device = device;

    public (int Page, int Block) Allocate()
    {
        if (_free.Count > 0) return _free.Pop();
        if (_next >= PageBlocks)
        {
            var resource = _device.CreateBuffer((ulong)PageBlocks * BlockSize, HeapType.Upload, ResourceStates.GenericRead);
            resource.Name = "RageForge world constants";
            void* mapped;
            resource.Map(0, null, &mapped).CheckError();
            _pages.Add((resource, (nint)mapped, resource.GPUVirtualAddress));
            _next = 0;
        }
        return (_pages.Count - 1, _next++);
    }

    public void Free((int Page, int Block) slot) => _free.Push(slot);

    public ulong Gpu((int Page, int Block) slot) => _pages[slot.Page].Gpu + (ulong)slot.Block * BlockSize;

    public void Write<T>((int Page, int Block) slot, int offset, in T value) where T : unmanaged =>
        Unsafe.Write((byte*)_pages[slot.Page].Cpu + slot.Block * BlockSize + offset, value);

    public void Dispose()
    {
        foreach (var page in _pages)
        {
            page.Resource.Unmap(0);
            page.Resource.Dispose();
        }
        _pages.Clear();
    }
}

public sealed class WorldTextureSlot(object key)
{
    public object Key { get; } = key;
    public GpuTexture? Texture;
    public int Refs;
    public ulong Hash;
    public uint Base, Size, Ceiling = uint.MaxValue, Wanted, Pending;
    public double LastWanted;
    public bool Dead;
    public int Version;
    public long Bytes => Texture?.Bytes ?? 0;
    public int Srv => Texture?.Srv ?? 0;
}

public sealed class WorldGpuMesh : IDisposable
{
    public required ID3D12Resource Vertices { get; init; }
    public required ID3D12Resource Indices { get; init; }
    public required int VertexView { get; init; }
    public required uint IndexCount { get; init; }
    public required bool ShortIndices { get; init; }
    public required WorldMaterial Material { get; init; }
    public WorldTextureSlot? Albedo { get; init; }
    public WorldTextureSlot? Normal { get; init; }
    public WorldTextureSlot? Specular { get; init; }
    public WorldTextureSlot? Mask { get; init; }
    public WorldTextureSlot[] Layers { get; init; } = [];
    public WorldTextureSlot?[] Materials { get; init; } = [];
    public WorldTextureSlot? Tint { get; init; }
    public ID3D12Resource? TerrainExtra { get; init; }
    public int TerrainExtraView { get; init; }
    public bool IsArray { get; init; }
    public long Bytes { get; init; }
    public (int Page, int Block) Constants = (-1, -1);
    public int ConstantsVersion = -1;
    public ulong ConstantsGpu;
    public bool Blend => Material.Blend && Albedo is not null;
    public bool Decal => Blend && Material.Decal;
    public bool Coverage => Material.Coverage && Albedo is not null;
    public bool Cutout => Material.Cutout;
    public bool Water => Material.Water;

    public int TextureVersion()
    {
        int v = (Albedo?.Version ?? 0) * 31 + (Normal?.Version ?? 0);
        v = v * 31 + (Specular?.Version ?? 0);
        v = v * 31 + (Mask?.Version ?? 0);
        foreach (var l in Layers) v = v * 31 + l.Version;
        foreach (var l in Materials) v = v * 31 + (l?.Version ?? 0);
        v = v * 31 + (Tint?.Version ?? 0);
        return v;
    }

    public void Dispose()
    {
        Vertices.Dispose();
        Indices.Dispose();
        TerrainExtra?.Dispose();
    }
}

public sealed class WorldGpuBatch(WorldGpuMesh mesh, Vector3 center, float radius, bool small, int triangles, int[] lodIds)
{
    public WorldGpuMesh Mesh { get; } = mesh;
    public Vector3 Center { get; } = center;
    public float Radius { get; } = radius;
    public bool Small { get; } = small;
    public int Triangles { get; } = triangles;
    public int[] LodIds { get; } = lodIds;
    public int CheckedVersion = -1;
    public bool Hidden;
}

public sealed class WorldGpuGroup(List<WorldGpuMesh> meshes, ID3D12Resource instances, int instanceView, int count, Vector3 center, float radius, bool small)
{
    public List<WorldGpuMesh> Meshes { get; } = meshes;
    public ID3D12Resource Instances { get; } = instances;
    public int InstanceView { get; } = instanceView;
    public int Count { get; } = count;
    public Vector3 Center { get; } = center;
    public float Radius { get; } = radius;
    public bool Small { get; } = small;
    public float MaxDistance { get; init; } = float.PositiveInfinity;
    public int[] LodIds { get; init; } = [];
    public int CheckedVersion = -1;
    public bool Hidden;

    public bool TooFar(Vector3 eye) => MaxDistance < float.PositiveInfinity && Vector3.Distance(eye, Center) - Radius > MaxDistance;
}

public sealed class WorldGpuChunk
{
    public readonly List<WorldGpuBatch> Batches = [];
    public readonly List<WorldGpuGroup> Groups = [];
    public readonly List<WorldGpuMesh> Owned = [];
    public readonly List<object> Textures = [];
    public readonly List<object> Shared = [];
}

public sealed class WorldSharedModel(WorldGpuChunk holder, List<WorldGpuMesh> meshes, long bytes)
{
    public WorldGpuChunk Holder { get; } = holder;
    public List<WorldGpuMesh> Meshes { get; } = meshes;
    public long Bytes { get; } = bytes;
    public int Refs;
    public double ReleasedAt;
}
