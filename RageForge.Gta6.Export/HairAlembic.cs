/* RAGEFORGE - Hair Alembic */

using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace RageForge.Gta6.Export;

public enum HairAlembicSpace
{
    Unreal,
    Maya,
}

public static class HairAlembic
{
    private const ulong DataBit = 1UL << 63;
    private const float Centimetres = 100f;
    private const string CurveMeta = "schema=AbcGeom_Curve_v2;schemaBaseType=AbcGeom_GeomBase_v1;schemaObjTitle=AbcGeom_Curve_v2:.geom";
    private const string XformMeta = "schema=AbcGeom_Xform_v3;schemaObjTitle=AbcGeom_Xform_v3:.xform";

    private enum Pod : byte
    {
        Bool = 0,
        Uint8 = 1,
        Int8 = 2,
        Int32 = 6,
        Float32 = 10,
        Float64 = 11,
        String = 12,
    }

    private enum Kind : byte
    {
        Compound = 0,
        Scalar = 1,
        Array = 2,
    }

    private sealed record Property(string Name, Kind Kind, Pod Pod, byte Extent, string Meta, bool Homogenous, ulong Group);

    private sealed record Child(string Name, string Meta, ulong Group);

    private sealed class Writer
    {
        public MemoryStream Buffer { get; } = new();
        public List<string> Meta { get; } = [];

        public Writer()
        {
            Buffer.Write([0x4f, 0x67, 0x61, 0x77, 0x61, 0xff, 0x00, 0x01]);
            Buffer.Write(new byte[8]);
        }

        public byte Intern(string s)
        {
            if (s.Length == 0) return 0;
            int at = Meta.IndexOf(s);
            if (at >= 0) return (byte)(at + 1);
            if (Meta.Count >= 254 || s.Length > 255) return 0xff;
            Meta.Add(s);
            return (byte)Meta.Count;
        }

        private void U64(ulong v)
        {
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(b, v);
            Buffer.Write(b);
        }

        public ulong Data(ReadOnlySpan<byte> data)
        {
            if (data.Length == 0) return DataBit;
            ulong at = (ulong)Buffer.Length;
            U64((ulong)data.Length);
            Buffer.Write(data);
            return at | DataBit;
        }

        public ulong Keyed(ReadOnlySpan<byte> payload)
        {
            ulong at = (ulong)Buffer.Length;
            U64((ulong)(16 + payload.Length));
            Buffer.Write(MD5.HashData(payload));
            Buffer.Write(payload);
            return at | DataBit;
        }

        public ulong Group(IReadOnlyList<ulong> children)
        {
            if (children.Count == 0) return 0;
            ulong at = (ulong)Buffer.Length;
            U64((ulong)children.Count);
            foreach (ulong c in children) U64(c);
            return at;
        }

        public byte[] Finish(ulong root)
        {
            var bytes = Buffer.ToArray();
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(8), root);
            return bytes;
        }
    }

    private static ulong Scalar(Writer w, ReadOnlySpan<byte> payload) => w.Group([w.Keyed(payload)]);

    private static ulong Array(Writer w, ReadOnlySpan<byte> payload) => w.Group([w.Keyed(payload), DataBit]);

    private static ulong Strings(Writer w, IReadOnlyList<string> values)
    {
        var payload = new List<byte>();
        foreach (var s in values)
        {
            payload.AddRange(Encoding.UTF8.GetBytes(s));
            payload.Add(0);
        }
        var dims = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(dims, (ulong)values.Count);
        var data = w.Keyed([.. payload]);
        return w.Group([data, w.Data(dims)]);
    }

    private static ulong Compound(Writer w, IReadOnlyList<Property> properties)
    {
        var headers = new List<byte>();
        var children = new List<ulong>();
        foreach (var p in properties)
        {
            byte meta = w.Intern(p.Meta);
            int longest = Math.Max(Math.Max(Encoding.UTF8.GetByteCount(p.Name), meta == 0xff ? p.Meta.Length : 0), 1);
            uint hint = longest <= byte.MaxValue ? 0u : longest <= ushort.MaxValue ? 1u : 2u;
            uint info = (uint)p.Kind & 3 | (hint & 3) << 2;
            if (p.Kind != Kind.Compound)
            {
                info |= ((uint)p.Pod & 0xf) << 4;
                if (p.Homogenous) info |= 1u << 10;
                info |= 1u << 11;
                info |= (uint)p.Extent << 12;
            }
            info |= (uint)meta << 20;
            headers.AddRange(BitConverter.GetBytes(info));
            void Sized(uint v)
            {
                if (hint == 0) headers.Add((byte)v);
                else if (hint == 1) headers.AddRange(BitConverter.GetBytes((ushort)v));
                else headers.AddRange(BitConverter.GetBytes(v));
            }
            if (p.Kind != Kind.Compound) Sized(1);
            var name = Encoding.UTF8.GetBytes(p.Name);
            Sized((uint)name.Length);
            headers.AddRange(name);
            if (meta == 0xff)
            {
                var m = Encoding.UTF8.GetBytes(p.Meta);
                Sized((uint)m.Length);
                headers.AddRange(m);
            }
            children.Add(p.Group);
        }
        children.Add(w.Data([.. headers]));
        return w.Group(children);
    }

    private static ulong Object(Writer w, ulong properties, IReadOnlyList<Child> children)
    {
        var headers = new List<byte>();
        var refs = new List<ulong> { properties };
        foreach (var c in children)
        {
            var name = Encoding.UTF8.GetBytes(c.Name);
            headers.AddRange(BitConverter.GetBytes((uint)name.Length));
            headers.AddRange(name);
            byte meta = w.Intern(c.Meta);
            headers.Add(meta);
            if (meta == 0xff)
            {
                var m = Encoding.UTF8.GetBytes(c.Meta);
                headers.AddRange(BitConverter.GetBytes((uint)m.Length));
                headers.AddRange(m);
            }
            refs.Add(c.Group);
        }
        var digest = headers.ToArray();
        headers.AddRange(MD5.HashData(BitConverter.GetBytes(properties)));
        headers.AddRange(MD5.HashData(digest));
        refs.Add(w.Data([.. headers]));
        return w.Group(refs);
    }

    private static ulong Xform(Writer w, ulong? user)
    {
        var matrix = new byte[16 * 8];
        for (int i = 0; i < 4; i++) BinaryPrimitives.WriteDoubleLittleEndian(matrix.AsSpan(i * 5 * 8), 1.0);
        var props = new List<Property>
        {
            new(".inherits", Kind.Scalar, Pod.Bool, 1, "", true, Scalar(w, [1])),
            new(".ops", Kind.Scalar, Pod.Uint8, 1, "", true, Scalar(w, [0x30])),
            new(".vals", Kind.Scalar, Pod.Float64, 16, "", true, Scalar(w, matrix)),
        };
        if (user is { } u) props.Add(new(".userProperties", Kind.Compound, Pod.Bool, 0, "", false, u));
        var xform = Compound(w, props);
        return Compound(w, [new(".xform", Kind.Compound, Pod.Bool, 0, "schema=AbcGeom_Xform_v3", false, xform), new("visible", Kind.Scalar, Pod.Int8, 1, "", true, Scalar(w, [1]))]);
    }

    private static byte[] Bytes<T>(ReadOnlySpan<T> values) where T : unmanaged => System.Runtime.InteropServices.MemoryMarshal.AsBytes(values).ToArray();

    private static string Clean(string raw, string fallback)
    {
        var s = new string([.. raw.Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_')]);
        return s.Length == 0 ? fallback : char.IsAsciiDigit(s[0]) ? "_" + s : s;
    }

    public static Vector3 Space(Vector3 rage, HairAlembicSpace space)
    {
        var yUp = new Vector3(rage.X, rage.Z, -rage.Y) * Centimetres;
        return space == HairAlembicSpace.Unreal ? new Vector3(yUp.X, yUp.Z, yUp.Y) : yUp;
    }

    private static (ulong Object, Vector3 Min, Vector3 Max) Curves(Writer w, HairStrandSet set, int groupId, string groupName, HairAlembicSpace space)
    {
        int k = set.K, n = set.Positions.Length, strands = set.Strands;
        var points = set.Positions.Select(p => Space(p, space)).ToArray();
        var min = points.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = points.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        double[] bounds = [min.X, min.Y, min.Z, max.X, max.Y, max.Z];
        var widths = Enumerable.Range(0, n).Select(i => MathF.Max(set.Width.Length == n ? set.Width[i] : 0.0001f, 1e-5f) * Centimetres).ToArray();
        var arb = new List<Property>
        {
            new("groom_width", Kind.Array, Pod.Float32, 1, "arrayExtent=1;geoScope=vtx;isGeomParam=true;podExtent=1;podName=float32_t", true, Array(w, Bytes<float>(widths))),
        };
        if (set.RootUv.Length == n)
        {
            var uv = Enumerable.Range(0, strands).SelectMany(s => new[] { set.RootUv[s * k].X, 1 - set.RootUv[s * k].Y }).ToArray();
            arb.Add(new("groom_root_uv", Kind.Array, Pod.Float32, 2, "arrayExtent=1;geoScope=uni;interpretation=vector;isGeomParam=true;podExtent=2;podName=float32_t", false, Array(w, Bytes<float>(uv))));
        }
        arb.Add(new("groom_group_id", Kind.Array, Pod.Int32, 1, "arrayExtent=1;geoScope=con;isGeomParam=true;podExtent=1;podName=int32_t", true, Array(w, BitConverter.GetBytes(groupId))));
        arb.Add(new("groom_group_name", Kind.Array, Pod.String, 1, "arrayExtent=1;geoScope=con;isGeomParam=true;podExtent=1;podName=string", false, Strings(w, [groupName])));
        if (set.Guides) arb.Add(new("groom_guide", Kind.Array, Pod.Int32, 1, "arrayExtent=1;geoScope=con;isGeomParam=true;podExtent=1;podName=int32_t", true, Array(w, BitConverter.GetBytes(1))));
        arb.Add(new("groom_id", Kind.Array, Pod.Int32, 1, "arrayExtent=1;geoScope=uni;isGeomParam=true;podExtent=1;podName=int32_t", true, Array(w, Bytes<int>(Enumerable.Range(0, strands).ToArray()))));
        if (set.Clump.Length == n && set.Clump.Any(c => c > 0))
            arb.Add(new("groom_clumpid", Kind.Array, Pod.Int32, 1, "arrayExtent=1;geoScope=uni;isGeomParam=true;podExtent=1;podName=int32_t", true,
                Array(w, Bytes<int>(Enumerable.Range(0, strands).Select(s => (int)MathF.Round(set.Clump[s * k])).ToArray()))));
        if (set.Colour.Length == n)
            arb.Add(new("groom_color", Kind.Array, Pod.Float32, 3, "arrayExtent=1;geoScope=vtx;interpretation=rgb;isGeomParam=true;podExtent=3;podName=float32_t", false,
                Array(w, Bytes<float>(set.Colour.SelectMany(c => new[] { Math.Clamp(c.X, 0f, 1f), Math.Clamp(c.Y, 0f, 1f), Math.Clamp(c.Z, 0f, 1f) }).ToArray()))));
        var arbGroup = Compound(w, arb);
        var geom = Compound(w,
        [
            new(".selfBnds", Kind.Scalar, Pod.Float64, 6, "interpretation=box", true, Scalar(w, Bytes<double>(bounds))),
            new("P", Kind.Array, Pod.Float32, 3, "geoScope=vtx;interpretation=point", false, Array(w, Bytes<float>(points.SelectMany(p => new[] { p.X, p.Y, p.Z }).ToArray()))),
            new("nVertices", Kind.Array, Pod.Int32, 1, "", true, Array(w, Bytes<int>(Enumerable.Repeat(k, strands).ToArray()))),
            new("curveBasisAndType", Kind.Scalar, Pod.Uint8, 4, "", true, Scalar(w, [1, 0, 0, 0])),
            new("width", Kind.Array, Pod.Float32, 1, "arrayExtent=1;geoScope=vtx;isGeomParam=true;podExtent=1;podName=float32_t", true, Array(w, Bytes<float>(widths))),
            new(".arbGeomParams", Kind.Compound, Pod.Bool, 0, "", false, arbGroup),
        ]);
        var props = Compound(w, [new(".geom", Kind.Compound, Pod.Bool, 0, "schema=AbcGeom_Curve_v2;schemaBaseType=AbcGeom_GeomBase_v1", false, geom)]);
        return (Object(w, props, []), min, max);
    }

    public static byte[] Build(string name, IReadOnlyList<HairStrandSet> sets, HairAlembicSpace space = HairAlembicSpace.Unreal)
    {
        var valid = sets.Where(s => s.K >= 2 && s.Positions.Length > 0 && s.Positions.Length % s.K == 0).ToList();
        var w = new Writer();
        var version = w.Data(BitConverter.GetBytes(0));
        var library = w.Data(BitConverter.GetBytes(10803));
        var groups = new Dictionary<string, int>();
        var used = new Dictionary<string, int>();
        var pieces = new List<Child>();
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        foreach (var set in valid)
        {
            string groupName = set.Guides && set.Name.EndsWith("_guides", StringComparison.Ordinal) ? set.Name[..^7] : set.Name;
            if (!groups.TryGetValue(groupName, out int id)) groups[groupName] = id = groups.Count;
            string baseName = Clean(set.Name, set.Guides ? "guides" : "strands");
            int count = used.GetValueOrDefault(baseName);
            used[baseName] = count + 1;
            string xformName = count == 0 ? baseName : $"{baseName}_{count}";
            var (curves, min, max) = Curves(w, set, id, groupName, space);
            low = Vector3.Min(low, min);
            high = Vector3.Max(high, max);
            var xform = Object(w, Xform(w, null), [new Child(xformName + "Shape", CurveMeta, curves)]);
            pieces.Add(new Child(xformName, XformMeta, xform));
        }
        if (low.X > high.X) low = high = Vector3.Zero;
        var user = Compound(w,
        [
            new("groom_version_major", Kind.Scalar, Pod.Int32, 1, "", true, Scalar(w, BitConverter.GetBytes(1))),
            new("groom_version_minor", Kind.Scalar, Pod.Int32, 1, "", true, Scalar(w, BitConverter.GetBytes(5))),
        ]);
        var groom = Object(w, Xform(w, user), pieces);
        double[] all = [low.X, low.Y, low.Z, high.X, high.Y, high.Z];
        var childBounds = Compound(w, [new(".childBnds", Kind.Scalar, Pod.Float64, 6, "interpretation=box", true, Scalar(w, Bytes<double>(all)))]);
        var top = Object(w, childBounds, [new Child(Clean(name, "Groom"), XformMeta, groom)]);
        var archiveMeta = w.Data(Encoding.UTF8.GetBytes($"_ai_AlembicVersion=Alembic 1.8.3;_ai_Application=RageForge;_ai_Description=Groom curves ({(space == HairAlembicSpace.Unreal ? "cm Z-up" : "cm Y-up")})"));
        var sampling = new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(sampling, 1);
        BinaryPrimitives.WriteDoubleLittleEndian(sampling.AsSpan(4), 1.0);
        BinaryPrimitives.WriteUInt32LittleEndian(sampling.AsSpan(12), 1);
        var samplings = w.Data(sampling);
        var table = new List<byte>();
        foreach (var m in w.Meta)
        {
            var b = Encoding.UTF8.GetBytes(m);
            table.Add((byte)b.Length);
            table.AddRange(b);
        }
        var indexed = w.Data([.. table]);
        return w.Finish(w.Group([version, library, top, archiveMeta, samplings, indexed]));
    }
}
