/* RAGEFORGE - Grooms */

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public sealed record Groom(Vector3[] Points, int Strands, int PointsPerStrand, int[] Roots, float Width, uint[] Bones, byte[] BoneIndices, byte[] BoneWeights);

public static class Grooms
{
    public const byte Type = 3;
    public const uint Tag = 0x7d8f3db3;
    private const int SkinSlots = 8;
    private const float MaxStrandLength = 2f;
    private const float MaxGuideSpread = 0.02f;

    public static bool IsGroom(RageResource r) => r.Sys.Length >= 0xE0 && r.Sys[0x1A] == Type && r.U32(0x1C) == Tag;

    public static float Half(ushort h) => (float)BitConverter.UInt16BitsToHalf(h);

    public static Groom? Parse(RageResource r)
    {
        if (!IsGroom(r) || r.SysOff(r.U64(0x70)) is not { } desc || r.GfxOff(r.U64(desc + 0x18)) is not { } at) return null;
        var g = r.Gfx.AsSpan(at);
        if (g.Length < 0x60) return null;
        int strands = BinaryPrimitives.ReadUInt16LittleEndian(g[0x58..]);
        int triangles = BinaryPrimitives.ReadUInt16LittleEndian(g[0x5A..]);
        int points = (int)BinaryPrimitives.ReadUInt32LittleEndian(g[0x5C..]);
        if (strands == 0 || points is 0 or > 1024) return null;
        var gfx = r.Gfx;
        int A(int i) => (int)BinaryPrimitives.ReadUInt32LittleEndian(gfx.AsSpan(at + 4 * i));
        int B(int i) => (int)BinaryPrimitives.ReadUInt32LittleEndian(gfx.AsSpan(at + 0x30 + 4 * i));
        int b4 = B(4), b5 = B(5), a4 = A(4), a5 = A(5);
        if (b5 <= 0 || b5 + (long)strands * points * 8 > g.Length) return null;
        var positions = new Vector3[strands * points];
        for (int i = 0; i < positions.Length; i++)
        {
            var p = g.Slice(b5 + 8 * i, 8);
            positions[i] = new Vector3(Half(BinaryPrimitives.ReadUInt16LittleEndian(p)), Half(BinaryPrimitives.ReadUInt16LittleEndian(p[2..])), Half(BinaryPrimitives.ReadUInt16LittleEndian(p[4..])));
        }
        var roots = new List<int>();
        if (triangles > 0 && b4 > 0 && b4 + (long)triangles * 6 <= g.Length)
            for (int t = 0; t < triangles; t++)
            {
                int i0 = BinaryPrimitives.ReadUInt16LittleEndian(g[(b4 + 6 * t)..]), i1 = BinaryPrimitives.ReadUInt16LittleEndian(g[(b4 + 6 * t + 2)..]), i2 = BinaryPrimitives.ReadUInt16LittleEndian(g[(b4 + 6 * t + 4)..]);
                if (i0 < strands && i1 < strands && i2 < strands) roots.AddRange([i0, i1, i2]);
            }
        int boneCount = (int)r.U32(0x98);
        var bones = boneCount is > 0 and <= 4096 && r.SysOff(r.U64(0xA0)) is { } bo ? Enumerable.Range(0, boneCount).Select(i => r.U32(bo + 4 * i)).ToArray() : [];
        var indices = a4 > 0 && a4 + (long)strands * SkinSlots <= g.Length ? g.Slice(a4, strands * SkinSlots).ToArray() : new byte[strands * SkinSlots];
        var weights = a5 > 0 && a5 + (long)strands * SkinSlots <= g.Length ? g.Slice(a5, strands * SkinSlots).ToArray() : new byte[strands * SkinSlots];
        float width = Half(r.U16(0xF0)) is var w && float.IsFinite(w) && w is > 0 and < 0.01f ? w : 0f;
        return new Groom(positions, strands, points, [.. roots], width, bones, indices, weights);
    }

    public static DecodedMesh Ribbons(Groom groom, (uint Root, uint Tip)[] tone, int perTriangle, float minWidth, int seed)
    {
        int k = groom.PointsPerStrand;
        var strands = new List<(int A, int B, int C, float WA, float WB)>();
        for (int s = 0; s < groom.Strands; s++) strands.Add((s, s, s, 1f, 0f));
        var random = new Random(seed);
        for (int t = 0; t + 2 < groom.Roots.Length; t += 3)
        {
            if (Spread(groom, groom.Roots[t], groom.Roots[t + 1], groom.Roots[t + 2]) > MaxGuideSpread) continue;
            for (int n = 0; n < perTriangle; n++)
            {
                float r1 = MathF.Sqrt(random.NextSingle()), r2 = random.NextSingle();
                strands.Add((groom.Roots[t], groom.Roots[t + 1], groom.Roots[t + 2], 1 - r1, (1 - r2) * r1));
            }
        }
        var positions = new List<Vec3>(strands.Count * k * 2);
        var normals = new List<Vec3>(strands.Count * k * 2);
        var uvs = new List<Vec2>(strands.Count * k * 2);
        var roots = new List<Vec2>(strands.Count * k * 2);
        var indices = new List<uint>(strands.Count * (k - 1) * 12);
        var joints = new List<ushort>(strands.Count * k * 8);
        var weights = new List<byte>(strands.Count * k * 8);
        var colours = new List<byte>(strands.Count * k * 8);
        int variant = 0;
        float baseWidth = MathF.Max(groom.Width * 4, minWidth);
        var valid = new bool[groom.Strands];
        for (int s = 0; s < groom.Strands; s++)
        {
            var root = groom.Points[s * k];
            valid[s] = true;
            for (int i = 0; i < k && valid[s]; i++)
            {
                var p = groom.Points[s * k + i];
                valid[s] = float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z) && Vector3.DistanceSquared(p, root) < MaxStrandLength * MaxStrandLength;
            }
        }
        var rootNormals = RootNormals(groom);
        foreach (var (a, b, c, wa, wb) in strands)
        {
            if (!valid[a] || !valid[b] || !valid[c]) continue;
            var (rootColour, tipColour) = tone[variant++ % tone.Length];
            var rootNormal = rootNormals[a] * wa + rootNormals[b] * wb + rootNormals[c] * (1 - wa - wb);
            rootNormal = rootNormal.LengthSquared() > 1e-12f ? Vector3.Normalize(rootNormal) : Vector3.UnitZ;
            float wc = 1 - wa - wb;
            var (sj, sw) = Skin(groom, wa >= wb && wa >= wc ? a : wb >= wc ? b : c);
            uint first = (uint)positions.Count;
            for (int i = 0; i < k; i++)
            {
                var p = groom.Points[a * k + i] * wa + groom.Points[b * k + i] * wb + groom.Points[c * k + i] * wc;
                var q = i + 1 < k ? groom.Points[a * k + i + 1] * wa + groom.Points[b * k + i + 1] * wb + groom.Points[c * k + i + 1] * wc : p + (p - (groom.Points[a * k + i - 1] * wa + groom.Points[b * k + i - 1] * wb + groom.Points[c * k + i - 1] * wc));
                var tangent = q - p;
                tangent = tangent.LengthSquared() > 1e-12f ? Vector3.Normalize(tangent) : Vector3.UnitZ;
                var side = Vector3.Cross(tangent, rootNormal);
                if (side.LengthSquared() < 1e-8f) side = Vector3.Cross(tangent, Vector3.UnitX);
                side = Vector3.Normalize(side) * (baseWidth * (1 - 0.7f * i / Math.Max(1, k - 1)) * 0.5f);
                float along = i / (float)Math.Max(1, k - 1);
                var colour = Ramp(rootColour, tipColour, along);
                foreach (var (v, across) in new[] { (p - side, 0f), (p + side, 1f) })
                {
                    colours.AddRange(colour);
                    uvs.Add(new Vec2(across, along));
                    roots.Add(Octahedral(rootNormal));
                    positions.Add(new Vec3(v.X, v.Y, v.Z));
                    normals.Add(new Vec3(tangent.X, tangent.Y, tangent.Z));
                    joints.AddRange(sj);
                    weights.AddRange(sw);
                }
                if (i == 0) continue;
                uint v0 = first + (uint)(2 * (i - 1)), v1 = v0 + 1, v2 = v0 + 2, v3 = v0 + 3;
                indices.AddRange([v0, v2, v1, v1, v2, v3, v0, v1, v2, v1, v3, v2]);
            }
        }
        return new DecodedMesh
        {
            Positions = positions,
            Normals = normals,
            Uvs = [(0u, uvs), (1u, roots)],
            Strands = true,
            Indices = indices,
            Joints = [.. joints],
            Weights = [.. weights],
            BonePalette = groom.Bones,
            VertexTint = [.. colours],
            Texture = Solid(),
        };
    }

    private static Vector3[] RootNormals(Groom groom)
    {
        int k = groom.PointsPerStrand;
        var normals = new Vector3[groom.Strands];
        var centre = Vector3.Zero;
        for (int s = 0; s < groom.Strands; s++) centre += groom.Points[s * k];
        centre /= Math.Max(1, groom.Strands);
        for (int t = 0; t + 2 < groom.Roots.Length; t += 3)
        {
            int a = groom.Roots[t], b = groom.Roots[t + 1], c = groom.Roots[t + 2];
            var pa = groom.Points[a * k];
            var n = Vector3.Cross(groom.Points[b * k] - pa, groom.Points[c * k] - pa);
            if (!float.IsFinite(n.X) || n.LengthSquared() < 1e-14f) continue;
            if (Vector3.Dot(n, pa - centre) < 0) n = -n;
            n = Vector3.Normalize(n);
            normals[a] += n;
            normals[b] += n;
            normals[c] += n;
        }
        for (int s = 0; s < groom.Strands; s++)
        {
            if (normals[s].LengthSquared() > 1e-12f)
            {
                normals[s] = Vector3.Normalize(normals[s]);
                continue;
            }
            var outward = groom.Points[s * k] - centre;
            normals[s] = outward.LengthSquared() > 1e-12f ? Vector3.Normalize(outward) : Vector3.UnitZ;
        }
        return normals;
    }

    private static float Spread(Groom groom, int a, int b, int c)
    {
        int k = groom.PointsPerStrand;
        float worst = 0;
        for (int i = 0; i < k; i++)
        {
            var pa = groom.Points[a * k + i];
            var pb = groom.Points[b * k + i];
            var pc = groom.Points[c * k + i];
            worst = MathF.Max(worst, MathF.Max(Vector3.Distance(pa, pb), MathF.Max(Vector3.Distance(pb, pc), Vector3.Distance(pa, pc))));
        }
        return float.IsFinite(worst) ? worst : float.MaxValue;
    }

    private static Vec2 Octahedral(Vector3 n)
    {
        n /= MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z);
        if (n.Z >= 0) return new Vec2(n.X, n.Y);
        return new Vec2((1 - MathF.Abs(n.Y)) * MathF.Sign(n.X), (1 - MathF.Abs(n.X)) * MathF.Sign(n.Y));
    }

    private static byte[] Ramp(uint root, uint tip, float t)
    {
        var colour = new byte[4];
        for (int c = 0; c < 3; c++)
        {
            float a = MathF.Pow(((root >> (8 * c)) & 0xff) / 255f, 2.4f), b = MathF.Pow(((tip >> (8 * c)) & 0xff) / 255f, 2.4f);
            float mixed = MathF.Pow(a + (b - a) * t, 1 / 2.4f);
            colour[c] = (byte)(mixed * 255 + 0.5f);
        }
        colour[3] = 255;
        return colour;
    }

    private static DecodedTexture Solid()
    {
        var rgba = new byte[4 * 4 * 4];
        for (int i = 0; i < 16; i++)
        {
            rgba[4 * i] = rgba[4 * i + 1] = rgba[4 * i + 2] = 255;
            rgba[4 * i + 3] = 255;
        }
        return new DecodedTexture { Rgba = rgba, Width = 4, Height = 4, Mip = 0, Key = 0x4841_4952_0000_0000UL };
    }

    private static (ushort[] Joints, byte[] Weights) Skin(Groom groom, int strand)
    {
        var slots = Enumerable.Range(0, SkinSlots).Select(i => (Index: groom.BoneIndices[strand * SkinSlots + i], Weight: groom.BoneWeights[strand * SkinSlots + i]))
            .Where(x => x.Weight > 0 && x.Index < groom.Bones.Length).OrderByDescending(x => x.Weight).Take(4).ToList();
        if (slots.Count == 0) slots.Add((0, 255));
        var joints = new ushort[4];
        var weights = new byte[4];
        int sum = slots.Sum(x => x.Weight);
        for (int i = 0; i < slots.Count; i++)
        {
            joints[i] = slots[i].Index;
            weights[i] = (byte)Math.Clamp(slots[i].Weight * 255 / Math.Max(1, sum), 0, 255);
        }
        return (joints, weights);
    }
}

public sealed class HairLinks
{
    private const int CacheVersion = 1;
    private readonly Dictionary<ulong, ulong[]> _pieces;
    private readonly Dictionary<ulong, IndexEntry> _files;

    private HairLinks(Dictionary<ulong, ulong[]> pieces, Dictionary<ulong, IndexEntry> files)
    {
        _pieces = pieces;
        _files = files;
    }

    public int Assets => _pieces.Count;

    public List<IndexEntry> GroomsOf(string placeholder)
    {
        if (!_pieces.TryGetValue(Murmur3.NameId(placeholder.ToLowerInvariant()), out var ids)) return [];
        return [.. ids.Select(id => _files.GetValueOrDefault(id)).OfType<IndexEntry>()];
    }

    public static HairLinks Load(string root, IReadOnlyList<IndexEntry> index, string cacheDir)
    {
        const string archive = "packs.rpf";
        var packs = index.Where(e => e.Archive == archive).ToList();
        var byOffset = packs.GroupBy(e => e.Offset).ToDictionary(g => g.Key, g => g.First());
        var files = new Dictionary<ulong, IndexEntry>();
        if (TocIndex.Load(TocIndex.CachePath(cacheDir, archive), new FileInfo(Path.Combine(root, archive))) is { } toc)
            foreach (var f in toc.Files)
                if (f.Entry.FileId is { } id && (byOffset.GetValueOrDefault((ulong)f.DataStart) ?? byOffset.GetValueOrDefault((ulong)f.Start)) is { } e)
                    files.TryAdd(id, e);
        string cache = Path.Combine(cacheDir, "hair_links.txt");
        var pieces = new Dictionary<ulong, ulong[]>();
        if (File.Exists(cache) && File.ReadLines(cache).FirstOrDefault() == $"v{CacheVersion}")
        {
            foreach (var line in File.ReadLines(cache).Skip(1))
                if (line.Split('\t') is [var guid, var ids])
                    pieces[Convert.ToUInt64(guid, 16)] = [.. ids.Split(',').Select(x => Convert.ToUInt64(x, 16))];
            return new HairLinks(pieces, files);
        }
        var found = new ConcurrentDictionary<ulong, ulong[]>();
        Parallel.ForEach(packs.Where(e => e.Kind == ResourceKind.RageObj && e.Size >= 0x8000 && e.Name.StartsWith("rsc_", StringComparison.Ordinal)),
            new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
            {
                try
                {
                    var head = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                    if (head.Sys.Length < 0x70 || head.U32(0x10) != 0x100 || head.U64(0x18) != 0x5000_0060 || Grooms.IsGroom(head)) return;
                    var full = e.Load(Path.Combine(root, e.Archive), withGfx: true);
                    foreach (var (guid, ids) in Table([.. full.Sys, .. full.Gfx])) found[guid] = ids;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
                {
                }
            });
        foreach (var (k, v) in found) pieces[k] = v;
        Directory.CreateDirectory(cacheDir);
        File.WriteAllLines(cache, [$"v{CacheVersion}", .. pieces.Select(p => $"{p.Key:x16}\t{string.Join(',', p.Value.Select(x => x.ToString("x16")))}")]);
        return new HairLinks(pieces, files);
    }

    public static IEnumerable<(ulong Guid, ulong[] Ids)> Table(byte[] b)
    {
        ulong U64(int o) => o >= 0 && o + 8 <= b.Length ? BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(o)) : 0;
        uint U32(int o) => o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o)) : 0;
        int groups = (int)U32(0x10);
        for (int g = 0; g < groups; g++)
            for (int s = 0; s < 16; s++)
            {
                int o = 0x60 + g * 528 + 16 + s * 32;
                ulong guid = U64(o), pointer = U64(o + 24);
                if (guid == 0 || U64(o + 8) != 0 || U64(o + 16) != 0 || pointer >> 28 != 5) continue;
                int q = (int)(pointer & 0x0fff_ffff);
                int n = (int)U32(q);
                if (n == 0 || n % 8 != 0 || n > 2048) continue;
                yield return (guid, [.. Enumerable.Range(0, n / 8).Select(i => U64(q + 4 + 8 * i))]);
            }
    }
}
