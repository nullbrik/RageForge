/* RAGEFORGE - Scene Batcher */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.World;

public sealed class SceneBatch
{
    public required float[] Vertices { get; set; }
    public required uint[] Indices { get; set; }
    public DecodedTexture? Texture { get; set; }
    public DecodedTexture? Normal { get; set; }
    public DecodedTexture? Mask { get; set; }
    public DecodedTexture?[]? Layers { get; set; }
    public TerrainBlend? Terrain { get; set; }
    public float[]? TerrainExtra { get; set; }
    public IReadOnlyList<DecodedTexture>? TextureArray { get; set; }
    public bool Cutout { get; init; }
    public byte Emissive { get; init; }
    public float Bumpiness { get; init; } = 1f;
    public DecodedTexture? Specular { get; set; }
    public float SpecularIntensity { get; init; }
    public bool Coverage { get; init; }
    public bool Billboard { get; init; }
    public int[] LodIds { get; init; } = [];
    public bool Blend { get; init; }
    public bool Decal { get; init; }
    public bool Water { get; init; }
    public bool Small { get; init; }
    public MaterialLook Look { get; init; } = MaterialLook.None;
    public Vector3 Center { get; init; }
    public float Radius { get; init; }
    public int Triangles { get; init; }

    public void Release()
    {
        Vertices = [];
        Indices = [];
        Texture = null;
        Normal = null;
        Specular = null;
        Mask = null;
        Layers = null;
        Terrain = null;
        TerrainExtra = null;
        TextureArray = null;
    }
}

public sealed record InstanceGroup(int Model, Matrix4x4[] Transforms, Vector3 Center, float Radius, bool Small, int Tint = 0, float MaxDistance = float.PositiveInfinity)
{
    public int[] LodIds => Transforms.Any(t => t.M14 >= 0f) ? [] : [.. Transforms.Select(t => (int)(-t.M14 - 1f)).Distinct()];
}

public static class SceneBatcher
{
    public const long DuplicationBudget = 50_000;
    public const int Stride = 10;
    private const int MaxVertices = 1 << 16;
    public const int MaxArrayLayers = 256;
    public const int TerrainExtraStride = 3;

    private readonly record struct Key(int CellX, int CellY, bool Small, byte[]? Texture, byte[]? Normal, bool Cutout, bool Blend, bool Decal,
        byte[]? Mask, byte[]? Layer0, byte[]? Layer1, byte[]? Layer2, byte[]? Layer3, byte Emissive = 0,
        TtpfFormat? ArrayFormat = null, uint ArrayWidth = 0, uint ArrayHeight = 0, int ArrayLevels = 0, float Bumpiness = 0f, bool Coverage = false, bool Billboard = false, byte[]? Specular = null, float SpecularIntensity = 0f)
    {
        public MaterialLook Look { get; init; } = MaterialLook.None;
        public TerrainBlend? Terrain { get; init; }
        public bool Water { get; init; }
    }

    private sealed class KeyComparer : IEqualityComparer<Key>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals(Key a, Key b) =>
            a.CellX == b.CellX && a.CellY == b.CellY && a.Small == b.Small && ReferenceEquals(a.Texture, b.Texture)
            && ReferenceEquals(a.Normal, b.Normal) && a.Cutout == b.Cutout && a.Blend == b.Blend && a.Decal == b.Decal
            && ReferenceEquals(a.Mask, b.Mask) && ReferenceEquals(a.Layer0, b.Layer0) && ReferenceEquals(a.Layer1, b.Layer1)
            && ReferenceEquals(a.Layer2, b.Layer2) && ReferenceEquals(a.Layer3, b.Layer3) && a.Emissive == b.Emissive
            && a.ArrayFormat == b.ArrayFormat && a.ArrayWidth == b.ArrayWidth && a.ArrayHeight == b.ArrayHeight && a.ArrayLevels == b.ArrayLevels
            && a.Bumpiness == b.Bumpiness && a.Coverage == b.Coverage && a.Billboard == b.Billboard
            && ReferenceEquals(a.Specular, b.Specular) && a.SpecularIntensity == b.SpecularIntensity && a.Look == b.Look
            && ReferenceEquals(a.Terrain, b.Terrain) && a.Water == b.Water;

        public int GetHashCode(Key k) => HashCode.Combine(HashCode.Combine(k.CellX, k.CellY, k.Small, Id(k.Texture), Id(k.Normal), k.Cutout, k.Blend, k.Decal),
            Id(k.Mask), Id(k.Layer0), Id(k.Layer1), Id(k.Layer2), HashCode.Combine(Id(k.Layer3), k.Emissive, k.ArrayFormat, k.ArrayWidth, k.ArrayHeight, k.ArrayLevels, k.Bumpiness), HashCode.Combine(k.Coverage, k.Billboard, Id(k.Specular), k.SpecularIntensity, k.Look.Model, k.Terrain is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Terrain), k.Water));

        private static int Id(byte[]? a) => a is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a);
    }

    private readonly record struct Part(DecodedMesh Mesh, Matrix4x4 Transform, List<Vec2>? Uv, List<Vec2>? Uv1, int Vertices, int Triangles, int Row, int Layer = -1, int LodId = -1)
    {
        public byte[]? Alpha => Mesh.VertexAlpha is { } a && a.Length == Vertices ? a : null;

        public byte[]? Artificial => Mesh.ArtificialLight is { } a && a.Length == Vertices ? a : null;

        public float Tint(int vertex)
        {
            uint c = Mesh.TintColour(Row, vertex) ?? 0xFFFF_FFFFu;
            float r = 1f - Transform.M14, g = 1f - Transform.M24, b = 1f - Transform.M34;
            if (r == 1f && g == 1f && b == 1f) return BitConverter.UInt32BitsToSingle(c);
            static uint Scale(uint channel, float f) => (uint)Math.Clamp(MathF.Round(channel * f), 0f, 255f);
            uint packed = Scale(c & 0xFF, r) | Scale((c >> 8) & 0xFF, g) << 8 | Scale((c >> 16) & 0xFF, b) << 16 | (c & 0xFF00_0000u);
            return BitConverter.UInt32BitsToSingle(packed);
        }
    }

    private sealed class Group(Key key, DecodedTexture? texture, DecodedTexture? normal, TerrainLayers? terrain)
    {
        public readonly Key Key = key;
        public readonly DecodedTexture? Texture = texture;
        public readonly DecodedTexture? Normal = normal;
        public readonly TerrainLayers? Terrain = terrain;
        public readonly List<Part> Parts = [];
        public readonly List<DecodedTexture> ArrayLayers = [];
        public readonly Dictionary<byte[], int> LayerOf = new(ReferenceEqualityComparer.Instance);
        public int Vertices;

        public bool Accepts(int vertices, DecodedTexture? layer) =>
            Vertices + vertices <= MaxVertices
            && (layer is not { } l || LayerOf.ContainsKey(l.Rgba) || ArrayLayers.Count < MaxArrayLayers);

        public int LayerFor(DecodedTexture? layer)
        {
            if (layer is not { } l) return -1;
            if (LayerOf.TryGetValue(l.Rgba, out int index)) return index;
            index = ArrayLayers.Count;
            ArrayLayers.Add(l);
            LayerOf[l.Rgba] = index;
            return index;
        }
    }

    private static (Key Key, DecodedTexture? Texture, DecodedTexture? Normal, TerrainLayers? Terrain, List<Vec2>? Uv, List<Vec2>? Uv1) KeyOf(
        int cellX, int cellY, bool small, DecodedMesh mesh, bool arrays = false)
    {
        int vc = mesh.Positions.Count;
        bool water = mesh.Pass == MaterialPass.Water;
        var uv = !water && mesh.Uvs.Count > 0 && mesh.Uvs[0].Uv.Count == vc ? mesh.Uvs[0].Uv : null;
        var terrain = uv is not null && mesh.Terrain is { LayerUv: { } lu } t && lu.Count == vc ? t : null;
        var tex = uv is not null && terrain is null ? mesh.Texture : null;
        var nrm = uv is not null ? mesh.NormalMap : null;
        bool cutout = tex is not null && mesh.TextureCutout;
        bool blend = tex is not null && !cutout && mesh.Pass is MaterialPass.Alpha or MaterialPass.Decal;
        var layers = terrain?.Layers;
        var billboard = terrain is null && mesh.Billboard is { } bb && bb.Count == vc ? bb : null;
        DecodedTexture? spec = tex is not null && mesh.SpecularMap is { } sm && mesh.SpecularIntensity > 0f ? sm : null;
        var blocks = arrays && nrm is null && spec is null && billboard is null ? tex?.Blocks : null;
        var key = new Key(cellX, cellY, small, blocks is null ? tex?.Rgba : null, nrm?.Rgba, cutout, blend, mesh.Pass == MaterialPass.Decal,
            terrain?.Mask.Rgba, Layer(layers, 0), Layer(layers, 1), Layer(layers, 2), Layer(layers, 3), tex is not null ? mesh.Emissive : (byte)0,
            blocks?.Format, blocks?.Width ?? 0, blocks?.Height ?? 0, blocks?.Levels.Length ?? 0, nrm is not null ? mesh.Bumpiness : 0f, tex is not null && mesh.Coverage, billboard is not null, spec?.Rgba, spec is null ? 0f : mesh.SpecularIntensity)
        { Look = terrain is null ? mesh.Look ?? ShadingModels.Classify(mesh.Shader, mesh.Constants) : MaterialLook.None, Terrain = terrain?.Blend, Water = water };
        return (key, tex, nrm, terrain, uv, terrain?.LayerUv ?? billboard);
    }

    private static byte[]? Layer(DecodedTexture?[]? layers, int k) => layers is not null && k < layers.Length ? layers[k]?.Rgba : null;

    public static bool IsInstanced(int instanceCount, long vertices) =>
        instanceCount >= 2 && vertices * (instanceCount - 1) > DuplicationBudget;

    private static HashSet<int> InstancedModels(Scene scene, bool all) =>
        scene.Instances.GroupBy(i => i.Model)
            .Where(g => scene.Models[g.Key].Resident || (all ? g.Count() >= 2 : IsInstanced(g.Count(), scene.Models[g.Key].Meshes.Sum(m => (long)m.Positions.Count))))
            .Select(g => g.Key)
            .ToHashSet();

    public static List<InstanceGroup> Groups(Scene scene, float cellSize = 150f, float smallRadius = 3f, bool instanceAll = false)
    {
        var instanced = InstancedModels(scene, instanceAll);
        var result = new List<InstanceGroup>();
        foreach (var g in scene.Instances
                     .Where(i => instanced.Contains(i.Model))
                     .GroupBy(i =>
                     {
                         var c = Vector3.Transform(scene.Models[i.Model].Center, i.Transform);
                         return (i.Model, i.Tint, (int)MathF.Floor(c.X / cellSize), (int)MathF.Floor(c.Y / cellSize), i.MaxDistance);
                     }))
        {
            var model = scene.Models[g.Key.Model];
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            float maxScale = 0f;
            var transforms = new Matrix4x4[g.Count()];
            int k = 0;
            foreach (var inst in g)
            {
                var t = inst.Transform;
                transforms[k++] = inst.LodId >= 0 && t.M14 == 0f ? t with { M14 = -(inst.LodId + 1f) } : t;
                float sc = MathF.Max(new Vector3(t.M11, t.M12, t.M13).Length(), new Vector3(t.M31, t.M32, t.M33).Length());
                maxScale = MathF.Max(maxScale, sc);
                var c = Vector3.Transform(model.Center, t);
                min = Vector3.Min(min, c);
                max = Vector3.Max(max, c);
            }
            float radius = (max - min).Length() * 0.5f + model.Radius * maxScale;
            result.Add(new InstanceGroup(g.Key.Model, transforms, (min + max) * 0.5f, radius, model.Radius * maxScale < smallRadius, g.Key.Tint, g.Key.MaxDistance));
        }
        return result;
    }

    public static List<SceneBatch> Build(Scene scene, float cellSize = 200f, float smallRadius = 3f, bool textureArrays = false, bool instanceAll = false)
    {
        var normals = new ConcurrentDictionary<DecodedMesh, Vector3[]>();
        var instanced = InstancedModels(scene, instanceAll);
        var perCell = scene.Instances
            .Where(i => !instanced.Contains(i.Model))
            .GroupBy(i =>
            {
                var c = Vector3.Transform(scene.Models[i.Model].Center, i.Transform);
                return ((int)MathF.Floor(c.X / cellSize), (int)MathF.Floor(c.Y / cellSize));
            })
            .ToList();

        var pending = new ConcurrentBag<Group>();
        Parallel.ForEach(perCell, cell =>
        {
            var groups = new Dictionary<Key, List<Group>>(KeyComparer.Instance);
            foreach (var inst in cell)
            {
                var model = scene.Models[inst.Model];
                var t = inst.Transform;
                float scale = MathF.Max(new Vector3(t.M11, t.M12, t.M13).Length(), new Vector3(t.M31, t.M32, t.M33).Length());
                bool small = model.Radius * scale < smallRadius;
                foreach (var mesh in model.Meshes)
                {
                    int vc = mesh.Positions.Count;
                    if (vc == 0 || mesh.Indices.Count < 3) continue;
                    var (key, tex, nrm, terrain, uv, uv1) = KeyOf(cell.Key.Item1, cell.Key.Item2, small, mesh, textureArrays);
                    var layer = key.ArrayFormat is null ? null : tex;
                    if (!groups.TryGetValue(key, out var list))
                        groups[key] = list = [new Group(key, layer is null ? tex : null, nrm, terrain)];
                    var g = list[^1];
                    if (!g.Accepts(vc, layer))
                        list.Add(g = new Group(key, layer is null ? tex : null, nrm, terrain));
                    g.Parts.Add(new Part(mesh, t, uv, layer is null ? uv1 : null, vc, mesh.Indices.Count / 3, inst.Tint, g.LayerFor(layer), inst.LodId));
                    g.Vertices += vc;
                }
            }
            foreach (var list in groups.Values)
                foreach (var g in list)
                    if (g.Vertices > 0)
                        pending.Add(g);
        });
        var result = new ConcurrentBag<SceneBatch>();
        Parallel.ForEach(pending, g => result.Add(Fill(g, normals)));
        return [.. result];
    }

    public static Dictionary<(int Model, int Tint), List<SceneBatch>> MergeModels(Scene scene, IEnumerable<(int Model, int Tint)> variants)
    {
        var normals = new ConcurrentDictionary<DecodedMesh, Vector3[]>();
        var result = new ConcurrentDictionary<(int Model, int Tint), List<SceneBatch>>();
        Parallel.ForEach(variants, variant =>
        {
            var (mi, row) = variant;
            if (scene.Models[mi].Resident) return;
            var groups = new Dictionary<Key, List<Group>>(KeyComparer.Instance);
            foreach (var mesh in scene.Models[mi].Meshes)
            {
                int vc = mesh.Positions.Count;
                if (vc == 0 || mesh.Indices.Count < 3) continue;
                var (key, tex, nrm, terrain, uv, uv1) = KeyOf(0, 0, false, mesh);
                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = [new Group(key, tex, nrm, terrain)];
                var g = list[^1];
                if (g.Vertices + vc > MaxVertices)
                    list.Add(g = new Group(key, tex, nrm, terrain));
                g.Parts.Add(new Part(mesh, Matrix4x4.Identity, uv, uv1, vc, mesh.Indices.Count / 3, row));
                g.Vertices += vc;
            }
            result[variant] = [.. groups.Values.SelectMany(l => l).Where(g => g.Vertices > 0).Select(g => Fill(g, normals))];
        });
        return new Dictionary<(int Model, int Tint), List<SceneBatch>>(result);
    }

    public static readonly float White = BitConverter.UInt32BitsToSingle(0xffff_ffff);

    public static float PackNormal(Vector3 n, byte alpha)
    {
        static uint Snorm(float v) => (uint)(byte)(sbyte)Math.Clamp(MathF.Round(v * 127f), -127f, 127f);
        uint bits = Snorm(n.X) | Snorm(n.Y) << 8 | Snorm(n.Z) << 16 | (uint)(alpha * 127 / 255) << 24;
        return BitConverter.UInt32BitsToSingle(bits);
    }

    private static SceneBatch Fill(Group g, ConcurrentDictionary<DecodedMesh, Vector3[]> normals)
    {
        long vertexCount = g.Parts.Sum(p => (long)p.Vertices);
        long triangleCount = g.Parts.Sum(p => (long)p.Triangles);
        var vertices = new float[vertexCount * Stride];
        var indices = new uint[triangleCount * 3];
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        int vo = 0, io = 0, eo = 0;
        uint baseIndex = 0;
        var extra = g.Terrain?.Blend is not null ? new float[vertexCount * TerrainExtraStride] : null;
        foreach (var part in g.Parts)
        {
            var mesh = part.Mesh;
            var t = part.Transform;
            t.M14 = t.M24 = t.M34 = 0f;
            var n = normals.GetOrAdd(mesh, MeshNormals.Compute);
            var normalMatrix = Matrix4x4.Invert(t, out var inverse) ? Matrix4x4.Transpose(inverse) : t;
            for (int i = 0; i < part.Vertices; i++)
            {
                var p = Vector3.Transform(new Vector3(mesh.Positions[i].X, mesh.Positions[i].Y, mesh.Positions[i].Z), t);
                var nn = g.Key.Billboard ? new Vector3(mesh.BillboardUp.X, mesh.BillboardUp.Y, mesh.BillboardUp.Z) : Vector3.TransformNormal(n[i], normalMatrix);
                float len = nn.Length();
                if (len > 1e-12f) nn /= len;
                vertices[vo++] = p.X;
                vertices[vo++] = p.Y;
                vertices[vo++] = p.Z;
                vertices[vo++] = PackNormal(nn, part.Alpha is { } alpha ? alpha[i] : (byte)255);
                vertices[vo++] = part.Uv is null ? 0f : part.Uv[i].U;
                vertices[vo++] = part.Uv is null ? 0f : part.Uv[i].V;
                vertices[vo++] = part.Layer >= 0 ? part.Layer : part.Uv1 is null ? 0f : part.Uv1[i].U;
                vertices[vo++] = part.Uv1 is not null ? part.Uv1[i].V : part.Artificial is { } art ? art[i] / 255f : 0f;
                vertices[vo++] = part.Tint(i);
                vertices[vo++] = part.LodId;
                if (extra is not null)
                {
                    var tu = part.Mesh.Terrain?.ThirdUv is { } list && list.Count == part.Vertices ? list : null;
                    var tc = part.Mesh.Terrain?.Colours is { } c && c.Length == part.Vertices * 4 ? c : null;
                    extra[eo++] = tu is null ? 0f : tu[i].U;
                    extra[eo++] = tu is null ? 0f : tu[i].V;
                    extra[eo++] = tc is null ? 0f : BitConverter.ToSingle(tc, i * 4);
                }
                float reach = g.Key.Billboard && part.Uv1 is { } bb ? MathF.Sqrt(bb[i].U * bb[i].U + bb[i].V * bb[i].V) : 0f;
                min = Vector3.Min(min, p - new Vector3(reach));
                max = Vector3.Max(max, p + new Vector3(reach));
            }
            var ix = mesh.Indices;
            uint vc = (uint)part.Vertices;
            for (int k = 0; k + 2 < ix.Count; k += 3)
            {
                if (ix[k] >= vc || ix[k + 1] >= vc || ix[k + 2] >= vc) continue;
                indices[io++] = baseIndex + ix[k];
                indices[io++] = baseIndex + ix[k + 1];
                indices[io++] = baseIndex + ix[k + 2];
            }
            baseIndex += vc;
        }
        if (io < indices.Length)
            Array.Resize(ref indices, io);

        return new SceneBatch
        {
            Vertices = vertices,
            Indices = indices,
            Texture = g.Texture,
            TextureArray = g.ArrayLayers.Count > 0 ? g.ArrayLayers : null,
            Normal = g.Normal,
            Mask = g.Terrain?.Mask,
            Layers = g.Terrain?.Layers,
            Terrain = g.Terrain?.Blend,
            TerrainExtra = extra,
            Cutout = g.Key.Cutout,
            Emissive = g.Key.Emissive,
            Bumpiness = g.Key.Bumpiness,
            Specular = g.Key.Specular is null ? null : g.Parts[0].Mesh.SpecularMap,
            SpecularIntensity = g.Key.SpecularIntensity,
            Coverage = g.Key.Coverage,
            Billboard = g.Key.Billboard,
            LodIds = g.Parts.Any(p => p.LodId < 0) ? [] : [.. g.Parts.Select(p => p.LodId).Distinct()],
            Blend = g.Key.Blend,
            Decal = g.Key.Decal,
            Water = g.Key.Water,
            Small = g.Key.Small,
            Look = g.Key.Look,
            Center = (min + max) * 0.5f,
            Radius = (max - min).Length() * 0.5f,
            Triangles = io / 3,
        };
    }
}
