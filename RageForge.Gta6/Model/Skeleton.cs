/* RAGEFORGE - Skeleton */

using System.Numerics;
using System.Text;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.Model;

public sealed record Bone(int Index, string Name, int Parent, uint NameHash, Quaternion Rotation, Vector3 Translation, Vector3 Scale, Matrix4x4 Bind, uint ParentHash = 0);

public sealed class Skeleton
{
    public const int BoneSize = 0x50;
    private const int MaxBones = 4096;

    private Dictionary<uint, int>? _byHash;

    public required IReadOnlyList<Bone> Bones { get; init; }

    public int? IndexOf(uint nameHash)
    {
        var byHash = _byHash ??= HashIndex(Bones);
        return byHash.TryGetValue(nameHash, out int index) ? index : null;
    }

    private static Dictionary<uint, int> HashIndex(IReadOnlyList<Bone> bones)
    {
        var byHash = new Dictionary<uint, int>(bones.Count);
        for (int i = 0; i < bones.Count; i++)
            byHash.TryAdd(bones[i].NameHash, bones[i].Index);
        return byHash;
    }

    public static Skeleton? Find(RageResource r) => FindAll(r, true).FirstOrDefault();

    public static List<Skeleton> FindAll(RageResource r, bool firstOnly = false)
    {
        var found = new List<Skeleton>();
        for (int p = 0; p + BoneSize <= r.Sys.Length; p += 16)
        {
            if (Record(r, p, 0) is not { Parent: -1 } first) continue;
            var raw = new List<Bone> { first };
            while (raw.Count < MaxBones && p + (raw.Count + 1) * BoneSize <= r.Sys.Length && Record(r, p + raw.Count * BoneSize, raw.Count) is { } next)
                raw.Add(next);
            if (raw.Count < 2 || raw.Any(b => b.Parent >= raw.Count)) continue;
            if (WithBinds(r, p, raw) is not { } bones) continue;
            found.Add(new Skeleton { Bones = bones });
            if (firstOnly) break;
            p += raw.Count * BoneSize - 16;
        }
        return found;
    }

    private static Bone? Record(RageResource r, int q, int index)
    {
        if (r.U16(q + 0x48) != index) return null;
        if (r.SysOff(r.U64(q + 0x30)) is not { } at || Name(r.Sys, at) is not { } name) return null;
        ushort parent = r.U16(q + 0x46);
        return new Bone(index, name, parent == 0xffff ? -1 : parent, r.U32(q + 0x1c),
            new Quaternion(r.F32(q), r.F32(q + 4), r.F32(q + 8), r.F32(q + 12)),
            new Vector3(r.F32(q + 0x10), r.F32(q + 0x14), r.F32(q + 0x18)),
            new Vector3(r.F32(q + 0x20), r.F32(q + 0x24), r.F32(q + 0x28)),
            Matrix4x4.Identity, parent == 0xffff ? r.U32(q + 0x2c) : 0);
    }

    private static string? Name(byte[] sys, int at)
    {
        int end = at;
        while (end < sys.Length && end - at < 96 && sys[end] != 0)
        {
            byte c = sys[end];
            if (!(char.IsAsciiLetterOrDigit((char)c) || c is (byte)'_' or (byte)'-' or (byte)'.' or (byte)' ' or (byte)'#' or (byte)'+')) return null;
            end++;
        }
        return end > at && end < sys.Length && sys[end] == 0 ? Encoding.ASCII.GetString(sys, at, end - at) : null;
    }

    private static List<Bone>? WithBinds(RageResource r, int start, List<Bone> bones)
    {
        ulong target = 0x5000_0000UL | (uint)start;
        int header = -1;
        for (int o = 0; o + 0x20 <= r.Sys.Length; o += 8)
            if (r.U64(o) == target) { header = o; break; }
        if (header < 0 || r.SysOff(r.U64(header + 8)) is not { } inverse || inverse + 64L * bones.Count > r.Sys.Length)
            return null;
        if (r.SysOff(r.U64(header + 0x18)) is { } parents)
            foreach (var b in bones)
                if (r.U16(parents + 2 * b.Index) != (b.Parent < 0 ? 0xffff : b.Parent))
                    return null;
        var result = new List<Bone>(bones.Count);
        foreach (var b in bones)
        {
            int o = inverse + 64 * b.Index;
            var m = new Matrix4x4(
                r.F32(o), r.F32(o + 4), r.F32(o + 8), 0,
                r.F32(o + 16), r.F32(o + 20), r.F32(o + 24), 0,
                r.F32(o + 32), r.F32(o + 36), r.F32(o + 40), 0,
                r.F32(o + 48), r.F32(o + 52), r.F32(o + 56), 1);
            result.Add(b with { Bind = Matrix4x4.Invert(m, out var bind) ? bind : Matrix4x4.Identity });
        }
        return result;
    }

    public bool Resolves(IEnumerable<uint> hashes) => hashes.All(h => IndexOf(h) is not null);

    public static Skeleton Compose(IReadOnlyList<Skeleton> own, Skeleton? reference)
    {
        var bones = new List<Bone>(reference?.Bones ?? []);
        var byHash = new Dictionary<uint, int>();
        foreach (var b in bones) byHash.TryAdd(b.NameHash, b.Index);
        foreach (var sk in own)
        {
            var map = new int[sk.Bones.Count];
            var space = new Matrix4x4[sk.Bones.Count];
            foreach (var b in sk.Bones)
            {
                int parent = b.Parent >= 0 ? map[b.Parent] : b.ParentHash != 0 && byHash.TryGetValue(b.ParentHash, out int p) ? p : -1;
                space[b.Index] = b.Parent >= 0 ? space[b.Parent] : b.ParentHash != 0 && parent >= 0 ? bones[parent].Bind : Matrix4x4.Identity;
                if (byHash.TryGetValue(b.NameHash, out int existing))
                {
                    map[b.Index] = existing;
                    continue;
                }
                map[b.Index] = bones.Count;
                byHash[b.NameHash] = bones.Count;
                bones.Add(b with { Index = bones.Count, Parent = parent, Bind = b.Bind * space[b.Index] });
            }
        }
        return new Skeleton { Bones = bones };
    }

    public static Dictionary<int, uint[]> Palettes(RageResource r, IReadOnlySet<int> geometryStructs)
    {
        var result = new Dictionary<int, uint[]>();
        for (int m = 0; m + 0x30 <= r.Sys.Length; m += 8)
        {
            if (r.SysOff(r.U64(m + 8)) is not { } geoms) continue;
            int n = r.U16(m + 0x10);
            if (n is 0 or > 256 || geoms + 8L * n > r.Sys.Length) continue;
            if (r.SysOff(r.U64(geoms)) is not { } g0 || !geometryStructs.Contains(g0)) continue;
            int count = r.U16(m + 0x14);
            if (count is 0 or > 1024 || r.SysOff(r.U64(m + 0x28)) is not { } at || at + 4L * count > r.Sys.Length) continue;
            var palette = new uint[count];
            bool sorted = true;
            for (int k = 0; k < count; k++)
            {
                palette[k] = r.U32(at + 4 * k);
                if (k > 0 && palette[k] <= palette[k - 1]) { sorted = false; break; }
            }
            if (!sorted) continue;
            for (int j = 0; j < n; j++)
                if (r.SysOff(r.U64(geoms + 8 * j)) is { } g && geometryStructs.Contains(g))
                    result.TryAdd(g, palette);
        }
        return result;
    }
}
