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

public sealed record Groom(Vector3[] Points, int Strands, int PointsPerStrand, int[] Roots, float Width, uint[] Bones, byte[] BoneIndices, byte[] BoneWeights)
{
    public byte[] TriCounts { get; init; } = [];
    public uint Seed { get; init; }
    public float[] Lengths { get; init; } = [];
    public (float Amount, float Lowest) LengthVariation { get; init; } = (0, 1);
    public byte[] PickSteps { get; init; } = [];
    public byte[] Corners { get; init; } = [];
    public int[] GuideTriangles { get; init; } = [];
    public Vector2[] RootUvs { get; init; } = [];
    public (float A, float B) ClumpScale { get; init; } = (1, 1);
    public byte ClumpType { get; init; }
    public uint ClumpSeed { get; init; }
    public float[] Profile { get; init; } = [];
    public byte[] Taper { get; init; } = [];
    public StrandStyle Curl { get; init; }
    public StyleRecord[] Styles { get; init; } = [];
    public byte[] Twist { get; init; } = [];
    public byte[] StyleSteps { get; init; } = [];
    public uint ContextPreset { get; init; }
    public uint LodPreset { get; init; }
    public ulong MaterialMap { get; init; }
    public GroomSimulation? Simulation { get; init; }
}

public sealed record StrandLook(StrandColourSet? Colours, StrandParameterSet? Parameters, HairLodPreset? Lod)
{
    public StrandContext? Context { get; init; }
    public StrandMaterialMap? MaterialMap { get; init; }
}

public sealed record GroomSimulation(float[] PointW, float[] Compliance, float[] Bend, float[] Rest, float[] Leash, byte LeashExponent, bool BendOn, float Damping)
{
    public float VelocityClamping { get; init; }
}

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
        if (strands == 0 || points is < 2 or > 1024) return null;
        var gfx = r.Gfx;
        int A(int i) => (int)BinaryPrimitives.ReadUInt32LittleEndian(gfx.AsSpan(at + 4 * i));
        int B(int i) => (int)BinaryPrimitives.ReadUInt32LittleEndian(gfx.AsSpan(at + 0x30 + 4 * i));
        int b0 = B(0), b4 = B(4), b5 = B(5), b6 = B(6), a0 = A(0), a1 = A(1), a2 = A(2), a3 = A(3), a4 = A(4), a5 = A(5);
        uint G32(int o) => o + 4 <= gfx.Length - at ? BinaryPrimitives.ReadUInt32LittleEndian(gfx.AsSpan(at + o)) : 0;
        ushort G16(int o) => o + 2 <= gfx.Length - at ? BinaryPrimitives.ReadUInt16LittleEndian(gfx.AsSpan(at + o)) : (ushort)0;
        if (b5 <= 0 || b5 + (long)strands * points * 8 > g.Length) return null;
        var positions = new Vector3[strands * points];
        for (int i = 0; i < positions.Length; i++)
        {
            var p = g.Slice(b5 + 8 * i, 8);
            positions[i] = new Vector3(Half(BinaryPrimitives.ReadUInt16LittleEndian(p)), Half(BinaryPrimitives.ReadUInt16LittleEndian(p[2..])), Half(BinaryPrimitives.ReadUInt16LittleEndian(p[4..])));
        }
        var roots = new List<int>();
        var counts = new List<byte>();
        bool hasCounts = b6 > 0 && b6 + (long)triangles * 4 <= g.Length;
        if (triangles > 0 && b4 > 0 && b4 + (long)triangles * 6 <= g.Length)
            for (int t = 0; t < triangles; t++)
            {
                int i0 = BinaryPrimitives.ReadUInt16LittleEndian(g[(b4 + 6 * t)..]), i1 = BinaryPrimitives.ReadUInt16LittleEndian(g[(b4 + 6 * t + 2)..]), i2 = BinaryPrimitives.ReadUInt16LittleEndian(g[(b4 + 6 * t + 4)..]);
                if (i0 >= strands || i1 >= strands || i2 >= strands) continue;
                roots.AddRange([i0, i1, i2]);
                if (hasCounts) counts.AddRange(g.Slice(b6 + 4 * t, 4).ToArray());
            }
        byte[] Section(int offset, int stride) => offset > 0 && offset + (long)strands * stride <= gfx.Length - at ? gfx.AsSpan(at + offset, strands * stride).ToArray() : [];
        var lengths = b0 > 0 && b0 + (long)strands * 2 <= g.Length ? Enumerable.Range(0, strands).Select(i => Half(G16(b0 + 2 * i))).ToArray() : [];
        var rootUvs = a2 > 0 && a2 + (long)strands * 4 <= g.Length ? Enumerable.Range(0, strands).Select(i => new Vector2(Half(G16(a2 + 4 * i)), Half(G16(a2 + 4 * i + 2)))).ToArray() : [];
        var guideTriangles = a1 > 0 && a1 + (long)strands * 4 <= g.Length ? Enumerable.Range(0, strands).Select(i => (int)G16(a1 + 4 * i)).ToArray() : [];
        float SysByte(int o, float fallback) => o < r.Sys.Length ? r.Sys[o] / 255f : fallback;
        int boneCount = (int)r.U32(0x98);
        var bones = boneCount is > 0 and <= 4096 && r.SysOff(r.U64(0xA0)) is { } bo ? Enumerable.Range(0, boneCount).Select(i => r.U32(bo + 4 * i)).ToArray() : [];
        var indices = a4 > 0 && a4 + (long)strands * SkinSlots <= g.Length ? g.Slice(a4, strands * SkinSlots).ToArray() : new byte[strands * SkinSlots];
        var weights = a5 > 0 && a5 + (long)strands * SkinSlots <= g.Length ? g.Slice(a5, strands * SkinSlots).ToArray() : new byte[strands * SkinSlots];
        float width = Half(r.U16(0xF0)) is var w && float.IsFinite(w) && w is > 0 and < 0.01f ? w : 0f;
        float SysHalf(int o) => Half(r.U16(o)) is var v && float.IsFinite(v) && MathF.Abs(v) < 1e4f ? v : 0f;
        var curl = r.Sys.Length >= 0x110 ? new StrandStyle(SysHalf(0xF8), SysHalf(0xFA), SysHalf(0xFC), SysHalf(0xFE), SysHalf(0x100), SysHalf(0x102)) : default;
        return new Groom(positions, strands, points, [.. roots], width, bones, indices, weights)
        {
            Curl = curl,
            Styles = StyleRecords(gfx, at, (int)G32(0x20)),
            Twist = Section((int)G32(0x24), 4),
            StyleSteps = Section((int)G32(0x28), 4),
            ContextPreset = r.Sys.Length >= 0xCC ? r.U32(0xC8) : 0,
            LodPreset = r.Sys.Length >= 0xD0 ? r.U32(0xCC) : 0,
            MaterialMap = r.Sys.Length >= 0x90 ? r.U64(0x88) : 0,
            Simulation = Simulation(g, strands, points, b5, B(1), B(2), B(3), G32(0x50), G32(0x70), SysHalf(0xF6)) is { } simulation ? simulation with { VelocityClamping = SysHalf(0xF4) } : null,
            TriCounts = hasCounts ? [.. counts] : [],
            Seed = G32(0x7C),
            Lengths = lengths,
            LengthVariation = (Half(G16(0x60)), Half(G16(0x62))),
            PickSteps = Section(a3, 4),
            Corners = Section(a0, 4),
            GuideTriangles = guideTriangles,
            RootUvs = rootUvs,
            ClumpScale = (SysByte(0x12A, 1), SysByte(0x12B, 1)),
            ClumpType = 0x12D < r.Sys.Length ? r.Sys[0x12D] : (byte)0,
            ClumpSeed = G32(0x80),
            Taper = r.Sys.Length >= 0x120 ? r.Sys.AsSpan(0x110, 16).ToArray() : [],
            Profile = g.Length >= 0xA0 ? [.. g.Slice(0x90, 16).ToArray().Select(b => b / 255f)] : [],
        };
    }

    private static StyleRecord[] StyleRecords(byte[] gfx, int at, int start)
    {
        if (start <= 0) return [];
        uint U32(int o) => at + o + 4 <= gfx.Length && o >= 0 ? BinaryPrimitives.ReadUInt32LittleEndian(gfx.AsSpan(at + o)) : 0;
        float H(int o) => at + o + 2 <= gfx.Length ? Half(BinaryPrimitives.ReadUInt16LittleEndian(gfx.AsSpan(at + o))) : float.NaN;
        int length = gfx.Length - at;
        int end = length;
        for (int o = 0; o < 0x50; o += 4)
            if ((int)U32(o) is var p && p > start) end = Math.Min(end, p);
        var records = new List<StyleRecord>();
        int s = start;
        while (s + 12 <= end && records.Count < 4)
        {
            var low = new Vector2(H(s), H(s + 2));
            var high = new Vector2(H(s + 4), H(s + 6));
            var samples = new List<uint>();
            int q = s + 8;
            for (; q + 4 <= end; q += 4)
            {
                uint v = U32(q);
                if (samples.Count > 0 && v >> 20 < samples[^1] >> 20) break;
                samples.Add(v);
            }
            if (!float.IsFinite(low.X) || !float.IsFinite(low.Y) || !float.IsFinite(high.X) || !float.IsFinite(high.Y) || samples.Count < 2) break;
            if (records.Count > 0 && records[0].Samples.Length != samples.Count) break;
            records.Add(new StyleRecord(low, high, [.. samples]));
            s = q;
        }
        return [.. records];
    }

    private static GroomSimulation? Simulation(ReadOnlySpan<byte> g, int strands, int k, int positions, int b1, int b2, int b3, uint flags, uint leashWord, float damping)
    {
        int n = strands * k;
        if (b1 <= 0 || b2 <= 0 || positions <= 0 || b1 + (long)n * 4 > g.Length || b2 + (long)n * 2 > g.Length || positions + (long)n * 8 > g.Length) return null;
        var c = new float[n];
        var bend = new float[n];
        var rest = new float[n];
        var pointW = new float[n];
        for (int i = 0; i < n; i++)
        {
            c[i] = Half(BinaryPrimitives.ReadUInt16LittleEndian(g[(b1 + 4 * i)..]));
            bend[i] = Half(BinaryPrimitives.ReadUInt16LittleEndian(g[(b1 + 4 * i + 2)..]));
            rest[i] = Half(BinaryPrimitives.ReadUInt16LittleEndian(g[(b2 + 2 * i)..]));
            pointW[i] = Half(BinaryPrimitives.ReadUInt16LittleEndian(g[(positions + 8 * i + 6)..]));
        }
        for (int i = 0; i < n; i++)
            if (!float.IsFinite(c[i]) || c[i] < 0 || c[i] >= 1e4f || !float.IsFinite(rest[i]) || rest[i] < 0 || rest[i] >= 1e4f || !float.IsFinite(bend[i])) return null;
        var leash = Array.Empty<float>();
        if (b3 > 0 && k > 1 && b3 + (long)strands * (k - 1) * 4 <= g.Length)
        {
            leash = new float[n];
            for (int i = 0; i < n; i++)
                leash[i] = i % k == 0 ? 0 : g[b3 + 4 * (i / k * (k - 1) + i % k - 1) + 3] / 600f;
        }
        return new GroomSimulation(pointW, c, bend, rest, leash, (byte)(leashWord >> 16), (flags & 0x80) != 0, MathF.Max(damping, 0));
    }

    public static DecodedMesh Ribbons(Groom groom, (uint Root, uint Tip)[] tone, int perTriangle, float minWidth, int seed, StrandLook? look = null, HairColliders? colliders = null)
    {
        int k = groom.PointsPerStrand;
        var stored = groom;
        if (HairGrowth.Settle(groom, colliders) is { } settled) groom = groom with { Points = settled };
        float share = MathF.Min(1f, CoatBudget / (float)Math.Max(1, HairGrowth.FullCount(groom) * k));
        var strands = Shuffled(HairGrowth.Coat(groom, share, colliders, look?.MaterialMap) ?? Interpolated(groom, perTriangle, seed));
        var parameters = look?.Parameters;
        var colourSet = look?.Colours;
        var positions = new List<Vec3>(strands.Count * k * 2);
        var normals = new List<Vec3>(strands.Count * k * 2);
        var uvs = new List<Vec2>(strands.Count * k * 2);
        var roots = new List<Vec2>(strands.Count * k * 2);
        var indices = new List<uint>(strands.Count * (k - 1) * 12);
        var joints = new List<ushort>(strands.Count * k * 8);
        var weights = new List<byte>(strands.Count * k * 8);
        var colours = new List<byte>(strands.Count * k * 8);
        float width = groom.Width > 0 ? groom.Width : DefaultWidth;
        bool flatTaper = groom.Taper.Length != 16 || groom.Taper.All(t => t == 0);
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
        var kept = strands.Where(st => valid[st.A] && valid[st.B] && valid[st.C]).ToList();
        var rig = new HairRig(stored, groom.Points, kept, rootNormals);
        if (look?.Context is { Styled: true } context)
        {
            var styled = rig.Evaluate(groom.Points, null, null, context);
            for (int s = 0; s < kept.Count; s++) kept[s] = kept[s] with { Points = styled.AsSpan(s * k, k).ToArray() };
        }
        strands = kept;
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        int drawn = 0;
        foreach (var strand in strands)
        {
            var (a, b, c) = (strand.A, strand.B, strand.C);
            if (!valid[a] || !valid[b] || !valid[c]) continue;
            drawn++;
            int variant = strand.Variant & 3;
            var (rootColour, tipColour) = tone[strand.Variant % tone.Length];
            float wa = strand.Weights.X, wb = strand.Weights.Y, wc = strand.Weights.Z;
            var rootNormal = rootNormals[a] * wa + rootNormals[b] * wb + rootNormals[c] * wc;
            rootNormal = rootNormal.LengthSquared() > 1e-12f ? Vector3.Normalize(rootNormal) : Vector3.UnitZ;
            var (sj, sw) = Skin(groom, wa >= wb && wa >= wc ? a : wb >= wc ? b : c);
            uint first = (uint)positions.Count;
            var line = strand.Points;
            var tangent = Vector3.UnitZ;
            for (int i = 0; i < k; i++)
            {
                var p = line[i];
                low = Vector3.Min(low, p);
                high = Vector3.Max(high, p);
                var step = i + 1 < k ? line[i + 1] - p : p - line[i - 1];
                if (step.LengthSquared() > 1e-12f) tangent = Vector3.Normalize(step);
                float along = i / (float)Math.Max(1, k - 1);
                float taper = flatTaper ? 1 - 0.6f * along : MathF.Max(groom.Taper[Math.Min((int)(along * 15), 15)] / 255f, 0.15f);
                float half = parameters is not null ? 0.5f * parameters.Ramps[variant].Width(along) : width * 0.5f * taper / share;
                var colour = colourSet is not null ? Linear(colourSet.Ramps[variant].At(along)) : Ramp(rootColour, tipColour, along);
                colour[3] = (byte)Math.Clamp(MathF.Round(half / MaxHalfWidth * 255), 1, 255);
                float packed = along;
                if (parameters is not null)
                {
                    var v = parameters.Ramps[variant].At(along);
                    packed = -(1 + Quantise(v.G0, 255) + 256f * Quantise(v.Fill, 255) + 65536f * Quantise(v.Profile, 254));
                }
                foreach (float across in (ReadOnlySpan<float>)[0f, 1f])
                {
                    colours.AddRange(colour);
                    uvs.Add(new Vec2(across, packed));
                    roots.Add(Octahedral(rootNormal));
                    positions.Add(new Vec3(p.X, p.Y, p.Z));
                    normals.Add(new Vec3(tangent.X, tangent.Y, tangent.Z));
                    joints.AddRange(sj);
                    weights.AddRange(sw);
                }
                if (i == 0) continue;
                uint v0 = first + (uint)(2 * (i - 1)), v1 = v0 + 1, v2 = v0 + 2, v3 = v0 + 3;
                indices.AddRange([v0, v2, v1, v1, v2, v3, v0, v1, v2, v1, v3, v2]);
            }
        }
        var extent = high - low;
        var lod = look?.Lod is { ThicknessCurveVersion: 1 or 2 } preset && parameters is not null
            ? new StrandLodRule(preset.ThicknessCurveVersion, parameters.Ramps[0].MeanWidth(), preset.TargetThickness, preset.DistanceScale, preset.MinDistance, preset.UseThicknessCurve, preset.DistanceCutoff,
                drawn > 0 ? 0.5f * MathF.Max(extent.X, MathF.Max(extent.Y, extent.Z)) : 0f, preset.ShadowLodScale)
            : null;
        var output = new DecodedMesh
        {
            Positions = positions,
            Normals = normals,
            Uvs = [(0u, uvs), (1u, roots)],
            Strands = true,
            Coverage = true,
            Indices = indices,
            Joints = [.. joints],
            Weights = [.. weights],
            BonePalette = groom.Bones,
            VertexTint = [.. colours],
            Texture = Solid(),
            StrandPiece = new StrandPiece(drawn, HairGrowth.FullCount(groom), parameters is not null, parameters?.StandardBsdf ?? false, parameters?.FresnelScale ?? 1f, lod) { PointsPerStrand = k, VerticesPerPoint = 2 },
        };
        HairRig.Attach(output, rig);
        return output;
    }

    private static float Quantise(float v, int top) => MathF.Round(Math.Clamp(v, 0f, 1f) * top);

    private static byte[] Linear(Vector3 srgb)
    {
        static byte Decode(float c)
        {
            c = Math.Clamp(c, 0f, 1f);
            float l = c < 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
            return (byte)(l * 255 + 0.5f);
        }
        return [Decode(srgb.X), Decode(srgb.Y), Decode(srgb.Z), 255];
    }

    private static List<GrownStrand> Shuffled(List<GrownStrand> strands)
    {
        static uint Mix(uint x)
        {
            x ^= x >> 17;
            x *= 0xed5ad4bbu;
            x ^= x >> 11;
            x *= 0xac4c1b51u;
            x ^= x >> 15;
            x *= 0x31848babu;
            return x ^ (x >> 14);
        }
        return [.. strands.Select((s, i) => (s, Key: Mix((uint)i + 0x6a09e667u), i)).OrderBy(x => x.Key).ThenBy(x => x.i).Select(x => x.s)];
    }

    private const float CoatBudget = 750_000f;
    private const float DefaultWidth = 0.0003f;
    private const float MaxHalfWidth = 0.001f;

    private static List<GrownStrand> Interpolated(Groom groom, int perTriangle, int seed)
    {
        int k = groom.PointsPerStrand;
        var strands = new List<GrownStrand>();
        Vector3[] Line(int a, int b, int c, Vector3 w)
        {
            var line = new Vector3[k];
            for (int i = 0; i < k; i++) line[i] = groom.Points[a * k + i] * w.X + groom.Points[b * k + i] * w.Y + groom.Points[c * k + i] * w.Z;
            return line;
        }
        for (int s = 0; s < groom.Strands; s++) strands.Add(new GrownStrand(Line(s, s, s, Vector3.UnitX), s, s, s, Vector3.UnitX, (byte)(s & 3)));
        var random = new Random(seed);
        for (int t = 0; t + 2 < groom.Roots.Length; t += 3)
        {
            if (Spread(groom, groom.Roots[t], groom.Roots[t + 1], groom.Roots[t + 2]) > MaxGuideSpread) continue;
            for (int n = 0; n < perTriangle; n++)
            {
                float r1 = MathF.Sqrt(random.NextSingle()), r2 = random.NextSingle();
                var w = new Vector3(1 - r1, (1 - r2) * r1, r2 * r1);
                int a = groom.Roots[t], b = groom.Roots[t + 1], c = groom.Roots[t + 2];
                strands.Add(new GrownStrand(Line(a, b, c, w), a, b, c, w, (byte)(strands.Count & 3)));
            }
        }
        return strands;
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

    public List<IndexEntry> GroomsOf(ulong asset) =>
        _pieces.TryGetValue(asset, out var ids) ? [.. ids.Select(id => _files.GetValueOrDefault(id)).OfType<IndexEntry>()] : [];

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
        int groups = Math.Min((int)U32(0x10), Math.Max(0, (b.Length - 0x60) / 528));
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
