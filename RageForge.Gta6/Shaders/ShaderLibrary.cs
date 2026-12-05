/* RAGEFORGE - Shader Databases */

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace RageForge.Gta6.Shaders;

public readonly record struct ShaderVariable(byte Kind, byte Dimension, ushort Index, uint A, uint B, uint C, uint Name, uint Alias)
{
    public byte Flags => (byte)(A >> 8);
    public bool IsConstantBuffer => (Kind & 0x7f) == 0x30;
    public byte? MaterialTextureSlot => (Flags & 0x80) != 0 && (Kind & 0x3f) == 0x02 ? (byte)Index : null;
    public uint Space => (Flags & 0x80) != 0 ? 2u : (Flags & 0x40) != 0 ? 1u : 0u;
    public uint Register => Index + ((Kind & 0x80) != 0 ? 256u : 0u);

    public string ResourceKind => Kind switch
    {
        0x02 or 0x82 => "texture",
        0x42 or 0xc2 => "texture_array",
        0x1c => "rw_texture",
        0x23 => "sampler",
        0x30 or 0xb0 => "cbuffer",
        _ => $"kind_{Kind:x2}",
    };

    public string MemberType => Kind switch
    {
        0x01 => "int",
        0x02 => "int2",
        0x03 => "int3",
        0x04 => "int4",
        0x09 => "float",
        0x0a => "float2",
        0x0b => "float3",
        0x0c => "float4",
        0x0e => "float4x4",
        _ => $"type_{Kind:x2}",
    };
}

public sealed record VariableTable(IReadOnlyList<ShaderVariable> Resources, IReadOnlyList<ShaderVariable> Members, IReadOnlyList<(uint Name, uint Value)> Entries)
{
    public IEnumerable<ShaderVariable> MembersOf(int resource)
    {
        var r = Resources[resource];
        int count = (int)(r.A & 0xff);
        int distance = (int)(r.A >> 16);
        if (count == 0 || distance % 24 != 0) yield break;
        int first = resource + distance / 24 - Resources.Count;
        for (int i = 0; i < count && first + i >= 0 && first + i < Members.Count; i++)
            yield return Members[first + i];
    }
}

public sealed record ShaderProgram(int Section, string Name, byte Kind, ulong Id, uint Mask, int DataOffset, int DataSize, VariableTable Table);

public sealed record ShaderPass(string Name, int?[] Programs, byte[] Flags);

public sealed record ShaderTechnique(string Name, IReadOnlyList<ShaderPass> Passes);

public sealed record ShaderEffect(string Name, int Database, uint LoadedSize, int[][] Programs, VariableTable? Table, IReadOnlyList<ShaderTechnique> Techniques);

public sealed record ShaderDatabaseInfo(int Offset, ulong Id, (int Start, int Count)[] Sections, int FirstEffect, int Effects, int EffectsStated);

public sealed class ShaderLibrary
{
    public const int StateSize = 140;
    public const uint Shared = 0x8000_0000;
    public static readonly string[] SectionNames = ["vertex", "pixel", "geometry", "section3", "section4", "compute"];

    private readonly byte[] _file;

    public IReadOnlyList<ShaderDatabaseInfo> Databases { get; }
    public IReadOnlyList<ShaderProgram> Programs { get; }
    public IReadOnlyList<ShaderEffect> Effects { get; }

    private ShaderLibrary(byte[] file, List<ShaderDatabaseInfo> databases, List<ShaderProgram> programs, List<ShaderEffect> effects)
    {
        _file = file;
        Databases = databases;
        Programs = programs;
        Effects = effects;
    }

    public ShaderProgram? Program(ShaderEffect e, int section, int number)
    {
        var (start, count) = Databases[e.Database].Sections[section];
        return number >= 0 && number < count ? Programs[start + number] : null;
    }

    public byte[]? Compiled(ShaderProgram p)
    {
        if (p.DataOffset < 0 || p.DataOffset + (long)p.DataSize > _file.Length) return null;
        try
        {
            using var ms = new MemoryStream(_file, p.DataOffset, p.DataSize);
            using var ds = new DeflateStream(ms, CompressionMode.Decompress);
            using var o = new MemoryStream();
            ds.CopyTo(o);
            return o.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public static byte[]? ContainerDigest(ReadOnlySpan<byte> d)
    {
        if (d.Length < 32 || !d[..4].SequenceEqual("DXBC"u8)) return null;
        int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(d[28..]);
        for (int i = 0; i < n && 32 + 4 * i + 4 <= d.Length; i++)
        {
            int at = (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(32 + 4 * i)..]);
            if (at >= 0 && at + 28 <= d.Length && d.Slice(at, 4).SequenceEqual("HASH"u8)) return d.Slice(at + 12, 16).ToArray();
        }
        return null;
    }

    public byte[]? Digest(ShaderProgram p) => Compiled(p) is { } d ? ContainerDigest(d) : null;

    private static uint U32(byte[] b, int p) => p >= 0 && p + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p)) : throw new InvalidDataException();

    private static ushort U16(byte[] b, int p) => p >= 0 && p + 2 <= b.Length ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(p)) : throw new InvalidDataException();

    public static (VariableTable Table, int End)? TableAt(byte[] b, int p)
    {
        try
        {
            int size = (int)U32(b, p);
            int resources = U16(b, p + 4), members = U16(b, p + 6), entries = U16(b, p + 8), size2 = U16(b, p + 10);
            int records = 12 + 24 * (resources + members);
            if (size2 != (size & 0xffff) || size < records - 4 + 8 * entries || p + 4L + size > b.Length) return null;
            ShaderVariable Var(int i)
            {
                int q = p + 12 + 24 * i;
                uint t = U32(b, q);
                return new ShaderVariable((byte)t, (byte)(t >> 8), (ushort)(t >> 16), U32(b, q + 4), U32(b, q + 8), U32(b, q + 12), U32(b, q + 16), U32(b, q + 20));
            }
            var res = Enumerable.Range(0, resources).Select(Var).ToArray();
            var mem = Enumerable.Range(resources, members).Select(Var).ToArray();
            var ent = Enumerable.Range(0, entries).Select(i => (U32(b, p + records + 8 * i), U32(b, p + records + 8 * i + 4))).ToArray();
            return (new VariableTable(res, mem, ent), p + 4 + size);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static (string Name, int Next)? NameAt(byte[] b, int p)
    {
        if (p < 0 || p >= b.Length) return null;
        int n = b[p];
        if (n < 2 || p + n >= b.Length || b[p + n] != 0) return null;
        var s = b.AsSpan(p + 1, n - 1);
        foreach (byte c in s)
            if (!(char.IsAsciiLetterOrDigit((char)c) || c is (byte)'_' or (byte)':' or (byte)'.')) return null;
        return (Encoding.ASCII.GetString(s), p + n + 1);
    }

    public static (ShaderProgram Program, int Next)? ProgramAt(byte[] b, int p, int section)
    {
        if (NameAt(b, p) is not var (name, q)) return null;
        try
        {
            byte kind = b[q];
            int size = (int)U32(b, q + 1);
            if (U32(b, q + 5) != 0x000ddce7 || (int)U32(b, q + 9) != size || size < 12) return null;
            int data = q + 17;
            if ((long)data + size > b.Length) return null;
            int end = data + size;
            ulong id = BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(end - 12));
            uint mask = U32(b, end - 4);
            if (TableAt(b, end + StateSize) is not var (table, next)) return null;
            return (new ShaderProgram(section, name, kind, id, mask, data, size - 12, table), next);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private ref struct Cursor(byte[] b, int p)
    {
        public readonly byte[] B = b;
        public int P = p;

        public uint U32()
        {
            uint v = ShaderLibrary.U32(B, P);
            P += 4;
            return v;
        }

        public ReadOnlySpan<byte> Take(long n)
        {
            if (n < 0 || P + n > B.Length) throw new InvalidDataException();
            var s = B.AsSpan(P, (int)n);
            P += (int)n;
            return s;
        }

        public ReadOnlySpan<byte> Items(int size) => Take((long)U32() * size);

        public ReadOnlySpan<byte> Sized() => Take(U32());
    }

    public static (ShaderEffect Effect, int Next)? EffectAt(byte[] b, int p, int[] counts, int database)
    {
        if (NameAt(b, p) is not var (name, q) || name.Contains(':')) return null;
        try
        {
            var c = new Cursor(b, q);
            uint loaded = c.U32();
            var lists = new int[6][];
            for (int k = 0; k < 6; k++)
            {
                int n = (int)c.U32();
                if ((uint)n > (uint)counts[k]) return null;
                lists[k] = new int[n];
                for (int i = 0; i < n; i++)
                {
                    lists[k][i] = (int)c.U32();
                    if (lists[k][i] >= counts[k]) return null;
                }
            }
            c.Take(0x50);
            c.Items(16);
            c.Items(24);
            c.Items(0x44);
            c.Items(0x24);
            var techniqueWords = Words(c.Items(4));
            var passes = c.Items(24).ToArray();
            c.Items(4);
            uint first = c.U32();
            if (first != Shared) c.Take(first);
            int at = c.P;
            c.Sized();
            var table = TableAt(b, at) is var (t, tEnd) && tEnd == c.P && (t.Resources.Count > 0 || t.Members.Count > 0) ? t : null;
            c.Sized();
            int blocks = (int)(c.U32() & 0xff_ffff);
            for (int i = 0; i < blocks; i++)
            {
                uint size = c.U32();
                if (size == Shared) c.U32();
                else c.Take(size);
            }
            var names = c.Sized().ToArray();
            string? NameOf(int o)
            {
                if (o < 0 || o >= names.Length) return null;
                int end = Array.IndexOf(names, (byte)0, o);
                return end < 0 ? null : Encoding.ASCII.GetString(names, o, end - o);
            }
            var techniques = new List<ShaderTechnique>();
            int pass = 0;
            foreach (uint w in techniqueWords)
            {
                var list = new List<ShaderPass>();
                for (int k = 0; k < (int)(w >> 24); k++, pass++)
                {
                    if (24 * pass + 24 > passes.Length) return null;
                    var x = passes.AsSpan(24 * pass, 24);
                    if (NameOf(BinaryPrimitives.ReadUInt16LittleEndian(x[14..])) is not { } passName) return null;
                    var programs = new int?[6];
                    for (int j = 0; j < 6; j++) programs[j] = x[j] == 0 ? null : x[j] - 1;
                    list.Add(new ShaderPass(passName, programs, x[6..14].ToArray()));
                }
                if (NameOf((int)(w & 0x7fff)) is not { } techniqueName) return null;
                techniques.Add(new ShaderTechnique(techniqueName, list));
            }
            return (new ShaderEffect(name, database, loaded, lists, table, techniques), c.P);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static uint[] Words(ReadOnlySpan<byte> s)
    {
        var w = new uint[s.Length / 4];
        for (int i = 0; i < w.Length; i++) w[i] = BinaryPrimitives.ReadUInt32LittleEndian(s[(4 * i)..]);
        return w;
    }

    public static ShaderLibrary Read(byte[] b)
    {
        var databases = new List<ShaderDatabaseInfo>();
        var programs = new List<ShaderProgram>();
        var effects = new List<ShaderEffect>();
        int p = 0;
        while (true)
        {
            int at = b.AsSpan(p).IndexOf("SGD5"u8);
            if (at < 0) break;
            at += p;
            p = DatabaseAt(b, at, databases, programs, effects) is { } end ? Math.Max(end, at + 4) : at + 4;
        }
        if (databases.Count == 0) throw new InvalidDataException("No shader database found.");
        return new ShaderLibrary(b, databases, programs, effects);
    }

    private static int? DatabaseAt(byte[] b, int offset, List<ShaderDatabaseInfo> databases, List<ShaderProgram> programs, List<ShaderEffect> effects)
    {
        try
        {
            var c = new Cursor(b, offset + 4);
            ulong id = BinaryPrimitives.ReadUInt64LittleEndian(c.Take(8));
            uint shared = c.U32();
            for (uint i = 0; i < shared; i++) c.Sized();
            c.Sized();
            int p = c.P;
            if (U32(b, p) > 0 && ProgramAt(b, p + 4, 0) is null) return null;
            var sections = new (int, int)[6];
            var parsed = new List<ShaderProgram>();
            for (int s = 0; s < 6; s++)
            {
                int n = (int)U32(b, p);
                p += 4;
                sections[s] = (programs.Count + parsed.Count, n);
                for (int i = 0; i < n; i++)
                {
                    if (ProgramAt(b, p, s) is not var (program, next)) throw new InvalidDataException($"Shader database at 0x{offset:x}: section {s} program {i} at 0x{p:x} does not parse.");
                    parsed.Add(program);
                    p = next;
                }
            }
            programs.AddRange(parsed);
            var counts = sections.Select(s => s.Item2).ToArray();
            int stated = (int)U32(b, p);
            p += 4;
            int firstEffect = effects.Count;
            for (int i = 0; i < stated; i++)
            {
                if (EffectAt(b, p, counts, databases.Count) is not var (effect, next)) break;
                effects.Add(effect);
                p = next;
            }
            databases.Add(new ShaderDatabaseInfo(offset, id, sections, firstEffect, effects.Count - firstEffect, stated));
            return p;
        }
        catch (InvalidDataException ex) when (!ex.Message.StartsWith("Shader database", StringComparison.Ordinal))
        {
            return null;
        }
    }
}
