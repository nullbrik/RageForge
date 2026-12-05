/* RAGEFORGE - Scaleform Movie */

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace RageForge.Gta6.Ui;

public sealed record AbcClass(string Name, string Package, string ShortName, string? SuperClass, bool IsInterface, IReadOnlyList<string> Interfaces);

public readonly record struct MovieSymbol(ushort Id, string Name);

public readonly record struct MovieTag(ushort Code, int Offset, int Length);

public sealed class ScaleformMovie
{
    private const int MaxCapacity = 4096;
    public const ushort TagEnd = 0;
    public const ushort TagExportAssets = 56;
    public const ushort TagDoAbcRaw = 72;
    public const ushort TagDefineFont3 = 75;
    public const ushort TagSymbolClass = 76;
    public const ushort TagDoAbc = 82;

    public required string Magic { get; init; }
    public required byte Version { get; init; }
    public required float Width { get; init; }
    public required float Height { get; init; }
    public required float FrameRate { get; init; }
    public required ushort FrameCount { get; init; }
    public required byte[] Body { get; init; }
    public required IReadOnlyList<MovieTag> Tags { get; init; }
    public required IReadOnlyList<AbcClass> Classes { get; init; }
    public required IReadOnlyList<MovieSymbol> Symbols { get; init; }
    public required IReadOnlyList<MovieSymbol> Exports { get; init; }
    public string? Error { get; init; }

    public string? RootClass => Symbols.FirstOrDefault(s => s.Id == 0).Name;

    public IEnumerable<string> Packages => Classes.Select(c => c.Package).Where(p => p.Length > 0).Distinct().Order(StringComparer.Ordinal);

    public ReadOnlySpan<byte> Tag(MovieTag t) => Body.AsSpan(t.Offset, t.Length);

    public static bool Is(ReadOnlySpan<byte> d) => d.Length >= 8 && (d.StartsWith("GFX"u8) || d.StartsWith("CFX"u8) || d.StartsWith("FWS"u8) || d.StartsWith("CWS"u8));

    public static ScaleformMovie? Parse(byte[] movie)
    {
        if (!Is(movie)) return null;
        byte[] body;
        if (movie[0] is (byte)'C')
        {
            try
            {
                using var z = new ZLibStream(new MemoryStream(movie, 8, movie.Length - 8), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                z.CopyTo(ms);
                body = ms.ToArray();
            }
            catch (InvalidDataException) { return null; }
        }
        else body = movie[8..];

        int xmin, xmax, ymin, ymax, p;
        try
        {
            var bits = new BitCursor(body, 0);
            int n = (int)bits.Unsigned(5);
            (xmin, xmax, ymin, ymax) = (bits.Signed(n), bits.Signed(n), bits.Signed(n), bits.Signed(n));
            p = bits.ByteLength;
        }
        catch (InvalidDataException) { return null; }
        if (p + 4 > body.Length) return null;
        float rate = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(p)) / 256f;
        ushort frames = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(p + 2));
        p += 4;

        var tags = new List<MovieTag>();
        var classes = new List<AbcClass>();
        var symbols = new List<MovieSymbol>();
        var exports = new List<MovieSymbol>();
        string? error = null;
        while (p + 2 <= body.Length)
        {
            ushort header = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(p));
            p += 2;
            ushort code = (ushort)(header >> 6);
            long length = header & 0x3f;
            if (length == 0x3f)
            {
                if (p + 4 > body.Length) { error = "truncated tag header"; break; }
                length = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(p));
                p += 4;
            }
            if (p + length > body.Length) { error = $"truncated tag {code}"; break; }
            if (code == TagEnd) break;
            var tag = new MovieTag(code, p, (int)length);
            tags.Add(tag);
            var span = body.AsSpan(p, (int)length);
            p += (int)length;
            try
            {
                switch (code)
                {
                    case TagSymbolClass: symbols.AddRange(SymbolTable(span)); break;
                    case TagExportAssets: exports.AddRange(SymbolTable(span)); break;
                    case TagDoAbc:
                        {
                            int nul = span.Length > 4 ? span[4..].IndexOf((byte)0) : -1;
                            if (nul < 0) throw new InvalidDataException("unterminated DoABC name");
                            classes.AddRange(AbcClasses(span[(4 + nul + 1)..]));
                            break;
                        }
                    case TagDoAbcRaw: classes.AddRange(AbcClasses(span)); break;
                }
            }
            catch (InvalidDataException ex) { error ??= $"tag {code}: {ex.Message}"; }
        }
        return new ScaleformMovie
        {
            Magic = Encoding.ASCII.GetString(movie, 0, 3),
            Version = movie[3],
            Width = (xmax - xmin) / 20f,
            Height = (ymax - ymin) / 20f,
            FrameRate = rate,
            FrameCount = frames,
            Body = body,
            Tags = tags,
            Classes = classes,
            Symbols = symbols,
            Exports = exports,
            Error = error,
        };
    }

    private static List<MovieSymbol> SymbolTable(ReadOnlySpan<byte> t)
    {
        if (t.Length < 2) throw new InvalidDataException("truncated symbol table");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(t);
        int p = 2;
        var list = new List<MovieSymbol>(count);
        for (int i = 0; i < count; i++)
        {
            if (p + 2 > t.Length) throw new InvalidDataException("truncated symbol entry");
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(t[p..]);
            p += 2;
            int nul = t[p..].IndexOf((byte)0);
            if (nul < 0) throw new InvalidDataException("unterminated symbol name");
            list.Add(new MovieSymbol(id, Encoding.UTF8.GetString(t.Slice(p, nul))));
            p += nul + 1;
        }
        return list;
    }

    private static string Qualify(string package, string name) => package.Length == 0 ? name : name.Length == 0 ? package : $"{package}.{name}";

    public static List<AbcClass> AbcClasses(ReadOnlySpan<byte> abc)
    {
        var r = new AbcCursor(abc);
        r.U16();
        r.U16();
        for (int i = 1, n = r.U30(); i < n; i++) r.U30();
        for (int i = 1, n = r.U30(); i < n; i++) r.U30();
        int doubles = r.U30();
        if (doubles > 1) r.Skip((doubles - 1) * 8);

        int stringCount = r.U30();
        var strings = new List<string>(Math.Clamp(stringCount, 1, MaxCapacity)) { "" };
        for (int i = 1; i < stringCount; i++) strings.Add(r.String());
        string S(int i) => i >= 0 && i < strings.Count ? strings[i] : "";

        int nsCount = r.U30();
        var namespaces = new List<string>(Math.Clamp(nsCount, 1, MaxCapacity)) { "" };
        for (int i = 1; i < nsCount; i++)
        {
            r.U8();
            namespaces.Add(S(r.U30()));
        }
        string Ns(int i) => i >= 0 && i < namespaces.Count ? namespaces[i] : "";

        for (int i = 1, n = r.U30(); i < n; i++)
            for (int k = 0, m = r.U30(); k < m; k++) r.U30();

        int mnCount = r.U30();
        var names = new List<(string Package, string Name)>(Math.Clamp(mnCount, 1, MaxCapacity)) { ("", "") };
        for (int i = 1; i < mnCount; i++)
        {
            byte kind = r.U8();
            switch (kind)
            {
                case 0x07 or 0x0d:
                    {
                        int ns = r.U30();
                        names.Add((Ns(ns), S(r.U30())));
                        break;
                    }
                case 0x0f or 0x10: names.Add(("", S(r.U30()))); break;
                case 0x11 or 0x12: names.Add(("", "")); break;
                case 0x09 or 0x0e:
                    {
                        int nm = r.U30();
                        r.U30();
                        names.Add(("", S(nm)));
                        break;
                    }
                case 0x1b or 0x1c: r.U30(); names.Add(("", "")); break;
                case 0x1d:
                    {
                        int q = r.U30();
                        for (int k = 0, m = r.U30(); k < m; k++) r.U30();
                        names.Add(q < names.Count ? names[q] : ("", ""));
                        break;
                    }
                default: throw new InvalidDataException($"unknown multiname kind 0x{kind:x}");
            }
        }
        (string Package, string Name) N(int i) => i >= 0 && i < names.Count ? names[i] : ("", "");

        for (int i = 0, n = r.U30(); i < n; i++)
        {
            int parameters = r.U30();
            r.U30();
            for (int k = 0; k < parameters; k++) r.U30();
            r.U30();
            byte flags = r.U8();
            if ((flags & 0x08) != 0)
                for (int k = 0, m = r.U30(); k < m; k++) { r.U30(); r.U8(); }
            if ((flags & 0x80) != 0)
                for (int k = 0; k < parameters; k++) r.U30();
        }
        for (int i = 0, n = r.U30(); i < n; i++)
        {
            r.U30();
            for (int k = 0, m = r.U30(); k < m; k++) { r.U30(); r.U30(); }
        }

        int classCount = r.U30();
        var classes = new List<AbcClass>(Math.Clamp(classCount, 0, MaxCapacity));
        for (int i = 0; i < classCount; i++)
        {
            int nameIndex = r.U30();
            int superIndex = r.U30();
            byte flags = r.U8();
            if ((flags & 0x08) != 0) r.U30();
            var interfaces = new List<string>();
            for (int k = 0, m = r.U30(); k < m; k++)
            {
                var (ip, iname) = N(r.U30());
                var full = Qualify(ip, iname);
                if (full.Length > 0) interfaces.Add(full);
            }
            r.U30();
            for (int k = 0, m = r.U30(); k < m; k++)
            {
                r.U30();
                byte kindByte = r.U8();
                int kind = kindByte & 0x0f;
                if (kind is 0 or 6)
                {
                    r.U30();
                    r.U30();
                    if (r.U30() != 0) r.U8();
                }
                else if (kind is >= 1 and <= 5) { r.U30(); r.U30(); }
                else throw new InvalidDataException($"unknown trait kind {kind}");
                if ((kindByte & 0x40) != 0)
                    for (int q = 0, mc = r.U30(); q < mc; q++) r.U30();
            }
            var (package, shortName) = N(nameIndex);
            string? super = superIndex != 0 ? Qualify(N(superIndex).Package, N(superIndex).Name) : null;
            classes.Add(new AbcClass(Qualify(package, shortName), package, shortName, string.IsNullOrEmpty(super) ? null : super, (flags & 0x04) != 0, interfaces));
        }
        return classes;
    }

    public JsonObject Summary(bool details = false)
    {
        var node = new JsonObject
        {
            ["magic"] = Magic,
            ["version"] = Version,
            ["width"] = Width,
            ["height"] = Height,
            ["frame_rate"] = FrameRate,
            ["frame_count"] = FrameCount,
            ["root_class"] = RootClass,
            ["tags"] = Tags.Count,
            ["classes"] = Classes.Count,
            ["symbols"] = Symbols.Count,
            ["exports"] = Exports.Count,
            ["fonts"] = Tags.Count(t => t.Code == TagDefineFont3),
            ["packages"] = new JsonArray([.. Packages.Select(p => (JsonNode)p)]),
        };
        if (Error is not null) node["error"] = Error;
        if (details)
        {
            node["class_list"] = new JsonArray([.. Classes.Select(c =>
            {
                var o = new JsonObject { ["name"] = c.Name };
                if (c.SuperClass is not null) o["super"] = c.SuperClass;
                if (c.IsInterface) o["interface"] = true;
                if (c.Interfaces.Count > 0) o["implements"] = new JsonArray([.. c.Interfaces.Select(x => (JsonNode)x)]);
                return (JsonNode)o;
            })]);
            node["symbol_list"] = new JsonArray([.. Symbols.Select(s => (JsonNode)new JsonObject { ["id"] = s.Id, ["name"] = s.Name })]);
            node["export_list"] = new JsonArray([.. Exports.Select(s => (JsonNode)new JsonObject { ["id"] = s.Id, ["name"] = s.Name })]);
        }
        return node;
    }

    private ref struct AbcCursor(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _pos;

        public byte U8()
        {
            if (_pos >= _data.Length) throw new InvalidDataException($"truncated ABC at 0x{_pos:x}");
            return _data[_pos++];
        }

        public ushort U16()
        {
            if (_pos + 2 > _data.Length) throw new InvalidDataException($"truncated ABC at 0x{_pos:x}");
            ushort v = BinaryPrimitives.ReadUInt16LittleEndian(_data[_pos..]);
            _pos += 2;
            return v;
        }

        public void Skip(int n)
        {
            if (n < 0 || _pos + (long)n > _data.Length) throw new InvalidDataException($"truncated ABC at 0x{_pos:x}");
            _pos += n;
        }

        public int U30()
        {
            uint v = 0;
            for (int shift = 0; shift < 35; shift += 7)
            {
                byte b = U8();
                v |= (uint)(b & 0x7f) << shift;
                if ((b & 0x80) == 0) break;
            }
            return (int)(v & 0x3fff_ffff);
        }

        public string String()
        {
            int n = U30();
            if (_pos + (long)n > _data.Length) throw new InvalidDataException($"truncated ABC string at 0x{_pos:x}");
            var s = Encoding.UTF8.GetString(_data.Slice(_pos, n));
            _pos += n;
            return s;
        }
    }
}

public ref struct BitCursor(ReadOnlySpan<byte> data, int byteOffset)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private long _bit = (long)byteOffset * 8;

    public int ByteLength => (int)((_bit + 7) / 8);

    public uint Unsigned(int n)
    {
        uint v = 0;
        for (int i = 0; i < n; i++)
        {
            long index = _bit >> 3;
            if (index >= _data.Length) throw new InvalidDataException("bit field runs past the data");
            v = (v << 1) | (uint)((_data[(int)index] >> (7 - (int)(_bit & 7))) & 1);
            _bit++;
        }
        return v;
    }

    public int Signed(int n)
    {
        if (n == 0) return 0;
        long v = Unsigned(n);
        return (int)((v & (1L << (n - 1))) != 0 ? v - (1L << n) : v);
    }
}
