/* RAGEFORGE - Fragment Physics */

using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.Physics;

public sealed record FragArchetype(uint Kind, string? Name, float Mass, Vector3 Inertia, float GravityFactor, float MaxSpeed, float MaxAngularSpeed, float BuoyancyFactor, Vector3[] Damping, ulong TypeFlags, ulong IncludeFlags)
{
    public Vector3 LinearC => Damping[0];
    public Vector3 LinearV => Damping[1];
    public Vector3 LinearV2 => Damping[2];
    public Vector3 AngularC => Damping[3];
    public Vector3 AngularV => Damping[4];
    public Vector3 AngularV2 => Damping[5];
}

public sealed record FragBound(byte Kind, float Radius, float Margin, Vector3 Min, Vector3 Max, Vector3 Centroid, Vector3 CentreOfGravity, float Volume)
{
    public string? KindName => FragNames.BoundKind(Kind);
}

public sealed record FragGroup(int Index, uint NameHash, ushort Bone, ushort Unknown, ushort? FirstChildGroup, ushort? Parent, ushort ChildGroupCount, ushort FirstChild, ushort ChildEnd, float Mass, float[] Tuning, uint[] Flags)
{
    public float Strength => Tuning[0];
    public float ForceTransmissionUp => Tuning[1];
    public float ForceTransmissionDown => Tuning[2];
    public float MinDamageForce => Tuning[4];
    public float DamageHealth => Tuning[5];
    public float JointStiffness => Tuning[7];
    public bool Breakable => Strength >= 0 && Parent is not null;

    public float? TuningValue(string name) =>
        FragNames.Tuning.FirstOrDefault(t => t.Name == name) is { Name: not null } t && t.Index < Tuning.Length ? Tuning[t.Index] : null;

    public bool Has(string flag) => FragNames.GroupFlagNames(Flags).Names.Contains(flag);
}

public sealed record FragChild(int Index, ushort? Number, ushort Group, float Mass, Vector3 Inertia, Quaternion Rotation, Vector3 Offset, ulong TypeFlags, ulong IncludeFlags, FragBound? Bound, Vector3? Position)
{
    public bool InUse => Number is not null;
}

public readonly record struct JointLimit(uint BoneHash, Vector3 Min, Vector3 Max);

public sealed class FragPhysics
{
    public const int GroupSize = 0x70;
    public const int ChildSize = 0x50;
    public const int JointLimitSize = 0x30;

    public required FragArchetype Archetype { get; init; }
    public Vector3 CentreOfGravity { get; init; }
    public Vector4 BoundingSphere { get; init; }
    public required FragGroup[] Groups { get; init; }
    public required FragChild[] Children { get; init; }
    public float[] RootTail { get; init; } = [];
    public JointLimit[] RotationLimits { get; init; } = [];
    public JointLimit[] TranslationLimits { get; init; } = [];

    public uint RootFlags => RootTail.Length > 0 ? BitConverter.SingleToUInt32Bits(RootTail[0]) : 0;
    public float MinMoveForce => RootTail.Length > 1 ? RootTail[1] : 0;

    public IEnumerable<FragChild> ChildrenOf(FragGroup g) =>
        Children[g.FirstChild..g.ChildEnd].Where(c => c.InUse);

    public IEnumerable<FragGroup> ChildGroupsOf(FragGroup g) =>
        g.FirstChildGroup is { } f ? Groups.Skip(f).Take(g.ChildGroupCount) : [];

    public JointLimit? RotationLimitOf(uint boneHash) => RotationLimits.Cast<JointLimit?>().FirstOrDefault(l => l!.Value.BoneHash == boneHash);

    public JointLimit? TranslationLimitOf(uint boneHash) => TranslationLimits.Cast<JointLimit?>().FirstOrDefault(l => l!.Value.BoneHash == boneHash);

    public static FragPhysics? Decode(RageResource r) => TryDecode(r, out var p) is null ? p : null;

    public static string? TryDecode(RageResource r, out FragPhysics? physics)
    {
        physics = null;
        int n = r.Sys.Length;
        if (n < 0x100) return "short";
        int groupCount = r.U16(0x34), childCount = r.U16(0x36);
        if (groupCount is < 1 or > 255 || childCount is < 1 or > 1024) return "counts";
        if (r.SysOff(r.U64(0x10)) is not { } arch) return "archetype ptr";
        if (ReadArchetype(r, arch) is not { } archetype) return "archetype";
        if (r.SysOff(r.U64(0x20)) is not { } gp) return "groups ptr";
        if (r.SysOff(r.U64(0x28)) is not { } cp) return "children ptr";
        if (gp < 8 || r.U64(gp - 8) != (ulong)groupCount || gp + (long)GroupSize * groupCount > n || cp + (long)ChildSize * childCount > n) return "arrays";

        int? transforms = null;
        if (r.SysOff(r.U64(arch + 0x20)) is { } comp && comp + 0xA0 <= n && r.Sys[comp + 0x10] == 6
            && r.U16(comp + 0x98) == childCount && r.SysOff(r.U64(comp + 0x78)) is { } t && t + 64L * childCount <= n)
            transforms = t;

        var children = new FragChild[childCount];
        for (int i = 0; i < childCount; i++)
        {
            int o = cp + ChildSize * i;
            float mass = r.F32(o + 0x2C);
            var rot = new Quaternion(r.F32(o), r.F32(o + 4), r.F32(o + 8), r.F32(o + 12));
            ushort raw = r.U16(o + 0x4A);
            ushort? number = raw == 0xFFFF ? null : raw;
            if (!float.IsFinite(mass) || mass < 0 || !Finite(rot.X, rot.Y, rot.Z, rot.W) || number > i) return "child";
            children[i] = new FragChild(i, number, r.U16(o + 0x48), mass, V3(r, o + 0x20), rot, V3(r, o + 0x10), r.U64(o + 0x38), r.U64(o + 0x40),
                r.SysOff(r.U64(o + 0x30)) is { } b ? ReadBound(r, b) : null, transforms is { } x ? V3(r, x + 64 * i + 48) : null);
        }

        var groups = new FragGroup[groupCount];
        for (int g = 0; g < groupCount; g++)
        {
            int o = gp + GroupSize * g;
            ushort U(int k) => r.U16(o + 0x10 + 2 * k);
            var tuning = new float[36];
            for (int k = 0; k < 36; k++) tuning[k] = (float)BitConverter.UInt16BitsToHalf(r.U16(o + 0x28 + 2 * k));
            ushort first = U(5), end = U(6);
            if (first > end || end > childCount) return "group range";
            float mass = children[first..end].Where(c => c.InUse).Sum(c => c.Mass);
            groups[g] = new FragGroup(g, r.U32(o + 8), U(0), U(1), Opt(U(2)), Opt(U(3)), U(4), first, end, mass, tuning, [r.U32(o), r.U32(o + 4)]);
        }
        if (groups.Any(g => g.Parent >= groupCount) || children.Any(c => c.Group >= groupCount)) return "links";

        var (rotation, translation) = r.SysOff(r.U64(0x18)) is { } d && d + 0x98 <= n ? JointLimits(r, d) : ([], []);
        var tail = new float[9];
        for (int k = 0; k < 9; k++) tail[k] = r.F32(0xB8 + 4 * k);
        physics = new FragPhysics
        {
            Archetype = archetype,
            CentreOfGravity = V3(r, 0x60),
            BoundingSphere = new Vector4(r.F32(0x80), r.F32(0x84), r.F32(0x88), r.F32(0x8C)),
            Groups = groups,
            Children = children,
            RootTail = tail,
            RotationLimits = rotation,
            TranslationLimits = translation,
        };
        return null;
    }

    public static (JointLimit[] Rotation, JointLimit[] Translation) JointLimits(RageResource r, int drawable)
    {
        int n = r.Sys.Length;
        if (r.SysOff(r.U64(drawable + 0x90)) is not { } j || j + 0x48 > n) return ([], []);
        JointLimit[] Read(int countAt, int pointerAt)
        {
            int count = r.U16(j + countAt);
            if (count == 0 || count > 1024 || r.SysOff(r.U64(j + pointerAt)) is not { } t || t + (long)JointLimitSize * count > n) return [];
            var list = new JointLimit[count];
            for (int i = 0; i < count; i++)
            {
                int o = t + JointLimitSize * i;
                list[i] = new JointLimit(r.U32(o + 0x20), V3(r, o), V3(r, o + 0x10));
                if (!Finite(list[i].Min.X, list[i].Min.Y, list[i].Min.Z, list[i].Max.X, list[i].Max.Y, list[i].Max.Z)) return [];
            }
            return list;
        }
        return (Read(0x28, 0x30), Read(0x38, 0x40));
    }

    public static FragArchetype? ReadArchetype(RageResource r, int o)
    {
        if (o + 0xD0 > r.Sys.Length) return null;
        float mass = r.F32(o + 0x4C), inverse = r.F32(o + 0x5C);
        if (!(mass > 0 && float.IsFinite(mass) && MathF.Abs(mass * inverse - 1) < 1e-3f)) return null;
        var damping = new Vector3[6];
        for (int k = 0; k < 6; k++) damping[k] = V3(r, o + 0x70 + 16 * k);
        return new FragArchetype(r.U32(o + 0x10), r.SysOff(r.U64(o + 0x18)) is { } p ? CString(r, p) : null, mass, V3(r, o + 0x40),
            r.F32(o + 0x60), r.F32(o + 0x64), r.F32(o + 0x68), r.F32(o + 0x6C), damping, r.U64(o + 0x28), r.U64(o + 0x30));
    }

    public static FragBound? ReadBound(RageResource r, int o)
    {
        if (o + 0x70 > r.Sys.Length) return null;
        var max = V3(r, o + 0x20);
        var min = V3(r, o + 0x30);
        if (!Finite(min.X, min.Y, min.Z, max.X, max.Y, max.Z) || min.X > max.X + 1e-4f || min.Y > max.Y + 1e-4f || min.Z > max.Z + 1e-4f) return null;
        return new FragBound(r.Sys[o + 0x10], r.F32(o + 0x14), r.F32(o + 0x2C), min, max, V3(r, o + 0x40), V3(r, o + 0x50), r.F32(o + 0x6C));
    }

    public static (FragBound Composite, (FragBound? Bound, Vector3? Position, ulong? Type, ulong? Include)[] Children)? DrawableBound(RageResource r)
    {
        int n = r.Sys.Length;
        if (r.SysOff(r.U64(0xC8)) is not { } b || b + 0xA0 > n || r.Sys[b + 0x10] != 6 || ReadBound(r, b) is not { } root) return null;
        int count = r.U16(b + 0x98);
        if (count is 0 or > 4096 || r.SysOff(r.U64(b + 0x70)) is not { } kids || kids + 8L * count > n) return null;
        int? xf = r.SysOff(r.U64(b + 0x78));
        int? fl = r.SysOff(r.U64(b + 0x88)) is { } f && f + 16L * count <= n ? f : null;
        var children = new (FragBound?, Vector3?, ulong?, ulong?)[count];
        for (int i = 0; i < count; i++)
            children[i] = (r.SysOff(r.U64(kids + 8 * i)) is { } c ? ReadBound(r, c) : null,
                xf is { } t && t + 64L * (i + 1) <= n ? V3(r, t + 64 * i + 48) : null,
                fl is { } x ? r.U64(x + 16 * i) : null, fl is { } y ? r.U64(y + 16 * i + 8) : null);
        return (root, children);
    }

    private static string? CString(RageResource r, int p)
    {
        int end = Array.IndexOf(r.Sys, (byte)0, p);
        if (end < 0 || end - p > 256) return null;
        return System.Text.Encoding.ASCII.GetString(r.Sys, p, end - p);
    }

    private static ushort? Opt(ushort v) => v == 0xFFFF ? null : v;

    private static Vector3 V3(RageResource r, int o) => new(r.F32(o), r.F32(o + 4), r.F32(o + 8));

    private static bool Finite(params float[] v) => v.All(float.IsFinite);
}

public readonly record struct BodyPiece(uint BoneHash, Matrix4x4 Local, byte Kind, float RadiusPositive, float RadiusNegative, float Length, Vector3 Min, Vector3 Max);

public static class BodyBounds
{
    public const byte Sphere = 0;
    public const byte TaperedCapsule = 2;
    public const byte Box = 3;

    public static List<BodyPiece> Pieces(RageResource r)
    {
        var list = new List<BodyPiece>();
        if (FragPhysics.Decode(r) is not { } f) return list;
        int n = r.Sys.Length;
        if (r.SysOff(r.U64(0x10)) is not { } arch || r.SysOff(r.U64(arch + 0x20)) is not { } comp || comp + 0xA0 > n || r.Sys[comp + 0x10] != 6) return list;
        if (r.SysOff(r.U64(comp + 0x78)) is not { } t || t + 64L * f.Children.Length > n || r.SysOff(r.U64(0x28)) is not { } cp) return list;
        foreach (var c in f.Children.Where(c => c.InUse))
        {
            if (c.Group >= f.Groups.Length) continue;
            if (r.SysOff(r.U64(cp + FragPhysics.ChildSize * c.Index + 0x30)) is not { } b || b + 0x80 > n) continue;
            byte kind = r.Sys[b + 0x10];
            float margin = r.F32(b + 0x2C);
            (float rp, float rn, float len) = kind switch
            {
                Sphere => (margin, margin, 0f),
                TaperedCapsule => (r.F32(b + 0x70), r.F32(b + 0x74), r.F32(b + 0x78)),
                Box => (0f, 0f, 0f),
                _ => (float.NaN, 0f, 0f),
            };
            if (float.IsNaN(rp)) continue;
            var min = new Vector3(r.F32(b + 0x30), r.F32(b + 0x34), r.F32(b + 0x38));
            var max = new Vector3(r.F32(b + 0x20), r.F32(b + 0x24), r.F32(b + 0x28));
            if (!Ok(min.X, max.X) || !Ok(min.Y, max.Y) || !Ok(min.Z, max.Z)) continue;
            if (!new[] { rp, rn, len }.All(v => float.IsFinite(v) && v >= 0 && v < 2)) continue;
            int m = t + 64 * c.Index;
            var local = new Matrix4x4(
                r.F32(m), r.F32(m + 4), r.F32(m + 8), 0,
                r.F32(m + 16), r.F32(m + 20), r.F32(m + 24), 0,
                r.F32(m + 32), r.F32(m + 36), r.F32(m + 40), 0,
                r.F32(m + 48), r.F32(m + 52), r.F32(m + 56), 1);
            if (!float.IsFinite(local.GetDeterminant())) continue;
            list.Add(new BodyPiece(f.Groups[c.Group].NameHash, local, kind, rp, rn, len, min, max));
        }
        return list;
    }

    private static bool Ok(float lo, float hi) => float.IsFinite(lo) && float.IsFinite(hi) && lo <= hi && hi - lo < 2;

    public static string DefaultBoundsOf(bool female) => female ? "defaultfemale_fr1_000_bounds" : "defaultmale_mr1_000_bounds";
}
