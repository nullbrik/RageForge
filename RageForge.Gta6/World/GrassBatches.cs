/* RAGEFORGE - Grass Batches */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public readonly record struct GrassInstance(Vector3 Position, Vector3 Normal, byte R, byte G, byte B, byte Scale, byte Occlusion, byte Extra, ushort Tail);

public sealed record GrassBatch(uint Archetype, Vector3 Min, Vector3 Max, Vector3 ScaleRange, float LodDistance, int Count, GrassInstance[] Instances)
{
    public Vector3 Center => (Min + Max) * 0.5f;

    public float ScaleOf(in GrassInstance i) =>
        ScaleRange.Y > ScaleRange.X ? ScaleRange.X + (ScaleRange.Y - ScaleRange.X) * i.Scale / 255f : MathF.Max(ScaleRange.X, 1e-3f) is var s && s > 0 ? s : 1f;

    public static Quaternion Orientation(Vector3 normal)
    {
        if (normal.LengthSquared() < 1e-6f) return Quaternion.Identity;
        var n = Vector3.Normalize(normal);
        float d = Vector3.Dot(Vector3.UnitZ, n);
        if (d > 0.99999f) return Quaternion.Identity;
        if (d < -0.99999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, n)), MathF.Acos(d)));
    }

    public Matrix4x4 Transform(in GrassInstance i)
    {
        float s = ScaleOf(i);
        return Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(Orientation(i.Normal)) * Matrix4x4.CreateTranslation(i.Position);
    }

    public IEnumerable<MapEntity> Entities()
    {
        foreach (var i in Instances)
        {
            float s = ScaleOf(i);
            yield return new MapEntity(Archetype, i.Position, Quaternion.Conjugate(Orientation(i.Normal)), s, s, -1, LodDistance, 0, 0,
                Tint: (uint)(i.R | i.G << 8 | i.B << 16), Level: LodLevel.Hd);
        }
    }
}

public static class GrassBatches
{
    public const uint ContainerField = 0xf14a15be;
    public const uint BatchField = 0x7c475b5d;
    public const uint InstanceField = 0xed86f522;
    public const int BatchSize = 416;
    public const int InstanceSize = 16;

    public static bool Has(RageResource r) => MapPlacement.Blocks(r).Any(b => b.Hash == BatchField);

    public static List<GrassBatch> Read(RageResource r, bool instances = true)
    {
        var result = new List<GrassBatch>();
        var blocks = MapPlacement.Blocks(r);
        foreach (var block in blocks)
        {
            if (block.Hash != BatchField || r.SysOff(block.Ptr) is not { } at || at + (long)block.Size > r.Sys.Length) continue;
            for (int o = at; o + BatchSize <= at + block.Size; o += BatchSize)
                result.Add(Batch(r, blocks, o, instances));
        }
        return result;
    }

    private static GrassBatch Batch(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, int o, bool withInstances)
    {
        var min = new Vector3(r.F32(o + 0x80), r.F32(o + 0x84), r.F32(o + 0x88));
        var max = new Vector3(r.F32(o + 0x90), r.F32(o + 0x94), r.F32(o + 0x98));
        var range = new Vector3(r.F32(o + 0xa0), r.F32(o + 0xa4), r.F32(o + 0xa8));
        int count = r.U16(o + 0x180);
        GrassInstance[] list = [];
        if (withInstances && count > 0 && Array(r, blocks, r.U64(o + 0x178), count) is { } span)
        {
            list = new GrassInstance[count];
            for (int k = 0; k < count; k++)
                list[k] = Decode(span.Page.AsSpan(span.Start + InstanceSize * k, InstanceSize), min, max);
        }
        return new GrassBatch(r.U32(o + 0x44), min, max, range, r.F32(o + 0xb8), count, list);
    }

    public static GrassInstance Decode(ReadOnlySpan<byte> b, Vector3 min, Vector3 max)
    {
        var q = new Vector3(BinaryPrimitives.ReadUInt16LittleEndian(b), BinaryPrimitives.ReadUInt16LittleEndian(b[2..]), BinaryPrimitives.ReadUInt16LittleEndian(b[4..])) / 65535f;
        float nx = b[6] / 255f * 2f - 1f, ny = b[7] / 255f * 2f - 1f;
        float nz = MathF.Sqrt(MathF.Max(0f, 1f - nx * nx - ny * ny));
        return new GrassInstance(min + (max - min) * q, new Vector3(nx, ny, nz), b[8], b[9], b[10], b[11], b[12], b[13], BinaryPrimitives.ReadUInt16LittleEndian(b[14..]));
    }

    private static (byte[] Page, int Start)? Array(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, ulong reference, int count)
    {
        long bytes = (long)count * InstanceSize;
        int index = (int)(reference & 0xffff) - 1;
        long offset = (long)(reference >> 20);
        if (index >= 0 && index < blocks.Count && offset + bytes <= blocks[index].Size)
        {
            if (r.SysOff(blocks[index].Ptr) is { } s && s + offset + bytes <= r.Sys.Length) return (r.Sys, s + (int)offset);
            if (r.GfxOff(blocks[index].Ptr) is { } g && g + offset + bytes <= r.Gfx.Length) return (r.Gfx, g + (int)offset);
        }
        if (r.SysOff(reference) is { } direct && direct + bytes <= r.Sys.Length) return (r.Sys, direct);
        if (r.GfxOff(reference) is { } gfx && gfx + bytes <= r.Gfx.Length) return (r.Gfx, gfx);
        return null;
    }
}

public readonly record struct GrassCatalogRow(int File, uint Archetype, Vector3 Min, Vector3 Max, float LodDistance, int Count);

public sealed class GrassCatalog
{
    private const uint FileMagic = 0x53524752;
    private const int FileVersion = 1;
    public const string FileName = "grass_batches.bin";

    public required IReadOnlyList<(string Archive, ulong Offset)> Files { get; init; }
    public required IReadOnlyList<GrassCatalogRow> Rows { get; init; }

    public long Instances => Rows.Sum(r => (long)r.Count);

    public static string PathIn(string indexDir) => System.IO.Path.Combine(indexDir, FileName);

    public static IEnumerable<IndexEntry> Candidates(IEnumerable<IndexEntry> index) =>
        index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Tag is null or "mp" && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase));

    public static GrassCatalog Build(IReadOnlyList<IndexEntry> index, string gameRoot, IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        var candidates = Candidates(index).ToList();
        var found = new System.Collections.Concurrent.ConcurrentBag<(IndexEntry Entry, List<GrassBatch> Batches)>();
        int done = 0;
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = ct },
            () => new Dictionary<string, FileStream>(StringComparer.OrdinalIgnoreCase), (e, _, streams) =>
            {
                try
                {
                    if (!streams.TryGetValue(e.Archive, out var stream))
                        streams[e.Archive] = stream = RageResource.OpenShared(System.IO.Path.Combine(gameRoot, e.Archive));
                    var batches = GrassBatches.Read(e.Load(stream, withGfx: false), instances: false);
                    if (batches.Count > 0) found.Add((e, batches));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
                {
                }
                int d = Interlocked.Increment(ref done);
                if (d % 512 == 0 || d == candidates.Count) progress?.Report((d, candidates.Count));
                return streams;
            }, streams =>
            {
                foreach (var s in streams.Values) s.Dispose();
            });
        var files = new List<(string, ulong)>();
        var rows = new List<GrassCatalogRow>();
        foreach (var (e, batches) in found.OrderBy(f => f.Entry.Archive, StringComparer.Ordinal).ThenBy(f => f.Entry.Offset))
        {
            int file = files.Count;
            files.Add((e.Archive, e.Offset));
            foreach (var b in batches)
                rows.Add(new GrassCatalogRow(file, b.Archetype, b.Min, b.Max, b.LodDistance, b.Count));
        }
        return new GrassCatalog { Files = files, Rows = rows };
    }

    public void Save(string path)
    {
        using var stream = File.Create(path);
        using var w = new BinaryWriter(stream);
        w.Write(FileMagic);
        w.Write(FileVersion);
        w.Write(Files.Count);
        foreach (var (archive, offset) in Files)
        {
            w.Write(archive);
            w.Write(offset);
        }
        w.Write(Rows.Count);
        foreach (var r in Rows)
        {
            w.Write(r.File);
            w.Write(r.Archetype);
            w.Write(r.Min.X); w.Write(r.Min.Y); w.Write(r.Min.Z);
            w.Write(r.Max.X); w.Write(r.Max.Y); w.Write(r.Max.Z);
            w.Write(r.LodDistance);
            w.Write(r.Count);
        }
    }

    public static GrassCatalog? Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            using var r = new BinaryReader(stream);
            if (r.ReadUInt32() != FileMagic || r.ReadInt32() != FileVersion) return null;
            var files = new List<(string, ulong)>(r.ReadInt32());
            for (int k = files.Capacity; k > 0; k--) files.Add((r.ReadString(), r.ReadUInt64()));
            var rows = new List<GrassCatalogRow>(r.ReadInt32());
            for (int k = rows.Capacity; k > 0; k--)
                rows.Add(new GrassCatalogRow(r.ReadInt32(), r.ReadUInt32(), new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                    new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), r.ReadSingle(), r.ReadInt32()));
            return new GrassCatalog { Files = files, Rows = rows };
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public IEnumerable<GrassCatalogRow> Near(Vector2 centre, float radius) =>
        Rows.Where(r => Vector2.Distance(Vector2.Clamp(centre, new Vector2(r.Min.X, r.Min.Y), new Vector2(r.Max.X, r.Max.Y)), centre) <= radius);
}
