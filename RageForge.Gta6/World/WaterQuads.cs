/* RAGEFORGE - Water Quads */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public enum WaterQuadShape : byte
{
    Rectangle = 0,
    TriangleSouthWest = 1,
    TriangleNorthWest = 2,
    TriangleNorthEast = 3,
    TriangleSouthEast = 4,
}

public enum WaterClass : byte
{
    Sea,
    BelowSea,
    Inland,
}

public readonly record struct WaterQuad(short MinX, short MinY, short MaxX, short MaxY, float Z, WaterQuadShape Shape, uint Alpha, bool Invisible, bool LimitedDepth, bool NoStencil)
{
    public Vector2[] Outline() => Shape switch
    {
        WaterQuadShape.TriangleSouthWest => [new(MinX, MinY), new(MaxX, MinY), new(MinX, MaxY)],
        WaterQuadShape.TriangleNorthWest => [new(MinX, MinY), new(MaxX, MaxY), new(MinX, MaxY)],
        WaterQuadShape.TriangleNorthEast => [new(MaxX, MinY), new(MaxX, MaxY), new(MinX, MaxY)],
        WaterQuadShape.TriangleSouthEast => [new(MinX, MinY), new(MaxX, MinY), new(MaxX, MaxY)],
        _ => [new(MinX, MinY), new(MaxX, MinY), new(MaxX, MaxY), new(MinX, MaxY)],
    };

    public float Area => (MaxX - MinX) * (float)(MaxY - MinY) * (Shape == WaterQuadShape.Rectangle ? 1f : 0.5f);
}

public sealed class WaterQuads
{
    public const uint RootStruct = 0xd61c731e;
    public const uint QuadStruct = 0x73c700a6;
    public const uint QuadsMember = 0x9566f8d5;
    public const uint MinXMember = 0x245d6d2b;
    public const uint MinYMember = 0xf4058c7c;
    public const uint MaxXMember = 0xb76ec073;
    public const uint MaxYMember = 0xca3465fe;
    public const uint ZMember = 0xb6606c9e;
    public const uint TypeMember = 0xef3665c9;
    public const uint InvisibleMember = 0xe6957fd9;
    public const uint LimitedDepthMember = 0xddfcbb06;
    public const uint NoStencilMember = 0x158bcb33;
    public const int QuadSize = 44;
    public const int DefaultQuadsOffset = 0xe0;
    public const float DefaultSeaLevel = 0.3f;
    private const float ClassTolerance = 0.05f;

    public required IReadOnlyList<WaterQuad> Quads { get; init; }

    public float SeaLevel
    {
        get
        {
            var levels = Quads.GroupBy(q => MathF.Round(q.Z * 100f)).OrderByDescending(g => g.Count()).FirstOrDefault();
            return levels is null ? DefaultSeaLevel : levels.Key / 100f;
        }
    }

    public WaterClass ClassOf(in WaterQuad q, float sea) =>
        MathF.Abs(q.Z - sea) < ClassTolerance ? WaterClass.Sea : q.Z < sea - ClassTolerance ? WaterClass.BelowSea : WaterClass.Inland;

    public static List<WaterQuad> Parse(PsoFile pso)
    {
        var result = new List<WaterQuad>();
        pso.Structs.TryGetValue(QuadStruct, out var quad);
        int stride = Math.Max(quad?.Size ?? QuadSize, QuadSize);
        int At(uint member, int fallback) => quad?.OffsetOf(member) is { } o && o < stride ? o : fallback;
        int minX = At(MinXMember, 0), minY = At(MinYMember, 2), maxX = At(MaxXMember, 4), maxY = At(MaxYMember, 6);
        int z = At(ZMember, 0x18), type = At(TypeMember, 0x1c);
        int invisible = At(InvisibleMember, 0x28), limited = At(LimitedDepthMember, 0x29), noStencil = At(NoStencilMember, 0x2a);

        IEnumerable<int> Starts()
        {
            pso.Structs.TryGetValue(RootStruct, out var root);
            int field = root?.OffsetOf(QuadsMember) ?? DefaultQuadsOffset;
            bool any = false;
            foreach (var (hash, size, offset) in pso.Blocks)
            {
                if (hash != RootStruct || offset < 0 || field + 10 > size) continue;
                int count = pso.U16(offset + field + 8);
                if (count == 0 || pso.Resolve(pso.U64(offset + field)) is not { } array || array + (long)count * stride > pso.Data.Length) continue;
                any = true;
                for (int k = 0; k < count; k++) yield return array + k * stride;
            }
            if (any) yield break;
            foreach (var (hash, size, offset) in pso.Blocks)
            {
                if (hash != QuadStruct || offset < 0) continue;
                for (int o = offset; o + stride <= offset + size; o += stride) yield return o;
            }
        }

        foreach (int o in Starts())
        {
            float height = pso.F32(o + z);
            if (!float.IsFinite(height)) continue;
            byte shape = pso.Data[o + type];
            result.Add(new WaterQuad((short)pso.U16(o + minX), (short)pso.U16(o + minY), (short)pso.U16(o + maxX), (short)pso.U16(o + maxY), height,
                shape <= 4 ? (WaterQuadShape)shape : WaterQuadShape.Rectangle, pso.U32(o + 8), pso.Data[o + invisible] != 0, pso.Data[o + limited] != 0, pso.Data[o + noStencil] != 0));
        }
        return result;
    }

    public static WaterQuads? Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var key = BitConverter.GetBytes(RootStruct);
        var found = new List<WaterQuad>();
        var gate = new Lock();
        Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Pso && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)), e =>
        {
            try
            {
                var data = e.ReadAll(Path.Combine(gameRoot, e.Archive));
                if (data.AsSpan().IndexOf(key) < 0 || PsoFile.Parse(data) is not { } pso || !pso.Structs.ContainsKey(RootStruct)) return;
                var quads = Parse(pso);
                lock (gate) if (quads.Count > found.Count) { found.Clear(); found.AddRange(quads); }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return found.Count == 0 ? null : new WaterQuads { Quads = found };
    }

    public float[] Triangles(bool includeInvisible = false)
    {
        var data = new List<float>(Quads.Count * 18);
        foreach (var q in Quads)
        {
            if (q.Invisible && !includeInvisible) continue;
            var p = q.Outline();
            for (int k = 1; k + 1 < p.Length; k++)
                foreach (var v in new[] { p[0], p[k], p[k + 1] })
                {
                    data.Add(v.X);
                    data.Add(v.Y);
                    data.Add(q.Z);
                }
        }
        return [.. data];
    }
}
