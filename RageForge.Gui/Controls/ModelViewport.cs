/* RAGEFORGE - Model Viewport */

using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Avalonia;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport : OpenGlControlBase, Avalonia.Rendering.ICustomHitTest
{
    public static readonly StyledProperty<IReadOnlyList<DecodedMesh>?> MeshesProperty =
        AvaloniaProperty.Register<ModelViewport, IReadOnlyList<DecodedMesh>?>(nameof(Meshes));

    public static readonly StyledProperty<Scene?> SceneProperty =
        AvaloniaProperty.Register<ModelViewport, Scene?>(nameof(Scene));

    public static readonly StyledProperty<Vector4> SceneFocusProperty =
        AvaloniaProperty.Register<ModelViewport, Vector4>(nameof(SceneFocus));

    public static readonly StyledProperty<double> TimeOfDayProperty =
        AvaloniaProperty.Register<ModelViewport, double>(nameof(TimeOfDay), 13.0);

    public static readonly StyledProperty<bool> ShowWaterProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(ShowWater), true);

    public static readonly StyledProperty<bool> ShadowsProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(Shadows));

    public static readonly StyledProperty<bool> VertexOcclusionProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(VertexOcclusion));

    public static readonly StyledProperty<double> ExposureProperty =
        AvaloniaProperty.Register<ModelViewport, double>(nameof(Exposure), 1.0);

    public static readonly StyledProperty<bool> AutoExposureProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(AutoExposure));

    public static readonly StyledProperty<bool> LinearAlbedoProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(LinearAlbedo));

    public static readonly StyledProperty<double> AlphaReferenceProperty =
        AvaloniaProperty.Register<ModelViewport, double>(nameof(AlphaReference), 0.5);

    private const int GL_ARRAY_BUFFER = 0x8892;
    private const int GL_ELEMENT_ARRAY_BUFFER = 0x8893;
    private const int GL_STATIC_DRAW = 0x88E4;
    private const int GL_FLOAT = 0x1406;
    private const int GL_UNSIGNED_INT = 0x1405;
    private const int GL_UNSIGNED_SHORT = 0x1403;
    private const int GL_BYTE = 0x1400;
    private const int GL_UNSIGNED_BYTE = 0x1401;
    private const int GL_TRIANGLES = 0x0004;
    private const int GL_LINES = 0x0001;
    private const int GL_TEXTURE_2D = 0x0DE1;
    private const int GL_TEXTURE0 = 0x84C0;
    private const int GL_TEXTURE1 = 0x84C1;
    private const int GL_RGBA = 0x1908;
    private const int GL_RGBA8 = 0x8058;
    private const int GL_DEPTH_COMPONENT24 = 0x81A6;
    private const int GL_TEXTURE_MIN_FILTER = 0x2801;
    private const int GL_TEXTURE_MAG_FILTER = 0x2800;
    private const int GL_TEXTURE_WRAP_S = 0x2802;
    private const int GL_TEXTURE_WRAP_T = 0x2803;
    private const int GL_LINEAR = 0x2601;
    private const int GL_NEAREST = 0x2600;
    private const int GL_LINEAR_MIPMAP_LINEAR = 0x2703;
    private const int GL_REPEAT = 0x2901;
    private const int GL_DEPTH_TEST = 0x0B71;
    private const int GL_LEQUAL = 0x0203;
    private const int GL_COLOR_BUFFER_BIT = 0x4000;
    private const int GL_DEPTH_BUFFER_BIT = 0x0100;
    private const int GL_FRAMEBUFFER = 0x8D40;
    private const int GL_READ_FRAMEBUFFER = 0x8CA8;
    private const int GL_DRAW_FRAMEBUFFER = 0x8CA9;
    private const int GL_RENDERBUFFER = 0x8D41;
    private const int GL_COLOR_ATTACHMENT0 = 0x8CE0;
    private const int GL_DEPTH_ATTACHMENT = 0x8D00;
    private const int GL_FRAMEBUFFER_COMPLETE = 0x8CD5;
    private const int GL_VERTEX_SHADER = 0x8B31;
    private const int GL_FRAGMENT_SHADER = 0x8B30;
    private const int GL_BLEND = 0x0BE2;
    private const int GL_SAMPLE_ALPHA_TO_COVERAGE = 0x809E;
    private const int GL_SRC_ALPHA = 0x0302;
    private const int GL_ONE_MINUS_SRC_ALPHA = 0x0303;
    private const int GL_POLYGON_OFFSET_FILL = 0x8037;
    private const int GL_DEPTH_COMPONENT32F = 0x8CAC;
    private const int GL_GEQUAL = 0x0206;
    private const int GL_LOWER_LEFT = 0x8CA1;
    private const int GL_NEGATIVE_ONE_TO_ONE = 0x935E;
    private const int GL_ZERO_TO_ONE = 0x935F;
    private const float CameraNear = 0.01f;
    private const int GL_KEEP = 0x1E00;
    private const int GL_REPLACE = 0x1E01;
    private const int GL_TEXTURE_MAX_LEVEL = 0x813D;
    private const int GL_VERSION = 0x1F02;
    private const int GL_RENDERER = 0x1F01;
    private const int GL_EXTENSIONS = 0x1F03;
    private const int GL_NUM_EXTENSIONS = 0x821D;
    private const int GL_COMPRESSED_RGBA_S3TC_DXT1 = 0x83F1;
    private const int GL_COMPRESSED_RGBA_S3TC_DXT3 = 0x83F2;
    private const int GL_COMPRESSED_RGBA_S3TC_DXT5 = 0x83F3;
    private const int GL_COMPRESSED_RED_RGTC1 = 0x8DBB;
    private const int GL_COMPRESSED_RG_RGTC2 = 0x8DBD;
    private const int GL_COMPRESSED_RGBA_BPTC_UNORM = 0x8E8C;
    private const float DetailRange = 400f;
    private const float DetailScale = 128f * 512f;
    private const uint DetailMax = 1024;
    private const long DetailBudget = 384L << 20;
    private const int DetailInFlight = 4;
    private const double DetailInterval = 0.25;
    private const double DetailLinger = 2.0;
    private const double DetailSettle = 0.05;
    private const int MaxDetailLevel = 4;
    private const int Samples = 4;
    private const int Stride = SceneBatcher.Stride * sizeof(float);
    private const float SmallDistance = 120f;
    private const double UploadBudgetMs = 6;
    private const double MaxUploadBudgetMs = 30;
    private const float WaterLevel = 0f;
    private const double CollectInterval = 10;
    private float _viewRadius = 3000f;
    private float _groundY;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GenerateMipmapFn(int target);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Uniform4fFn(int location, float x, float y, float z, float w);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Uniform3fFn(int location, float x, float y, float z);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void RenderbufferStorageMultisampleFn(int target, int samples, int format, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void BlendFuncFn(int sfactor, int dfactor);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DrawElementsInstancedFn(int mode, int count, int type, IntPtr indices, int instanceCount);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DrawArraysInstancedFn(int mode, int first, int count, int instanceCount);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void VertexAttribDivisorFn(int index, int divisor);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void PolygonOffsetFn(float factor, float units);
    private delegate void ScissorFn(int x, int y, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ClipControlFn(int origin, int depth);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DrawBuffersFn(int count, IntPtr buffers);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ReadBufferFn(int source);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void CullFaceFn(int mode);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Uniform1fvFn(int location, int count, IntPtr values);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Uniform2iFn(int location, int x, int y);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void CompressedTexImage2DFn(int target, int level, int internalFormat, int width, int height, int border, int imageSize, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr GetStringiFn(int name, uint index);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TexStorage2DFn(int target, int levels, int internalFormat, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TexImage3DFn(int target, int level, int internalFormat, int width, int height, int depth, int border, int format, int type, IntPtr data);

    private delegate void TexStorage3DFn(int target, int levels, int internalFormat, int width, int height, int depth);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void CompressedTexSubImage3DFn(int target, int level, int x, int y, int z, int width, int height, int depth, int format, int imageSize, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void CompressedTexSubImage2DFn(int target, int level, int x, int y, int width, int height, int format, int imageSize, IntPtr data);

    private sealed class GpuTexture(object key)
    {
        public object Key { get; } = key;
        public int Name;
        public int Refs;
        public ulong Hash;
        public uint Base;
        public uint Size;
        public uint Ceiling = uint.MaxValue;
        public uint Wanted;
        public uint Pending;
        public long Bytes;
        public double LastWanted;
        public bool Dead;
    }

    private readonly record struct DetailRequest(GpuTexture Texture, uint Size);

    private readonly record struct DetailResult(GpuTexture Texture, uint Size, MipChain? Chain);

    private sealed record GpuMesh(int Vao, int Vbo, int Ibo, int Count, GpuTexture? Texture, GpuTexture? Normal, bool Cutout, bool Blend)
    {
        public bool IsArray { get; init; }
        public byte Emissive { get; init; }
        public float Bumpiness { get; init; } = 1f;
        public bool Coverage { get; init; }
        public bool Billboard { get; init; }
        public GpuTexture? Specular { get; init; }
        public float SpecularIntensity { get; init; }
        public bool Decal { get; init; }
        public bool Strand { get; init; }
        public StrandPiece? StrandPiece { get; init; }
        public Vector3 StrandCentre { get; init; }
        public bool Skin { get; init; }
        public bool Cornea { get; init; }
        public bool MetalRough { get; init; }
        public GpuTexture? DetailRegion { get; init; }
        public GpuTexture? DetailNormal { get; init; }
        public GpuTexture? DetailControl { get; init; }
        public Vector4 DetailSettings { get; init; }
        public GpuTexture? Weave { get; init; }
        public Vector4 WeaveSettings { get; init; }
        public Vector4 Sheen { get; init; }
        public float SheenRoughness { get; init; }
        public GpuTexture? Mask { get; init; }
        public GpuTexture[] Layers { get; init; } = [];
        public int IndexType { get; init; } = GL_UNSIGNED_INT;
        public PaintFinish? Paint { get; init; }
        public MaterialLook Look { get; init; } = MaterialLook.None;
        public byte Gap { get; init; }
    }

    private sealed record GpuBatch(GpuMesh Mesh, Vector3 Center, float Radius, bool Small, int Triangles)
    {
        public int[] LodIds { get; init; } = [];
        public int CheckedVersion { get; set; } = -1;
        public bool Hidden { get; set; }
    }

    private bool LodHidden(int[] ids, ref int checkedVersion, ref bool hidden)
    {
        if (ids.Length == 0 || LodTree is not { } tree) return false;
        if (checkedVersion != tree.Version)
        {
            hidden = !tree.AnyVisible(ids);
            checkedVersion = tree.Version;
        }
        return hidden;
    }

    private bool LodHidden(GpuBatch b)
    {
        int v = b.CheckedVersion;
        bool h = b.Hidden;
        bool result = LodHidden(b.LodIds, ref v, ref h);
        b.CheckedVersion = v;
        b.Hidden = h;
        return result;
    }

    private bool LodHidden(GpuGroup g)
    {
        int v = g.CheckedVersion;
        bool h = g.Hidden;
        bool result = LodHidden(g.LodIds, ref v, ref h);
        g.CheckedVersion = v;
        g.Hidden = h;
        return result;
    }

    private sealed record GpuGroup(List<(int Vao, GpuMesh Mesh)> Meshes, int InstanceVbo, int Count, Vector3 Center, float Radius, bool Small)
    {
        public float MaxDistance { get; init; } = float.PositiveInfinity;
        public int[] LodIds { get; init; } = [];
        public int CheckedVersion { get; set; } = -1;
        public bool Hidden { get; set; }

        public bool TooFar(Vector3 eye) => MaxDistance < float.PositiveInfinity && Vector3.Distance(eye, Center) - Radius > MaxDistance;
    }

    private sealed class Chunk
    {
        public readonly List<GpuBatch> Batches = [];
        public readonly List<GpuGroup> Groups = [];
        public readonly List<GpuMesh> OwnedMeshes = [];
        public readonly List<object> Textures = [];
        public readonly List<(uint Archetype, int Tint)> Shared = [];
        public readonly List<(DecodedMesh Mesh, List<Vec2>? Uv, int Vbo)> Posable = [];
        public int Level;
    }

    private sealed class SharedModel(Chunk holder, List<GpuMesh> meshes, long bytes)
    {
        public Chunk Holder { get; } = holder;
        public List<GpuMesh> Meshes { get; } = meshes;
        public long Bytes { get; } = bytes;
        public int Refs;
        public double ReleasedAt;
    }

    private const long SpareSharedBytes = 512L << 20;
    private readonly Dictionary<(uint Archetype, int Tint), SharedModel> _shared = [];
    private readonly ConcurrentDictionary<(uint Archetype, int Tint), byte> _resident = new();
    private long _sharedBytes;

    public bool IsResident(uint archetype, int tint) => _resident.ContainsKey((archetype, tint));

    public long SharedBytes => Interlocked.Read(ref _sharedBytes);

    public event Action<object>? ChunkIncomplete;

    private void ReleaseShared((uint Archetype, int Tint) key)
    {
        if (!_shared.TryGetValue(key, out var model)) return;
        if (--model.Refs <= 0)
        {
            model.Refs = 0;
            model.ReleasedAt = _clock.Elapsed.TotalSeconds;
        }
    }

    private void TrimShared(GlInterface gl, bool all = false)
    {
        long spare = _shared.Values.Where(m => m.Refs == 0).Sum(m => m.Bytes);
        if (!all && spare <= SpareSharedBytes) return;
        foreach (var (key, model) in _shared.Where(kv => kv.Value.Refs == 0).OrderBy(kv => kv.Value.ReleasedAt).ToList())
        {
            if (!all && spare <= SpareSharedBytes) break;
            FreeChunk(gl, model.Holder);
            _shared.Remove(key);
            _resident.TryRemove(key, out _);
            spare -= model.Bytes;
            Interlocked.Add(ref _sharedBytes, -model.Bytes);
        }
    }

    private sealed class Upload(object key, Scene scene, Chunk chunk, IEnumerator<bool> steps)
    {
        public object Key { get; } = key;
        public Scene Scene { get; } = scene;
        public Chunk Chunk { get; } = chunk;
        public IEnumerator<bool> Steps { get; } = steps;
    }

    private readonly Dictionary<object, Chunk> _chunks = [];
    private readonly ConcurrentQueue<(object Key, Scene? Scene, int Level)> _pending = new();
    private readonly List<(object Key, Scene Scene, int Level)> _work = [];
    private Upload? _upload;
    private readonly Dictionary<object, GpuTexture> _textures = [];
    private readonly HashSet<GpuTexture> _streamed = [];
    private readonly Channel<DetailRequest> _detailQueue = Channel.CreateUnbounded<DetailRequest>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentQueue<DetailResult> _detailDone = new();
    private Task? _detailWorker;
    private int _detailInFlight;
    private double _detailAt = double.NegativeInfinity;
    private Vector3 _detailEye = new(float.NaN);
    private bool _detailDirty;
    private long _textureBytes, _detailBytes;
    private CompressedTexImage2DFn? _compressedTexImage;
    private TexStorage2DFn? _texStorage;
    private TexStorage3DFn? _texStorage3D;
    private TexImage3DFn? _texImage3D;
    private const int GL_TEXTURE_3D = 0x806F;
    private const int GL_TEXTURE_WRAP_R = 0x8072;
    private const int GL_R16F = 0x822D;
    private const int HairUnit = 12;
    private readonly int[] _hairTex = new int[4];
    private HairLighting? _hairUploaded;
    private bool _hairReady;
    private CompressedTexSubImage3DFn? _compressedTexSubImage3D;
    private const int GL_TEXTURE_2D_ARRAY = 0x8C1A;
    private const int ArrayUnit = 8;
    private const int LodUnit = 10;
    private const int GL_RGBA16F = 0x881A;
    private const int GL_R32F = 0x822E;
    private const int GL_CLAMP_TO_EDGE = 0x812F;
    private const int GL_HALF_FLOAT = 0x140B;
    private const int GL_COLOR_ATTACHMENT1 = 0x8CE1;
    private const int GL_COLOR_ATTACHMENT2 = 0x8CE2;
    private const int GL_COLOR_ATTACHMENT3 = 0x8CE3;
    private const int GL_CULL_FACE = 0x0B44;
    private const int GL_FRONT = 0x0404;
    private const int GL_ONE = 1;
    private const int GBufferCount = 4;
    private const int GBufferUnit = 11;
    private IReadOnlyList<RageForge.Gta5.Maps.Gta5LodLight>? _lodLights;
    private bool _lodLightsDirty;
    private bool _hdr;
    private int _msGBuffer1, _msGBuffer2, _msGBuffer3;
    private int _resolveFbo, _lightFbo, _resolveW, _resolveH, _resolveDepth;
    private readonly int[] _resolveTex = new int[GBufferCount];
    private int _deferredProgram, _dVp, _dInvVp, _dEye, _dScale, _dShape;
    private int _toneProgram;
    private int _lumSampleProgram, _lumReduceProgram, _lumAdaptProgram, _bloomBrightProgram, _bloomBlurProgram, _finalProgram;
    private int _aBlend, _bStep, _uGammaSpace, _dGammaSpace;
    private Uniform2iFn? _uniform2i;
    private static readonly int[] LumSizes = [81, 27, 9, 3, 1];
    private readonly int[] _lumFbo = new int[5], _lumTex = new int[5], _adaptFbo = new int[2], _adaptTex = new int[2], _bloomFbo = new int[2], _bloomTex = new int[2];
    private int _adaptCurrent, _bloomW, _bloomH;
    private bool _adaptValid;
    private double _adaptUntil;
    private const float LumBlendSpeed = 2f;
    private int _sphereVao, _sphereCount, _coneVao, _coneCount;
    private readonly int[] _volumeInstanceVbo = new int[2];
    private readonly int[] _lightInstances = new int[2];
    private readonly int[] _volumeVbo = new int[2];
    private readonly int[] _volumeIbo = new int[2];

    public void SetLodLights(IReadOnlyList<RageForge.Gta5.Maps.Gta5LodLight>? lights)
    {
        _lodLights = lights;
        _lodLightsDirty = true;
        RequestNextFrameRendering();
    }
    private const int GL_R8 = 0x8229;
    private const int GL_RED = 0x1903;
    private int _lodTex, _lodRows, _uLodVis, _uLodOn, _sLodVis, _sLodOn;
    private RageForge.Gta5.Maps.Gta5LodTree? _lodTexTree;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TexSubImage2DFn(int target, int level, int x, int y, int width, int height, int format, int type, IntPtr data);

    private TexSubImage2DFn? _texSubImage2D;

    public RageForge.Gta5.Maps.Gta5LodTree? LodTree { get; set; }
    private int _uTexArray, _uUseArray, _sUseArray;
    private CompressedTexSubImage2DFn? _compressedTexSubImage;
    private Dictionary<TtpfFormat, int> _native = [];
    private double _lastCollect;
    private readonly HashSet<Key> _keys = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly System.Diagnostics.Stopwatch _frameWatch = new();
    private readonly string? _benchLog = Environment.GetEnvironmentVariable("RAGEFORGE_BENCH");
    private readonly bool _benchFly = Environment.GetEnvironmentVariable("RAGEFORGE_BENCH_STILL") is null;
    private static readonly object SingleKey = new();
    private static readonly object PoseKey = new();

    public void RefreshPose()
    {
        _pending.Enqueue((PoseKey, null, 0));
        RequestNextFrameRendering();
    }

    private GenerateMipmapFn? _generateMipmap;
    private Uniform4fFn? _uniform4f;
    private Uniform3fFn? _uniform3f;
    private RenderbufferStorageMultisampleFn? _storageMs;
    private BlendFuncFn? _blendFunc;
    private PolygonOffsetFn? _polygonOffset;
    private ScissorFn? _scissor;
    private int _shadowTurn;
    private bool _shadowFilled;
    private readonly bool[] _cascadeDirty = new bool[6];
    private const int GL_SCISSOR_TEST = 0x0C11;
    private const int NearCascades = 2;
    private ClipControlFn? _clipControl;
    private DrawBuffersFn? _drawBuffers;
    private ReadBufferFn? _readBuffer;
    private CullFaceFn? _cullFace;
    private DrawElementsInstancedFn? _drawInstanced;
    private DrawArraysInstancedFn? _drawArraysInstanced;
    private VertexAttribDivisorFn? _attribDivisor;
    private int _program, _gridProgram, _gridVao, _gridVbo, _gridCount;
    private int _uMvp, _uModel, _uInstanced, _uTex, _uNormalTex, _uHasTex, _uHasNormal, _uCutout, _uBlend, _uLight, _uEye, _gMvp, _uEmissive, _uSkin, _uMetalRough, _uSkinDetail, _uDetailSettings, _uModelSky, _uStrand, _uPixelAngle, _sStrand, _sLightModel, _uHairTables, _uModelNormal, _uHairM, _uHairN, _uHairA, _uHairP, _uBumpiness, _uCoverage, _uAlphaRef, _sAlphaRef, _uBillboard, _uEyeModel, _uSpecTex, _uHasSpec, _uSpecIntensity, _uCornea, _uWeave, _uSheen, _uSheenRoughness, _uStrandPiece;
    private float _emissiveAlways, _emissiveNight;
    private int _uVertexAo;
    private int _uLightColor, _uFill, _uSkyAmbient, _uGroundAmbient, _uFog, _uDirAmbient, _uArtificialUp, _uArtificialDown;
    private int _uLayers, _uMask;
    private readonly int[] _uLayer = new int[4];
    private int _skyProgram, _skyVao, _skyVbo, _sInvVp, _sEye, _sSun, _sSunColor, _sZenith, _sHorizon, _sNight;
    private int _waterProgram, _waterVao, _waterVbo, _wVp, _wArea, _wEye, _wLight, _wLightColor, _wZenith, _wHorizon, _wDeep, _wFog;
    private int _wMesh, _wHole0, _wHole1, _meshWaterVao, _meshWaterVbo, _meshWaterCount;
    private int _lightProgram, _lightVao, _lightVbo, _lightCount, _lVp, _lRight, _lUp, _lEye, _lNight, _lPixel;
    private int _shadowProgram, _sMvp, _sInstanced, _sCutout, _shadowFbo, _shadowTex, _uShadowVp, _uShadowOn, _uShadowTexel, _uShadowSplit, _uShadowBias, _uShadowMap, _uClipZeroToOne;
    private bool _shadowFailed;
    private int _chunkVersion;
    private (int Version, Matrix4x4 View, Vector3 Light, float Aspect)? _shadowState;
    private readonly Matrix4x4[] _shadowVp = new Matrix4x4[CascadeCount];
    private const int ShadowSize = 1024;
    private const int CascadeCount = 6;
    private static readonly float[] CascadeIntervals = [7f, 20f, 65f, 160f, 600f, 3000f];
    private const float ShadowMaxDistance = 3000f;
    private const int ShadowUnit = 7;
    private const int SpecularUnit = 9;
    private const int GL_DEPTH_COMPONENT = 0x1902;
    private const int GL_UNSIGNED_INT_TYPE = 0x1405;
    private const int GL_TEXTURE_COMPARE_MODE = 0x884C;
    private const int GL_TEXTURE_COMPARE_FUNC = 0x884D;
    private const int GL_COMPARE_REF_TO_TEXTURE = 0x884E;
    private const int GL_TEXTURE_WRAP_S_SHADOW = 0x2802;
    private const int GL_TEXTURE_WRAP_T_SHADOW = 0x2803;
    private const int GL_CLAMP_TO_EDGE_SHADOW = 0x812F;
    private const int GL_TEXTURE_MIN_FILTER_SHADOW = 0x2801;
    private const int GL_TEXTURE_MAG_FILTER_SHADOW = 0x2800;
    private const int GL_LESS_SHADOW = 0x0201;
    private float[]? _lightData;
    private volatile bool _lightsDirty;
    private float[]? _waterTriangles;
    private Vector4[] _waterHoles = [];
    private volatile bool _waterDirty;
    private int _msFbo, _msColor, _msDepth, _msW, _msH;
    private bool _msFailed;
    private bool _contextLost;
    private object? _sceneKey;
    private Scene? _uploadedScene;
    private Vector3 _center;
    private float _radius = 1f;
    private float _yaw = 0.7f, _pitch = 0.45f, _distance = 3f;
    private Vector3 _pan;
    private Vector3 _reportedEye = new(float.NaN);
    private Point? _last;
    private bool _panning, _aerial, _streaming;
    private double _lastFrame, _statsAt, _frameMs;
    private int _frames, _drawCalls, _triangles;

    public event Action<string>? StatsUpdated;
    public event Action? SceneLost;
    public event Action? InitFailed;
    public event Action<Vector3, float>? CameraMoved;

    public ModelViewport()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public IReadOnlyList<DecodedMesh>? Meshes
    {
        get => GetValue(MeshesProperty);
        set => SetValue(MeshesProperty, value);
    }

    public Scene? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public Vector4 SceneFocus
    {
        get => GetValue(SceneFocusProperty);
        set => SetValue(SceneFocusProperty, value);
    }

    public double TimeOfDay
    {
        get => GetValue(TimeOfDayProperty);
        set => SetValue(TimeOfDayProperty, value);
    }

    public bool ShowWater
    {
        get => GetValue(ShowWaterProperty);
        set => SetValue(ShowWaterProperty, value);
    }

    public bool Shadows
    {
        get => GetValue(ShadowsProperty);
        set => SetValue(ShadowsProperty, value);
    }

    public bool VertexOcclusion
    {
        get => GetValue(VertexOcclusionProperty);
        set => SetValue(VertexOcclusionProperty, value);
    }

    public double Exposure
    {
        get => GetValue(ExposureProperty);
        set => SetValue(ExposureProperty, value);
    }

    public bool LinearAlbedo
    {
        get => GetValue(LinearAlbedoProperty);
        set => SetValue(LinearAlbedoProperty, value);
    }

    public bool AutoExposure
    {
        get => GetValue(AutoExposureProperty);
        set => SetValue(AutoExposureProperty, value);
    }

    public double AlphaReference
    {
        get => GetValue(AlphaReferenceProperty);
        set => SetValue(AlphaReferenceProperty, value);
    }

    public bool IsReady { get; private set; }

    public Func<ulong, uint, MipChain?>? TextureSource { get; set; }

    public Func<double, Atmosphere>? AtmosphereSource
    {
        get => _atmosphereSource;
        set
        {
            _atmosphereSource = value;
            RequestNextFrameRendering();
        }
    }

    private Func<double, Atmosphere>? _atmosphereSource;

    public bool IsNative(TtpfFormat format) => Volatile.Read(ref _native).ContainsKey(format);

    public int ChunkCount => _chunks.Count;

    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SceneProperty)
        {
            if (_sceneKey is { } old) _pending.Enqueue((old, null, 0));
            _sceneKey = null;
            _uploadedScene = null;
            if (change.GetNewValue<Scene?>() is { } scene)
            {
                _sceneKey = scene;
                _pending.Enqueue((scene, scene, 0));
                _streaming = false;
            }
            FitCamera();
            RequestNextFrameRendering();
        }
        else if (change.Property == TimeOfDayProperty || change.Property == ShowWaterProperty || change.Property == ExposureProperty || change.Property == ShadowsProperty)
        {
            _adaptUntil = _clock.Elapsed.TotalSeconds + 3;
            RequestNextFrameRendering();
        }
        else if (change.Property == PaintOverrideProperty)
        {
            OnPaintOverrideChanged();
        }
        else if (change.Property == MeshesProperty)
        {
            _pending.Enqueue((SingleKey, null, 0));
            FitCamera();
            RequestNextFrameRendering();
        }
    }

    public void AddChunk(object key, Scene scene, int level = 0)
    {
        _pending.Enqueue((key, scene, Math.Clamp(level, 0, MaxDetailLevel)));
        RequestNextFrameRendering();
    }

    public void RemoveChunk(object key)
    {
        _pending.Enqueue((key, null, 0));
        RequestNextFrameRendering();
    }

    public void BeginStreaming(Vector3 zUpTarget, float viewRadius, float cameraRadius = 0)
    {
        _streaming = true;
        _aerial = true;
        _viewRadius = viewRadius;
        _groundY = zUpTarget.Z;
        _center = new Vector3(zUpTarget.X, zUpTarget.Z, -zUpTarget.Y);
        _radius = cameraRadius > 0 ? cameraRadius : Math.Clamp(viewRadius * 0.25f, 40f, 140f);
        _reportedEye = new Vector3(float.NaN);
        ResetView();
    }

    public (Vector3 Target, float Yaw, float Pitch, float Distance)? StartView { get; set; }

    public void ResetView()
    {
        _yaw = 0.7f;
        _pan = Vector3.Zero;
        if (StartView is { } start && (_streaming || Meshes is not null && Scene is null))
        {
            _pan = new Vector3(start.Target.X, start.Target.Z, -start.Target.Y) - _center;
            _yaw = start.Yaw;
            _pitch = start.Pitch;
            _distance = start.Distance;
            RequestNextFrameRendering();
            return;
        }
        if ((Scene is not null || _streaming) && _aerial)
        {
            _pitch = 0.75f;
            _distance = _radius * 2.2f;
        }
        else if (Scene is not null)
        {
            _pitch = 0.15f;
            _distance = MathF.Min(3f, _radius * 0.5f);
        }
        else
        {
            _pitch = 0.45f;
            _distance = _radius * 2.6f;
        }
        RequestNextFrameRendering();
    }

    private void FitCamera()
    {
        if (Scene is not null && SceneFocus.W > 0)
        {
            _center = new Vector3(SceneFocus.X, SceneFocus.Z, -SceneFocus.Y);
            _radius = SceneFocus.W;
            _aerial = true;
            ResetView();
            return;
        }
        _aerial = false;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        void Add(Vector3 zUp)
        {
            if (!float.IsFinite(zUp.X) || !float.IsFinite(zUp.Y) || !float.IsFinite(zUp.Z)) return;
            var v = new Vector3(zUp.X, zUp.Z, -zUp.Y);
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        if (Scene is { } scene)
        {
            foreach (var inst in scene.Instances)
                Add(Vector3.Transform(scene.Models[inst.Model].Center, inst.Transform));
        }
        else if (Meshes is { } meshes)
        {
            foreach (var m in meshes)
                foreach (var p in m.Positions)
                    Add(new Vector3(p.X, p.Y, p.Z));
        }
        if (min.X > max.X) return;
        _center = (min + max) * 0.5f;
        _radius = MathF.Max(0.01f, (max - min).Length() * 0.5f);
        ResetView();
    }

    private const string VertexShader = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aNormal;
        layout(location = 2) in vec2 aUv;
        layout(location = 7) in vec2 aUv1;
        layout(location = 8) in vec4 aTint;
        layout(location = 9) in float aLod;
        layout(location = 3) in vec4 aI0;
        layout(location = 4) in vec4 aI1;
        layout(location = 5) in vec4 aI2;
        layout(location = 6) in vec4 aI3;
        uniform mat4 uMvp;
        uniform mat4 uModel;
        uniform int uInstanced;
        uniform highp int uBillboard;
        uniform vec3 uEyeModel;
        uniform highp sampler2D uLodVis;
        uniform int uLodOn;
        uniform highp int uStrand;
        uniform highp vec4 uStrandPiece;
        uniform float uPixelAngle;
        out vec3 vWorld;
        out vec3 vNormal;
        out vec2 vUv;
        out vec2 vUv1;
        out float vAlpha;
        out vec4 vTint;
        out float vCover;
        out vec3 vRamp;
        void main() {
            vCover = 1.0;
            vRamp = vec3(-1.0);
            vUv = aUv;
            vec4 local = vec4(aPos, 1.0);
            vec3 n = aNormal.xyz;
            vec3 instTint = vec3(1.0);
            float lod = aLod;
            if (uInstanced == 1 && aI0.w < 0.0) lod = -aI0.w - 1.0;
            if (uLodOn == 1 && lod >= 0.0) {
                int id = int(lod + 0.5);
                if (texelFetch(uLodVis, ivec2(id % 4096, id / 4096), 0).r < 0.002) {
                    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                    return;
                }
            }
            if (uInstanced == 1) {
                instTint = vec3(1.0) - max(vec3(aI0.w, aI1.w, aI2.w), vec3(0.0));
                mat4 inst = mat4(vec4(aI0.xyz, 0.0), vec4(aI1.xyz, 0.0), vec4(aI2.xyz, 0.0), aI3);
                local = inst * local;
                n = transpose(inverse(mat3(inst))) * n;
            }
            if (uBillboard == 1) {
                vec3 up = normalize(aNormal.xyz);
                vec3 dir = normalize(local.xyz - uEyeModel);
                vec3 side = normalize(cross(dir, up));
                local.xyz += side * aUv1.x + up * aUv1.y;
                n = normalize(uEyeModel - local.xyz);
            }
            if (uStrand == 1) {
                vec3 t = normalize(aNormal.xyz);
                vec3 toEye = uEyeModel - local.xyz;
                float dist = max(length(toEye), 1e-6);
                vec3 side = cross(t, toEye / dist);
                float sl = length(side);
                side = sl > 1e-5 ? side / sl : vec3(0.0);
                float own = aTint.a * 0.001 * max(uStrandPiece.x, 1.0);
                float hw = min(max(own, dist * uPixelAngle), 0.005);
                vCover = clamp(own / max(hw, 1e-9), 0.0, 1.0);
                local.xyz += side * hw * (aUv.x * 2.0 - 1.0);
                if (aUv.y < 0.0) {
                    float packed = -aUv.y - 1.0;
                    float pz = floor(packed / 65536.0);
                    float rest = packed - pz * 65536.0;
                    float py = floor(rest / 256.0);
                    vRamp = vec3((rest - py * 256.0) / 255.0, py / 255.0, pz / 254.0);
                }
                vUv = vec2(aUv.x, 0.5);
            }
            vWorld = (uModel * local).xyz;
            vNormal = mat3(uModel) * n;
            vUv1 = aUv1;
            vAlpha = aNormal.w;
            vTint = vec4(aTint.rgb * instTint, aTint.a);
            gl_Position = uMvp * local;
        }
        """;

    private const string Finish = """
        vec3 tonemap(vec3 c) {
            c = c / (c + vec3(1.0)) * 1.6;
            return pow(clamp(c, 0.0, 1.0), vec3(1.0 / 2.2));
        }

        vec3 finish(vec3 c) {
        #ifdef HDR
            return c;
        #else
            return tonemap(c);
        #endif
        }

        vec3 applyFog(vec3 c, vec4 fog, float dist) {
            float f = 1.0 - exp(-pow(dist * fog.w, 2.0));
            return mix(c, fog.rgb, clamp(f, 0.0, 1.0));
        }

        """;

    private const string FragmentShader = """
        in vec3 vWorld;
        in vec3 vNormal;
        in vec2 vUv;
        in vec2 vUv1;
        in float vAlpha;
        in vec4 vTint;
        in float vCover;
        in vec3 vRamp;
        uniform highp vec4 uStrandPiece;
        uniform float uFrameIndex;
        uniform sampler2D uTex;
        uniform sampler2D uNormalTex;
        uniform sampler2D uSpecTex;
        uniform int uHasSpec;
        uniform int uSkin;
        uniform int uCornea;
        uniform int uMetalRough;
        uniform int uSkinDetail;
        uniform vec4 uDetailSettings;
        uniform vec4 uWeave;
        uniform vec4 uSheen;
        uniform float uSheenRoughness;
        vec2 gDetailNormal = vec2(0.0);
        uniform int uGammaSpace;
        uniform float uSpecIntensity;
        uniform sampler2D uMask;
        uniform sampler2D uLayer0;
        uniform sampler2D uLayer1;
        uniform sampler2D uLayer2;
        uniform sampler2D uLayer3;
        uniform highp sampler2DShadow uShadowMap;
        uniform highp sampler2DArray uTexArray;
        uniform int uUseArray;
        uniform mat4 uShadowVp[6];
        uniform float uShadowOn;
        uniform float uShadowTexel;
        uniform float uShadowSplit;
        uniform float uShadowBias;
        uniform int uClipZeroToOne;

        vec3 cascadeCoord(int i, vec3 world) {
            vec3 c = (uShadowVp[i] * vec4(world, 1.0)).xyz;
            return vec3(c.xy * 0.5 + 0.5, uClipZeroToOne == 1 ? c.z : c.z * 0.5 + 0.5);
        }

        float cascadeLit(int i, vec3 p) {
            float z = p.z - uShadowBias;
            float tx = uShadowTexel / uShadowSplit;
            float lit = 0.0;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    lit += texture(uShadowMap, vec3((p.x + float(i)) / uShadowSplit + float(x) * tx, p.y + float(y) * uShadowTexel, z));
            return lit / 9.0;
        }

        float modelTap(vec3 world, bool wide) {
            vec3 p = cascadeCoord(0, world);
            if (min(p.x, p.y) <= 0.0 || max(p.x, p.y) >= 1.0 || p.z >= 1.0) return 1.0;
            if (wide) return cascadeLit(0, p);
            return texture(uShadowMap, vec3(p.xy, p.z - uShadowBias));
        }

        float modelShadow(vec3 world, vec3 dx, vec3 dy) {
            if (uShadowOn < 0.5) return 1.0;
            float s = modelTap(world, true);
            for (int k = 0; k < 4; k++) {
                float a = float(k & 1) * 2.0 - 1.0;
                float b = float(k >> 1) * 2.0 - 1.0;
                s += modelTap(world + dx * a + dy * b, false);
                vec3 d = (k < 2 ? dx : dy) * a;
                s += modelTap(world + d * 2.0, false) + modelTap(world + d * 4.0, false);
            }
            return s / 13.0;
        }

        float shadowAt(vec3 world) {
            if (uShadowOn < 0.5) return 1.0;
            float lo = uShadowTexel, hi = 1.0 - uShadowTexel;
            for (int i = 0; i < 6; i++) {
                vec3 p = cascadeCoord(i, world);
                if (min(p.x, p.y) <= lo || max(p.x, p.y) >= hi || p.z >= 1.0) continue;
                float lit = cascadeLit(i, p);
                float band = min(min(p.x, p.y), min(1.0 - p.x, 1.0 - p.y));
                if (band < 0.05 && i < 5) {
                    vec3 q = cascadeCoord(i + 1, world);
                    float next = min(q.x, q.y) > lo && max(q.x, q.y) < hi && q.z < 1.0 ? cascadeLit(i + 1, q) : 1.0;
                    lit = mix(next, lit, band / 0.05);
                }
                return lit;
            }
            return 1.0;
        }
        uniform int uLayers;
        uniform int uHasTex;
        uniform int uHasNormal;
        uniform float uBumpiness;
        uniform int uCutout;
        uniform int uCoverage;
        uniform highp int uBillboard;
        uniform float uAlphaRef;
        uniform float uEmissive;
        uniform mat4 uModelNormal;
        uniform highp int uStrand;
        uniform float uVertexAo;
        uniform int uBlend;
        uniform vec4 uLight;
        uniform vec4 uLightColor;
        uniform vec4 uFill;
        uniform vec4 uSkyAmbient;
        uniform vec4 uGroundAmbient;
        uniform vec4 uDirAmbient;
        uniform vec4 uArtificialUp;
        uniform vec4 uArtificialDown;
        uniform vec4 uFog;
        uniform vec4 uEye;
        #ifdef HDR
        layout(location = 0) out vec4 fragColor;
        layout(location = 1) out vec4 gAlbedo;
        layout(location = 2) out vec4 gNormal;
        layout(location = 3) out vec4 gSpecular;
        #else
        out vec4 fragColor;
        #endif

        vec3 perturb(vec3 n, vec3 p, vec2 uv) {
            vec2 xy = texture(uNormalTex, uv).xy * 2.0 - 1.0 + gDetailNormal;
            xy.y = -xy.y;
            vec3 m = vec3(xy * max(uBumpiness, 0.001), sqrt(abs(1.0 - dot(xy, xy))));
            vec3 dp1 = dFdx(p);
            vec3 dp2 = dFdy(p);
            vec2 duv1 = dFdx(uv);
            vec2 duv2 = dFdy(uv);
            vec3 dp2perp = cross(dp2, n);
            vec3 dp1perp = cross(n, dp1);
            vec3 t = dp2perp * duv1.x + dp1perp * duv2.x;
            vec3 b = dp2perp * duv1.y + dp1perp * duv2.y;
            float len = max(dot(t, t), dot(b, b));
            if (len < 1e-20) return n;
            float inv = inversesqrt(len);
            return normalize(mat3(t * inv, b * inv, n) * m);
        }

        float hairG(float b, float theta) {
            return exp(-0.5 * theta * theta / (b * b)) / (2.5066283 * b);
        }

        float hairF(float c) {
            return 0.046461 + (1.0 - 0.046461) * pow(1.0 - c, 5.0);
        }

        vec3 hairT(vec3 colour, float p) {
            vec3 lc = log(max(colour, vec3(0.0001)));
            return exp(-0.0478501 * lc * lc * p);
        }

        vec3 hairLight(vec3 colour, vec3 t, vec3 v, vec3 l, float rough, float scatter) {
            float vol = dot(v, l);
            float sinL = clamp(dot(t, l), -1.0, 1.0);
            float sinV = clamp(dot(t, v), -1.0, 1.0);
            float cosD = cos(0.5 * abs(asin(sinV) - asin(sinL)));
            vec3 lp = l - sinL * t;
            vec3 vp = v - sinV * t;
            float cosPhi = dot(lp, vp) * inversesqrt(dot(lp, lp) * dot(vp, vp) + 0.0001);
            float cosHalf = sqrt(clamp(0.5 + 0.5 * cosPhi, 0.0, 1.0));
            float np = 1.19 / cosD + 0.36 * cosD;
            float shift = 0.035;
            float r2 = rough * rough;
            vec3 s = vec3(hairG(r2 * 1.4142135 * cosHalf + 0.02, sinL + sinV + 2.0 * shift) * 0.25 * cosHalf * hairF(sqrt(clamp(0.5 + 0.5 * vol, 0.0, 1.0))));
            float a = 1.0 / np;
            float h = cosHalf * (1.0 + a * (0.6 - 0.8 * cosPhi));
            float fTT = hairF(cosD * sqrt(clamp(1.0 - h * h, 0.0, 1.0)));
            s += hairG(r2 * 0.5 + 0.02, sinL + sinV - shift) * exp(-3.65 * cosPhi - 3.98) * (1.0 - fTT) * (1.0 - fTT)
                * hairT(colour, 0.5 * sqrt(max(1.0 - h * h * a * a, 0.0)) / cosD * 2.0);
            float fTRT = hairF(cosD * 0.5);
            s += hairG(r2 * 2.0 + 0.02, sinL + sinV - 4.0 * shift) * exp(17.0 * cosPhi - 16.78) * (1.0 - fTRT) * (1.0 - fTRT) * fTRT
                * hairT(colour, 0.8 / cosD * 2.0);
            float kajiya = 1.0 - abs(sinL);
            vec3 fakeN = normalize(v - t * sinV);
            float ndl = clamp((dot(fakeN, l) + 1.0) * 0.25, 0.0, 1.0);
            s += sqrt(colour) * (mix(ndl, kajiya, 0.33) * scatter / 3.14159);
            return max(s, vec3(0.0));
        }

        uniform int uHairTables;
        uniform highp sampler3D uHairM;
        uniform highp sampler3D uHairN;
        uniform highp sampler2D uHairA;
        uniform highp sampler3D uHairP;

        const vec2 EnvTable[256] = vec2[256](
            vec2(0.8523, 0.9995),
            vec2(0.6112, 1.0000),
            vec2(0.4276, 1.0000),
            vec2(0.2910, 1.0000),
            vec2(0.1918, 1.0000),
            vec2(0.1217, 1.0000),
            vec2(0.0738, 1.0000),
            vec2(0.0423, 1.0000),
            vec2(0.0226, 1.0000),
            vec2(0.0111, 1.0000),
            vec2(0.0048, 1.0000),
            vec2(0.0018, 1.0000),
            vec2(0.0005, 1.0000),
            vec2(0.0001, 1.0000),
            vec2(0.0000, 1.0000),
            vec2(0.0000, 1.0000),
            vec2(0.7874, 0.9554),
            vec2(0.6006, 0.9946),
            vec2(0.4239, 0.9981),
            vec2(0.2898, 0.9995),
            vec2(0.1913, 0.9995),
            vec2(0.1215, 0.9995),
            vec2(0.0739, 1.0000),
            vec2(0.0425, 1.0000),
            vec2(0.0228, 1.0000),
            vec2(0.0112, 1.0000),
            vec2(0.0049, 1.0000),
            vec2(0.0018, 1.0000),
            vec2(0.0005, 1.0000),
            vec2(0.0001, 1.0000),
            vec2(0.0000, 1.0000),
            vec2(0.0000, 1.0000),
            vec2(0.6385, 0.8877),
            vec2(0.5464, 0.9605),
            vec2(0.4035, 0.9840),
            vec2(0.2820, 0.9932),
            vec2(0.1885, 0.9961),
            vec2(0.1206, 0.9967),
            vec2(0.0739, 0.9977),
            vec2(0.0430, 0.9992),
            vec2(0.0233, 0.9995),
            vec2(0.0115, 0.9995),
            vec2(0.0051, 0.9995),
            vec2(0.0019, 0.9995),
            vec2(0.0006, 0.9995),
            vec2(0.0001, 0.9994),
            vec2(0.0000, 1.0000),
            vec2(0.0000, 1.0000),
            vec2(0.5192, 0.8964),
            vec2(0.4482, 0.9074),
            vec2(0.3549, 0.9482),
            vec2(0.2589, 0.9704),
            vec2(0.1784, 0.9815),
            vec2(0.1169, 0.9870),
            vec2(0.0734, 0.9916),
            vec2(0.0434, 0.9938),
            vec2(0.0241, 0.9959),
            vec2(0.0123, 0.9964),
            vec2(0.0056, 0.9970),
            vec2(0.0023, 0.9975),
            vec2(0.0008, 0.9981),
            vec2(0.0002, 0.9991),
            vec2(0.0000, 0.9987),
            vec2(0.0000, 0.9979),
            vec2(0.4148, 0.9194),
            vec2(0.3520, 0.8836),
            vec2(0.2877, 0.9062),
            vec2(0.2201, 0.9328),
            vec2(0.1584, 0.9524),
            vec2(0.1081, 0.9660),
            vec2(0.0697, 0.9741),
            vec2(0.0426, 0.9802),
            vec2(0.0244, 0.9839),
            vec2(0.0130, 0.9862),
            vec2(0.0063, 0.9879),
            vec2(0.0027, 0.9873),
            vec2(0.0010, 0.9897),
            vec2(0.0003, 0.9911),
            vec2(0.0001, 0.9923),
            vec2(0.0000, 0.9929),
            vec2(0.3255, 0.9367),
            vec2(0.2733, 0.8865),
            vec2(0.2245, 0.8835),
            vec2(0.1766, 0.8992),
            vec2(0.1321, 0.9181),
            vec2(0.0937, 0.9344),
            vec2(0.0630, 0.9462),
            vec2(0.0403, 0.9541),
            vec2(0.0242, 0.9599),
            vec2(0.0135, 0.9663),
            vec2(0.0070, 0.9718),
            vec2(0.0033, 0.9757),
            vec2(0.0013, 0.9774),
            vec2(0.0005, 0.9802),
            vec2(0.0001, 0.9818),
            vec2(0.0000, 0.9830),
            vec2(0.2532, 0.9474),
            vec2(0.2112, 0.8970),
            vec2(0.1727, 0.8770),
            vec2(0.1371, 0.8760),
            vec2(0.1052, 0.8845),
            vec2(0.0771, 0.8927),
            vec2(0.0539, 0.9042),
            vec2(0.0359, 0.9175),
            vec2(0.0226, 0.9281),
            vec2(0.0132, 0.9350),
            vec2(0.0073, 0.9425),
            vec2(0.0037, 0.9479),
            vec2(0.0016, 0.9533),
            vec2(0.0006, 0.9575),
            vec2(0.0002, 0.9624),
            vec2(0.0000, 0.9643),
            vec2(0.1969, 0.9531),
            vec2(0.1627, 0.9039),
            vec2(0.1323, 0.8734),
            vec2(0.1052, 0.8564),
            vec2(0.0814, 0.8468),
            vec2(0.0608, 0.8539),
            vec2(0.0438, 0.8628),
            vec2(0.0301, 0.8718),
            vec2(0.0197, 0.8831),
            vec2(0.0123, 0.8936),
            vec2(0.0071, 0.9036),
            vec2(0.0038, 0.9119),
            vec2(0.0019, 0.9192),
            vec2(0.0008, 0.9251),
            vec2(0.0003, 0.9303),
            vec2(0.0001, 0.9350),
            vec2(0.1538, 0.9548),
            vec2(0.1257, 0.9040),
            vec2(0.1013, 0.8636),
            vec2(0.0802, 0.8312),
            vec2(0.0621, 0.8227),
            vec2(0.0470, 0.8192),
            vec2(0.0344, 0.8234),
            vec2(0.0243, 0.8300),
            vec2(0.0165, 0.8382),
            vec2(0.0107, 0.8461),
            vec2(0.0065, 0.8546),
            vec2(0.0037, 0.8614),
            vec2(0.0019, 0.8686),
            vec2(0.0009, 0.8766),
            vec2(0.0003, 0.8830),
            vec2(0.0001, 0.8895),
            vec2(0.1212, 0.9533),
            vec2(0.0977, 0.8966),
            vec2(0.0777, 0.8456),
            vec2(0.0610, 0.8151),
            vec2(0.0472, 0.7979),
            vec2(0.0360, 0.7907),
            vec2(0.0266, 0.7875),
            vec2(0.0192, 0.7864),
            vec2(0.0133, 0.7891),
            vec2(0.0088, 0.7921),
            vec2(0.0056, 0.7965),
            vec2(0.0033, 0.8032),
            vec2(0.0018, 0.8096),
            vec2(0.0009, 0.8161),
            vec2(0.0004, 0.8223),
            vec2(0.0001, 0.8291),
            vec2(0.0968, 0.9495),
            vec2(0.0766, 0.8830),
            vec2(0.0600, 0.8253),
            vec2(0.0468, 0.7947),
            vec2(0.0362, 0.7746),
            vec2(0.0275, 0.7598),
            vec2(0.0205, 0.7486),
            vec2(0.0148, 0.7417),
            vec2(0.0105, 0.7363),
            vec2(0.0071, 0.7353),
            vec2(0.0046, 0.7371),
            vec2(0.0028, 0.7383),
            vec2(0.0016, 0.7417),
            vec2(0.0008, 0.7456),
            vec2(0.0004, 0.7497),
            vec2(0.0001, 0.7547),
            vec2(0.0784, 0.9437),
            vec2(0.0605, 0.8640),
            vec2(0.0468, 0.8066),
            vec2(0.0363, 0.7724),
            vec2(0.0278, 0.7460),
            vec2(0.0211, 0.7244),
            vec2(0.0157, 0.7076),
            vec2(0.0114, 0.6930),
            vec2(0.0082, 0.6854),
            vec2(0.0056, 0.6782),
            vec2(0.0037, 0.6729),
            vec2(0.0023, 0.6696),
            vec2(0.0014, 0.6687),
            vec2(0.0007, 0.6685),
            vec2(0.0003, 0.6695),
            vec2(0.0001, 0.6708),
            vec2(0.0645, 0.9361),
            vec2(0.0485, 0.8407),
            vec2(0.0370, 0.7836),
            vec2(0.0283, 0.7447),
            vec2(0.0215, 0.7119),
            vec2(0.0162, 0.6853),
            vec2(0.0120, 0.6617),
            vec2(0.0088, 0.6459),
            vec2(0.0063, 0.6301),
            vec2(0.0043, 0.6179),
            vec2(0.0029, 0.6084),
            vec2(0.0019, 0.6008),
            vec2(0.0011, 0.5945),
            vec2(0.0006, 0.5895),
            vec2(0.0003, 0.5861),
            vec2(0.0001, 0.5835),
            vec2(0.0539, 0.9270),
            vec2(0.0394, 0.8180),
            vec2(0.0296, 0.7591),
            vec2(0.0223, 0.7134),
            vec2(0.0168, 0.6754),
            vec2(0.0125, 0.6421),
            vec2(0.0093, 0.6175),
            vec2(0.0068, 0.5937),
            vec2(0.0048, 0.5746),
            vec2(0.0034, 0.5590),
            vec2(0.0023, 0.5442),
            vec2(0.0015, 0.5317),
            vec2(0.0009, 0.5215),
            vec2(0.0005, 0.5121),
            vec2(0.0003, 0.5044),
            vec2(0.0001, 0.4975),
            vec2(0.0457, 0.9166),
            vec2(0.0324, 0.7979),
            vec2(0.0239, 0.7313),
            vec2(0.0178, 0.6790),
            vec2(0.0132, 0.6347),
            vec2(0.0098, 0.5997),
            vec2(0.0071, 0.5679),
            vec2(0.0052, 0.5417),
            vec2(0.0037, 0.5199),
            vec2(0.0026, 0.4989),
            vec2(0.0018, 0.4812),
            vec2(0.0012, 0.4658),
            vec2(0.0007, 0.4514),
            vec2(0.0004, 0.4391),
            vec2(0.0002, 0.4276),
            vec2(0.0001, 0.4174),
            vec2(0.0393, 0.9050),
            vec2(0.0269, 0.7754),
            vec2(0.0194, 0.7023),
            vec2(0.0142, 0.6430),
            vec2(0.0104, 0.5938),
            vec2(0.0076, 0.5540),
            vec2(0.0056, 0.5196),
            vec2(0.0040, 0.4909),
            vec2(0.0029, 0.4641),
            vec2(0.0020, 0.4416),
            vec2(0.0014, 0.4215),
            vec2(0.0009, 0.4031),
            vec2(0.0006, 0.3867),
            vec2(0.0003, 0.3719),
            vec2(0.0002, 0.3580),
            vec2(0.0001, 0.3458)
        );

        vec2 envTable(float nv, float y) {
            float px = clamp(nv * 16.0 - 0.5, 0.0, 15.0);
            float py = clamp(y * 16.0 - 0.5, 0.0, 15.0);
            int x0 = int(floor(px));
            int y0 = int(floor(py));
            int x1 = min(x0 + 1, 15);
            int y1 = min(y0 + 1, 15);
            float fx = px - float(x0);
            float fy = py - float(y0);
            vec2 a = mix(EnvTable[y0 * 16 + x0], EnvTable[y0 * 16 + x1], fx);
            vec2 b = mix(EnvTable[y1 * 16 + x0], EnvTable[y1 * 16 + x1], fx);
            return mix(a, b, fy);
        }

        vec3 octahedral(vec2 e) {
            vec3 n = vec3(e, 1.0 - abs(e.x) - abs(e.y));
            if (n.z < 0.0) n.xy = (1.0 - abs(n.yx)) * vec2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
            return normalize(n);
        }

        vec3 hairGame(vec3 colour, vec3 t, vec3 n, vec3 root, vec3 v, vec3 l, float g0, float y, float e) {
            vec3 c = normalize(cross(n, t));
            float sinO = clamp(dot(v, t), -1.0, 1.0);
            float sinI = clamp(dot(l, t), -1.0, 1.0);
            float ln = dot(l, n);
            float lc = dot(l, c);
            float vn = dot(v, n);
            float vc = dot(v, c);
            float cosPhi = clamp((ln * vn + lc * vc) / sqrt(max((vn * vn + vc * vc) * (ln * ln + lc * lc), 0.000001)), -1.0, 1.0);
            float h = clamp(vc / sqrt(max(0.000001, 1.0 - sinO * sinO)), -1.0, 1.0);
            vec4 a = textureLod(uHairA, vec2(clamp(sinO * sinO, 0.0, 1.0), 0.5), 0.0);
            float f = a.r;
            vec3 lcol = log(max(colour, vec3(0.0000001)));
            vec3 tt0 = exp(-0.0478501 * lcol * lcol * a.a);
            vec3 tt = (1.0 - f) * (1.0 - f) * tt0;
            vec3 trt = (f * tt0) * tt;
            vec3 res = (f * tt0) * trt / max(vec3(0.0001), vec3(1.0) - f * tt0);
            float pz = 1.0 - g0;
            vec3 pc = vec3(
                textureLod(uHairP, vec3(colour.r, y, pz), 0.0).r,
                textureLod(uHairP, vec3(colour.g, y, pz), 0.0).r,
                textureLod(uHairP, vec3(colour.b, y, pz), 0.0).r);
            float z0 = 1.0 - g0;
            float zb = 0.375 + 0.25 * z0;
            float zc = 0.25 + 0.5 * z0;
            vec2 muv = vec2(0.5 + 0.5 * sinI, 0.5 + 0.5 * sinO);
            vec4 m0 = textureLod(uHairM, vec3(muv, z0), 0.0);
            vec4 mb = textureLod(uHairM, vec3(muv, zb), 0.0);
            vec4 mc = textureLod(uHairM, vec3(muv, zc), 0.0);
            float tphi = 0.5 + 0.5 * cosPhi;
            float nx = clamp(abs(sinO) * abs(sinO) * abs(sinO), 0.0, 1.0);
            vec3 n1 = textureLod(uHairN, vec3(nx, 0.515873 + 0.484127 * tphi, 0.5 + 0.5 * h), 0.0).rgb;
            vec3 n2 = textureLod(uHairN, vec3(nx, 0.484127 * tphi, 0.5 + 0.5 * h), 0.0).rgb;
            float cosI = sqrt(clamp(1.0 - sinI * sinI, 0.0, 1.0));
            float nr = mix(n1.r, cosI / 3.14159265, 0.333);
            float ntrt = mix(n1.b, cosI, 0.25);
            float nr2 = mix(n2.r, nr, 0.333);
            float ng2 = mix(n2.g, n1.g, 0.333);
            float nb2 = mix(n2.b, ntrt, 0.25);
            vec3 q = tt * y;
            float inv2pi = 0.15915494;
            vec3 s0 = tt * ng2 * m0.g + trt * nb2 * m0.b + res * m0.a * inv2pi;
            vec3 sc = vec3(f * nr * mc.r) + tt * n1.g * mc.g + trt * ntrt * mc.b + res * mc.a * inv2pi;
            vec3 sb = q * q * cosI * inv2pi + (vec3(f * mb.r) + tt * mb.g + trt * mb.b + res * mb.a) * inv2pi;
            vec3 coloured = pc * (s0 + q * sc + q * q * sb);
            float w = (clamp(dot(root, l), 0.0, 1.0) * clamp(1.0 + cosPhi, 0.0, 1.0) * (1.0 - e) + e) * (1.5 - 0.5 * e);
            return max(w * (coloured * colour / max(colour, vec3(0.000001)) + vec3(f * m0.r * nr2)), vec3(0.0));
        }

        float hairAmbient(vec3 t, vec3 v, float g0, float o) {
            float sinO = clamp(dot(v, t), -1.0, 1.0);
            float cosO = sqrt(max(1.0 - sinO * sinO, 0.0));
            float f = textureLod(uHairA, vec2(clamp(sinO * sinO, 0.0, 1.0), 0.5), 0.0).r;
            return (0.31831 + 0.68169 * exp(-7.21348 * g0 * (1.0 - 0.5 * ((1.0 - f) + cosO)))) * (0.195 + 0.91 * o);
        }

        uniform int uModelSky;
        const vec3 ModelSkyTop = vec3(0.25, 0.45, 0.85);
        const vec3 ModelSkyHorizon = vec3(0.75, 0.82, 0.9);
        const vec3 ModelSun = vec3(1.0, 0.95, 0.88);
        const float ModelAmbient = 0.9;
        const float ModelBounce = 0.5;
        const float GroundAlbedo = 0.15;

        vec3 neutralColour(vec3 c, float k) {
            return mix(c, vec3(dot(c, vec3(0.2126, 0.7152, 0.0722))), k);
        }

        vec3 modelGround() {
            vec3 sunOnGround = ModelSun * (max(normalize(uLight.xyz).y, 0.0) * 3.0 / 3.14159);
            vec3 g = vec3(0.185, 0.19, 0.20) * (sunOnGround + neutralColour(ModelSkyTop, 0.8) * ModelAmbient);
            vec3 w = vec3(0.2126, 0.7152, 0.0722);
            return g * min(1.0, 0.6 * dot(ModelSkyHorizon, w) / max(dot(g, w), 0.00001));
        }

        float sunGlow(float s, float n, float amp, float a) {
            float k = 1.0 / (1.0 + 0.5 * n * a * a);
            return amp * k * pow(s, n * k);
        }

        vec3 modelEnvironment(vec3 d, float blur) {
            float a = blur * blur;
            float y = clamp(d.y, -1.0, 1.0);
            float t = mix(max(y, 0.0), 0.35, min(a * 1.5, 1.0));
            vec3 c = mix(ModelSkyHorizon, ModelSkyTop, pow(t, 0.6));
            float s = max(dot(d, normalize(uLight.xyz)), 0.0);
            c += ModelSun * (sunGlow(s, 8.0, 0.15, a) + sunGlow(s, 160.0, 0.45, a));
            vec3 g = mix(modelGround(), ModelSkyHorizon, 0.1 * exp(min(y, 0.0) * 12.0) * (1.0 - min(a * 1.5, 1.0)));
            float w = 0.006 + 1.5 * a;
            return mix(g, c, smoothstep(-w, w, y));
        }

        vec3 modelSkyLight(vec3 n) {
            return mix(neutralColour(ModelSkyHorizon, 0.8) * 0.6, neutralColour(ModelSkyTop, 0.8), n.y * 0.5 + 0.5) * ModelAmbient;
        }

        vec3 modelAmbient(vec3 n) {
            vec3 l = normalize(uLight.xyz);
            vec3 sunOnGround = ModelSun * (3.0 * max(l.y, 0.0) / 3.14159);
            vec3 ground = GroundAlbedo * (sunOnGround + modelSkyLight(vec3(0.0, 1.0, 0.0)));
            float below = 0.5 - 0.5 * clamp(n.y, -1.0, 1.0);
            vec3 sky = modelSkyLight(n) * (1.0 - 0.8 * smoothstep(0.0, 1.0, -n.y));
            return sky + ground * below + sunOnGround * (GroundAlbedo * ModelBounce);
        }

        vec3 skyAround(vec3 d) {
            if (uSkyLight == 1) return skyIrradiance(d);
            if (uModelSky == 1) return modelAmbient(d);
            return mix(uGroundAmbient.rgb, uSkyAmbient.rgb, clamp(d.y, -1.0, 1.0) * 0.5 + 0.5);
        }

        vec3 environmentAround(vec3 d, float blur) {
            if (uSkyLight == 1) return skyRadiance(d, blur);
            if (uModelSky == 1) return modelEnvironment(d, blur);
            return skyAround(d);
        }

        vec3 strandLight(vec3 colour, vec3 t, vec3 v, vec3 l, vec3 sun, float shadow) {
            bool ramped = vRamp.x >= 0.0;
            float g0 = ramped ? clamp(vRamp.x, 0.0, 1.0) : 0.33;
            float e = ramped ? clamp(vRamp.y, 0.0, 1.0) : 0.5;
            float profile = ramped ? clamp(vRamp.z, 0.0, 1.0) : 1.0;
            if (uHairTables == 0)
                return hairLight(colour, t, v, l, ramped ? clamp(1.0 - g0, 0.12, 0.85) : 0.33, ramped ? clamp(e, 0.15, 0.9) : 0.5) * sun * shadow
                    + sqrt(colour) * 0.4 * uSkyAmbient.rgb * (ramped ? 0.65 + 0.35 * profile : 1.0);
            vec3 side = normalize(cross(t, v));
            vec2 q = floor(gl_FragCoord.xy) + vec2(5.58824 * mod(uFrameIndex, 64.0));
            float u = 2.0 * fract(52.9829 * fract(0.0671106 * q.x + 0.00583715 * q.y)) - 1.0;
            vec3 tube = normalize(side * u + cross(side, t) * sqrt(max(1.0 - u * u, 0.0)));
            vec3 root = octahedral(vUv1);
            root = normalize(mat3(uModelNormal) * root);
            float y = ramped ? 0.5 + 0.4 * profile : 0.6067;
            vec3 sky = skyAround(t);
            if (uStrandPiece.y > 0.5) {
                float rs = clamp(g0, 0.05, 1.0);
                vec3 f0s = vec3(0.046461 * clamp(uStrandPiece.z, 0.0, 1.0));
                float nls = max(dot(tube, l), 0.0);
                float nvs = max(dot(tube, v), 0.001);
                vec3 hs = normalize(v + l);
                float nhs = max(dot(tube, hs), 0.0);
                float a2s = rs * rs * rs * rs;
                float dds = nhs * nhs * (a2s - 1.0) + 1.0;
                float ks = (rs + 1.0) * (rs + 1.0) / 8.0;
                float gs = (nls / (nls * (1.0 - ks) + ks)) * (nvs / (nvs * (1.0 - ks) + ks));
                vec3 frs = f0s + (1.0 - f0s) * pow(1.0 - max(dot(hs, v), 0.0), 5.0);
                vec3 specs = a2s / (3.14159 * dds * dds) * gs * frs / max(4.0 * nls * nvs, 0.001);
                float shade = uShadowOn > 0.5 ? shadow : smoothstep(-0.35, 0.35, dot(root, l));
                return ((1.0 - frs) * colour / 3.14159 + specs) * sun * nls * shade + sky * (colour + f0s);
            }
            vec3 direct = hairGame(colour, t, tube, root, v, l, g0, y, e) * sun;
            float o = sqrt((ramped ? floor(15.0 * profile + 0.5) / 15.0 : 1.0) * strandOpenness());
            float m = max(0.001, (1.0 - g0) * (1.0 - g0));
            float nv = max(abs(dot(v, tube)), 0.0001);
            float rg = 1.0 - g0;
            vec2 env = envTable(nv, 0.5 + 0.5 * rg);
            float eg = max(env.y, 0.001);
            float f0 = 0.046461 * (ramped ? max(0.5, uStrandPiece.z) : 1.0);
            float fenv = clamp((0.3 + 1.4 * o) * mix(0.55 + 0.65 * m, 1.4 + 0.16 * m, m) * (env.x * (1.0 - f0) + eg * f0), 0.0, 1.0);
            vec3 spec = environmentAround(reflect(-v, tube), clamp(rg, 0.0, 1.0)) * ModelAmbient * fenv * (1.0 + (1.0 / eg - 1.0) * f0);
            vec3 ambient = sky * colour * hairAmbient(t, v, g0, o) * (1.0 - fenv) + spec;
            return direct * shadow + ambient;
        }

        float weaveGain(float g) {
            return g < 0.5 ? 0.1 + 1.8 * g : 1.0 + 0.5 * (g - 0.5);
        }

        float charlieL(float x, float r) {
            float t = (1.0 - r) * (1.0 - r);
            float a = 25.3245 - 3.7772 * t;
            float b = 3.32435 + 0.50552 * t;
            float c = 0.16801 + 0.03022 * t;
            float d = -1.27393 - 0.70367 * t;
            float e = -4.85967 + 0.53913 * t;
            return a / (1.0 + b * pow(max(x, 0.0001), c)) + d * x + e;
        }

        float charlieLambda(float c, float r) {
            return c < 0.5 ? exp(charlieL(c, r)) : exp(2.0 * charlieL(0.5, r) - charlieL(1.0 - c, r));
        }

        float charlieDistribution(float alpha, float ndh) {
            float inv = 1.0 / max(alpha, 0.04);
            float sin2 = max(1.0 - ndh * ndh, 0.0078125);
            return (2.0 + inv) * pow(sin2, 0.5 * inv) / 6.2831853;
        }

        void main() {
            vec4 base = uHasTex == 1 ? (uUseArray == 1 ? texture(uTexArray, vec3(vUv, vUv1.x)) : texture(uTex, vUv)) : vec4(0.62, 0.64, 0.68, 1.0);
            if (uLayers > 0) {
                vec4 w = mix(vTint, texture(uMask, vUv), vTint.a);
                vec3 l0 = texture(uLayer0, vUv1).rgb;
                vec3 l1 = uLayers > 1 ? texture(uLayer1, vUv1).rgb : l0;
                vec3 l2 = uLayers > 2 ? texture(uLayer2, vUv1).rgb : l0;
                vec3 l3 = uLayers > 3 ? texture(uLayer3, vUv1).rgb : l2;
                vec3 near = mix(l0, l1, w.b);
                vec3 far = mix(l2, l3, w.b);
                base = vec4(mix(near, far, w.g), 1.0);
            }
            if (uCornea == 1 && uHasTex == 1 && base.a > 0.05) {
                vec3 cv = normalize(uEye.xyz - vWorld);
                vec3 cn = normalize(vNormal);
                vec3 cp2 = cross(dFdy(vWorld), cn);
                vec3 cp1 = cross(cn, dFdx(vWorld));
                vec2 cu1 = dFdx(vUv);
                vec2 cu2 = dFdy(vUv);
                vec3 ct = cp2 * cu1.x + cp1 * cu2.x;
                vec3 cb = cp2 * cu1.y + cp1 * cu2.y;
                float clen = max(dot(ct, ct), dot(cb, cb));
                if (clen > 1e-20) {
                    float cinv = inversesqrt(clen);
                    vec3 vt = vec3(dot(cv, ct * cinv), dot(cv, cb * cinv), max(dot(cv, cn), 0.05));
                    float eta = 0.7518797;
                    float sin2 = eta * eta * max(1.0 - vt.z * vt.z, 0.0);
                    float cosT = sqrt(max(1.0 - sin2, 0.05));
                    vec2 bend = -(eta * vt.xy) / cosT;
                    float height = clamp((base.a - 0.05) * 1.05263, 0.0, 1.0);
                    vec4 iris = texture(uTex, vUv + bend * (0.045 * height));
                    base.rgb = mix(base.rgb, iris.rgb, clamp(base.a * 2.0, 0.0, 1.0));
                }
            }
            if (uCornea == 1) base.a = 1.0;
            if (uLayers == 0) base.rgb *= vTint.rgb;
            if (uCutout == 1 && base.a <= (uBillboard == 1 ? 0.25 : uAlphaRef)) discard;
            if (uCoverage == 1 && uStrand == 0) {
                if (base.a <= 0.0) discard;
                base.a = clamp(base.a * 7.0, 0.0, 1.0) * vAlpha;
            }
            if (uBlend == 1) {
                if (base.a <= 0.0) discard;
                base.a *= vAlpha;
            }
            vec3 albedo = uGammaSpace == 1 ? base.rgb : pow(base.rgb, vec3(2.2));
            if (uWeave.w > 0.5) {
                float wc = cos(uWeave.y), ws = sin(uWeave.y);
                highp vec2 wp = vUv1 * uWeave.x;
                float wg = texture(uLayer3, vec2(wp.x * wc - wp.y * ws, wp.x * ws + wp.y * wc)).g;
                albedo *= mix(1.0, weaveGain(wg) / weaveGain(uWeave.z), base.a);
                base.a = 1.0;
            }
            if (uSkinDetail == 1) {
                vec2 tiling = uDetailSettings.zw;
                vec2 p = vUv * tiling;
                vec2 gx = dFdx(p), gy = dFdy(p);
                ivec2 size = textureSize(uLayer0, 0);
                vec2 at = vUv * vec2(size) - 0.5;
                ivec2 a0 = clamp(ivec2(floor(at)), ivec2(0), size - 1);
                ivec2 a1 = clamp(a0 + 1, ivec2(0), size - 1);
                vec4 g = vec4(texelFetch(uLayer0, a0, 0).g, texelFetch(uLayer0, ivec2(a1.x, a0.y), 0).g, texelFetch(uLayer0, ivec2(a0.x, a1.y), 0).g, texelFetch(uLayer0, a1, 0).g);
                int r0 = min(int(min(min(g.x, g.y), min(g.z, g.w)) * 255.0 + 0.5) >> 4, 15);
                int r1 = min(int(max(max(g.x, g.y), max(g.z, g.w)) * 255.0 + 0.5) >> 4, 15);
                float lod = clamp(log2(max(max(length(gx), length(gy)) * 256.0, 1e-6)), 0.0, 8.0);
                float hh = 0.5 * exp2(ceil(lod)) / 256.0;
                vec2 f = clamp(fract(p), vec2(hh), vec2(1.0 - hh));
                vec2 q0 = (vec2(float(r0 & 3), float(r0 >> 2)) + f) * 0.25;
                vec2 q1 = (vec2(float(r1 & 3), float(r1 >> 2)) + f) * 0.25;
                vec2 nn = textureLod(uLayer1, q0, lod).rg;
                float cc = textureLod(uLayer2, q0, lod).r;
                if (r1 != r0) {
                    nn = 0.5 * (nn + textureLod(uLayer1, q1, lod).rg);
                    cc = 0.5 * (cc + textureLod(uLayer2, q1, lod).r);
                }
                float mask = texture(uLayer0, vUv).r;
                gDetailNormal = uDetailSettings.y * mask * (nn * 2.0 - 1.0);
                albedo *= clamp(1.0 + uDetailSettings.x * mask * (cc * 2.0 - 1.0), 0.0, 1.0);
            }

            vec3 v = normalize(uEye.xyz - vWorld);
            vec3 n = normalize(vNormal);
            vec3 strand = n;
            if (uStrand == 1) n = normalize(v - strand * dot(strand, v));
            if (dot(n, v) < 0.0) n = -n;
            if (uHasNormal == 1) n = perturb(n, vWorld - uEye.xyz, vUv);

            vec3 key = normalize(uLight.xyz);
            float reach = uStrand == 1 ? 3.0 : 1.0;
            vec3 worldDx = dFdx(vWorld) * reach;
            vec3 worldDy = dFdy(vWorld) * reach;
            float sun = uShadowSplit < 1.5 ? modelShadow(vWorld, worldDx, worldDy) : shadowAt(vWorld);
            float shade = dot(n, key) > 0.0 || uStrand == 1 ? sun : 1.0;
            float dKey = max(dot(n, key), 0.0) * shade;
            float dFill = max(dot(n, normalize(uFill.xyz)), 0.0) * uFill.w;
            float up = n.y * 0.5 + 0.5;
            vec3 ambient = mix(uGroundAmbient.rgb, uSkyAmbient.rgb, up);
            if (uVertexAo > 0.5) {
                float natural = uLayers == 0 ? vTint.a : 1.0;
                float artificial = uLayers == 0 ? clamp(vUv1.y, 0.0, 1.0) : 0.0;
                ambient = ambient * natural + uDirAmbient.rgb + mix(uArtificialDown.rgb, uArtificialUp.rgb, up) * artificial;
            }
            vec3 h = normalize(key + v);
            float spec = pow(max(dot(n, h), 0.0), 48.0) * 0.22 * step(0.0, dKey);
            float specMask = 0.0;
            if (uVertexAo > 0.5) {
                float sx = uHasSpec == 1 ? texture(uSpecTex, vUv).x : 0.1;
                specMask = sx * sx * uSpecIntensity;
                float specb = clamp(dot(reflect(-v, n), key), 0.0, 1.0);
                spec = 0.00006 * max(exp(specb * 10.0) - 1.0, 0.0) * sx * sx * uSpecIntensity;
            }
            float rim = pow(1.0 - max(dot(n, v), 0.0), 3.0) * 0.12 * (1.0 - uVertexAo);

            vec3 color = albedo * (ambient + uLightColor.rgb * dKey + vec3(0.55, 0.65, 0.8) * dFill)
                + uLightColor.rgb * spec * shade + ambient * rim;
            if (uSkin == 1 || uModelSky == 1 && uStrand == 0) {
                vec4 sp = (uSkin == 1 || uCornea == 1 || uMetalRough == 1) && uHasSpec == 1 ? texture(uSpecTex, vUv) : vec4(0.0, 0.75, 1.0, 1.0);
                float rough = clamp(sp.g, 0.04, 1.0);
                float metal = uMetalRough == 1 ? sp.b : 0.0;
                vec3 hv = normalize(key + v);
                float ndl = max(dot(n, key), 0.0);
                float ndv = max(dot(n, v), 0.0001);
                float ndh = max(dot(n, hv), 0.0);
                float a2 = rough * rough * rough * rough;
                float dd = ndh * ndh * (a2 - 1.0) + 1.0;
                float distribution = a2 / (3.14159 * dd * dd);
                float kk = (rough + 1.0) * (rough + 1.0) / 8.0;
                float geometry = (ndl / (ndl * (1.0 - kk) + kk)) * (ndv / (ndv * (1.0 - kk) + kk));
                float amax = max(albedo.r, max(albedo.g, albedo.b));
                float f0s = uCornea == 1 ? 0.02504 : uSkin == 1 ? 0.04 * (uHasSpec == 1 ? uSpecIntensity : 1.0) * clamp((amax - 0.0015176) / (0.0069954 - 0.0015176), 0.0, 1.0) : 0.04;
                vec3 f0 = mix(vec3(f0s), albedo, metal);
                vec3 fresnel = f0 + (1.0 - f0) * pow(1.0 - max(dot(hv, v), 0.0), 5.0);
                vec3 specular = distribution * geometry * fresnel / max(4.0 * ndl * ndv, 0.001);
                vec3 kd = (1.0 - fresnel) * (1.0 - metal);
                vec3 direct = (kd * albedo / 3.14159 + specular) * uLightColor.rgb * 3.0 * ndl * sun;
                vec2 et = envTable(ndv, rough);
                float eg = max(et.y, 0.001);
                vec3 reflectance = (et.x * (1.0 - f0) + et.y * f0) * (1.0 + (1.0 / eg - 1.0) * f0);
                color = direct + kd * albedo * skyAround(n) + environmentAround(reflect(-v, n), rough) * (uModelSky == 1 ? ModelAmbient : 1.0) * reflectance;
                if (uSheenRoughness > 0.0) {
                    vec3 sheen = mix(sqrt(max(albedo, vec3(0.0))), uSheen.rgb, uSheen.w);
                    float sr = clamp(uSheenRoughness, 0.08, 1.0);
                    float visible = 1.0 / (1.0 + charlieLambda(ndl, sr) + charlieLambda(ndv, sr));
                    vec3 sheenDirect = sheen * (charlieDistribution(sr * sr, ndh) * visible / max(4.0 * ndl * ndv, 0.02)) * uLightColor.rgb * 3.0 * ndl * sun;
                    vec3 sheenAmbient = sheen * (0.2 + 0.8 * pow(1.0 - ndv, 3.0)) * skyAround(n) * 0.5;
                    color = color * (1.0 - 0.25 * clamp(max(sheen.r, max(sheen.g, sheen.b)), 0.0, 1.0)) + sheenDirect + sheenAmbient;
                }
            }
            if (uLookOn == 1 && uLookModel >= 0 && uSkin == 0 && uStrand == 0) {
                color = surfaceColour(albedo, n, v, key, sun, ambient);
                base.a = surfaceAlpha(base.a, n, v);
            }
            color += albedo * uEmissive;
            if (uStrand == 1)
                color = strandLight(base.rgb, strand, v, key, uLightColor.rgb * 3.0, sun);
            color = sceneFog(color, length(uEye.xyz - vWorld));
            color = viewModeColour(color, base, n);
            float outAlpha = uBlend == 1 || uCoverage == 1 && uStrand == 0 ? base.a : 1.0;
            if (uStrand == 1 && uCoverage == 1 && vCover < 0.999) {
                float strandSeed = floor(fract(sin(dot(vUv1, vec2(12.9898, 78.233))) * 43758.5453) * 64.0);
                float shift = 5.588238 * mod(strandSeed + uFrameIndex + 37.0, 64.0);
                int kept = 0;
                for (int s = 0; s < 4; s++) {
                    vec2 q = gl_FragCoord.xy + vec2(shift + float(s) * 5.588, shift + float(s) * 9.123);
                    if (vCover >= fract(52.9829 * fract(0.0671106 * q.x + 0.00583715 * q.y))) kept++;
                }
                if (kept == 0) discard;
                outAlpha = float(kept) / 4.0;
            }
            fragColor = vec4(finish(color), outAlpha);
            #ifdef HDR
            gAlbedo = vec4(base.rgb, outAlpha);
            gNormal = vec4(n * 0.5 + 0.5, outAlpha);
            gSpecular = vec4(clamp(specMask, 0.0, 1.0), uStrand == 1 ? 1.0 : 0.0, 0.0, outAlpha);
            #endif
        }
        """;

    private const string DeferredLightVertexShader = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 iPosFalloff;
        layout(location = 2) in vec4 iDirType;
        layout(location = 3) in vec4 iColour;
        layout(location = 4) in vec4 iParams;
        uniform mat4 uVp;
        uniform int uShape;
        flat out vec4 vPosFalloff;
        flat out vec4 vDirType;
        flat out vec4 vColour;
        flat out vec4 vParams;
        vec3 perp(vec3 n) {
            vec3 a = abs(n);
            if (a.x < a.y && a.x < a.z) return cross(n, vec3(1.0, 0.0, 0.0));
            if (a.y < a.z) return cross(n, vec3(0.0, 1.0, 0.0));
            return cross(n, vec3(0.0, 0.0, 1.0));
        }
        void main() {
            vec3 p;
            if (uShape == 1) {
                vec3 d = normalize(iDirType.xyz);
                vec3 tx = normalize(perp(d));
                vec3 ty = cross(d, tx);
                float r = iPosFalloff.w * tan(iParams.z);
                p = iPosFalloff.xyz + (tx * aPos.x + ty * aPos.y) * r + d * (aPos.z * iPosFalloff.w);
            } else {
                p = iPosFalloff.xyz + aPos * iParams.w;
            }
            vPosFalloff = iPosFalloff;
            vDirType = iDirType;
            vColour = iColour;
            vParams = iParams;
            gl_Position = uVp * vec4(p, 1.0);
        }
        """;

    private const string DeferredLightFragmentShader = """
        flat in vec4 vPosFalloff;
        flat in vec4 vDirType;
        flat in vec4 vColour;
        flat in vec4 vParams;
        uniform highp sampler2D uDepth;
        uniform sampler2D uAlbedo;
        uniform sampler2D uNormal;
        uniform sampler2D uSpecular;
        uniform mat4 uInvVp;
        uniform vec3 uEye;
        uniform float uScale;
        uniform int uGammaSpace;
        out vec4 fragColor;
        void main() {
            ivec2 px = ivec2(gl_FragCoord.xy);
            float depth = texelFetch(uDepth, px, 0).r;
            if (depth <= 0.0) discard;
            vec2 ndc = gl_FragCoord.xy / vec2(textureSize(uDepth, 0)) * 2.0 - 1.0;
            vec4 wp = uInvVp * vec4(ndc, depth, 1.0);
            vec3 p = wp.xyz / wp.w;
            vec3 norm = normalize(texelFetch(uNormal, px, 0).xyz * 2.0 - 1.0);
            vec3 diffuse = texelFetch(uAlbedo, px, 0).rgb;
            if (uGammaSpace == 0) diffuse = pow(diffuse, vec3(2.2));
            float specular = texelFetch(uSpecular, px, 0).r;
            vec3 srpos = vPosFalloff.xyz - p;
            float falloff = vPosFalloff.w;
            int type = int(vDirType.w + 0.5);
            if (type == 4) {
                vec3 ext = vDirType.xyz * vParams.z;
                vec3 ab = -2.0 * ext;
                vec3 av = srpos - ext;
                float h = clamp(dot(av, ab) / max(dot(ab, ab), 1e-6), 0.0, 1.0);
                srpos = av - ab * h;
            }
            float ldist = length(srpos);
            if (ldist > falloff || ldist <= 0.0) discard;
            vec3 ldir = srpos / ldist;
            float pclit = clamp(dot(ldir, norm), 0.0, 1.0);
            float d = ldist / falloff;
            float lamt = clamp((1.0 - d) / (1.0 + d * d * vParams.x), 0.0, 1.0);
            if (type == 2) {
                float ang = acos(clamp(-dot(ldir, vDirType.xyz), -1.0, 1.0));
                if (ang > vParams.z) discard;
                lamt *= clamp(1.0 - (ang - vParams.y) / max(vParams.z - vParams.y, 1e-4), 0.0, 1.0);
            }
            pclit *= lamt;
            if (pclit <= 0.0) discard;
            vec3 refl = reflect(normalize(p - uEye), norm);
            float specp = max(exp(clamp(dot(refl, ldir), 0.0, 1.0) * 10.0) - 1.0, 0.0);
            vec3 lcol = vColour.rgb;
            vec3 spec = lcol * (0.00006 * specp * specular * lamt);
            fragColor = vec4((lcol * diffuse * pclit + spec) * uScale, 1.0);
        }
        """;

    private const string ToneFragmentShader = """
        uniform highp sampler2D uHdrScene;
        out vec4 fragColor;
        float gamutCompress(float d, float lim, float thr, float pwr) {
            if (d <= thr) return d;
            float s = (lim - thr) / pow(max(pow((1.0 - thr) / (lim - thr), -pwr) - 1.0, 1e-4), 1.0 / pwr);
            float nd = (d - thr) / max(s, 1e-4);
            return thr + s * nd / pow(1.0 + pow(max(nd, 0.0), pwr), 1.0 / pwr);
        }
        vec3 aces(vec3 x) {
            vec3 c = max(x, vec3(0.0));
            vec3 ap1 = vec3(
                0.59719 * c.r + 0.35458 * c.g + 0.04823 * c.b,
                0.07600 * c.r + 0.90834 * c.g + 0.01566 * c.b,
                0.02840 * c.r + 0.13383 * c.g + 0.83777 * c.b);
            float ach = max(ap1.r, max(ap1.g, ap1.b));
            if (ach > 1e-5) {
                float inv = 1.0 / ach;
                float dr = gamutCompress((ach - ap1.r) * inv, 1.147, 0.815, 1.2);
                float dg = gamutCompress((ach - ap1.g) * inv, 1.264, 0.803, 1.2);
                float db = gamutCompress((ach - ap1.b) * inv, 1.312, 0.880, 1.2);
                ap1 = vec3(ach - dr * ach, ach - dg * ach, ach - db * ach);
            }
            vec3 v = ap1 * 1.65;
            vec3 a = v * (v + 0.0245786) - 0.000090537;
            vec3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
            vec3 o = a / b;
            vec3 rgb = vec3(
                1.60475 * o.r - 0.53108 * o.g - 0.07367 * o.b,
                -0.10208 * o.r + 1.10813 * o.g - 0.00605 * o.b,
                -0.00327 * o.r - 0.07276 * o.g + 1.07602 * o.b);
            return clamp(rgb, vec3(0.0), vec3(1.0));
        }
        vec3 srgb(vec3 c) {
            return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
        }
        void main() {
            fragColor = vec4(srgb(aces(texelFetch(uHdrScene, ivec2(gl_FragCoord.xy), 0).rgb)), 1.0);
        }
        """;

    private const string LumSampleShader = """
        uniform highp sampler2D uSrc;
        out vec4 fragColor;
        void main() {
            vec2 size = vec2(textureSize(uSrc, 0));
            vec2 at = floor(gl_FragCoord.xy) / 81.0 * size;
            vec3 c = texelFetch(uSrc, ivec2(at), 0).rgb;
            fragColor = vec4(dot(c, vec3(0.299, 0.587, 0.114)), 0.0, 0.0, 1.0);
        }
        """;

    private const string LumReduceShader = """
        uniform highp sampler2D uSrc;
        out vec4 fragColor;
        void main() {
            ivec2 at = ivec2(gl_FragCoord.xy) * 3;
            float sum = 0.0;
            for (int x = 0; x < 3; x++)
                for (int y = 0; y < 3; y++)
                    sum += texelFetch(uSrc, at + ivec2(x, y), 0).r;
            fragColor = vec4(sum / 9.0, 0.0, 0.0, 1.0);
        }
        """;

    private const string LumAdaptShader = """
        uniform highp sampler2D uSrc;
        uniform highp sampler2D uPrevious;
        uniform float uBlend;
        out vec4 fragColor;
        void main() {
            float t = max(texelFetch(uSrc, ivec2(0), 0).r, 0.0);
            float c = max(texelFetch(uPrevious, ivec2(0), 0).r, 0.0);
            fragColor = vec4(c + (t - c) * uBlend, 0.0, 0.0, 1.0);
        }
        """;

    private const string BloomBrightShader = """
        uniform highp sampler2D uSrc;
        uniform highp sampler2D uLum;
        out vec4 fragColor;
        void main() {
            ivec2 size = textureSize(uSrc, 0);
            ivec2 at = clamp(ivec2(gl_FragCoord.xy) * 8 + ivec2(4, 3), ivec2(0), size - 1);
            vec3 c = texelFetch(uSrc, at, 0).rgb;
            float lum = max(texelFetch(uLum, ivec2(0), 0).r, 0.75);
            c = max(vec3(0.0), c - 50.0);
            c *= 0.72 / (lum + 0.001);
            c *= (1.0 + c / 1.5);
            c /= (1.0 + c);
            fragColor = vec4(c, 1.0);
        }
        """;

    private const string BloomBlurShader = """
        uniform highp sampler2D uSrc;
        uniform ivec2 uStep;
        uniform float uWeights[15];
        out vec4 fragColor;
        void main() {
            ivec2 size = textureSize(uSrc, 0);
            ivec2 at = ivec2(gl_FragCoord.xy);
            vec3 sum = vec3(0.0);
            for (int i = 0; i < 15; i++)
                sum += texelFetch(uSrc, clamp(at + uStep * (i - 7), ivec2(0), size - 1), 0).rgb * uWeights[i];
            fragColor = vec4(sum, 1.0);
        }
        """;

    private const string FinalPassShader = """
        uniform highp sampler2D uSrc;
        uniform highp sampler2D uLum;
        uniform highp sampler2D uBloom;
        uniform int uEncode;
        out vec4 fragColor;
        void main() {
            vec3 c = texelFetch(uSrc, ivec2(gl_FragCoord.xy), 0).rgb;
            float lum = min(max(texelFetch(uLum, ivec2(0), 0).r, 0.2), 10.0);
            vec3 bloom = texture(uBloom, gl_FragCoord.xy / vec2(textureSize(uSrc, 0))).rgb;
            c *= 0.72 / (lum + 0.001);
            c *= (1.0 + c / 1.5);
            c /= (1.0 + c);
            c += 0.6 * bloom;
            if (uEncode == 1) c = mix(c * 12.92, 1.055 * pow(max(c, vec3(0.0)), vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
            float noise = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
            c += (noise - 0.5) / 255.0;
            fragColor = vec4(c, 1.0);
        }
        """;

    private const string SkyVertexShader = """
        layout(location = 0) in vec2 aPos;
        out vec2 vNdc;
        void main() {
            vNdc = aPos;
            gl_Position = vec4(aPos, 0.0, 1.0);
        }
        """;

    private const string SkyFragmentShader = """
        in vec2 vNdc;
        uniform mat4 uInvVp;
        uniform vec4 uEye;
        uniform vec4 uSun;
        uniform vec4 uSunColor;
        uniform vec4 uZenith;
        uniform vec4 uHorizon;
        uniform vec4 uNight;
        out vec4 fragColor;

        float hash(vec3 p) {
            p = fract(p * 0.3183099 + 0.1);
            p *= 17.0;
            return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
        }

        float noise2(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            float a = hash(vec3(i, 1.0));
            float b = hash(vec3(i + vec2(1.0, 0.0), 1.0));
            float c = hash(vec3(i + vec2(0.0, 1.0), 1.0));
            float d = hash(vec3(i + vec2(1.0, 1.0), 1.0));
            return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
        }

        float clouds(vec2 p) {
            float v = 0.0;
            float w = 0.5;
            for (int k = 0; k < 5; k++) {
                v += w * noise2(p);
                p = p * 2.03 + vec2(17.1, 9.2);
                w *= 0.5;
            }
            return v;
        }

        void main() {
            vec4 far = uInvVp * vec4(vNdc, 1.0, 1.0);
            vec3 dir = normalize(far.xyz / far.w - uEye.xyz);
            float h = dir.y;
            vec3 sky = mix(uHorizon.rgb, uZenith.rgb, pow(clamp(h, 0.0, 1.0), 0.45));
            if (h < 0.0) sky = mix(uHorizon.rgb, uHorizon.rgb * 0.45, clamp(-h * 4.0, 0.0, 1.0));
            vec3 sun = normalize(uSun.xyz);
            float s = max(dot(dir, sun), 0.0);
            sky += uSunColor.rgb * (pow(s, 900.0) * 24.0 + pow(s, 12.0) * 0.22 + pow(s, 3.0) * 0.08);
            vec3 moon = -sun;
            float m = max(dot(dir, moon), 0.0);
            sky += vec3(0.75, 0.8, 0.9) * pow(m, 1400.0) * 6.0 * uNight.x;
            if (uNight.y > 0.001 && h > 0.01) {
                vec2 p = dir.xz / h * 0.6 + vec2(uNight.z * 0.004, uNight.z * 0.0015);
                float n = clouds(p);
                float cover = clamp(uNight.y, 0.0, 1.0);
                float density = smoothstep(1.0 - cover * 0.85, 1.15 - cover * 0.7, n) * smoothstep(0.01, 0.18, h);
                float lit = clamp(0.55 + 0.45 * dot(normalize(vec3(sun.x, max(sun.y, 0.05), sun.z)), vec3(0.0, 1.0, 0.0)), 0.0, 1.0);
                vec3 base = mix(uHorizon.rgb, vec3(dot(uHorizon.rgb, vec3(0.333))), 0.5);
                vec3 cloud = base * (0.55 + 0.35 * cover) + uSunColor.rgb * 0.35 * lit * (1.0 - 0.6 * cover);
                cloud = mix(cloud, cloud * 0.55, smoothstep(0.6, 1.0, cover) * smoothstep(0.5, 0.9, n));
                sky = mix(sky, cloud, density * (1.0 - 0.7 * uNight.x));
            }
            if (h > 0.0) {
                vec3 cell = floor(dir * 900.0);
                float star = step(0.9985, hash(cell));
                sky += vec3(star) * smoothstep(0.6, 1.0, uNight.x) * smoothstep(0.05, 0.3, h) * (0.2 + 0.5 * hash(cell + 7.0));
            }
            fragColor = vec4(finish(sky), 1.0);
        }
        """;

    private const string ShadowVertexShader = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aNormal;
        layout(location = 8) in vec4 aTint;
        uniform highp int uStrand;
        uniform vec3 uLightModel;
        layout(location = 2) in vec2 aUv;
        layout(location = 7) in vec2 aUv1;
        layout(location = 9) in float aLod;
        layout(location = 3) in vec4 aI0;
        layout(location = 4) in vec4 aI1;
        layout(location = 5) in vec4 aI2;
        layout(location = 6) in vec4 aI3;
        uniform mat4 uMvp;
        uniform int uInstanced;
        uniform highp sampler2D uLodVis;
        uniform int uLodOn;
        out vec2 vUv;
        out float vLayer;
        void main() {
            float lod = aLod;
            if (uInstanced == 1 && aI0.w < 0.0) lod = -aI0.w - 1.0;
            if (uLodOn == 1 && lod >= 0.0) {
                int id = int(lod + 0.5);
                if (texelFetch(uLodVis, ivec2(id % 4096, id / 4096), 0).r < 0.002) {
                    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                    vUv = vec2(0.0);
                    vLayer = 0.0;
                    return;
                }
            }
            vLayer = aUv1.x;
            vec4 local = vec4(aPos, 1.0);
            if (uInstanced == 1)
                local = mat4(vec4(aI0.xyz, 0.0), vec4(aI1.xyz, 0.0), vec4(aI2.xyz, 0.0), aI3) * local;
            if (uStrand == 1) {
                vec3 side = cross(normalize(aNormal.xyz), uLightModel);
                float sl = length(side);
                side = sl > 1e-5 ? side / sl : vec3(0.0);
                local.xyz += side * (aTint.a * 0.001) * (aUv.x * 2.0 - 1.0);
            }
            vUv = aUv;
            gl_Position = uMvp * local;
        }
        """;

    private const string ShadowFragmentShader = """
        in vec2 vUv;
        in float vLayer;
        uniform sampler2D uTex;
        uniform highp sampler2DArray uTexArray;
        uniform int uUseArray;
        uniform int uCutout;
        uniform float uAlphaRef;
        out vec4 fragColor;
        void main() {
            if (uCutout == 1 && (uUseArray == 1 ? texture(uTexArray, vec3(vUv, vLayer)).a : texture(uTex, vUv).a) <= uAlphaRef) discard;
            fragColor = vec4(1.0);
        }
        """;

    private const string LightVertexShader = """
        layout(location = 0) in vec2 aCorner;
        layout(location = 1) in vec3 aPos;
        layout(location = 2) in vec4 aColor;
        uniform mat4 uVp;
        uniform vec4 uRight;
        uniform vec4 uUp;
        uniform vec4 uEye;
        uniform float uNight;
        uniform float uPixel;
        out vec2 vCorner;
        out vec3 vColor;
        void main() {
            float d = length(aPos - uEye.xyz);
            float size = max(min(aColor.a * min(d, 50.0) * 0.1, 3.0), d * uPixel * 2.5);
            vec3 p = aPos + (uRight.xyz * aCorner.x + uUp.xyz * aCorner.y) * size;
            vCorner = aCorner;
            vColor = aColor.rgb * uNight * clamp(aColor.a * 4.0, 0.35, 1.0);
            gl_Position = uVp * vec4(p, 1.0);
        }
        """;

    private const string LightFragmentShader = """
        in vec2 vCorner;
        in vec3 vColor;
        out vec4 fragColor;
        void main() {
            float r = dot(vCorner, vCorner);
            if (r > 1.0) discard;
            float glow = exp(-r * 5.0) + (1.0 - r) * 0.15;
            fragColor = vec4(vColor * glow, 1.0);
        }
        """;

    private const string WaterVertexShader = """
        layout(location = 0) in vec3 aPos;
        uniform mat4 uVp;
        uniform vec4 uArea;
        uniform highp int uMesh;
        out vec3 vWorld;
        void main() {
            vWorld = uMesh == 1 ? aPos : vec3(uArea.x + aPos.x * uArea.w, uArea.y, uArea.z + aPos.y * uArea.w);
            gl_Position = uVp * vec4(vWorld, 1.0);
        }
        """;

    private const string WaterFragmentShader = """
        in vec3 vWorld;
        uniform vec4 uEye;
        uniform vec4 uLight;
        uniform vec4 uLightColor;
        uniform vec4 uZenith;
        uniform vec4 uHorizon;
        uniform vec4 uDeep;
        uniform vec4 uFog;
        uniform highp int uMesh;
        uniform vec4 uHole0;
        uniform vec4 uHole1;
        out vec4 fragColor;

        bool inside(vec2 g, vec4 hole) {
            return all(greaterThan(g, hole.xy)) && all(lessThan(g, hole.zw));
        }

        void main() {
            vec2 g = vec2(vWorld.x, -vWorld.z);
            if (uMesh == 0 && (inside(g, uHole0) || inside(g, uHole1))) discard;
            vec2 p = vWorld.xz;
            vec3 n = normalize(vec3(
                sin(p.x * 0.21 + p.y * 0.13) * 0.035 + sin(p.x * 0.83 - p.y * 0.57) * 0.018 + sin(p.x * 2.7 + p.y * 1.9) * 0.008,
                1.0,
                cos(p.y * 0.19 - p.x * 0.11) * 0.035 + cos(p.y * 0.77 + p.x * 0.49) * 0.018 + cos(p.y * 2.3 - p.x * 2.1) * 0.008));
            vec3 v = normalize(uEye.xyz - vWorld);
            float f = 0.02 + 0.98 * pow(1.0 - max(dot(n, v), 0.0), 5.0);
            vec3 r = reflect(-v, n);
            vec3 sky = mix(uHorizon.rgb, uZenith.rgb, pow(clamp(r.y, 0.0, 1.0), 0.45));
            vec3 spec = uLightColor.rgb * pow(max(dot(r, normalize(uLight.xyz)), 0.0), 350.0) * 5.0;
            vec3 color = mix(uDeep.rgb, sky, f) + spec;
            color = applyFog(color, uFog, length(uEye.xyz - vWorld));
            fragColor = vec4(finish(color), mix(0.82, 1.0, f));
        }
        """;

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            bool es = GlVersion.Type == GlProfileType.OpenGLES;
            string header = es ? "#version 300 es\nprecision highp float;\n" : "#version 330 core\n";
            _storageMs = Proc<RenderbufferStorageMultisampleFn>(gl, "glRenderbufferStorageMultisample");
            _msFailed = _storageMs is null || !gl.IsBlitFramebufferAvailable;
            _drawBuffers = Proc<DrawBuffersFn>(gl, "glDrawBuffers");
            _readBuffer = Proc<ReadBufferFn>(gl, "glReadBuffer");
            _cullFace = Proc<CullFaceFn>(gl, "glCullFace");
            var extensions = Extensions(gl);
            _clipControl = extensions.Contains("GL_EXT_clip_control") ? Proc<ClipControlFn>(gl, "glClipControlEXT") : Proc<ClipControlFn>(gl, "glClipControl");
            _hdr = !_msFailed && _clipControl is not null && _drawBuffers is not null && _readBuffer is not null && _cullFace is not null
                && (extensions.Contains("GL_EXT_color_buffer_half_float") || extensions.Contains("GL_EXT_color_buffer_float") || !es);
            if (_hdr) header += "#define HDR\n";

            _program = Link(gl, header + VertexShader, LookShader(header));
            _gridProgram = Link(gl, header + """
                layout(location = 0) in vec3 aPos;
                uniform mat4 uMvp;
                void main() { gl_Position = uMvp * vec4(aPos, 1.0); }
                """, header + """
                out vec4 fragColor;
                void main() { fragColor = vec4(0.42, 0.42, 0.46, 1.0); }
                """);

            _uMvp = gl.GetUniformLocationString(_program, "uMvp");
            _uModel = gl.GetUniformLocationString(_program, "uModel");
            _uInstanced = gl.GetUniformLocationString(_program, "uInstanced");
            _uTex = gl.GetUniformLocationString(_program, "uTex");
            _uNormalTex = gl.GetUniformLocationString(_program, "uNormalTex");
            _uLayers = gl.GetUniformLocationString(_program, "uLayers");
            _uShadowVp = gl.GetUniformLocationString(_program, "uShadowVp");
            _uShadowOn = gl.GetUniformLocationString(_program, "uShadowOn");
            _uShadowTexel = gl.GetUniformLocationString(_program, "uShadowTexel");
            _uShadowSplit = gl.GetUniformLocationString(_program, "uShadowSplit");
            _uShadowBias = gl.GetUniformLocationString(_program, "uShadowBias");
            _uClipZeroToOne = gl.GetUniformLocationString(_program, "uClipZeroToOne");
            _uShadowMap = gl.GetUniformLocationString(_program, "uShadowMap");
            _uTexArray = gl.GetUniformLocationString(_program, "uTexArray");
            _uUseArray = gl.GetUniformLocationString(_program, "uUseArray");
            _uMask = gl.GetUniformLocationString(_program, "uMask");
            for (int k = 0; k < _uLayer.Length; k++)
                _uLayer[k] = gl.GetUniformLocationString(_program, $"uLayer{k}");
            _uHasTex = gl.GetUniformLocationString(_program, "uHasTex");
            _uHasNormal = gl.GetUniformLocationString(_program, "uHasNormal");
            _uCutout = gl.GetUniformLocationString(_program, "uCutout");
            _uEmissive = gl.GetUniformLocationString(_program, "uEmissive");
            _uStrand = gl.GetUniformLocationString(_program, "uStrand");
            _uSkin = gl.GetUniformLocationString(_program, "uSkin");
            _uCornea = gl.GetUniformLocationString(_program, "uCornea");
            _uMetalRough = gl.GetUniformLocationString(_program, "uMetalRough");
            _uSkinDetail = gl.GetUniformLocationString(_program, "uSkinDetail");
            _uDetailSettings = gl.GetUniformLocationString(_program, "uDetailSettings");
            _uWeave = gl.GetUniformLocationString(_program, "uWeave");
            _uSheen = gl.GetUniformLocationString(_program, "uSheen");
            _uSheenRoughness = gl.GetUniformLocationString(_program, "uSheenRoughness");
            _uModelSky = gl.GetUniformLocationString(_program, "uModelSky");
            _uPixelAngle = gl.GetUniformLocationString(_program, "uPixelAngle");
            _uHairTables = gl.GetUniformLocationString(_program, "uHairTables");
            _uModelNormal = gl.GetUniformLocationString(_program, "uModelNormal");
            _uHairM = gl.GetUniformLocationString(_program, "uHairM");
            _uHairN = gl.GetUniformLocationString(_program, "uHairN");
            _uHairA = gl.GetUniformLocationString(_program, "uHairA");
            _uHairP = gl.GetUniformLocationString(_program, "uHairP");
            _texImage3D = Proc<TexImage3DFn>(gl, "glTexImage3D");
            _uBumpiness = gl.GetUniformLocationString(_program, "uBumpiness");
            _uCoverage = gl.GetUniformLocationString(_program, "uCoverage");
            _uBillboard = gl.GetUniformLocationString(_program, "uBillboard");
            _uLodVis = gl.GetUniformLocationString(_program, "uLodVis");
            _uLodOn = gl.GetUniformLocationString(_program, "uLodOn");
            _uSpecTex = gl.GetUniformLocationString(_program, "uSpecTex");
            _uHasSpec = gl.GetUniformLocationString(_program, "uHasSpec");
            _uSpecIntensity = gl.GetUniformLocationString(_program, "uSpecIntensity");
            InitPaint(gl, _program);
            _uEyeModel = gl.GetUniformLocationString(_program, "uEyeModel");
            _uStrandPiece = gl.GetUniformLocationString(_program, "uStrandPiece");
            _uAlphaRef = gl.GetUniformLocationString(_program, "uAlphaRef");
            _uVertexAo = gl.GetUniformLocationString(_program, "uVertexAo");
            _uBlend = gl.GetUniformLocationString(_program, "uBlend");
            _uLight = gl.GetUniformLocationString(_program, "uLight");
            _uEye = gl.GetUniformLocationString(_program, "uEye");
            _gMvp = gl.GetUniformLocationString(_gridProgram, "uMvp");
            _uLightColor = gl.GetUniformLocationString(_program, "uLightColor");
            _uFill = gl.GetUniformLocationString(_program, "uFill");
            _uSkyAmbient = gl.GetUniformLocationString(_program, "uSkyAmbient");
            _uGroundAmbient = gl.GetUniformLocationString(_program, "uGroundAmbient");
            _uDirAmbient = gl.GetUniformLocationString(_program, "uDirAmbient");
            _uArtificialUp = gl.GetUniformLocationString(_program, "uArtificialUp");
            _uArtificialDown = gl.GetUniformLocationString(_program, "uArtificialDown");
            _uFog = gl.GetUniformLocationString(_program, "uFog");
            _uGammaSpace = gl.GetUniformLocationString(_program, "uGammaSpace");
            LocateLook(gl);

            _skyProgram = Link(gl, header + SkyVertexShader, header + Finish + SkyFragmentShader);
            _sInvVp = gl.GetUniformLocationString(_skyProgram, "uInvVp");
            _sEye = gl.GetUniformLocationString(_skyProgram, "uEye");
            _sSun = gl.GetUniformLocationString(_skyProgram, "uSun");
            _sSunColor = gl.GetUniformLocationString(_skyProgram, "uSunColor");
            _sZenith = gl.GetUniformLocationString(_skyProgram, "uZenith");
            _sHorizon = gl.GetUniformLocationString(_skyProgram, "uHorizon");
            _sNight = gl.GetUniformLocationString(_skyProgram, "uNight");

            _waterProgram = Link(gl, header + WaterVertexShader, header + Finish + WaterFragmentShader);
            _wVp = gl.GetUniformLocationString(_waterProgram, "uVp");
            _wArea = gl.GetUniformLocationString(_waterProgram, "uArea");
            _wEye = gl.GetUniformLocationString(_waterProgram, "uEye");
            _wLight = gl.GetUniformLocationString(_waterProgram, "uLight");
            _wLightColor = gl.GetUniformLocationString(_waterProgram, "uLightColor");
            _wZenith = gl.GetUniformLocationString(_waterProgram, "uZenith");
            _wHorizon = gl.GetUniformLocationString(_waterProgram, "uHorizon");
            _wDeep = gl.GetUniformLocationString(_waterProgram, "uDeep");
            _wFog = gl.GetUniformLocationString(_waterProgram, "uFog");
            _shadowProgram = Link(gl, header + ShadowVertexShader, header + ShadowFragmentShader);
            _sMvp = gl.GetUniformLocationString(_shadowProgram, "uMvp");
            _sInstanced = gl.GetUniformLocationString(_shadowProgram, "uInstanced");
            _sStrand = gl.GetUniformLocationString(_shadowProgram, "uStrand");
            _sLightModel = gl.GetUniformLocationString(_shadowProgram, "uLightModel");
            _sLodVis = gl.GetUniformLocationString(_shadowProgram, "uLodVis");
            _sLodOn = gl.GetUniformLocationString(_shadowProgram, "uLodOn");
            _sCutout = gl.GetUniformLocationString(_shadowProgram, "uCutout");
            _sAlphaRef = gl.GetUniformLocationString(_shadowProgram, "uAlphaRef");
            gl.UseProgram(_shadowProgram);
            gl.Uniform1i(gl.GetUniformLocationString(_shadowProgram, "uTex"), 0);
            gl.Uniform1i(gl.GetUniformLocationString(_shadowProgram, "uTexArray"), ArrayUnit);
            _sUseArray = gl.GetUniformLocationString(_shadowProgram, "uUseArray");
            _lightProgram = Link(gl, header + LightVertexShader, header + LightFragmentShader);
            _lVp = gl.GetUniformLocationString(_lightProgram, "uVp");
            _lRight = gl.GetUniformLocationString(_lightProgram, "uRight");
            _lUp = gl.GetUniformLocationString(_lightProgram, "uUp");
            _lEye = gl.GetUniformLocationString(_lightProgram, "uEye");
            _lNight = gl.GetUniformLocationString(_lightProgram, "uNight");
            _lPixel = gl.GetUniformLocationString(_lightProgram, "uPixel");
            _lightsDirty = true;
            _wMesh = gl.GetUniformLocationString(_waterProgram, "uMesh");
            _wHole0 = gl.GetUniformLocationString(_waterProgram, "uHole0");
            _wHole1 = gl.GetUniformLocationString(_waterProgram, "uHole1");
            _waterDirty = true;

            _generateMipmap = Proc<GenerateMipmapFn>(gl, "glGenerateMipmap");
            _uniform4f = Proc<Uniform4fFn>(gl, "glUniform4f");
            _uniform3f = Proc<Uniform3fFn>(gl, "glUniform3f");
            _blendFunc = Proc<BlendFuncFn>(gl, "glBlendFunc");
            _drawInstanced = Proc<DrawElementsInstancedFn>(gl, "glDrawElementsInstanced");
            _drawArraysInstanced = Proc<DrawArraysInstancedFn>(gl, "glDrawArraysInstanced");
            _attribDivisor = Proc<VertexAttribDivisorFn>(gl, "glVertexAttribDivisor");
            _polygonOffset = Proc<PolygonOffsetFn>(gl, "glPolygonOffset");
            _scissor = Proc<ScissorFn>(gl, "glScissor");
            _compressedTexImage = Proc<CompressedTexImage2DFn>(gl, "glCompressedTexImage2D");
            _texStorage = Proc<TexStorage2DFn>(gl, "glTexStorage2D");
            _texStorage3D = Proc<TexStorage3DFn>(gl, "glTexStorage3D");
            _compressedTexSubImage3D = Proc<CompressedTexSubImage3DFn>(gl, "glCompressedTexSubImage3D");
            _compressedTexSubImage = Proc<CompressedTexSubImage2DFn>(gl, "glCompressedTexSubImage2D");
            _texSubImage2D = Proc<TexSubImage2DFn>(gl, "glTexSubImage2D");
            Volatile.Write(ref _native, _compressedTexImage is null ? [] : NativeFormats(gl, es));
            if (_hdr)
            {
                _deferredProgram = Link(gl, header + DeferredLightVertexShader, header + DeferredLightFragmentShader);
                _dVp = gl.GetUniformLocationString(_deferredProgram, "uVp");
                _dInvVp = gl.GetUniformLocationString(_deferredProgram, "uInvVp");
                _dEye = gl.GetUniformLocationString(_deferredProgram, "uEye");
                _dScale = gl.GetUniformLocationString(_deferredProgram, "uScale");
                _dShape = gl.GetUniformLocationString(_deferredProgram, "uShape");
                gl.UseProgram(_deferredProgram);
                gl.Uniform1i(gl.GetUniformLocationString(_deferredProgram, "uDepth"), GBufferUnit);
                gl.Uniform1i(gl.GetUniformLocationString(_deferredProgram, "uAlbedo"), GBufferUnit + 1);
                gl.Uniform1i(gl.GetUniformLocationString(_deferredProgram, "uNormal"), GBufferUnit + 2);
                gl.Uniform1i(gl.GetUniformLocationString(_deferredProgram, "uSpecular"), GBufferUnit + 3);
                _toneProgram = Link(gl, header + SkyVertexShader, header + Finish + ToneFragmentShader);
                InitAccumulate(gl, header);
                InitHairBlur(gl, header);
                gl.UseProgram(_toneProgram);
                gl.Uniform1i(gl.GetUniformLocationString(_toneProgram, "uHdrScene"), GBufferUnit);
                _uniform2i = Proc<Uniform2iFn>(gl, "glUniform2i");
                _dGammaSpace = gl.GetUniformLocationString(_deferredProgram, "uGammaSpace");
                _lumSampleProgram = PostProgram(gl, header, LumSampleShader);
                _lumReduceProgram = PostProgram(gl, header, LumReduceShader);
                _lumAdaptProgram = PostProgram(gl, header, LumAdaptShader);
                _aBlend = gl.GetUniformLocationString(_lumAdaptProgram, "uBlend");
                _bloomBrightProgram = PostProgram(gl, header, BloomBrightShader);
                _bloomBlurProgram = PostProgram(gl, header, BloomBlurShader);
                _bStep = gl.GetUniformLocationString(_bloomBlurProgram, "uStep");
                var weights = BloomWeights(3f, 1.25f);
                if (Proc<Uniform1fvFn>(gl, "glUniform1fv") is { } uniform1fv)
                    unsafe
                    {
                        fixed (float* w = weights)
                            uniform1fv(gl.GetUniformLocationString(_bloomBlurProgram, "uWeights"), weights.Length, (IntPtr)w);
                    }
                _finalProgram = PostProgram(gl, header, FinalPassShader);
                _fEncode = gl.GetUniformLocationString(_finalProgram, "uEncode");
                (_sphereVao, _sphereCount) = BuildVolume(gl, 0, LightSphere(3));
                (_coneVao, _coneCount) = BuildVolume(gl, 1, LightCone(24));
                gl.UseProgram(0);
            }
            if (_benchLog is { } log)
            {
                try { File.AppendAllText(log, $"GL {gl.GetString(GL_VERSION)} | {gl.GetString(GL_RENDERER)} | native {string.Join(' ', _native.Keys)} | {string.Join(' ', Extensions(gl).Where(e => e.Contains("clip_control") || e.Contains("depth") || e.Contains("color_buffer") || e.Contains("float")))}{Environment.NewLine}"); }
                catch (IOException) { }
            }

            BuildGrid(gl);
            (_skyVao, _skyVbo) = BuildQuad(gl, [-1, -1, 3, -1, -1, 3]);
            (_waterVao, _waterVbo) = BuildQuad(gl, [-1, -1, 1, -1, 1, 1, -1, -1, 1, 1, -1, 1]);
            InitLook(gl, header);
            IsReady = true;
            if (_contextLost)
            {
                _contextLost = false;
                if (Meshes is not null) _pending.Enqueue((SingleKey, null, 0));
                if (_sceneKey is not null || _streaming) SceneLost?.Invoke();
            }
            else if (Meshes is not null)
            {
                _pending.Enqueue((SingleKey, null, 0));
            }
        }
        catch (Exception ex)
        {
            IsReady = false;
            if (_benchLog is { } log)
            {
                try { File.AppendAllText(log, $"GL init failed: {ex.Message}{Environment.NewLine}"); }
                catch (IOException) { }
            }
            InitFailed?.Invoke();
        }
    }

    private static HashSet<string> Extensions(GlInterface gl)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (gl.GetString(GL_EXTENSIONS) is { Length: > 0 } list)
                set.UnionWith(list.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            set.Clear();
        }
        ClearErrors(gl);
        if (set.Count == 0 && Proc<GetStringiFn>(gl, "glGetStringi") is { } stringi)
        {
            gl.GetIntegerv(GL_NUM_EXTENSIONS, out int n);
            for (uint i = 0; i < n; i++)
                if (Marshal.PtrToStringAnsi(stringi(GL_EXTENSIONS, i)) is { Length: > 0 } name)
                    set.Add(name);
            ClearErrors(gl);
        }
        return set;
    }

    private Dictionary<TtpfFormat, int> NativeFormats(GlInterface gl, bool es)
    {
        var ext = Extensions(gl);
        bool Has(params string[] names) => names.Any(ext.Contains);
        int version = GlVersion.Major * 10 + GlVersion.Minor;
        bool s3tc = Has("GL_EXT_texture_compression_s3tc", "GL_WEBGL_compressed_texture_s3tc");
        var map = new Dictionary<TtpfFormat, int>();
        if (s3tc || Has("GL_EXT_texture_compression_dxt1"))
            map[TtpfFormat.Bc1] = GL_COMPRESSED_RGBA_S3TC_DXT1;
        if (s3tc || Has("GL_ANGLE_texture_compression_dxt3"))
            map[TtpfFormat.Bc2] = GL_COMPRESSED_RGBA_S3TC_DXT3;
        if (s3tc || Has("GL_ANGLE_texture_compression_dxt5"))
            map[TtpfFormat.Bc3] = GL_COMPRESSED_RGBA_S3TC_DXT5;
        if (Has("GL_EXT_texture_compression_rgtc", "GL_ARB_texture_compression_rgtc") || (!es && version >= 30))
        {
            map[TtpfFormat.Bc4] = GL_COMPRESSED_RED_RGTC1;
            map[TtpfFormat.Bc5] = GL_COMPRESSED_RG_RGTC2;
        }
        if (Has("GL_EXT_texture_compression_bptc", "GL_ARB_texture_compression_bptc") || (!es && version >= 42))
            map[TtpfFormat.Bc7] = GL_COMPRESSED_RGBA_BPTC_UNORM;
        return map;
    }

    private static void ClearErrors(GlInterface gl)
    {
        for (int i = 0; i < 16 && gl.GetError() != 0; i++) { }
    }

    private static T? Proc<T>(GlInterface gl, string name) where T : Delegate
    {
        var p = gl.GetProcAddress(name);
        return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    private static int Link(GlInterface gl, string vs, string fs)
    {
        int v = gl.CreateShader(GL_VERTEX_SHADER);
        if (gl.CompileShaderAndGetError(v, vs) is { } ve) throw new InvalidOperationException(ve);
        int f = gl.CreateShader(GL_FRAGMENT_SHADER);
        if (gl.CompileShaderAndGetError(f, fs) is { } fe) throw new InvalidOperationException(fe);
        int p = gl.CreateProgram();
        gl.AttachShader(p, v);
        gl.AttachShader(p, f);
        if (gl.LinkProgramAndGetError(p) is { } le) throw new InvalidOperationException(le);
        gl.DeleteShader(v);
        gl.DeleteShader(f);
        return p;
    }

    private unsafe void BuildGrid(GlInterface gl)
    {
        const int n = 20;
        var lines = new List<float>();
        for (int i = -n; i <= n; i++)
        {
            lines.AddRange([i, 0, -n, i, 0, n]);
            lines.AddRange([-n, 0, i, n, 0, i]);
        }
        var data = lines.ToArray();
        _gridCount = data.Length / 3;
        _gridVao = gl.GenVertexArray();
        gl.BindVertexArray(_gridVao);
        _gridVbo = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, _gridVbo);
        fixed (float* p = data)
            gl.BufferData(GL_ARRAY_BUFFER, data.Length * sizeof(float), (IntPtr)p, GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, 12, IntPtr.Zero);
        gl.BindVertexArray(0);
    }

    private static unsafe (int Vao, int Vbo) BuildQuad(GlInterface gl, float[] data)
    {
        int vao = gl.GenVertexArray();
        gl.BindVertexArray(vao);
        int vbo = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, vbo);
        fixed (float* p = data)
            gl.BufferData(GL_ARRAY_BUFFER, data.Length * sizeof(float), (IntPtr)p, GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 2, GL_FLOAT, 0, 8, IntPtr.Zero);
        gl.BindVertexArray(0);
        return (vao, vbo);
    }

    private bool EnsureMultisample(GlInterface gl, int w, int h)
    {
        if (_msFailed || _storageMs is null) return false;
        if (_msFbo != 0 && w == _msW && h == _msH) return true;
        FreeMultisample(gl);

        _msFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, _msFbo);
        _msColor = gl.GenRenderbuffer();
        gl.BindRenderbuffer(GL_RENDERBUFFER, _msColor);
        _storageMs(GL_RENDERBUFFER, Samples, _hdr ? GL_RGBA16F : GL_RGBA8, w, h);
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, _msColor);
        if (_hdr)
        {
            _msGBuffer1 = GBufferTarget(gl, GL_COLOR_ATTACHMENT1, w, h);
            _msGBuffer2 = GBufferTarget(gl, GL_COLOR_ATTACHMENT2, w, h);
            _msGBuffer3 = GBufferTarget(gl, GL_COLOR_ATTACHMENT3, w, h);
        }
        _msDepth = gl.GenRenderbuffer();
        gl.BindRenderbuffer(GL_RENDERBUFFER, _msDepth);
        _storageMs(GL_RENDERBUFFER, Samples, _clipControl is null ? GL_DEPTH_COMPONENT24 : GL_DEPTH_COMPONENT32F, w, h);
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, _msDepth);
        gl.BindRenderbuffer(GL_RENDERBUFFER, 0);

        if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
        {
            FreeMultisample(gl);
            _msFailed = true;
            return false;
        }
        _msW = w;
        _msH = h;
        return true;
    }

    private int GBufferTarget(GlInterface gl, int attachment, int w, int h)
    {
        int target = gl.GenRenderbuffer();
        gl.BindRenderbuffer(GL_RENDERBUFFER, target);
        _storageMs!(GL_RENDERBUFFER, Samples, GL_RGBA8, w, h);
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, attachment, GL_RENDERBUFFER, target);
        return target;
    }

    private void FreeMultisample(GlInterface gl)
    {
        if (_msFbo != 0) gl.DeleteFramebuffer(_msFbo);
        if (_msColor != 0) gl.DeleteRenderbuffer(_msColor);
        foreach (int target in new[] { _msGBuffer1, _msGBuffer2, _msGBuffer3 })
            if (target != 0) gl.DeleteRenderbuffer(target);
        _msGBuffer1 = _msGBuffer2 = _msGBuffer3 = 0;
        if (_msDepth != 0) gl.DeleteRenderbuffer(_msDepth);
        _msFbo = _msColor = _msDepth = _msW = _msH = 0;
    }

    private unsafe bool ProcessPending(GlInterface gl)
    {
        bool dequeued = false;
        while (_pending.TryDequeue(out var op))
        {
            dequeued = true;
            _work.RemoveAll(w => w.Key.Equals(op.Key));
            if (_upload is { } current && current.Key.Equals(op.Key))
            {
                FreeChunk(gl, current.Chunk);
                _upload = null;
            }
            _chunkVersion++;
            if (_chunks.Remove(op.Key, out var old))
                FreeChunk(gl, old);
            if (ReferenceEquals(op.Key, PoseKey))
            {
                if (_chunks.TryGetValue(SingleKey, out var posed))
                    foreach (var (pm, puv, vbo) in posed.Posable)
                    {
                        var data = Vertices(pm, puv, null);
                        gl.BindBuffer(GL_ARRAY_BUFFER, vbo);
                        fixed (float* pd = data)
                            gl.BufferData(GL_ARRAY_BUFFER, (IntPtr)((long)data.Length * sizeof(float)), (IntPtr)pd, GL_STATIC_DRAW);
                    }
                gl.BindBuffer(GL_ARRAY_BUFFER, 0);
                continue;
            }
            if (ReferenceEquals(op.Key, SingleKey))
            {
                if (Meshes is { } meshes)
                    _chunks[SingleKey] = UploadMeshes(gl, meshes);
            }
            else if (op.Scene is { } scene)
                _work.Add((op.Key, scene, op.Level));
        }

        var start = _clock.Elapsed.TotalMilliseconds;
        double budget = _work.Count > 0 || _upload is not null ? Math.Clamp(_frameMs * 0.5, UploadBudgetMs, MaxUploadBudgetMs) : UploadBudgetMs;
        bool finished = false;
        while (_clock.Elapsed.TotalMilliseconds - start < budget)
        {
            if (_upload is null)
            {
                if (_work.Count == 0) break;
                var (key, scene, level) = _work[0];
                _work.RemoveAt(0);
                var chunk = new Chunk { Level = level };
                _upload = new Upload(key, scene, chunk, UploadScene(gl, scene, chunk).GetEnumerator());
            }
            if (_upload.Steps.MoveNext()) continue;
            _chunks[_upload.Key] = _upload.Chunk;
            _chunkVersion++;
            if (ReferenceEquals(_upload.Key, _sceneKey)) _uploadedScene = _upload.Scene;
            _upload = null;
            finished = true;
            _detailDirty = true;
        }
        ApplyDetail(gl, start + budget);
        TrimShared(gl);
        double now = _clock.Elapsed.TotalSeconds;
        if (finished && _upload is null && _work.Count == 0 && now - _lastCollect > CollectInterval)
        {
            _lastCollect = now;
            ThreadPool.QueueUserWorkItem(_ => GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false));
        }
        bool busy = _upload is not null || _work.Count > 0;
        Volatile.Write(ref _backlog, _work.Count + (_upload is null ? 0 : 1));
        if ((finished || dequeued) && !busy) UploadsDrained?.Invoke();
        return busy || !_detailDone.IsEmpty;
    }

    private int _backlog;

    public int UploadBacklog => Volatile.Read(ref _backlog) + _pending.Count;

    public event Action? UploadsDrained;

    private void FreeChunk(GlInterface gl, Chunk c)
    {
        foreach (var g in c.Groups)
        {
            foreach (var (vao, _) in g.Meshes)
                gl.DeleteVertexArray(vao);
            if (g.InstanceVbo != 0) gl.DeleteBuffer(g.InstanceVbo);
        }
        foreach (var b in c.Batches)
            FreeMesh(gl, b.Mesh);
        foreach (var m in c.OwnedMeshes)
            FreeMesh(gl, m);
        foreach (var t in c.Textures)
            ReleaseTexture(gl, t);
        foreach (var key in c.Shared)
            ReleaseShared(key);
        c.Shared.Clear();
    }

    private static void FreeMesh(GlInterface gl, GpuMesh m)
    {
        gl.DeleteVertexArray(m.Vao);
        gl.DeleteBuffer(m.Vbo);
        gl.DeleteBuffer(m.Ibo);
    }

    private void FreeAll(GlInterface gl)
    {
        if (_upload is { } current)
            FreeChunk(gl, current.Chunk);
        _upload = null;
        _work.Clear();
        foreach (var c in _chunks.Values)
            FreeChunk(gl, c);
        _chunks.Clear();
        TrimShared(gl, all: true);
        _chunkVersion++;
        foreach (var entry in _textures.Values)
        {
            gl.DeleteTexture(entry.Name);
            entry.Dead = true;
        }
        _textures.Clear();
        _streamed.Clear();
        _textureBytes = _detailBytes = 0;
    }

    private GpuTexture AcquireTexture(GlInterface gl, Chunk chunk, DecodedTexture t)
    {
        object key = t.Key != 0 ? (t.Key, t.Width) : new TextureIdentity(t.Rgba);
        chunk.Textures.Add(key);
        if (_textures.TryGetValue(key, out var entry))
        {
            entry.Refs++;
            return entry;
        }
        entry = new GpuTexture(key) { Refs = 1, Base = Math.Max(t.Width, t.Height) };
        entry.Size = entry.Base;
        var (name, bytes) = t.Blocks is { } blocks ? CreateTexture(gl, blocks) : (0, 0L);
        if (name == 0)
            (name, bytes) = CreateTexture(gl, new MipChain { Format = TtpfFormat.Rgba8, Width = t.Width, Height = t.Height, Levels = [t.Rgba] });
        entry.Name = name;
        entry.Bytes = bytes;
        _textureBytes += bytes;
        _textures[key] = entry;
        if (t.Key != 0 && TextureSource is not null)
        {
            entry.Hash = t.Key;
            _streamed.Add(entry);
        }
        return entry;
    }

    private unsafe (int Name, long Bytes) CreateTexture(GlInterface gl, MipChain chain)
    {
        bool native = chain.Format != TtpfFormat.Rgba8;
        int internalFormat = 0;
        if (native && (_compressedTexImage is null || !_native.TryGetValue(chain.Format, out internalFormat)))
            return (0, 0);
        ClearErrors(gl);
        int tex = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, tex);
        long bytes = 0;
        bool mipmapped;
        if (native)
        {
            bool immutable = _texStorage is not null && _compressedTexSubImage is not null;
            if (immutable)
                _texStorage!(GL_TEXTURE_2D, chain.Levels.Length, internalFormat, (int)chain.Width, (int)chain.Height);
            for (int level = 0; level < chain.Levels.Length; level++)
            {
                var data = chain.Levels[level];
                int lw = (int)Math.Max(chain.Width >> level, 1), lh = (int)Math.Max(chain.Height >> level, 1);
                fixed (byte* pd = data)
                {
                    if (immutable)
                        _compressedTexSubImage!(GL_TEXTURE_2D, level, 0, 0, lw, lh, internalFormat, data.Length, (IntPtr)pd);
                    else
                        _compressedTexImage!(GL_TEXTURE_2D, level, internalFormat, lw, lh, 0, data.Length, (IntPtr)pd);
                }
                bytes += data.Length;
            }
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, chain.Levels.Length - 1);
            mipmapped = chain.Levels.Length > 1;
            if (gl.GetError() != 0)
            {
                gl.DeleteTexture(tex);
                var reduced = new Dictionary<TtpfFormat, int>(_native);
                reduced.Remove(chain.Format);
                Volatile.Write(ref _native, reduced);
                return (0, 0);
            }
        }
        else
        {
            fixed (byte* pt = chain.Levels[0])
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, (int)chain.Width, (int)chain.Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IntPtr)pt);
            bytes = chain.Levels[0].LongLength;
            mipmapped = _generateMipmap is not null;
            if (_generateMipmap is { } gen)
            {
                gen(GL_TEXTURE_2D);
                bytes = bytes * 4 / 3;
            }
        }
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_REPEAT);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_REPEAT);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, mipmapped ? GL_LINEAR_MIPMAP_LINEAR : GL_LINEAR);
        return (tex, bytes);
    }

    private static uint DetailFor(Vector3 eye, Vector3 center, float radius)
    {
        if (!float.IsFinite(radius)) return 0;
        float d = MathF.Max(Vector3.Distance(eye, center) - radius, 1f);
        if (d > DetailRange) return 0;
        float texels = MathF.Min(DetailScale / d, DetailMax);
        return texels < 1f ? 0 : 1u << (int)MathF.Log2(texels);
    }

    private static void Want(GpuMesh m, uint size)
    {
        if (size == 0) return;
        Want(m.Texture, size);
        Want(m.Normal, size);
        Want(m.Mask, size);
        foreach (var l in m.Layers)
            Want(l, size);
    }

    private static void Want(GpuTexture? t, uint size)
    {
        if (t is not null && t.Hash != 0 && size > t.Wanted) t.Wanted = size;
    }

    private void UpdateDetail(Vector3 eye, double now, bool moving)
    {
        if (TextureSource is null || _streamed.Count == 0)
        {
            _detailDirty = false;
            return;
        }
        bool due = now - _detailAt >= DetailInterval;
        bool settled = !moving && (_detailDirty || eye != _detailEye) && now - _detailAt >= DetailSettle;
        if (!due && !settled) return;
        _detailAt = now;
        _detailEye = eye;
        _detailDirty = false;

        foreach (var t in _streamed)
            t.Wanted = 0;
        foreach (var chunk in _chunks.Values)
        {
            foreach (var b in chunk.Batches)
                Want(b.Mesh, DetailFor(eye, b.Center, b.Radius));
            foreach (var g in chunk.Groups)
            {
                uint size = DetailFor(eye, g.Center, g.Radius);
                if (size == 0) continue;
                foreach (var (_, m) in g.Meshes)
                    Want(m, size);
            }
        }

        var upgrades = new List<GpuTexture>();
        var downgrades = new List<GpuTexture>();
        foreach (var t in _streamed)
        {
            uint target = Math.Min(Math.Max(t.Wanted, t.Base), t.Ceiling);
            if (target >= t.Size) t.LastWanted = now;
            if (t.Pending != 0) continue;
            if (target > t.Size) upgrades.Add(t);
            else if (t.Size > t.Base && target < t.Size) downgrades.Add(t);
        }

        long projected = _detailBytes;
        var evictable = projected + (DetailBudget >> 4) > DetailBudget
            ? _streamed.Where(t => t.Pending == 0 && t.Size > t.Base).OrderBy(t => t.Wanted).ThenBy(t => t.LastWanted).ToList()
            : [];
        int evicted = 0;
        while (projected > DetailBudget && evicted < evictable.Count && _detailInFlight < DetailInFlight * 2)
        {
            var t = evictable[evicted++];
            projected -= t.Bytes;
            Request(t, t.Base);
        }

        foreach (var t in upgrades.OrderByDescending(t => t.Wanted).ThenBy(t => t.Size))
        {
            if (_detailInFlight >= DetailInFlight) break;
            uint target = Math.Min(Math.Max(t.Wanted, t.Base), t.Ceiling);
            long estimate = t.Bytes * ((long)target * target) / Math.Max(1L, (long)t.Size * t.Size);
            while (projected + estimate > DetailBudget && evicted < evictable.Count && evictable[evicted].Wanted < t.Wanted)
            {
                var victim = evictable[evicted++];
                if (victim.Pending != 0) continue;
                projected -= victim.Bytes;
                Request(victim, victim.Base);
            }
            if (projected + estimate > DetailBudget) break;
            projected += estimate;
            Request(t, target);
        }

        foreach (var t in downgrades)
        {
            if (_detailInFlight >= DetailInFlight) break;
            if (now - t.LastWanted < DetailLinger) continue;
            Request(t, Math.Max(t.Wanted, t.Base));
        }
    }

    private void Request(GpuTexture t, uint size)
    {
        if (t.Pending != 0 || size == t.Size) return;
        t.Pending = size;
        _detailInFlight++;
        _detailWorker ??= Task.Run(DetailWorker);
        _detailQueue.Writer.TryWrite(new DetailRequest(t, size));
    }

    private async Task DetailWorker()
    {
        await foreach (var r in _detailQueue.Reader.ReadAllAsync())
        {
            MipChain? chain = null;
            if (!r.Texture.Dead && TextureSource is { } source)
            {
                try { chain = source(r.Texture.Hash, r.Size); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException) { chain = null; }
            }
            _detailDone.Enqueue(new DetailResult(r.Texture, r.Size, chain));
            Avalonia.Threading.Dispatcher.UIThread.Post(RequestNextFrameRendering);
        }
    }

    private void ApplyDetail(GlInterface gl, double deadline)
    {
        bool first = true;
        while ((first || _clock.Elapsed.TotalMilliseconds < deadline) && _detailDone.TryDequeue(out var r))
        {
            _detailInFlight--;
            var t = r.Texture;
            t.Pending = 0;
            _detailDirty = true;
            if (t.Dead) continue;
            if (r.Chain is not { } chain)
            {
                if (r.Size > t.Size) t.Ceiling = t.Size;
                continue;
            }
            uint got = Math.Max(chain.Width, chain.Height);
            if (r.Size > t.Size && got <= t.Size)
            {
                t.Ceiling = t.Size;
                continue;
            }
            if (got < r.Size) t.Ceiling = got;
            if (got == t.Size) continue;
            var (name, bytes) = CreateTexture(gl, chain);
            if (name == 0) continue;
            first = false;
            _detailDirty = true;
            gl.DeleteTexture(t.Name);
            _textureBytes += bytes - t.Bytes;
            if (t.Size > t.Base) _detailBytes -= t.Bytes;
            t.Name = name;
            t.Bytes = bytes;
            t.Size = got;
            if (t.Size > t.Base) _detailBytes += t.Bytes;
        }
    }

    private sealed class TextureIdentity(byte[] rgba)
    {
        private readonly byte[] _rgba = rgba;

        public override bool Equals(object? obj) => obj is TextureIdentity other && ReferenceEquals(other._rgba, _rgba);

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_rgba);
    }

    private unsafe GpuTexture? AcquireArray(GlInterface gl, Chunk chunk, IReadOnlyList<DecodedTexture> layers)
    {
        if (_texStorage3D is not { } storage || _compressedTexSubImage3D is not { } upload || layers[0].Blocks is not { } first
            || !_native.TryGetValue(first.Format, out int internalFormat))
            return null;
        ClearErrors(gl);
        int tex = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D_ARRAY, tex);
        int levels = first.Levels.Length;
        storage(GL_TEXTURE_2D_ARRAY, levels, internalFormat, (int)first.Width, (int)first.Height, layers.Count);
        long bytes = 0;
        for (int layer = 0; layer < layers.Count; layer++)
        {
            if (layers[layer].Blocks is not { } chain || chain.Levels.Length != levels) continue;
            for (int level = 0; level < levels; level++)
            {
                var data = chain.Levels[level];
                int lw = (int)Math.Max(first.Width >> level, 1), lh = (int)Math.Max(first.Height >> level, 1);
                fixed (byte* pd = data)
                    upload(GL_TEXTURE_2D_ARRAY, level, 0, 0, layer, lw, lh, 1, internalFormat, data.Length, (IntPtr)pd);
                bytes += data.Length;
            }
        }
        gl.TexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MAX_LEVEL, levels - 1);
        gl.TexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_S, GL_REPEAT);
        gl.TexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_T, GL_REPEAT);
        gl.TexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MIN_FILTER, levels > 1 ? GL_LINEAR_MIPMAP_LINEAR : GL_LINEAR);
        gl.BindTexture(GL_TEXTURE_2D_ARRAY, 0);
        if (gl.GetError() != 0)
        {
            gl.DeleteTexture(tex);
            return null;
        }
        var entry = new GpuTexture(layers) { Refs = 1, Name = tex, Bytes = bytes, Base = Math.Max(first.Width, first.Height) };
        entry.Size = entry.Base;
        _textures[layers] = entry;
        _textureBytes += bytes;
        chunk.Textures.Add(layers);
        return entry;
    }

    private void ReleaseTexture(GlInterface gl, object key)
    {
        if (!_textures.TryGetValue(key, out var entry)) return;
        if (--entry.Refs > 0) return;
        gl.DeleteTexture(entry.Name);
        entry.Dead = true;
        _textureBytes -= entry.Bytes;
        if (entry.Size > entry.Base) _detailBytes -= entry.Bytes;
        _textures.Remove(key);
        _streamed.Remove(entry);
    }

    private unsafe GpuMesh UploadGeometry(GlInterface gl, Chunk chunk, float[] vertices, uint[] indices,
        DecodedTexture? texture, DecodedTexture? normal, bool cutout, bool blend, DecodedTexture? mask = null, DecodedTexture?[]? layers = null, byte emissive = 0,
        IReadOnlyList<DecodedTexture>? array = null, float bumpiness = 1f, bool coverage = false, bool billboard = false,
        DecodedTexture? specular = null, float specularIntensity = 0f, bool decal = false)
    {
        int vao = gl.GenVertexArray();
        gl.BindVertexArray(vao);
        int vbo = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, vbo);
        fixed (float* pv = vertices)
            gl.BufferData(GL_ARRAY_BUFFER, (IntPtr)((long)vertices.Length * sizeof(float)), (IntPtr)pv, GL_STATIC_DRAW);
        int ibo = gl.GenBuffer();
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, ibo);
        bool shortIndices = vertices.Length / SceneBatcher.Stride <= ushort.MaxValue + 1;
        if (shortIndices)
        {
            var narrow = new ushort[indices.Length];
            for (int k = 0; k < indices.Length; k++) narrow[k] = (ushort)indices[k];
            fixed (ushort* ps = narrow)
                gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, (IntPtr)((long)narrow.Length * sizeof(ushort)), (IntPtr)ps, GL_STATIC_DRAW);
        }
        else
        {
            fixed (uint* pi = indices)
                gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, (IntPtr)((long)indices.Length * sizeof(uint)), (IntPtr)pi, GL_STATIC_DRAW);
        }
        BindVertexLayout(gl);
        gl.BindVertexArray(0);
        var tex = array is { Count: > 0 } ? AcquireArray(gl, chunk, array) : texture is { } t ? AcquireTexture(gl, chunk, t) : null;
        var nrm = normal is { } n ? AcquireTexture(gl, chunk, n) : null;
        var spc = specular is { } sp ? AcquireTexture(gl, chunk, sp) : null;
        var maskName = mask is { } mk && layers is { Length: > 0 } ? AcquireTexture(gl, chunk, mk) : null;
        GpuTexture[] layerNames = maskName is null || layers is null
            ? []
            : [.. layers.Where(l => l is not null).Take(4).Select(l => AcquireTexture(gl, chunk, l!.Value))];
        return new GpuMesh(vao, vbo, ibo, indices.Length, tex, nrm, cutout, blend) { Mask = maskName, Layers = layerNames, IndexType = shortIndices ? GL_UNSIGNED_SHORT : GL_UNSIGNED_INT, Emissive = tex is null ? (byte)0 : emissive, IsArray = tex is not null && array is { Count: > 0 }, Bumpiness = bumpiness, Coverage = tex is not null && coverage, Billboard = billboard, Specular = spc, SpecularIntensity = spc is null ? 0f : specularIntensity, Decal = blend && decal };
    }

    private static void BindVertexLayout(GlInterface gl)
    {
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, Stride, IntPtr.Zero);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 4, GL_BYTE, 1, Stride, (IntPtr)12);
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 2, GL_FLOAT, 0, Stride, (IntPtr)16);
        gl.EnableVertexAttribArray(7);
        gl.VertexAttribPointer(7, 2, GL_FLOAT, 0, Stride, (IntPtr)24);
        gl.EnableVertexAttribArray(8);
        gl.VertexAttribPointer(8, 4, GL_UNSIGNED_BYTE, 1, Stride, (IntPtr)32);
        gl.EnableVertexAttribArray(9);
        gl.VertexAttribPointer(9, 1, GL_FLOAT, 0, Stride, (IntPtr)36);
    }

    private GpuMesh UploadBatch(GlInterface gl, Chunk chunk, SceneBatch b) =>
        UploadGeometry(gl, chunk, b.Vertices, b.Indices, b.Texture, b.Normal, b.Cutout, b.Blend, b.Mask, b.Layers, b.Emissive, b.TextureArray, b.Bumpiness, b.Coverage, b.Billboard, b.Specular, b.SpecularIntensity, b.Decal) with { Look = b.Look };

    private IEnumerable<bool> UploadScene(GlInterface gl, Scene scene, Chunk chunk)
    {
        foreach (var b in scene.Batches)
        {
            if (b.Indices.Length == 0) continue;
            chunk.Batches.Add(new GpuBatch(UploadBatch(gl, chunk, b), ToYUp(b.Center), b.Radius, b.Small, b.Triangles) { LodIds = b.LodIds });
            b.Release();
            yield return true;
        }

        var models = new Dictionary<(int Model, int Tint), List<GpuMesh>>();
        bool incomplete = false;
        foreach (var group in scene.InstanceGroups)
        {
            var variant = (group.Model, group.Tint);
            if (!models.TryGetValue(variant, out var meshes))
            {
                var key = (scene.Models[group.Model].Archetype, group.Tint);
                if (_shared.TryGetValue(key, out var known))
                {
                    known.Refs++;
                    meshes = known.Meshes;
                    chunk.Shared.Add(key);
                }
                else if (scene.ModelBatches.TryGetValue(variant, out var merged))
                {
                    var holder = new Chunk();
                    meshes = [];
                    long bytes = 0;
                    foreach (var b in merged)
                        if (b.Indices.Length > 0)
                        {
                            bytes += (long)b.Vertices.Length * sizeof(float) + (long)b.Indices.Length * sizeof(uint);
                            meshes.Add(UploadBatch(gl, holder, b));
                        }
                    holder.OwnedMeshes.AddRange(meshes);
                    _shared[key] = new SharedModel(holder, meshes, bytes) { Refs = 1 };
                    _resident[key] = 0;
                    Interlocked.Add(ref _sharedBytes, bytes);
                    chunk.Shared.Add(key);
                }
                else
                {
                    meshes = [];
                    incomplete = true;
                }
                models[variant] = meshes;
            }
            if (meshes.Count > 0) chunk.Groups.Add(UploadGroup(gl, group, meshes));
            yield return true;
        }
        if (incomplete && _upload is { } upload) ChunkIncomplete?.Invoke(upload.Key);
        foreach (var list in scene.ModelBatches.Values)
            foreach (var b in list)
                b.Release();
    }

    private unsafe GpuGroup UploadGroup(GlInterface gl, InstanceGroup group, List<GpuMesh> meshes)
    {
        int instanceVbo = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, instanceVbo);
        fixed (Matrix4x4* pm = group.Transforms)
            gl.BufferData(GL_ARRAY_BUFFER, (IntPtr)((long)group.Transforms.Length * 64), (IntPtr)pm, GL_STATIC_DRAW);
        var vaos = new List<(int Vao, GpuMesh Mesh)>(meshes.Count);
        foreach (var mesh in meshes)
        {
            int vao = gl.GenVertexArray();
            gl.BindVertexArray(vao);
            gl.BindBuffer(GL_ARRAY_BUFFER, mesh.Vbo);
            BindVertexLayout(gl);
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, mesh.Ibo);
            gl.BindBuffer(GL_ARRAY_BUFFER, instanceVbo);
            for (int k = 0; k < 4; k++)
            {
                gl.EnableVertexAttribArray(3 + k);
                gl.VertexAttribPointer(3 + k, 4, GL_FLOAT, 0, 64, (IntPtr)(k * 16));
                _attribDivisor?.Invoke(3 + k, 1);
            }
            gl.BindVertexArray(0);
            vaos.Add((vao, mesh));
        }
        return new GpuGroup(vaos, instanceVbo, group.Transforms.Length, ToYUp(group.Center), group.Radius, group.Small) { MaxDistance = group.MaxDistance, LodIds = group.LodIds };
    }

    private static float[] Vertices(DecodedMesh m, List<Vec2>? uv, List<Vec2>? layerUv)
    {
        int vc = m.Positions.Count;
        if (layerUv is null && (m.Strands || m.Weave is not null) && m.Uvs.Count > 1 && m.Uvs[1].Uv.Count == vc) layerUv = m.Uvs[1].Uv;
        m.KeepVertexAlpha();
        m.KeepVertexTint();
        var alpha = m.VertexAlpha is { } va && va.Length == vc ? va : null;
        var tints = m.VertexTint is { } vt && vt.Length == 4 * vc ? vt : null;
        var normals = MeshNormals.Compute(m);
        var verts = new float[vc * SceneBatcher.Stride];
        for (int i = 0; i < vc; i++)
        {
            int o = i * SceneBatcher.Stride;
            verts[o] = m.Positions[i].X;
            verts[o + 1] = m.Positions[i].Y;
            verts[o + 2] = m.Positions[i].Z;
            verts[o + 3] = SceneBatcher.PackNormal(normals[i], alpha is null ? (byte)255 : alpha[i]);
            if (uv is not null)
            {
                verts[o + 4] = uv[i].U;
                verts[o + 5] = uv[i].V;
            }
            if (layerUv is not null)
            {
                verts[o + 6] = layerUv[i].U;
                verts[o + 7] = layerUv[i].V;
            }
            verts[o + 8] = tints is null ? SceneBatcher.White : BitConverter.UInt32BitsToSingle(BitConverter.ToUInt32(tints, 4 * i));
            verts[o + 9] = -1f;
        }
        return verts;
    }

    private Chunk UploadMeshes(GlInterface gl, IReadOnlyList<DecodedMesh> meshes)
    {
        var chunk = new Chunk();
        foreach (var m in meshes)
        {
            int vc = m.Positions.Count;
            if (vc == 0 || m.Indices.Count < 3) continue;
            var uv = m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == vc ? m.Uvs[0].Uv : null;
            var terrain = uv is not null && m.Terrain is { LayerUv: { } lu } t && lu.Count == vc ? t : null;
            var layerUv = terrain?.LayerUv;
            if (m.Pass == MaterialPass.Decal && m.Texture is null && terrain is null) continue;
            var verts = Vertices(m, uv, layerUv);
            var tex = uv is not null && terrain is null ? m.Texture : null;
            var nrm = uv is not null ? m.NormalMap : null;
            bool blend = tex is not null && !m.TextureCutout && m.Pass is MaterialPass.Alpha or MaterialPass.Decal;
            var spec = uv is null ? null : m.Skin || m.Cornea ? m.SpecularMap : m.MetalRoughness;
            var mesh = UploadGeometry(gl, chunk, verts, [.. m.Indices], tex, nrm, m.TextureCutout, blend, terrain?.Mask, terrain?.Layers, m.Emissive, null, m.Bumpiness, m.Coverage, specular: spec, specularIntensity: spec is null ? 0f : m.SpecularIntensity, decal: m.Pass == MaterialPass.Decal);
            if (m.Strands) mesh = mesh with { Strand = true, StrandPiece = m.StrandPiece, StrandCentre = ToYUp(Centre(m.Positions)) };
            if (m.Skin) mesh = mesh with { Skin = true };
            if (m.Cornea) mesh = mesh with { Cornea = true };
            if (m.Paint is { } paint) mesh = mesh with { Paint = paint };
            if (!m.Skin && !m.Cornea && spec is not null) mesh = mesh with { MetalRough = true };
            mesh = mesh with { Look = ShadingModels.Classify(m.Shader, m.Constants), Gap = TextureGap(m) };
            if (m.Skin && uv is not null && m.SkinDetail is { } region && m.SkinDetailNormal is { } detailNormal && m.SkinDetailControl is { } detailControl)
                mesh = mesh with { DetailRegion = AcquireTexture(gl, chunk, region), DetailNormal = AcquireTexture(gl, chunk, detailNormal), DetailControl = AcquireTexture(gl, chunk, detailControl), DetailSettings = m.SkinDetailSettings };
            if (!m.Skin && tex is not null && m.Weave is { } weave && m.Uvs.Count > 1 && m.Uvs[1].Uv.Count == vc)
                mesh = mesh with { Weave = AcquireTexture(gl, chunk, weave), WeaveSettings = m.WeaveSettings };
            if (m.SheenRoughness > 0) mesh = mesh with { Sheen = m.Sheen, SheenRoughness = m.SheenRoughness };
            if (terrain is null) chunk.Posable.Add((m, uv, mesh.Vbo));
            chunk.Batches.Add(new GpuBatch(mesh, Vector3.Zero, float.PositiveInfinity, false, m.Indices.Count / 3));
        }
        return chunk;
    }

    private static readonly Vector3 Background = new(0.11f, 0.11f, 0.125f);

    private static float Untonemapped(float display)
    {
        float target = display <= 0.04045f ? display / 12.92f : MathF.Pow((display + 0.055f) / 1.055f, 2.4f);
        float lo = 0f, hi = 16f;
        for (int i = 0; i < 40; i++)
        {
            float mid = (lo + hi) * 0.5f;
            float v = mid * 1.65f;
            float curve = (v * (v + 0.0245786f) - 0.000090537f) / (v * (0.983729f * v + 0.4329510f) + 0.238081f);
            if (curve < target) lo = mid;
            else hi = mid;
        }
        return (lo + hi) * 0.5f;
    }

    private static Vector3 ToYUp(Vector3 zUp) => new(zUp.X, zUp.Z, -zUp.Y);

    private static Vector3 Centre(List<Vec3> points)
    {
        if (points.Count == 0) return Vector3.Zero;
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        foreach (var p in points)
        {
            var v = new Vector3(p.X, p.Y, p.Z);
            low = Vector3.Min(low, v);
            high = Vector3.Max(high, v);
        }
        return (low + high) * 0.5f;
    }

    private int StrandDraw(GlInterface gl, GpuMesh m, Vector3 eye)
    {
        if (m.StrandPiece is not { } piece)
        {
            _uniform4f?.Invoke(_uStrandPiece, 1f, 0f, 1f, 0f);
            return m.Count;
        }
        _strandEye = eye;
        int count = m.Count;
        float widen = 1f;
        if (piece.Lod is { } lod && piece.Strands > 0 && count % piece.Strands == 0)
        {
            float share = lod.Share(Vector3.Distance(eye, m.StrandCentre), StrandLodRule.ReferenceLines, MathF.Tan(0.4f));
            int drawn = piece.Indices(count, share);
            widen = Math.Clamp(count / (float)Math.Max(drawn, 1), 1f, 50f);
            count = drawn;
        }
        _uniform4f?.Invoke(_uStrandPiece, widen, piece.StandardBsdf ? 1f : 0f, piece.FresnelScale, piece.Ramped ? 1f : 0f);
        return count;
    }

    protected override unsafe void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (!IsReady || !IsEffectivelyVisible) return;
        bool morePending = ProcessPending(gl);

        _frameWatch.Restart();
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _lastFrame, 0, 0.1);
        _lastFrame = now;
        bool moving = ApplyMovement(dt);
        if (_benchLog is not null && _benchFly && _streaming)
        {
            _pan.X += dt * 40f;
            moving = true;
        }
        else if (_benchLog is not null && _benchFly && _chunks.Count > 0)
        {
            _yaw += dt * 0.35f;
            moving = true;
        }

        double scale = Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int w = Math.Max(1, (int)(Bounds.Width * scale));
        int h = Math.Max(1, (int)(Bounds.Height * scale));

        bool ms = EnsureMultisample(gl, w, h);
        gl.BindFramebuffer(GL_FRAMEBUFFER, ms ? _msFbo : fb);
        gl.Viewport(0, 0, w, h);
        if (ms && _hdr && !_streaming && Scene is null)
            gl.ClearColor(Untonemapped(Background.X), Untonemapped(Background.Y), Untonemapped(Background.Z), 1f);
        else
            gl.ClearColor(Background.X, Background.Y, Background.Z, 1f);
        _clipControl?.Invoke(GL_LOWER_LEFT, GL_ZERO_TO_ONE);
        bool reversed = _clipControl is not null;
        gl.ClearDepth(reversed ? 0f : 1f);
        SetTargets(GBufferCount);
        gl.Clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
        SetTargets(1);
        bool lodOn = UpdateLodVisibility(gl);
        gl.Enable(GL_DEPTH_TEST);
        gl.DepthFunc(reversed ? GL_GEQUAL : GL_LEQUAL);

        var target = _center + _pan;
        var eye = target + new Vector3(
            MathF.Cos(_pitch) * MathF.Sin(_yaw),
            MathF.Sin(_pitch),
            MathF.Cos(_pitch) * MathF.Cos(_yaw)) * _distance;
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);
        float near = reversed ? CameraNear : MathF.Max(_distance * 0.005f, 0.05f);
        float far = _streaming ? _distance + MathF.Max(7000f, _viewRadius * 1.2f) : _distance + _radius * 4f;
        var proj = reversed ? ReversedPerspective(0.8f, w / (float)h, CameraNear) : Matrix4x4.CreatePerspectiveFieldOfView(0.8f, w / (float)h, near, far);
        var model = new Matrix4x4(
            1, 0, 0, 0,
            0, 0, -1, 0,
            0, 1, 0, 0,
            0, 0, 0, 1);
        var vp = view * proj;
        var mvp = model * vp;

        bool world = _streaming || Scene is not null;
        float lightScale = 0f;
        _gbuffer = ms && _hdr;
        var atmosphere = world ? AtmosphereSource?.Invoke(TimeOfDay) ?? Atmosphere.At(TimeOfDay) : ModelAtmosphere();
        bool shadowed = world ? Shadows && atmosphere.Night < 0.5f && RenderShadows(gl, model, view, w / (float)h, near, atmosphere.Light, eye) : RenderModelShadow(gl, model, ModelKeyLight(atmosphere));
        RenderOcclusionDepth(gl, world, model, mvp, EyeModelOf(model, eye), w, h, reversed, ms ? _msFbo : fb);
        if (shadowed)
        {
            gl.BindFramebuffer(GL_FRAMEBUFFER, ms ? _msFbo : fb);
            gl.Viewport(0, 0, w, h);
            gl.DepthFunc(reversed ? GL_GEQUAL : GL_LEQUAL);
        }
        if (world || PresetSky)
            DrawSky(gl, vp, eye, atmosphere);
        else
        {
            float cell = MathF.Pow(10, MathF.Floor(MathF.Log10(_radius * 2f))) / 4f;
            var gridModel = Matrix4x4.CreateScale(cell) * Matrix4x4.CreateTranslation(_center.X, _center.Y - _radius, _center.Z);
            var gridMvp = gridModel * vp;
            gl.UseProgram(_gridProgram);
            gl.UniformMatrix4fv(_gMvp, 1, false, &gridMvp);
            gl.BindVertexArray(_gridVao);
            gl.DrawArrays(GL_LINES, 0, (IntPtr)_gridCount);
        }

        gl.UseProgram(_program);
        gl.UniformMatrix4fv(_uMvp, 1, false, &mvp);
        gl.UniformMatrix4fv(_uModel, 1, false, &model);
        gl.Uniform1i(_uTex, 0);
        gl.Uniform1i(_uNormalTex, 1);
        gl.Uniform1i(_uSpecTex, SpecularUnit);
        gl.Uniform1i(_uLodVis, LodUnit);
        gl.Uniform1i(_uLodOn, lodOn ? 1 : 0);
        gl.Uniform1i(_uMask, 2);
        gl.Uniform1i(_uShadowMap, ShadowUnit);
        gl.Uniform1i(_uClipZeroToOne, reversed ? 1 : 0);
        bool exposurePass = AutoExposure && ms && _hdr;
        bool cameraSpace = exposurePass && !LinearAlbedo;
        gl.Uniform1i(_uGammaSpace, cameraSpace ? 1 : 0);
        gl.Uniform1i(_uTexArray, ArrayUnit);
        gl.Uniform1i(_uUseArray, 0);
        for (int k = 0; k < _uLayer.Length; k++)
            gl.Uniform1i(_uLayer[k], 3 + k);
        gl.Uniform1i(_uLayers, 0);
        gl.Uniform1i(_uInstanced, 0);
        _uniform4f?.Invoke(_uEye, eye.X, eye.Y, eye.Z, 1);
        var eyeModel = Matrix4x4.Invert(model, out var toModel) ? Vector3.Transform(eye, toModel) : eye;
        _uniform3f?.Invoke(_uEyeModel, eyeModel.X, eyeModel.Y, eyeModel.Z);
        gl.Uniform1i(_uBillboard, 0);
        gl.Uniform1i(_uStrand, 0);
        SetFrameIndex(gl);
        gl.Uniform1i(_uSkin, 0);
        gl.Uniform1i(_uCornea, 0);
        gl.Uniform1i(_uMetalRough, 0);
        gl.Uniform1i(_uSkinDetail, 0);
        _uniform4f?.Invoke(_uWeave, 0, 0, 0, 0);
        _uniform4f?.Invoke(_uSheen, 0, 0, 0, 0);
        gl.Uniform1f(_uSheenRoughness, 0);
        gl.Uniform1i(_uModelSky, world ? 0 : 1);
        gl.Uniform1f(_uPixelAngle, 2f * MathF.Tan(0.4f) / Math.Max(1, h));
        BindHairTables(gl);
        var modelNormal = model;
        gl.UniformMatrix4fv(_uModelNormal, 1, false, &modelNormal);
        if (shadowed)
        {
            var cascades = world ? _shadowVp : Enumerable.Repeat(_modelShadowVp, CascadeCount).ToArray();
            fixed (Matrix4x4* matrices = cascades)
                gl.UniformMatrix4fv(_uShadowVp, CascadeCount, false, matrices);
            gl.Uniform1f(_uShadowOn, 1f);
            gl.Uniform1f(_uShadowTexel, 1f / (world ? ShadowSize : ModelShadowSize));
            gl.Uniform1f(_uShadowSplit, world ? CascadeCount : 1f);
            gl.Uniform1f(_uShadowBias, world ? WorldShadowBias : ModelShadowBias);
            gl.ActiveTexture(GL_TEXTURE0 + ShadowUnit);
            gl.BindTexture(GL_TEXTURE_2D, world ? _shadowTex : _modelShadowTex);
            gl.ActiveTexture(GL_TEXTURE0);
        }
        else
            gl.Uniform1f(_uShadowOn, 0f);
        if (world)
        {
            float exposure = (float)Exposure;
            gl.Uniform1f(_uVertexAo, VertexOcclusion ? 1f : 0f);
            SetVec(_uLight, atmosphere.Light, 0);
            SetVec(_uLightColor, atmosphere.LightColor * exposure, 0);
            SetVec(_uFill, Vector3.UnitY, 0);
            SetVec(_uSkyAmbient, atmosphere.SkyAmbient * exposure, 0);
            _emissiveAlways = 0.25f + 1.25f * atmosphere.Night;
            _emissiveNight = 1.5f * atmosphere.Night;
            SetVec(_uGroundAmbient, atmosphere.GroundAmbient * exposure, 0);
            SetVec(_uDirAmbient, atmosphere.DirectionalAmbient * exposure, 0);
            SetVec(_uArtificialUp, atmosphere.ArtificialUp * exposure, 0);
            SetVec(_uArtificialDown, atmosphere.ArtificialDown * exposure, 0);
            lightScale = cameraSpace ? 1f : atmosphere.HdrScale * exposure;
            SetVec(_uFog, atmosphere.Horizon, FogDensity(atmosphere));
        }
        else
        {
            var light = ModelKeyLight(atmosphere);
            SetVec(_uLight, light, 0);
            SetVec(_uLightColor, ModelKeyColour(atmosphere), 0);
            SetVec(_uFill, Vector3.Normalize(new Vector3(-light.X, 0.35f, -light.Z)), 0.35f);
            SetVec(_uSkyAmbient, new Vector3(0.30f, 0.33f, 0.38f), 0);
            SetVec(_uGroundAmbient, new Vector3(0.16f, 0.15f, 0.14f), 0);
            _emissiveAlways = 0.25f;
            _emissiveNight = 0f;
            gl.Uniform1f(_uVertexAo, 0f);
            SetVec(_uFog, Vector3.Zero, 0);
        }

        PrepareLook(gl, world);
        PrepareSkyLight(gl, world, atmosphere, eye);
        PrepareOcclusion(gl, world, vp, eye, w, h, reversed);
        UpdateDetail(eye, now, moving);
        var planes = FrustumPlanes(vp);
        SetTargets(GBufferCount);
        DrawChunks(gl, planes, eye, DrawPass.Solid);
        DrawChunks(gl, planes, eye, DrawPass.Decal);
        SetTargets(1);
        if (world && ShowWater && (_streaming || _aerial))
        {
            DrawWater(gl, vp, eye, far, atmosphere);
            gl.UseProgram(_program);
        }
        DrawChunks(gl, planes, eye, DrawPass.Alpha);
        if (!world) DrawWireframe(gl, mvp);
        if (world && atmosphere.Night > 0.01f)
        {
            DrawLights(gl, vp, view, eye, atmosphere.Night, h);
            gl.UseProgram(_program);
        }
        gl.BindVertexArray(0);
        gl.ActiveTexture(GL_TEXTURE0);

        if (_gbuffer && EnsureResolve(gl, w, h))
        {
            ComposeDeferred(gl, fb, w, h, vp, eye, lightScale, cameraSpace, exposurePass, dt);
            if (cameraSpace)
            {
                if (moving || morePending || _detailDirty) _adaptUntil = now + 3;
                if (now < _adaptUntil) RequestNextFrameRendering();
            }
        }
        else if (ms)
        {
            gl.BindFramebuffer(GL_READ_FRAMEBUFFER, _msFbo);
            gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, fb);
            gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
            gl.BindFramebuffer(GL_FRAMEBUFFER, fb);
        }
        _clipControl?.Invoke(GL_LOWER_LEFT, GL_NEGATIVE_ONE_TO_ONE);
        gl.ClearDepth(1f);
        gl.DepthFunc(GL_LEQUAL);

        ReportCamera(eye, target);
        if (moving || morePending || _detailDirty)
            RequestNextFrameRendering();
        ReportStats(now);
    }

    public Vector3 LookTarget { get; private set; }

    private void ReportCamera(Vector3 yUpEye, Vector3 yUpTarget)
    {
        LookTarget = new Vector3(yUpTarget.X, -yUpTarget.Z, yUpTarget.Y);
        if (!_streaming) return;
        float height = MathF.Max(0f, yUpEye.Y - _groundY);
        var state = new Vector3(yUpEye.X, height, yUpEye.Z);
        if (float.IsFinite(_reportedEye.X) && Vector3.Distance(_reportedEye, state) < MathF.Max(10f, height * 0.05f)) return;
        _reportedEye = state;
        CameraMoved?.Invoke(new Vector3(yUpEye.X, -yUpEye.Z, yUpEye.Y), height);
    }

    private void ReportStats(double now)
    {
        _frameMs = _frameMs * 0.9 + _frameWatch.Elapsed.TotalMilliseconds * 0.1;
        _frames++;
        if (now - _statsAt < 0.5) return;
        double fps = _frames / Math.Max(1e-3, now - _statsAt);
        _statsAt = now;
        _frames = 0;
        string text = $"{_frameMs:F1} ms CPU    {fps:F0} fps    {_drawCalls:N0} draws    {_triangles / 1_000_000.0:F2} M triangles    {_chunks.Count} chunks    {_textureBytes >> 20} MB textures ({_detailBytes >> 20} MB sharp)    {GC.GetTotalMemory(false) >> 20} MB managed";
        StatsUpdated?.Invoke(text);
        MemoryLog.Report("gl " + Name, () => text + "; " + _drawLogText);
        if (_benchLog is { } log)
        {
            try { File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss} {text}{Environment.NewLine}"); }
            catch (IOException) { }
        }
    }

    private struct DrawState
    {
        public int Texture, Normal, HasTexture, HasNormal, Cutout, Coverage, Billboard, Mask, Layers, UseArray, Array, Specular, Strand, Skin, Cornea, SkinDetail, MetalRough;
        public float Emissive, Bumpiness, SpecularIntensity, SheenRoughness;
        public int Layer0, Layer1, Layer2, Layer3;
        public Vector4 Weave, Sheen;
    }

    private void SetVec(int location, Vector3 v, float w) => _uniform4f?.Invoke(location, v.X, v.Y, v.Z, w);

    private float FogDensity(Atmosphere a) => a.FogDensity * MathF.Min(1f, 3000f / MathF.Max(_viewRadius, 1f));

    private unsafe void DrawSky(GlInterface gl, Matrix4x4 vp, Vector3 eye, Atmosphere a)
    {
        if (!Matrix4x4.Invert(vp, out var inv)) return;
        if (DrawPhysicalSky(gl, inv, eye, a)) return;
        gl.Disable(GL_DEPTH_TEST);
        gl.DepthMask(0);
        gl.UseProgram(_skyProgram);
        gl.UniformMatrix4fv(_sInvVp, 1, false, &inv);
        _uniform4f?.Invoke(_sEye, eye.X, eye.Y, eye.Z, 1);
        _uniform4f?.Invoke(_sSun, a.Sun.X, a.Sun.Y, a.Sun.Z, 0);
        _uniform4f?.Invoke(_sSunColor, a.SunColor.X, a.SunColor.Y, a.SunColor.Z, 0);
        _uniform4f?.Invoke(_sZenith, a.Zenith.X, a.Zenith.Y, a.Zenith.Z, 0);
        _uniform4f?.Invoke(_sHorizon, a.Horizon.X, a.Horizon.Y, a.Horizon.Z, 0);
        _uniform4f?.Invoke(_sNight, a.Night, a.CloudCover, (float)(_clock.Elapsed.TotalSeconds % 100000.0), 0);
        gl.BindVertexArray(_skyVao);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        gl.DepthMask(1);
        gl.Enable(GL_DEPTH_TEST);
    }

    private unsafe void DrawWater(GlInterface gl, Matrix4x4 vp, Vector3 eye, float far, Atmosphere a)
    {
        if (_blendFunc is not { } blendFunc) return;
        gl.UseProgram(_waterProgram);
        gl.UniformMatrix4fv(_wVp, 1, false, &vp);
        _uniform4f?.Invoke(_wArea, eye.X, WaterLevel, eye.Z, far * 0.98f);
        _uniform4f?.Invoke(_wEye, eye.X, eye.Y, eye.Z, 1);
        _uniform4f?.Invoke(_wLight, a.Light.X, a.Light.Y, a.Light.Z, 0);
        _uniform4f?.Invoke(_wLightColor, a.LightColor.X, a.LightColor.Y, a.LightColor.Z, 0);
        _uniform4f?.Invoke(_wZenith, a.Zenith.X, a.Zenith.Y, a.Zenith.Z, 0);
        _uniform4f?.Invoke(_wHorizon, a.Horizon.X, a.Horizon.Y, a.Horizon.Z, 0);
        _uniform4f?.Invoke(_wDeep, a.WaterDeep.X, a.WaterDeep.Y, a.WaterDeep.Z, 0);
        _uniform4f?.Invoke(_wFog, a.Horizon.X, a.Horizon.Y, a.Horizon.Z, FogDensity(a));
        if (_waterDirty) UploadWater(gl);
        var holes = _waterHoles;
        var h0 = holes.Length > 0 ? holes[0] : new Vector4(1, 1, 0, 0);
        var h1 = holes.Length > 1 ? holes[1] : new Vector4(1, 1, 0, 0);
        _uniform4f?.Invoke(_wHole0, h0.X, h0.Y, h0.Z, h0.W);
        _uniform4f?.Invoke(_wHole1, h1.X, h1.Y, h1.Z, h1.W);
        gl.Uniform1i(_wMesh, 0);
        gl.Enable(GL_BLEND);
        blendFunc(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
        gl.BindVertexArray(_waterVao);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)6);
        if (_meshWaterVao != 0 && _meshWaterCount > 0)
        {
            gl.Uniform1i(_wMesh, 1);
            gl.BindVertexArray(_meshWaterVao);
            gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)_meshWaterCount);
        }
        gl.Disable(GL_BLEND);
    }

    private unsafe bool EnsureShadowTarget(GlInterface gl)
    {
        if (_shadowFbo != 0) return true;
        if (_shadowFailed) return false;
        _shadowFilled = false;
        _shadowTex = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, _shadowTex);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_COMPONENT32F, ShadowSize * CascadeCount, ShadowSize, 0, GL_DEPTH_COMPONENT, GL_FLOAT, IntPtr.Zero);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER_SHADOW, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER_SHADOW, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S_SHADOW, GL_CLAMP_TO_EDGE_SHADOW);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T_SHADOW, GL_CLAMP_TO_EDGE_SHADOW);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_MODE, GL_COMPARE_REF_TO_TEXTURE);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_FUNC, GL_LESS_SHADOW);
        gl.BindTexture(GL_TEXTURE_2D, 0);
        _shadowFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, _shadowFbo);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, _shadowTex, 0);
        if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE) return true;
        FreeShadows(gl);
        _shadowFailed = true;
        return false;
    }

    private void FreeShadows(GlInterface gl)
    {
        if (_shadowFbo != 0) gl.DeleteFramebuffer(_shadowFbo);
        if (_shadowTex != 0) gl.DeleteTexture(_shadowTex);
        _shadowFbo = _shadowTex = 0;
        _shadowState = null;
        FreeModelShadow(gl);
    }

    private static Vector3[] SliceCorners(Matrix4x4 viewInverse, float aspect, float near, float far)
    {
        float t = MathF.Tan(0.4f);
        var corners = new Vector3[8];
        int k = 0;
        foreach (float d in new[] { near, far })
            foreach (var (sx, sy) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
                corners[k++] = Vector3.Transform(new Vector3(sx * t * aspect * d, sy * t * d, -d), viewInverse);
        return corners;
    }

    private static readonly Vector3[] AabbCorners =
    [
        new(1f, 1f, -1f), new(-1f, 1f, -1f), new(1f, -1f, -1f), new(-1f, -1f, -1f),
        new(1f, 1f, 1f), new(-1f, 1f, 1f), new(1f, -1f, 1f), new(-1f, -1f, 1f),
    ];

    private static readonly int[] AabbTriangles = [0, 1, 2, 1, 2, 3, 4, 5, 6, 5, 6, 7, 0, 2, 4, 2, 4, 6, 1, 3, 5, 3, 5, 7, 0, 1, 4, 1, 4, 5, 2, 3, 6, 3, 6, 7];

    private (int Version, Vector3 Min, Vector3 Max)? _sceneBounds;

    private Vector3[]? SceneCorners(Matrix4x4 lightView)
    {
        if (_sceneBounds is not { } cached || cached.Version != _chunkVersion)
        {
            var (lo, hi) = SceneBounds();
            _sceneBounds = cached = (_chunkVersion, lo, hi);
        }
        var (_, min, max) = cached;
        if (min.X > max.X) return null;
        min -= new Vector3(100f);
        max += new Vector3(100f);
        var centre = (min + max) * 0.5f;
        var extent = (max - min) * 0.5f;
        return [.. AabbCorners.Select(c => Vector3.Transform(c * extent + centre, lightView))];
    }

    private (Vector3 Min, Vector3 Max) SceneBounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var chunk in _chunks.Values)
        {
            foreach (var b in chunk.Batches)
                if (float.IsFinite(b.Radius))
                {
                    min = Vector3.Min(min, b.Center - new Vector3(b.Radius));
                    max = Vector3.Max(max, b.Center + new Vector3(b.Radius));
                }
            foreach (var g in chunk.Groups)
            {
                min = Vector3.Min(min, g.Center - new Vector3(g.Radius));
                max = Vector3.Max(max, g.Center + new Vector3(g.Radius));
            }
        }
        return (min, max);
    }

    private static (float Near, float Far)? NearAndFar(Vector3[]? points, float minX, float maxX, float minY, float maxY)
    {
        if (points is null) return null;
        float near = float.MaxValue, far = float.MinValue;
        var triangles = new (Vector3 A, Vector3 B, Vector3 C, bool Culled)[16];
        var pass = new int[3];
        for (int t = 0; t < 12; t++)
        {
            triangles[0] = (points[AabbTriangles[t * 3]], points[AabbTriangles[t * 3 + 1]], points[AabbTriangles[t * 3 + 2]], false);
            int count = 1;
            for (int plane = 0; plane < 4; plane++)
            {
                float edge = plane switch { 0 => minX, 1 => maxX, 2 => minY, _ => maxY };
                int axis = plane < 2 ? 0 : 1;
                for (int i = 0; i < count; i++)
                {
                    if (triangles[i].Culled) continue;
                    var tri = triangles[i];
                    Vector3[] pts = [tri.A, tri.B, tri.C];
                    int inside = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        float v = axis == 0 ? pts[k].X : pts[k].Y;
                        pass[k] = plane % 2 == 0 ? (v > edge ? 1 : 0) : (v < edge ? 1 : 0);
                        inside += pass[k];
                    }
                    if (pass[1] != 0 && pass[0] == 0) { (pts[0], pts[1]) = (pts[1], pts[0]); pass[0] = 1; pass[1] = 0; }
                    if (pass[2] != 0 && pass[1] == 0) { (pts[1], pts[2]) = (pts[2], pts[1]); pass[1] = 1; pass[2] = 0; }
                    if (pass[1] != 0 && pass[0] == 0) { (pts[0], pts[1]) = (pts[1], pts[0]); pass[0] = 1; pass[1] = 0; }
                    float Axis(Vector3 v) => axis == 0 ? v.X : v.Y;
                    if (inside == 0)
                        triangles[i] = (pts[0], pts[1], pts[2], true);
                    else if (inside == 1)
                    {
                        var d01 = pts[1] - pts[0];
                        var d02 = pts[2] - pts[0];
                        float hit = edge - Axis(pts[0]);
                        var p01 = pts[0] + d01 * (hit / Axis(d01));
                        var p02 = pts[0] + d02 * (hit / Axis(d02));
                        triangles[i] = (pts[0], p02, p01, false);
                    }
                    else if (inside == 2)
                    {
                        if (count >= triangles.Length) continue;
                        triangles[count] = triangles[i + 1];
                        var d20 = pts[0] - pts[2];
                        var d21 = pts[1] - pts[2];
                        float hit = edge - Axis(pts[2]);
                        var p20 = pts[2] + d20 * (hit / Axis(d20));
                        var p21 = pts[2] + d21 * (hit / Axis(d21));
                        triangles[i + 1] = (pts[0], pts[1], p20, false);
                        triangles[i] = (pts[1], p20, p21, false);
                        count++;
                        i++;
                    }
                    else
                        triangles[i] = (pts[0], pts[1], pts[2], false);
                }
            }
            for (int i = 0; i < count; i++)
            {
                if (triangles[i].Culled) continue;
                foreach (float z in new[] { triangles[i].A.Z, triangles[i].B.Z, triangles[i].C.Z })
                {
                    near = MathF.Min(near, z);
                    far = MathF.Max(far, z);
                }
            }
        }
        return near <= far ? (near, far) : null;
    }

    public static readonly StyledProperty<HairLighting?> HairLightingProperty =
        AvaloniaProperty.Register<ModelViewport, HairLighting?>(nameof(HairLighting));

    public HairLighting? HairLighting
    {
        get => GetValue(HairLightingProperty);
        set => SetValue(HairLightingProperty, value);
    }

    private unsafe void BindHairTables(GlInterface gl)
    {
        var tables = HairLighting;
        if (!ReferenceEquals(tables, _hairUploaded))
        {
            _hairUploaded = tables;
            _hairReady = tables is not null && _texImage3D is not null && UploadHairTables(gl, tables);
        }
        gl.Uniform1i(_uHairM, HairUnit);
        gl.Uniform1i(_uHairN, HairUnit + 1);
        gl.Uniform1i(_uHairA, HairUnit + 2);
        gl.Uniform1i(_uHairP, HairUnit + 3);
        gl.Uniform1i(_uHairTables, _hairReady ? 1 : 0);
        int[] targets = [GL_TEXTURE_3D, GL_TEXTURE_3D, GL_TEXTURE_2D, GL_TEXTURE_3D];
        for (int i = 0; i < 4; i++)
        {
            gl.ActiveTexture(GL_TEXTURE0 + HairUnit + i);
            gl.BindTexture(targets[i], _hairReady ? _hairTex[i] : 0);
        }
        gl.ActiveTexture(GL_TEXTURE0);
    }

    private unsafe bool UploadHairTables(GlInterface gl, HairLighting tables)
    {
        HairTable[] list = [tables.Fibre, tables.Azimuth, tables.Reflectance, tables.Colour];
        for (int i = 0; i < 4; i++)
        {
            var t = list[i];
            if (_hairTex[i] == 0) _hairTex[i] = gl.GenTexture();
            int target = i == 2 ? GL_TEXTURE_2D : GL_TEXTURE_3D;
            int internalFormat = t.Channels == 4 ? GL_RGBA16F : GL_R16F;
            int format = t.Channels == 4 ? GL_RGBA : GL_RED;
            gl.BindTexture(target, _hairTex[i]);
            fixed (float* data = t.Values)
            {
                if (target == GL_TEXTURE_2D)
                    gl.TexImage2D(target, 0, internalFormat, t.Width, t.Height, 0, format, GL_FLOAT, (IntPtr)data);
                else
                    _texImage3D!(target, 0, internalFormat, t.Width, t.Height, t.Depth, 0, format, GL_FLOAT, (IntPtr)data);
            }
            gl.TexParameteri(target, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
            gl.TexParameteri(target, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
            gl.TexParameteri(target, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
            gl.TexParameteri(target, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
            if (target == GL_TEXTURE_3D) gl.TexParameteri(target, GL_TEXTURE_WRAP_R, GL_CLAMP_TO_EDGE);
            gl.BindTexture(target, 0);
        }
        return gl.GetError() == 0;
    }

    private static readonly Vector3 ModelLight = Vector3.Normalize(new Vector3(0.45f, 0.75f, 0.35f));

    private const int ModelShadowSize = 4096;
    private const float ModelShadowBias = 0.0012f;
    private const float WorldShadowBias = 0.000125f;
    private int _modelShadowFbo, _modelShadowTex;
    private bool _modelShadowFailed;
    private Matrix4x4 _modelShadowVp;

    private unsafe bool EnsureModelShadowTarget(GlInterface gl)
    {
        if (_modelShadowFbo != 0) return true;
        if (_modelShadowFailed) return false;
        _modelShadowTex = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, _modelShadowTex);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_COMPONENT32F, ModelShadowSize, ModelShadowSize, 0, GL_DEPTH_COMPONENT, GL_FLOAT, IntPtr.Zero);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER_SHADOW, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER_SHADOW, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S_SHADOW, GL_CLAMP_TO_EDGE_SHADOW);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T_SHADOW, GL_CLAMP_TO_EDGE_SHADOW);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_MODE, GL_COMPARE_REF_TO_TEXTURE);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_FUNC, GL_LESS_SHADOW);
        gl.BindTexture(GL_TEXTURE_2D, 0);
        _modelShadowFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, _modelShadowFbo);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, _modelShadowTex, 0);
        if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE) return true;
        FreeModelShadow(gl);
        _modelShadowFailed = true;
        return false;
    }

    private void FreeModelShadow(GlInterface gl)
    {
        if (_modelShadowFbo != 0) gl.DeleteFramebuffer(_modelShadowFbo);
        if (_modelShadowTex != 0) gl.DeleteTexture(_modelShadowTex);
        _modelShadowFbo = _modelShadowTex = 0;
    }

    private unsafe bool RenderModelShadow(GlInterface gl, Matrix4x4 model, Vector3 light)
    {
        if (_shadowProgram == 0 || _radius <= 0 || !EnsureModelShadowTarget(gl)) return false;
        float r = MathF.Max(2f * _radius * 0.55f + 0.7f, 1f);
        var up = MathF.Abs(light.Y) > 0.95f ? Vector3.UnitX : Vector3.UnitY;
        _modelShadowVp = Matrix4x4.CreateLookAt(_center + light * (r + 1f), _center, up) * Matrix4x4.CreateOrthographicOffCenter(-r, r, -r, r, 0.1f, 2f * r + 2f);
        var fitted = _modelShadowVp;

        gl.BindFramebuffer(GL_FRAMEBUFFER, _modelShadowFbo);
        gl.Viewport(0, 0, ModelShadowSize, ModelShadowSize);
        gl.ClearDepth(1f);
        gl.Clear(GL_DEPTH_BUFFER_BIT);
        gl.Enable(GL_DEPTH_TEST);
        gl.DepthFunc(GL_LEQUAL);
        gl.Disable(GL_CULL_FACE);
        if (_polygonOffset is { } offset)
        {
            gl.Enable(GL_POLYGON_OFFSET_FILL);
            offset(2f, 2f);
        }
        gl.UseProgram(_shadowProgram);
        gl.Uniform1i(_sLodOn, 0);
        gl.Uniform1i(_sCutout, 0);
        gl.Uniform1i(_sInstanced, 0);
        var mvp = model * fitted;
        gl.UniformMatrix4fv(_sMvp, 1, false, &mvp);
        var lightModel = Matrix4x4.Invert(model, out var inverse) ? Vector3.Normalize(Vector3.TransformNormal(light, inverse)) : light;
        _uniform3f?.Invoke(_sLightModel, lightModel.X, lightModel.Y, lightModel.Z);
        int strandState = -1;
        foreach (var chunk in _chunks.Values)
            foreach (var b in chunk.Batches)
            {
                if (b.Mesh.Blend || b.Mesh.Coverage && !b.Mesh.Strand) continue;
                int strand = b.Mesh.Strand ? 1 : 0;
                if (strand != strandState) { gl.Uniform1i(_sStrand, strand); strandState = strand; }
                gl.BindVertexArray(b.Mesh.Vao);
                gl.DrawElements(GL_TRIANGLES, StrandShadowCount(b.Mesh), b.Mesh.IndexType, IntPtr.Zero);
            }
        gl.BindVertexArray(0);
        gl.Uniform1i(_sStrand, 0);
        gl.Disable(GL_POLYGON_OFFSET_FILL);
        return true;
    }

    private unsafe bool RenderShadows(GlInterface gl, Matrix4x4 model, Matrix4x4 view, float aspect, float near, Vector3 light, Vector3 eye)
    {
        if (_shadowProgram == 0 || light.Y < 0.05f || !EnsureShadowTarget(gl) || !Matrix4x4.Invert(view, out var viewInverse)) return false;
        var dir = Vector3.Normalize(light);
        var state = (_chunkVersion, view, dir, aspect);
        if (_shadowState == state && Array.IndexOf(_cascadeDirty, true) < 0) return true;
        if (_shadowState != state)
        {
            _shadowState = state;
            Array.Fill(_cascadeDirty, true);
        }
        var lightView = Matrix4x4.CreateLookAt(dir, Vector3.Zero, MathF.Abs(dir.Y) > 0.99f ? Vector3.UnitX : Vector3.UnitY);
        var scene = SceneCorners(lightView);
        var bounds = new (float Bound, float Texel)[CascadeCount];
        var fitted = new Matrix4x4[CascadeCount];
        for (int c = 0; c < CascadeCount; c++)
        {
            var corners = SliceCorners(viewInverse, aspect, near, CascadeIntervals[c]);
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var corner in corners)
            {
                var l = Vector3.Transform(corner, lightView);
                min = Vector3.Min(min, l);
                max = Vector3.Max(max, l);
            }
            float bound = (corners[0] - corners[6]).Length();
            var border = (new Vector2(bound) - new Vector2(max.X - min.X, max.Y - min.Y)) * 0.5f;
            float texel = bound / ShadowSize;
            float x0 = MathF.Floor((min.X - border.X) / texel) * texel, x1 = MathF.Floor((max.X + border.X) / texel) * texel;
            float y0 = MathF.Floor((min.Y - border.Y) / texel) * texel, y1 = MathF.Floor((max.Y + border.Y) / texel) * texel;
            var (nearZ, farZ) = NearAndFar(scene, x0, x1, y0, y1) ?? (min.Z, max.Z);
            var proj = Matrix4x4.CreateOrthographicOffCenter(x0, x1, y0, y1, -farZ, -nearZ);
            fitted[c] = lightView * proj;
            bounds[c] = (bound, texel);
        }
        bool everything = !_shadowFilled || _scissor is null;
        int far = -1;
        for (int k = 0; k < CascadeCount - NearCascades && far < 0; k++)
        {
            int c = NearCascades + (_shadowTurn + k) % (CascadeCount - NearCascades);
            if (_cascadeDirty[c]) far = c;
        }
        _shadowTurn++;
        bool Refresh(int c) => everything || (c < NearCascades && _cascadeDirty[c]) || c == far;
        for (int c = 0; c < CascadeCount; c++)
            if (Refresh(c))
            {
                _shadowVp[c] = fitted[c];
                _cascadeDirty[c] = false;
            }
        _shadowFilled = true;

        gl.BindFramebuffer(GL_FRAMEBUFFER, _shadowFbo);
        gl.Viewport(0, 0, ShadowSize * CascadeCount, ShadowSize);
        gl.ClearDepth(1f);
        if (everything) gl.Clear(GL_DEPTH_BUFFER_BIT);
        gl.Enable(GL_DEPTH_TEST);
        gl.DepthFunc(GL_LEQUAL);
        if (_polygonOffset is { } offset)
        {
            gl.Enable(GL_POLYGON_OFFSET_FILL);
            offset(1f, 0f);
        }
        gl.UseProgram(_shadowProgram);
        gl.Uniform1i(_sLodVis, LodUnit);
        gl.Uniform1i(_sLodOn, _lodTex != 0 && LodTree is not null ? 1 : 0);
        gl.Uniform1f(_sAlphaRef, (float)AlphaReference);
        int boundTexture = -1, boundArray = -1, cutout = -1, useArray = -1;
        float alphaRef = (float)AlphaReference;
        void Material(GpuMesh m)
        {
            int c = (m.Cutout || m.Coverage) && m.Texture is not null ? 1 : 0;
            if (c != cutout) { gl.Uniform1i(_sCutout, c); cutout = c; }
            if (c == 0) return;
            float r = m.Coverage && !m.Cutout ? CoverageShadowAlpha : (float)AlphaReference;
            if (r != alphaRef) { gl.Uniform1f(_sAlphaRef, r); alphaRef = r; }
            int a = m.IsArray ? 1 : 0;
            if (a != useArray) { gl.Uniform1i(_sUseArray, a); useArray = a; }
            int t = m.Texture!.Name;
            if (a == 1 && t != boundArray)
            {
                gl.ActiveTexture(GL_TEXTURE0 + ArrayUnit);
                gl.BindTexture(GL_TEXTURE_2D_ARRAY, t);
                gl.ActiveTexture(GL_TEXTURE0);
                boundArray = t;
            }
            else if (a == 0 && t != boundTexture)
            {
                gl.ActiveTexture(GL_TEXTURE0);
                gl.BindTexture(GL_TEXTURE_2D, t);
                boundTexture = t;
            }
        }
        for (int c = 0; c < CascadeCount; c++)
        {
            if (!Refresh(c)) continue;
            gl.Viewport(ShadowSize * c, 0, ShadowSize, ShadowSize);
            if (!everything && _scissor is { } scissor)
            {
                gl.Enable(GL_SCISSOR_TEST);
                scissor(ShadowSize * c, 0, ShadowSize, ShadowSize);
                gl.Clear(GL_DEPTH_BUFFER_BIT);
                gl.Disable(GL_SCISSOR_TEST);
            }
            var mvp = model * _shadowVp[c];
            gl.UniformMatrix4fv(_sMvp, 1, false, &mvp);
            gl.Uniform1i(_sInstanced, 0);
            var planes = FrustumPlanes(_shadowVp[c]);
            float minRadius = bounds[c].Texel * 5f;
            bool Caster(Vector3 center, float radius) =>
                radius > minRadius && Vector3.Distance(eye, center) - radius <= ShadowMaxDistance && InView(planes, eye, center, radius, false);
            foreach (var chunk in _chunks.Values)
                foreach (var b in chunk.Batches)
                {
                    if (b.Mesh.Blend || b.Mesh.Billboard || b.Mesh.Strand || !Caster(b.Center, b.Radius) || LodHidden(b)) continue;
                    Material(b.Mesh);
                    gl.BindVertexArray(b.Mesh.Vao);
                    gl.DrawElements(GL_TRIANGLES, b.Mesh.Count, b.Mesh.IndexType, IntPtr.Zero);
                }
            if (_drawInstanced is not { } drawInstanced) continue;
            gl.Uniform1i(_sInstanced, 1);
            foreach (var chunk in _chunks.Values)
                foreach (var g in chunk.Groups)
                {
                    if (g.TooFar(eye) || !Caster(g.Center, g.Radius) || LodHidden(g)) continue;
                    foreach (var (vao, m) in g.Meshes)
                    {
                        if (m.Blend || m.Billboard || m.Strand) continue;
                        Material(m);
                        gl.BindVertexArray(vao);
                        drawInstanced(GL_TRIANGLES, m.Count, m.IndexType, IntPtr.Zero, g.Count);
                    }
                }
        }
        gl.BindVertexArray(0);
        gl.Disable(GL_POLYGON_OFFSET_FILL);
        return true;
    }

    public void SetLights(float[]? zUpLights)
    {
        _lightData = zUpLights;
        _lightsDirty = true;
        RequestNextFrameRendering();
    }

    private unsafe void DrawLights(GlInterface gl, Matrix4x4 vp, Matrix4x4 view, Vector3 eye, float night, int height)
    {
        if (_blendFunc is not { } blendFunc || _drawArraysInstanced is not { } drawInstanced || _attribDivisor is not { } divisor) return;
        if (_lightsDirty) UploadLights(gl, divisor);
        if (_lightVao == 0 || _lightCount == 0) return;
        gl.UseProgram(_lightProgram);
        gl.UniformMatrix4fv(_lVp, 1, false, &vp);
        _uniform4f?.Invoke(_lRight, view.M11, view.M21, view.M31, 0);
        _uniform4f?.Invoke(_lUp, view.M12, view.M22, view.M32, 0);
        _uniform4f?.Invoke(_lEye, eye.X, eye.Y, eye.Z, 1);
        gl.Uniform1f(_lNight, Math.Clamp(night, 0f, 1f));
        gl.Uniform1f(_lPixel, 2f * MathF.Tan(0.4f) / Math.Max(1, height));
        gl.DepthMask(0);
        gl.Enable(GL_BLEND);
        blendFunc(1, 1);
        gl.BindVertexArray(_lightVao);
        drawInstanced(GL_TRIANGLES, 0, 6, _lightCount);
        gl.Disable(GL_BLEND);
        gl.DepthMask(1);
    }

    private unsafe void UploadLights(GlInterface gl, VertexAttribDivisorFn divisor)
    {
        _lightsDirty = false;
        if (_lightVao != 0) gl.DeleteVertexArray(_lightVao);
        if (_lightVbo != 0) gl.DeleteBuffer(_lightVbo);
        _lightVao = _lightVbo = _lightCount = 0;
        if (_lightData is not { Length: >= 4 } source || _waterVbo == 0) return;
        var data = new float[source.Length - source.Length % 4];
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            data[i] = source[i];
            data[i + 1] = source[i + 2];
            data[i + 2] = -source[i + 1];
            data[i + 3] = source[i + 3];
        }
        _lightVao = gl.GenVertexArray();
        gl.BindVertexArray(_lightVao);
        gl.BindBuffer(GL_ARRAY_BUFFER, _waterVbo);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 2, GL_FLOAT, 0, 8, IntPtr.Zero);
        _lightVbo = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, _lightVbo);
        fixed (float* p = data)
            gl.BufferData(GL_ARRAY_BUFFER, data.Length * sizeof(float), (IntPtr)p, GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, GL_FLOAT, 0, 16, IntPtr.Zero);
        divisor(1, 1);
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 4, GL_UNSIGNED_BYTE, 1, 16, (IntPtr)12);
        divisor(2, 1);
        gl.BindVertexArray(0);
        _lightCount = data.Length / 4;
    }

    public void SetWater(float[]? zUpTriangles, IReadOnlyList<Vector4> holes)
    {
        _waterTriangles = zUpTriangles;
        _waterHoles = [.. holes];
        _waterDirty = true;
        RequestNextFrameRendering();
    }

    private unsafe void UploadWater(GlInterface gl)
    {
        _waterDirty = false;
        if (_meshWaterVao != 0) gl.DeleteVertexArray(_meshWaterVao);
        if (_meshWaterVbo != 0) gl.DeleteBuffer(_meshWaterVbo);
        _meshWaterVao = _meshWaterVbo = _meshWaterCount = 0;
        if (_waterTriangles is not { Length: >= 9 } source) return;
        var data = new float[source.Length - source.Length % 3];
        for (int i = 0; i + 2 < data.Length; i += 3)
        {
            data[i] = source[i];
            data[i + 1] = source[i + 2];
            data[i + 2] = -source[i + 1];
        }
        _meshWaterVao = gl.GenVertexArray();
        gl.BindVertexArray(_meshWaterVao);
        _meshWaterVbo = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, _meshWaterVbo);
        fixed (float* p = data)
            gl.BufferData(GL_ARRAY_BUFFER, data.Length * sizeof(float), (IntPtr)p, GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, 12, IntPtr.Zero);
        gl.BindVertexArray(0);
        _meshWaterCount = data.Length / 3;
    }

    private enum DrawPass
    {
        Solid,
        Decal,
        Alpha,
    }

    private static bool InPass(GpuMesh m, DrawPass pass) => pass switch
    {
        DrawPass.Solid => !m.Blend,
        DrawPass.Decal => m.Blend && m.Decal,
        _ => m.Blend && !m.Decal,
    };

    private void DrawChunks(GlInterface gl, Vector4[] planes, Vector3 eye, DrawPass pass)
    {
        bool blended = pass != DrawPass.Solid;
        if (!blended)
        {
            _drawLogText = _drawLog?.ToString() ?? string.Empty;
            _drawLog = MemoryLog.Enabled && _chunks.Count == 1 ? new System.Text.StringBuilder() : null;
            _drawCalls = 0;
            _triangles = 0;
            _strandsDrawn = false;
        }
        {
            if (blended)
            {
                if (_blendFunc is not { } blendFunc) return;
                gl.Enable(GL_BLEND);
                blendFunc(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
                gl.DepthMask(0);
            }
            gl.Uniform1i(_uBlend, blended ? 1 : 0);
            gl.Uniform1i(_uCoverage, 0);
            gl.Uniform1f(_uAlphaRef, (float)AlphaReference);
            var state = new DrawState
            {
                Texture = -1, Normal = -1, HasTexture = -1, HasNormal = -1, Cutout = -1, Coverage = 0, Billboard = -1, Specular = -1, SpecularIntensity = -1, Mask = -1, Layers = -1, Emissive = -1, Bumpiness = -1, UseArray = -1, Array = -1,
                Layer0 = -1, Layer1 = -1, Layer2 = -1, Layer3 = -1, Weave = new Vector4(-1), Sheen = new Vector4(-1), SheenRoughness = -1,
            };

            foreach (var chunk in _chunks.Values)
                foreach (var b in chunk.Batches)
                {
                    if (!InPass(b.Mesh, pass)) continue;
                    if (!InView(planes, eye, b.Center, b.Radius, b.Small) || LodHidden(b) || !SlotShown(b.Mesh))
                    {
                        _drawLog?.Append($"{pass}:culled{(b.Mesh.Strand ? "/strand" : "")} | ");
                        continue;
                    }
                    int count = b.Mesh.Strand ? StrandDraw(gl, b.Mesh, eye) : b.Mesh.Count;
                    _drawLog?.Append($"{pass}:{(b.Mesh.Strand ? "strand" : b.Mesh.Coverage ? "coverage" : b.Mesh.Cutout ? "cutout" : b.Mesh.Decal ? "decal" : b.Mesh.Blend ? "blend" : "opaque")}/{(b.Mesh.Texture is null ? "noalb" : "alb")}/{count}of{b.Mesh.Count} | ");
                    if (count <= 0) continue;
                    _strandsDrawn |= b.Mesh.Strand;
                    Bind(gl, b.Mesh, ref state);
                    gl.BindVertexArray(b.Mesh.Vao);
                    gl.DrawElements(GL_TRIANGLES, count, b.Mesh.IndexType, IntPtr.Zero);
                    _drawCalls++;
                    _triangles += b.Triangles;
                }

            if (_drawInstanced is { } drawInstanced)
            {
                gl.Uniform1i(_uInstanced, 1);
                foreach (var chunk in _chunks.Values)
                    foreach (var g in chunk.Groups)
                    {
                        if (g.TooFar(eye) || !InView(planes, eye, g.Center, g.Radius, g.Small) || LodHidden(g)) continue;
                        foreach (var (vao, m) in g.Meshes)
                        {
                            if (!InPass(m, pass)) continue;
                            Bind(gl, m, ref state);
                            gl.BindVertexArray(vao);
                            drawInstanced(GL_TRIANGLES, m.Count, m.IndexType, IntPtr.Zero, g.Count);
                            _drawCalls++;
                            _triangles += m.Count / 3 * g.Count;
                        }
                    }
                gl.Uniform1i(_uInstanced, 0);
            }
            if (state.Coverage == 1) SetCoverage(gl, false);
            gl.Uniform1i(_uCoverage, 0);

            if (blended)
            {
                gl.Uniform1i(_uBlend, 0);
                gl.DepthMask(1);
                gl.Disable(GL_BLEND);
            }
        }
    }

    private bool _gbuffer;
    private System.Text.StringBuilder? _drawLog;
    private string _drawLogText = string.Empty;

    private unsafe void SetTargets(int count)
    {
        if (!_gbuffer || _drawBuffers is not { } drawBuffers) return;
        int* targets = stackalloc int[GBufferCount];
        for (int i = 0; i < count; i++)
            targets[i] = GL_COLOR_ATTACHMENT0 + i;
        drawBuffers(count, (IntPtr)targets);
    }

    private static (float[] Vertices, ushort[] Indices) Oriented(List<Vector3> vertices, List<(int A, int B, int C)> triangles, Vector3 inside)
    {
        var indices = new List<ushort>(triangles.Count * 3);
        foreach (var (a, b, c) in triangles)
        {
            var n = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            var centre = (vertices[a] + vertices[b] + vertices[c]) / 3f;
            bool outward = Vector3.Dot(n, centre - inside) > 0f;
            indices.AddRange(outward ? [(ushort)a, (ushort)b, (ushort)c] : [(ushort)a, (ushort)c, (ushort)b]);
        }
        return ([.. vertices.SelectMany(v => new[] { v.X, v.Y, v.Z })], [.. indices]);
    }

    private static (float[] Vertices, ushort[] Indices) LightSphere(int detail)
    {
        var vertices = new List<Vector3> { -Vector3.UnitX, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitY, -Vector3.UnitZ, Vector3.UnitZ };
        var triangles = new List<(int, int, int)> { (0, 4, 2), (4, 1, 2), (1, 5, 2), (5, 0, 2), (4, 0, 3), (1, 4, 3), (5, 1, 3), (0, 5, 3) };
        var lookup = new Dictionary<Vector3, int>();
        for (int i = 0; i < vertices.Count; i++)
            lookup[vertices[i]] = i;
        int Mid(int a, int b)
        {
            var m = Vector3.Normalize(vertices[a] + vertices[b]);
            if (!lookup.TryGetValue(m, out int i))
            {
                i = vertices.Count;
                vertices.Add(m);
                lookup[m] = i;
            }
            return i;
        }
        for (int d = 0; d < detail; d++)
        {
            var next = new List<(int, int, int)>(triangles.Count * 4);
            foreach (var (a, b, c) in triangles)
            {
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.AddRange([(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]);
            }
            triangles = next;
        }
        return Oriented(vertices, triangles, Vector3.Zero);
    }

    private static (float[] Vertices, ushort[] Indices) LightCone(int segments)
    {
        float k = 1f / MathF.Cos(MathF.PI / segments);
        var vertices = new List<Vector3> { Vector3.Zero, Vector3.UnitZ };
        var triangles = new List<(int, int, int)>();
        for (int i = 0; i < segments; i++)
        {
            float a = i * MathF.Tau / segments;
            vertices.Add(new Vector3(MathF.Cos(a) * k, MathF.Sin(a) * k, 1f));
        }
        for (int i = 0; i < segments; i++)
        {
            int r0 = 2 + i, r1 = 2 + (i + 1) % segments;
            triangles.Add((0, r0, r1));
            triangles.Add((1, r1, r0));
        }
        return Oriented(vertices, triangles, new Vector3(0f, 0f, 0.66f));
    }

    private unsafe (int Vao, int Count) BuildVolume(GlInterface gl, int slot, (float[] Vertices, ushort[] Indices) mesh)
    {
        int vao = gl.GenVertexArray();
        gl.BindVertexArray(vao);
        _volumeVbo[slot] = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, _volumeVbo[slot]);
        fixed (float* p = mesh.Vertices)
            gl.BufferData(GL_ARRAY_BUFFER, mesh.Vertices.Length * sizeof(float), (IntPtr)p, GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, 12, IntPtr.Zero);
        _volumeIbo[slot] = gl.GenBuffer();
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, _volumeIbo[slot]);
        fixed (ushort* p = mesh.Indices)
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, mesh.Indices.Length * sizeof(ushort), (IntPtr)p, GL_STATIC_DRAW);
        _volumeInstanceVbo[slot] = gl.GenBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, _volumeInstanceVbo[slot]);
        for (int k = 0; k < 4; k++)
        {
            gl.EnableVertexAttribArray(1 + k);
            gl.VertexAttribPointer(1 + k, 4, GL_FLOAT, 0, 64, (IntPtr)(k * 16));
            _attribDivisor?.Invoke(1 + k, 1);
        }
        gl.BindVertexArray(0);
        return (vao, mesh.Indices.Length);
    }

    private unsafe void UploadLodLights(GlInterface gl)
    {
        _lodLightsDirty = false;
        var volumes = new[] { new List<float>(), new List<float>() };
        foreach (var l in _lodLights ?? [])
        {
            float falloff = l.Info.Falloff;
            int type = l.Info.Type;
            if (falloff <= 0f || type is not (1 or 2 or 4)) continue;
            var p = ToYUp(l.Position);
            var dir = ToYUp(l.Info.Direction);
            float inner = l.Info.ConeInnerAngle * 0.012319971f, outer = l.Info.ConeOuterAngleOrCapExt * 0.012319971f;
            if (type == 4) outer = l.Info.ConeOuterAngleOrCapExt * 0.25f;
            uint v = l.Rgbi;
            float intensity = (v >> 24) / 255f * 96f;
            var colour = new Vector3((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF) / 255f * intensity;
            if (colour == Vector3.Zero) continue;
            bool cone = type == 2 && outer < 1.4f;
            float radius = (falloff + (type == 4 ? outer : 0f)) * 1.05f;
            volumes[cone ? 1 : 0].AddRange([p.X, p.Y, p.Z, falloff, dir.X, dir.Y, dir.Z, type, colour.X, colour.Y, colour.Z, 0f, l.Info.FalloffExponent, inner, outer, radius]);
        }
        for (int slot = 0; slot < 2; slot++)
        {
            var data = volumes[slot].ToArray();
            _lightInstances[slot] = data.Length / 16;
            gl.BindBuffer(GL_ARRAY_BUFFER, _volumeInstanceVbo[slot]);
            fixed (float* p = data)
                gl.BufferData(GL_ARRAY_BUFFER, data.Length * sizeof(float), (IntPtr)p, GL_STATIC_DRAW);
        }
        gl.BindBuffer(GL_ARRAY_BUFFER, 0);
    }

    private unsafe bool EnsureResolve(GlInterface gl, int w, int h)
    {
        if (_resolveFbo != 0 && w == _resolveW && h == _resolveH) return true;
        FreeResolve(gl);
        _resolveFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, _resolveFbo);
        for (int i = 0; i < GBufferCount; i++)
        {
            _resolveTex[i] = gl.GenTexture();
            gl.BindTexture(GL_TEXTURE_2D, _resolveTex[i]);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
            if (i == 0)
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, w, h, 0, GL_RGBA, GL_HALF_FLOAT, IntPtr.Zero);
            else
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, w, h, 0, GL_RGBA, GL_UNSIGNED_BYTE, IntPtr.Zero);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0 + i, GL_TEXTURE_2D, _resolveTex[i], 0);
        }
        _resolveDepth = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, _resolveDepth);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_COMPONENT32F, w, h, 0, GL_DEPTH_COMPONENT, GL_FLOAT, IntPtr.Zero);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, _resolveDepth, 0);
        bool complete = gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
        _lightFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, _lightFbo);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _resolveTex[0], 0);
        complete &= gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
        gl.BindTexture(GL_TEXTURE_2D, 0);
        if (!complete)
        {
            FreeResolve(gl);
            _hdr = false;
            return false;
        }
        _resolveW = w;
        _resolveH = h;
        return true;
    }

    private void FreeResolve(GlInterface gl)
    {
        if (_resolveFbo != 0) gl.DeleteFramebuffer(_resolveFbo);
        if (_lightFbo != 0) gl.DeleteFramebuffer(_lightFbo);
        for (int i = 0; i < GBufferCount; i++)
        {
            if (_resolveTex[i] != 0) gl.DeleteTexture(_resolveTex[i]);
            _resolveTex[i] = 0;
        }
        if (_resolveDepth != 0) gl.DeleteTexture(_resolveDepth);
        _resolveFbo = _lightFbo = _resolveDepth = _resolveW = _resolveH = 0;
    }

    private unsafe void ComposeDeferred(GlInterface gl, int fb, int w, int h, Matrix4x4 vp, Vector3 eye, float lightScale, bool gammaSpace, bool autoExposure, float dt)
    {
        int* targets = stackalloc int[GBufferCount];
        gl.BindFramebuffer(GL_READ_FRAMEBUFFER, _msFbo);
        gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, _resolveFbo);
        for (int i = 0; i < GBufferCount; i++)
        {
            for (int k = 0; k < GBufferCount; k++)
                targets[k] = k == i ? GL_COLOR_ATTACHMENT0 + i : 0;
            _readBuffer!(GL_COLOR_ATTACHMENT0 + i);
            _drawBuffers!(i + 1, (IntPtr)targets);
            gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        }
        gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_DEPTH_BUFFER_BIT, GL_NEAREST);
        _readBuffer!(GL_COLOR_ATTACHMENT0);

        gl.Disable(GL_DEPTH_TEST);
        if (_lodLightsDirty) UploadLodLights(gl);
        if (lightScale > 0f && _lightInstances[0] + _lightInstances[1] > 0 && _blendFunc is { } blendFunc && _drawInstanced is { } drawInstanced
            && Matrix4x4.Invert(vp, out var inverse))
        {
            gl.BindFramebuffer(GL_FRAMEBUFFER, _lightFbo);
            gl.Viewport(0, 0, w, h);
            gl.Enable(GL_BLEND);
            blendFunc(GL_ONE, GL_ONE);
            gl.DepthMask(0);
            gl.Enable(GL_CULL_FACE);
            _cullFace!(GL_FRONT);
            gl.UseProgram(_deferredProgram);
            gl.UniformMatrix4fv(_dVp, 1, false, &vp);
            gl.UniformMatrix4fv(_dInvVp, 1, false, &inverse);
            _uniform3f?.Invoke(_dEye, eye.X, eye.Y, eye.Z);
            gl.Uniform1f(_dScale, lightScale);
            gl.Uniform1i(_dGammaSpace, gammaSpace ? 1 : 0);
            int[] inputs = [_resolveDepth, _resolveTex[1], _resolveTex[2], _resolveTex[3]];
            for (int i = 0; i < inputs.Length; i++)
            {
                gl.ActiveTexture(GL_TEXTURE0 + GBufferUnit + i);
                gl.BindTexture(GL_TEXTURE_2D, inputs[i]);
            }
            (int Vao, int Count)[] shapes = [(_sphereVao, _sphereCount), (_coneVao, _coneCount)];
            for (int slot = 0; slot < 2; slot++)
            {
                if (_lightInstances[slot] == 0) continue;
                gl.Uniform1i(_dShape, slot);
                gl.BindVertexArray(shapes[slot].Vao);
                drawInstanced(GL_TRIANGLES, shapes[slot].Count, GL_UNSIGNED_SHORT, IntPtr.Zero, _lightInstances[slot]);
            }
            gl.Disable(GL_CULL_FACE);
            gl.DepthMask(1);
            gl.Disable(GL_BLEND);
        }

        gl.BindVertexArray(_skyVao);
        ApplyHairBlur(gl, w, h);
        if (autoExposure && EnsurePost(gl, w, h))
            PostProcess(gl, fb, w, h, dt);
        else
        {
            gl.BindFramebuffer(GL_FRAMEBUFFER, fb);
            gl.Viewport(0, 0, w, h);
            int toneSource = Accumulate(gl, _streaming || Scene is not null, vp, _resolveTex[0], w, h);
            gl.BindFramebuffer(GL_FRAMEBUFFER, fb);
            gl.Viewport(0, 0, w, h);
            gl.UseProgram(_toneProgram);
            Input(gl, 0, toneSource);
            gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        }
        gl.BindVertexArray(0);
        gl.ActiveTexture(GL_TEXTURE0);
        gl.Enable(GL_DEPTH_TEST);
    }

    private static int PostProgram(GlInterface gl, string header, string fragment)
    {
        int program = Link(gl, header + SkyVertexShader, header + fragment);
        gl.UseProgram(program);
        gl.Uniform1i(gl.GetUniformLocationString(program, "uSrc"), GBufferUnit);
        gl.Uniform1i(gl.GetUniformLocationString(program, "uLum"), GBufferUnit + 1);
        gl.Uniform1i(gl.GetUniformLocationString(program, "uPrevious"), GBufferUnit + 1);
        gl.Uniform1i(gl.GetUniformLocationString(program, "uBloom"), GBufferUnit + 2);
        return program;
    }

    private static float[] BloomWeights(float deviation, float multiplier)
    {
        static float Gaussian(float x, float rho) => 1f / MathF.Sqrt(2f * 3.14159265f * rho * rho) * MathF.Exp(-(x * x) / (2f * rho * rho));
        var weights = new float[15];
        weights[7] = Gaussian(0f, deviation);
        for (int i = 1; i < 8; i++)
            weights[7 - i] = weights[7 + i] = multiplier * Gaussian(i, deviation);
        return weights;
    }

    private static void Input(GlInterface gl, int slot, int texture)
    {
        gl.ActiveTexture(GL_TEXTURE0 + GBufferUnit + slot);
        gl.BindTexture(GL_TEXTURE_2D, texture);
    }

    private static (int Fbo, int Texture) PostTarget(GlInterface gl, int w, int h, int internalFormat, int format, int type, bool linear)
    {
        int texture = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, linear ? GL_LINEAR : GL_NEAREST);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, linear ? GL_LINEAR : GL_NEAREST);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        gl.TexImage2D(GL_TEXTURE_2D, 0, internalFormat, w, h, 0, format, type, IntPtr.Zero);
        int fbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, fbo);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
        return (fbo, texture);
    }

    private bool EnsurePost(GlInterface gl, int w, int h)
    {
        int bw = Math.Max(1, w / 8), bh = Math.Max(1, h / 8);
        if (_lumFbo[0] != 0 && bw == _bloomW && bh == _bloomH) return true;
        bool fresh = _lumFbo[0] == 0;
        if (fresh)
        {
            for (int i = 0; i < LumSizes.Length; i++)
                (_lumFbo[i], _lumTex[i]) = PostTarget(gl, LumSizes[i], LumSizes[i], GL_R32F, GL_RED, GL_FLOAT, false);
            for (int i = 0; i < 2; i++)
                (_adaptFbo[i], _adaptTex[i]) = PostTarget(gl, 1, 1, GL_R32F, GL_RED, GL_FLOAT, false);
            _adaptValid = false;
        }
        for (int i = 0; i < 2; i++)
        {
            if (_bloomFbo[i] != 0) gl.DeleteFramebuffer(_bloomFbo[i]);
            if (_bloomTex[i] != 0) gl.DeleteTexture(_bloomTex[i]);
            (_bloomFbo[i], _bloomTex[i]) = PostTarget(gl, bw, bh, GL_RGBA16F, GL_RGBA, GL_HALF_FLOAT, true);
        }
        bool complete = gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
        gl.BindTexture(GL_TEXTURE_2D, 0);
        _bloomW = bw;
        _bloomH = bh;
        if (!complete) FreePost(gl);
        return complete;
    }

    private void FreePost(GlInterface gl)
    {
        foreach (var fbo in _lumFbo.Concat(_adaptFbo).Concat(_bloomFbo))
            if (fbo != 0) gl.DeleteFramebuffer(fbo);
        foreach (var texture in _lumTex.Concat(_adaptTex).Concat(_bloomTex))
            if (texture != 0) gl.DeleteTexture(texture);
        Array.Clear(_lumFbo);
        Array.Clear(_lumTex);
        Array.Clear(_adaptFbo);
        Array.Clear(_adaptTex);
        Array.Clear(_bloomFbo);
        Array.Clear(_bloomTex);
        _bloomW = _bloomH = 0;
        _adaptValid = false;
    }

    private void PostProcess(GlInterface gl, int fb, int w, int h, float dt)
    {
        void Pass(int fbo, int width, int height, int program)
        {
            gl.BindFramebuffer(GL_FRAMEBUFFER, fbo);
            gl.Viewport(0, 0, width, height);
            gl.UseProgram(program);
        }

        Pass(_lumFbo[0], LumSizes[0], LumSizes[0], _lumSampleProgram);
        Input(gl, 0, _resolveTex[0]);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        for (int i = 1; i < LumSizes.Length; i++)
        {
            Pass(_lumFbo[i], LumSizes[i], LumSizes[i], _lumReduceProgram);
            Input(gl, 0, _lumTex[i - 1]);
            gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        }

        int next = 1 - _adaptCurrent;
        Pass(_adaptFbo[next], 1, 1, _lumAdaptProgram);
        Input(gl, 0, _lumTex[^1]);
        Input(gl, 1, _adaptTex[_adaptCurrent]);
        gl.Uniform1f(_aBlend, _adaptValid ? MathF.Min(dt * LumBlendSpeed, 1f) : 1f);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        _adaptCurrent = next;
        _adaptValid = true;
        int lum = _adaptTex[_adaptCurrent];

        Pass(_bloomFbo[0], _bloomW, _bloomH, _bloomBrightProgram);
        Input(gl, 0, _resolveTex[0]);
        Input(gl, 1, lum);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        Pass(_bloomFbo[1], _bloomW, _bloomH, _bloomBlurProgram);
        Input(gl, 0, _bloomTex[0]);
        _uniform2i?.Invoke(_bStep, 1, 0);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        Pass(_bloomFbo[0], _bloomW, _bloomH, _bloomBlurProgram);
        Input(gl, 0, _bloomTex[1]);
        _uniform2i?.Invoke(_bStep, 0, 1);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);

        Pass(fb, w, h, _finalProgram);
        gl.Uniform1i(_fEncode, LinearAlbedo ? 1 : 0);
        Input(gl, 0, _resolveTex[0]);
        Input(gl, 1, lum);
        Input(gl, 2, _bloomTex[0]);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
    }

    private unsafe bool UpdateLodVisibility(GlInterface gl)
    {
        if (LodTree is not { } tree || _texSubImage2D is not { } sub)
            return false;
        var target = _center + _pan;
        var eyeYUp = target + new Vector3(
            _distance * MathF.Cos(_pitch) * MathF.Sin(_yaw),
            _distance * MathF.Sin(_pitch),
            _distance * MathF.Cos(_pitch) * MathF.Cos(_yaw));
        bool fresh = _lodTex == 0 || !ReferenceEquals(_lodTexTree, tree) || _lodRows != tree.Rows;
        if (fresh)
        {
            if (_lodTex != 0) gl.DeleteTexture(_lodTex);
            _lodTex = gl.GenTexture();
            _lodTexTree = tree;
            _lodRows = tree.Rows;
            gl.ActiveTexture(GL_TEXTURE0 + LodUnit);
            gl.BindTexture(GL_TEXTURE_2D, _lodTex);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_R8, RageForge.Gta5.Maps.Gta5LodTree.Width, tree.Rows, 0, GL_RED, GL_UNSIGNED_BYTE, IntPtr.Zero);
        }
        bool changed = tree.Update(new Vector3(eyeYUp.X, -eyeYUp.Z, eyeYUp.Y));
        var dirty = tree.TakeDirty();
        if (fresh) dirty = (0, tree.Rows);
        gl.ActiveTexture(GL_TEXTURE0 + LodUnit);
        gl.BindTexture(GL_TEXTURE_2D, _lodTex);
        if (dirty is { } d)
        {
            fixed (byte* p = tree.Visible)
                sub(GL_TEXTURE_2D, 0, 0, d.FirstRow, RageForge.Gta5.Maps.Gta5LodTree.Width, d.Rows, GL_RED, GL_UNSIGNED_BYTE,
                    (IntPtr)(p + (long)d.FirstRow * RageForge.Gta5.Maps.Gta5LodTree.Width));
            _chunkVersion++;
        }
        gl.ActiveTexture(GL_TEXTURE0);
        return true;
    }

    private void SetCoverage(GlInterface gl, bool on)
    {
        if (on)
        {
            gl.Enable(GL_SAMPLE_ALPHA_TO_COVERAGE);
            gl.Enable(GL_BLEND);
            _blendFunc?.Invoke(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
        }
        else
        {
            gl.Disable(GL_SAMPLE_ALPHA_TO_COVERAGE);
            gl.Disable(GL_BLEND);
        }
    }

    private static bool InView(Vector4[] planes, Vector3 eye, Vector3 c, float radius, bool small)
    {
        if (float.IsInfinity(radius)) return true;
        if (small && Vector3.Distance(c, eye) - radius > SmallDistance) return false;
        foreach (var pl in planes)
            if (pl.X * c.X + pl.Y * c.Y + pl.Z * c.Z + pl.W < -radius)
                return false;
        return true;
    }

    private void Bind(GlInterface gl, GpuMesh m, ref DrawState s)
    {
        BindLook(gl, m);
        BindPaint(m.Paint);
        int texture = m.IsArray ? 0 : m.Texture?.Name ?? 0, normal = m.Normal?.Name ?? 0;
        int ht = m.Texture is not null ? 1 : 0, hn = normal != 0 ? 1 : 0, ct = m.Cutout ? 1 : 0;
        int ua = m.IsArray ? 1 : 0;
        if (ua != s.UseArray) { gl.Uniform1i(_uUseArray, ua); s.UseArray = ua; }
        if (m.IsArray && m.Texture!.Name != s.Array)
        {
            gl.ActiveTexture(GL_TEXTURE0 + ArrayUnit);
            gl.BindTexture(GL_TEXTURE_2D_ARRAY, m.Texture.Name);
            gl.ActiveTexture(GL_TEXTURE0);
            s.Array = m.Texture.Name;
        }
        if (ht != s.HasTexture) { gl.Uniform1i(_uHasTex, ht); s.HasTexture = ht; }
        if (hn != s.HasNormal) { gl.Uniform1i(_uHasNormal, hn); s.HasNormal = hn; }
        if (hn == 1 && m.Bumpiness != s.Bumpiness) { gl.Uniform1f(_uBumpiness, m.Bumpiness); s.Bumpiness = m.Bumpiness; }
        if (ct != s.Cutout) { gl.Uniform1i(_uCutout, ct); s.Cutout = ct; }
        int sp = m.Specular?.Name ?? 0;
        if (sp != s.Specular)
        {
            gl.Uniform1i(_uHasSpec, sp != 0 ? 1 : 0);
            BindUnit(gl, SpecularUnit, sp, ref s.Specular);
            gl.ActiveTexture(GL_TEXTURE0);
        }
        if (m.SpecularIntensity != s.SpecularIntensity) { gl.Uniform1f(_uSpecIntensity, m.SpecularIntensity); s.SpecularIntensity = m.SpecularIntensity; }
        int bb = m.Billboard ? 1 : 0;
        if (bb != s.Billboard) { gl.Uniform1i(_uBillboard, bb); s.Billboard = bb; }
        int cv = m.Coverage ? 1 : 0;
        if (cv != s.Coverage)
        {
            gl.Uniform1i(_uCoverage, cv);
            SetCoverage(gl, cv == 1);
            s.Coverage = cv;
        }
        float em = m.Emissive switch { 1 => _emissiveAlways, 2 => _emissiveNight, _ => 0f };
        if (em != s.Emissive) { gl.Uniform1f(_uEmissive, em); s.Emissive = em; }
        int strand = m.Strand ? 1 : 0;
        if (strand != s.Strand) { gl.Uniform1i(_uStrand, strand); s.Strand = strand; }
        int skin = m.Skin ? 1 : 0;
        if (skin != s.Skin) { gl.Uniform1i(_uSkin, skin); s.Skin = skin; }
        int cornea = m.Cornea ? 1 : 0;
        if (cornea != s.Cornea) { gl.Uniform1i(_uCornea, cornea); s.Cornea = cornea; }
        int metalRough = m.MetalRough ? 1 : 0;
        if (metalRough != s.MetalRough) { gl.Uniform1i(_uMetalRough, metalRough); s.MetalRough = metalRough; }
        int skinDetail = m.DetailRegion is not null && m.DetailNormal is not null && m.DetailControl is not null ? 1 : 0;
        if (skinDetail == 1)
        {
            BindUnit(gl, 3, m.DetailRegion!.Name, ref s.Layer0);
            BindUnit(gl, 4, m.DetailNormal!.Name, ref s.Layer1);
            BindUnit(gl, 5, m.DetailControl!.Name, ref s.Layer2);
            gl.ActiveTexture(GL_TEXTURE0);
            SetVec(_uDetailSettings, new Vector3(m.DetailSettings.X, m.DetailSettings.Y, m.DetailSettings.Z), m.DetailSettings.W);
        }
        if (skinDetail != s.SkinDetail) { gl.Uniform1i(_uSkinDetail, skinDetail); s.SkinDetail = skinDetail; }
        var weave = m.Weave is not null ? m.WeaveSettings : Vector4.Zero;
        if (m.Weave is { } weaveTexture)
        {
            BindUnit(gl, 6, weaveTexture.Name, ref s.Layer3);
            gl.ActiveTexture(GL_TEXTURE0);
        }
        if (weave != s.Weave) { _uniform4f?.Invoke(_uWeave, weave.X, weave.Y, weave.Z, weave.W); s.Weave = weave; }
        if (m.Sheen != s.Sheen) { _uniform4f?.Invoke(_uSheen, m.Sheen.X, m.Sheen.Y, m.Sheen.Z, m.Sheen.W); s.Sheen = m.Sheen; }
        if (m.SheenRoughness != s.SheenRoughness) { gl.Uniform1f(_uSheenRoughness, m.SheenRoughness); s.SheenRoughness = m.SheenRoughness; }
        if (texture != s.Texture)
        {
            gl.ActiveTexture(GL_TEXTURE0);
            gl.BindTexture(GL_TEXTURE_2D, texture);
            s.Texture = texture;
        }
        if (normal != s.Normal)
        {
            gl.ActiveTexture(GL_TEXTURE1);
            gl.BindTexture(GL_TEXTURE_2D, normal);
            s.Normal = normal;
        }
        int layers = m.Mask is not null ? m.Layers.Length : 0;
        if (layers != s.Layers) { gl.Uniform1i(_uLayers, layers); s.Layers = layers; }
        if (layers == 0) return;
        BindUnit(gl, 2, m.Mask!.Name, ref s.Mask);
        BindUnit(gl, 3, m.Layers[0].Name, ref s.Layer0);
        if (layers > 1) BindUnit(gl, 4, m.Layers[1].Name, ref s.Layer1);
        if (layers > 2) BindUnit(gl, 5, m.Layers[2].Name, ref s.Layer2);
        if (layers > 3) BindUnit(gl, 6, m.Layers[3].Name, ref s.Layer3);
    }

    private static void BindUnit(GlInterface gl, int unit, int texture, ref int bound)
    {
        if (texture == bound) return;
        gl.ActiveTexture(GL_TEXTURE0 + unit);
        gl.BindTexture(GL_TEXTURE_2D, texture);
        bound = texture;
    }

    private static Matrix4x4 ReversedPerspective(float fov, float aspect, float near)
    {
        float y = 1f / MathF.Tan(fov * 0.5f);
        return new Matrix4x4(
            y / aspect, 0, 0, 0,
            0, y, 0, 0,
            0, 0, 0, -1,
            0, 0, near, 0);
    }

    private static Vector4[] FrustumPlanes(Matrix4x4 m)
    {
        var c1 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var c2 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var c3 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var c4 = new Vector4(m.M14, m.M24, m.M34, m.M44);
        Vector4[] planes = [c4 + c1, c4 - c1, c4 + c2, c4 - c2, c3, c4 - c3];
        for (int i = 0; i < planes.Length; i++)
        {
            float len = new Vector3(planes[i].X, planes[i].Y, planes[i].Z).Length();
            if (len > 0) planes[i] /= len;
        }
        return planes;
    }

    private bool ApplyMovement(float dt)
    {
        if (_keys.Count == 0) return false;
        var forward = -new Vector3(MathF.Cos(_pitch) * MathF.Sin(_yaw), MathF.Sin(_pitch), MathF.Cos(_pitch) * MathF.Cos(_yaw));
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var move = Vector3.Zero;
        if (_keys.Contains(Key.W) || _keys.Contains(Key.Z) || _keys.Contains(Key.Up)) move += forward;
        if (_keys.Contains(Key.S) || _keys.Contains(Key.Down)) move -= forward;
        if (_keys.Contains(Key.D) || _keys.Contains(Key.Right)) move += right;
        if (_keys.Contains(Key.A) || _keys.Contains(Key.Q) || _keys.Contains(Key.Left)) move -= right;
        if (_keys.Contains(Key.E) || _keys.Contains(Key.Space)) move += Vector3.UnitY;
        if (_keys.Contains(Key.C)) move -= Vector3.UnitY;
        if (move == Vector3.Zero) return false;
        float baseSpeed = _streaming ? 2.5f * Math.Clamp(_distance, 2f, 40f) : MathF.Max(_radius * 0.35f, 2f);
        bool fast = _keys.Contains(Key.LeftShift) || _keys.Contains(Key.RightShift);
        bool slow = _keys.Contains(Key.LeftCtrl) || _keys.Contains(Key.RightCtrl);
        float speed = baseSpeed * (fast ? 4f : 1f) * (slow ? 0.25f : 1f);
        _pan += Vector3.Normalize(move) * speed * dt;
        return true;
    }

    private static bool IsMovementKey(Key k) => k is Key.W or Key.Z or Key.S or Key.A or Key.Q or Key.D or Key.E or Key.C
        or Key.Space or Key.Up or Key.Down or Key.Left or Key.Right or Key.LeftShift or Key.RightShift;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            _keys.Add(e.Key);
            return;
        }
        bool shortcut = e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is Key.S or Key.E;
        if (!IsMovementKey(e.Key) || shortcut || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return;
        if (_keys.Add(e.Key))
        {
            _lastFrame = _clock.Elapsed.TotalSeconds;
            RequestNextFrameRendering();
        }
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        _keys.Remove(e.Key);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _keys.Clear();
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        FreeAll(gl);
        while (_pending.TryDequeue(out _)) { }
        FreeMultisample(gl);
        FreeResolve(gl);
        FreePost(gl);
        foreach (var program in new[] { _lumSampleProgram, _lumReduceProgram, _lumAdaptProgram, _bloomBrightProgram, _bloomBlurProgram, _finalProgram })
            if (program != 0) gl.DeleteProgram(program);
        _lumSampleProgram = _lumReduceProgram = _lumAdaptProgram = _bloomBrightProgram = _bloomBlurProgram = _finalProgram = 0;
        foreach (var vao in new[] { _sphereVao, _coneVao })
            if (vao != 0) gl.DeleteVertexArray(vao);
        foreach (var buffer in _volumeVbo.Concat(_volumeIbo).Concat(_volumeInstanceVbo))
            if (buffer != 0) gl.DeleteBuffer(buffer);
        foreach (var program in new[] { _deferredProgram, _toneProgram })
            if (program != 0) gl.DeleteProgram(program);
        Array.Clear(_volumeVbo);
        Array.Clear(_volumeIbo);
        Array.Clear(_volumeInstanceVbo);
        Array.Clear(_lightInstances);
        _sphereVao = _coneVao = _deferredProgram = _toneProgram = 0;
        _lodLightsDirty = true;
        if (_gridVao != 0) gl.DeleteVertexArray(_gridVao);
        if (_gridVbo != 0) gl.DeleteBuffer(_gridVbo);
        if (_program != 0) gl.DeleteProgram(_program);
        if (_gridProgram != 0) gl.DeleteProgram(_gridProgram);
        foreach (var vao in new[] { _skyVao, _waterVao, _meshWaterVao, _lightVao })
            if (vao != 0) gl.DeleteVertexArray(vao);
        foreach (var vbo in new[] { _skyVbo, _waterVbo, _meshWaterVbo, _lightVbo })
            if (vbo != 0) gl.DeleteBuffer(vbo);
        if (_lightProgram != 0) gl.DeleteProgram(_lightProgram);
        if (_shadowProgram != 0) gl.DeleteProgram(_shadowProgram);
        FreeShadows(gl);
        FreeLook(gl);
        FreeAccumulate(gl);
        FreeHairBlur(gl);
        if (_hairBlurProgram != 0) gl.DeleteProgram(_hairBlurProgram);
        _hairBlurProgram = 0;
        if (_accumProgram != 0) gl.DeleteProgram(_accumProgram);
        _accumProgram = 0;
        _shadowProgram = 0;
        _shadowFailed = false;
        _meshWaterVao = _meshWaterVbo = _meshWaterCount = 0;
        _lightVao = _lightVbo = _lightCount = _lightProgram = 0;
        foreach (var program in new[] { _skyProgram, _waterProgram })
            if (program != 0) gl.DeleteProgram(program);
        _gridVao = _gridVbo = _program = _gridProgram = 0;
        _skyVao = _skyVbo = _waterVao = _waterVbo = _skyProgram = _waterProgram = 0;
        _contextLost = true;
        IsReady = false;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var props = e.GetCurrentPoint(this).Properties;
        _panning = props.IsRightButtonPressed || props.IsMiddleButtonPressed;
        _last = e.GetPosition(this);
        e.Pointer.Capture(this);
        if (e.ClickCount == 2)
            ResetView();
        Focus();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _last = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_last is not { } last) return;
        var p = e.GetPosition(this);
        float dx = (float)(p.X - last.X), dy = (float)(p.Y - last.Y);
        _last = p;
        if (_panning)
        {
            var right = new Vector3(MathF.Cos(_yaw), 0, -MathF.Sin(_yaw));
            float k = _distance * 0.0015f;
            if (_streaming)
            {
                var ahead = -new Vector3(MathF.Sin(_yaw), 0, MathF.Cos(_yaw));
                _pan += (-right * dx + ahead * dy) * k;
            }
            else
                _pan += (-right * dx + Vector3.UnitY * dy) * k;
        }
        else
        {
            _yaw -= dx * 0.008f;
            _pitch = Math.Clamp(_pitch + dy * 0.008f, -1.55f, 1.55f);
        }
        RequestNextFrameRendering();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        float max = _streaming ? MathF.Max(4000f, _viewRadius * 0.8f) : _radius * 40f;
        _distance = Math.Clamp(_distance * (e.Delta.Y > 0 ? 1f / 1.1f : 1.1f), MathF.Min(_radius * 0.05f, 1f), max);
        RequestNextFrameRendering();
        e.Handled = true;
    }

    protected override void OnSizeChanged(Avalonia.Controls.SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        RequestNextFrameRendering();
    }
}
