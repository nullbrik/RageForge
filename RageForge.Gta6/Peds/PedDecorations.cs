/* RAGEFORGE - Ped Decorations */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public enum DecorationSlot
{
    None,
    BodyUpper,
    BodyLower,
    Head,
}

public sealed record DecorationLayer(ulong[] Textures, uint ConstDiffuse, uint[] Inks, Vector4[] Clip, uint Flags, float Opacity, float Saturation, uint Set,
    float[] Matrix, Vector4[] Makeup, float[] Zone, uint RecordSet)
{
    public ulong Diffuse => Textures.Length > 0 ? Textures[0] : 0;

    public uint[] ConstExtra { get; init; } = [0, 0, 0, 0];

    public ulong Slot(int i) => i < Textures.Length ? Textures[i] : 0;
}

public sealed record Decoration(uint Name, uint Category, IReadOnlyList<DecorationLayer> Layers, ulong Projection);

public sealed class ProjectionMesh
{
    public const float Outside = -4.5f;

    private readonly List<(List<Vec2>?[] Sets, List<uint> Indices)> _parts;

    public ProjectionMesh(List<(List<Vec2>?[] Sets, List<uint> Indices)> parts) => _parts = parts;

    private static bool Inside(Vec2 p) => p.U > Outside && p.V > Outside;

    public List<(Vec2 At, Vec2 Carry)[]> Pairs(int at, int carry)
    {
        var result = new List<(Vec2, Vec2)[]>();
        foreach (var (sets, indices) in _parts)
        {
            if (sets[at] is not { } a || sets[carry] is not { } c) continue;
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                var tri = new (Vec2, Vec2)[3];
                bool ok = true;
                for (int k = 0; k < 3 && ok; k++)
                {
                    int i = (int)indices[t + k];
                    ok = i < a.Count && i < c.Count && Inside(a[i]) && Inside(c[i]);
                    if (ok) tri[k] = (a[i], c[i]);
                }
                if (ok) result.Add(tri);
            }
        }
        return result;
    }

    public List<Vec2[]> AtTriangles(int at)
    {
        var result = new List<Vec2[]>();
        foreach (var (sets, indices) in _parts)
        {
            if (sets[at] is not { } a) continue;
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                var tri = new Vec2[3];
                bool ok = true;
                for (int k = 0; k < 3 && ok; k++)
                {
                    int i = (int)indices[t + k];
                    ok = i < a.Count && Inside(a[i]);
                    if (ok) tri[k] = a[i];
                }
                if (ok) result.Add(tri);
            }
        }
        return result;
    }
}

public sealed class PedDecorations
{
    public const uint RecordStruct = 0x40e79f52;
    public const uint LayerStruct = 0x77f0121d;
    public const uint SetStruct = 0x91501997;
    public const uint SkinToneStruct = 0x27a7a4ef;
    public const uint Tag = 0xd9f1087b;
    public const uint SkinToneTag = 0x0d6de047;
    public const uint DefaultSkinTone = 0xac2315da;
    public const uint BodyUpperCategory = 0x3817131d;
    public const uint BodyLowerCategory = 0x44925bfd;
    public const uint HeadCategory = 0x378ad10c;
    public const string ProjectionSuffix = "_tattooprojection";
    public static readonly uint[] UvSlots = [3, 4, 14, 15, 16, 17];

    private const uint NameMember = 0xacec22be;
    private const uint CategoryMember = 0xb53667be;
    private const uint UvSetMember = 0x87652efd;
    private const uint ZoneMember = 0x6e8249bf;
    private const uint ProjectionMember = 0x50c3948e;
    private const uint LayersMember = 0xef888d7e;
    private const uint SetValuesMember = 0x24b9ad8a;
    private const uint TexturesMember = 0x5adaff50;
    private const uint ConstantsMember = 0x10c4c2d8;
    private const uint InksMember = 0x0d23ee2d;
    private const uint ClipMember = 0x207eec03;
    private const uint MakeupMember = 0x6eea8588;
    private const uint FlagsMember = 0x4b621302;
    private const uint OpacityMember = 0xc88b9e6d;
    private const uint SaturationMember = 0x0d4dd331;
    private const uint MatrixMember = 0x8b424621;
    private const uint ToneColourMember = 0xf6446016;

    private static readonly float[] Identity = [1, 0, 0, 0, 1, 0, 0, 0, 1];

    private readonly Dictionary<uint, Decoration> _records;
    private readonly Dictionary<uint, uint[]> _sets;
    private readonly Dictionary<uint, Vector3> _tones;
    private readonly Dictionary<ulong, IndexEntry> _projections;
    private readonly string _root;
    private readonly ConcurrentDictionary<ulong, ProjectionMesh?> _meshes = new();

    private PedDecorations(string root, Dictionary<uint, Decoration> records, Dictionary<uint, uint[]> sets, Dictionary<uint, Vector3> tones, Dictionary<ulong, IndexEntry> projections)
    {
        _root = root;
        _records = records;
        _sets = sets;
        _tones = tones;
        _projections = projections;
    }

    public int Count => _records.Count;

    public int Sets => _sets.Count;

    public int Projections => _projections.Count;

    public static DecorationSlot SlotOf(uint category) => category switch
    {
        BodyUpperCategory => DecorationSlot.BodyUpper,
        BodyLowerCategory => DecorationSlot.BodyLower,
        HeadCategory => DecorationSlot.Head,
        _ => DecorationSlot.None,
    };

    public static bool IsIdentity(float[] m) => m.AsSpan().SequenceEqual(Identity);

    public Decoration? Get(uint name) => _records.GetValueOrDefault(name);

    public IReadOnlyList<Decoration> Records(uint name)
    {
        if (_records.TryGetValue(name, out var d)) return [d];
        return _sets.TryGetValue(name, out var set) ? [.. set.Select(Get).OfType<Decoration>()] : [];
    }

    public uint? SkinToneWord(uint name)
    {
        if (!_tones.TryGetValue(name, out var c) && !_tones.TryGetValue(DefaultSkinTone, out c)) return null;
        uint B(float x) => (uint)Math.Clamp(DecorationBake.LinearToSrgb(x) * 255f + 0.5f, 0f, 255f);
        return 0xff00_0000u | B(c.Z) << 16 | B(c.Y) << 8 | B(c.X);
    }

    public ProjectionMesh? Projection(ulong id) => id == 0 || !_projections.TryGetValue(id, out var entry) ? null : _meshes.GetOrAdd(id, _ =>
    {
        try
        {
            var meshes = Drawable.ExtractMeshes(entry.Load(Path.Combine(_root, entry.Archive), withGfx: true));
            var parts = new List<(List<Vec2>?[], List<uint>)>();
            foreach (var m in meshes)
            {
                var sets = UvSlots.Select(s => m.Uvs.FirstOrDefault(u => u.Slot == s).Uv is { } uv && uv.Count == m.Positions.Count ? uv : null).ToArray();
                parts.Add((sets, m.Indices));
            }
            return new ProjectionMesh(parts);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    });

    public static PedDecorations Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var records = new Dictionary<uint, Decoration>();
        var sets = new Dictionary<uint, uint[]>();
        var tones = new Dictionary<uint, Vector3>();
        bool haveRecords = false, haveTones = false;
        foreach (var e in index.Where(e => e.Archive == "data.rpf" && e.Kind == ResourceKind.Pso))
        {
            if (haveRecords && haveTones) break;
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            bool hasRecord = !haveRecords && data.AsSpan().IndexOf(BitConverter.GetBytes(RecordStruct)) >= 0;
            bool hasTone = !haveTones && data.AsSpan().IndexOf(BitConverter.GetBytes(SkinToneStruct)) >= 0;
            if (!hasRecord && !hasTone || PsoFile.Parse(data) is not { } pso) continue;
            if (hasRecord && pso.Structs.ContainsKey(RecordStruct) && ReadRecords(pso, records, sets)) haveRecords = true;
            if (hasTone && pso.Structs.TryGetValue(SkinToneStruct, out var tone) && ReadTones(pso, tone, tones)) haveTones = true;
        }
        var projections = new Dictionary<ulong, IndexEntry>();
        foreach (var e in index.Where(e => e.Tag == "dr" && e.Name.EndsWith(ProjectionSuffix, StringComparison.OrdinalIgnoreCase)).OrderByDescending(e => e.Size))
            projections.TryAdd(Murmur3.NameId(e.Name), e);
        return new PedDecorations(root, records, sets, tones, projections);
    }

    private static (int Count, int At)? Array(PsoFile pso, int at)
    {
        int count = (int)pso.U32(at);
        if (count <= 0 || count > 100_000) return null;
        return pso.Resolve(pso.U64(at + 8)) is { } list ? (count, list) : null;
    }

    private static float[] Matrix(PsoFile pso, int at)
    {
        var m = new float[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                m[3 * r + c] = pso.F32(at + 16 * r + 4 * c);
        return m;
    }

    private static Vector4[] Rows(PsoFile pso, int at, int count) =>
        [.. Enumerable.Range(0, count).Select(i => new Vector4(pso.F32(at + 16 * i), pso.F32(at + 16 * i + 4), pso.F32(at + 16 * i + 8), pso.F32(at + 16 * i + 12)))];

    private static bool ReadRecords(PsoFile pso, Dictionary<uint, Decoration> records, Dictionary<uint, uint[]> sets)
    {
        var def = pso.Structs[RecordStruct];
        if (!pso.Structs.TryGetValue(LayerStruct, out var layerDef)) return false;
        int? R(uint name) => MetaReader.Member(def, name)?.Offset;
        int? L(uint name) => MetaReader.Member(layerDef, name)?.Offset;
        if (R(NameMember) is not { } name || R(CategoryMember) is not { } category || R(LayersMember) is not { } layers) return false;
        if (L(TexturesMember) is not { } textures || L(InksMember) is not { } inks || L(ClipMember) is not { } clip || L(MatrixMember) is not { } matrix) return false;
        int? zone = R(ZoneMember), recordSet = R(UvSetMember), projection = R(ProjectionMember);
        int? constants = L(ConstantsMember), makeup = L(MakeupMember), flags = L(FlagsMember), opacity = L(OpacityMember), saturation = L(SaturationMember), layerSet = L(UvSetMember);
        int before = records.Count;
        foreach (int o in pso.Objects(RecordStruct))
        {
            var z = zone is { } zo ? Matrix(pso, o + zo) : Identity;
            uint rs = recordSet is { } rso ? pso.U32(o + rso) : 0;
            var list = new List<DecorationLayer>();
            if (Array(pso, o + layers) is var (count, at))
                for (int i = 0; i < count; i++)
                {
                    int p = at + i * layerDef.Size;
                    var tex = Enumerable.Range(0, 5).Select(k => pso.U64(p + textures + 8 * k)).ToList();
                    while (tex.Count > 0 && tex[^1] == 0) tex.RemoveAt(tex.Count - 1);
                    list.Add(new DecorationLayer([.. tex], constants is { } co ? pso.U32(p + co) : 0, [pso.U32(p + inks), pso.U32(p + inks + 4), pso.U32(p + inks + 8)],
                        Rows(pso, p + clip, 4), flags is { } f ? pso.U32(p + f) : 0, opacity is { } op ? pso.F32(p + op) : 1f, saturation is { } sa ? pso.F32(p + sa) : 1f,
                        layerSet is { } ls ? pso.U32(p + ls) : 0, Matrix(pso, p + matrix), makeup is { } mk ? Rows(pso, p + mk, 3) : new Vector4[3], z, rs)
                    {
                        ConstExtra = constants is { } ce ? [pso.U32(p + ce + 4), pso.U32(p + ce + 8), pso.U32(p + ce + 12), pso.U32(p + ce + 16)] : [0, 0, 0, 0],
                    });
                }
            records.TryAdd(pso.U32(o + name), new Decoration(pso.U32(o + name), pso.U32(o + category), list, projection is { } pr ? pso.U64(o + pr) : 0));
        }
        if (pso.Structs.TryGetValue(SetStruct, out var setDef) && MetaReader.Member(setDef, NameMember) is { } setName && MetaReader.Member(setDef, SetValuesMember) is { } values)
            foreach (int o in pso.Objects(SetStruct))
                sets.TryAdd(pso.U32(o + setName.Offset), Array(pso, o + values.Offset) is var (n, at) ? [.. Enumerable.Range(0, n).Select(k => pso.U32(at + 4 * k))] : []);
        return records.Count > before;
    }

    private static bool ReadTones(PsoFile pso, SchemaStruct def, Dictionary<uint, Vector3> tones)
    {
        var name = MetaReader.Member(def, Joaat.Hash("name")) ?? (def.Members.Any(m => (m.Type & 0xff) == 0x4a) ? def.Members.First(m => (m.Type & 0xff) == 0x4a) : null);
        if (name is not { } nm || MetaReader.Member(def, ToneColourMember) is not { } colour) return false;
        int before = tones.Count;
        foreach (int o in pso.Objects(SkinToneStruct))
            tones.TryAdd(pso.U32(o + nm.Offset), new Vector3(pso.F32(o + colour.Offset), pso.F32(o + colour.Offset + 4), pso.F32(o + colour.Offset + 8)));
        return tones.Count > before;
    }
}
