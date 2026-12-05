/* RAGEFORGE - RBF0 Binary XML */

using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace RageForge.Gta6.Text;

public sealed record RbfStats(ushort Version, string Root, int Names, int Elements, int ValueElements, int Attributes, int Texts, int HexTexts, int MaxDepth);

public sealed class RbfException(string reason, int offset, string detail = "") : Exception($"{reason} at 0x{offset:x}{(detail.Length > 0 ? ": " + detail : "")}")
{
    public string Reason { get; } = reason;
    public int Offset { get; } = offset;
}

public sealed class RbfElement(string name)
{
    public string Name { get; } = name;
    public List<(string Name, object Value)> Attributes { get; } = [];
    public List<RbfElement> Children { get; } = [];
    public object? Value { get; set; }
    public byte[]? Text { get; set; }

    public object? Attribute(string name)
    {
        foreach (var (n, v) in Attributes)
            if (n == name) return v;
        return null;
    }

    public RbfElement? Child(string name) => Children.FirstOrDefault(c => c.Name == name);

    public IEnumerable<RbfElement> ChildrenNamed(string name) => Children.Where(c => c.Name == name);

    public string? TextString => Text is null ? null : Encoding.UTF8.GetString(Text).TrimEnd('\0');

    public object? Field(string name) => Attribute(name) ?? Child(name)?.Value;

    public double? Number(string name) => Field(name) switch
    {
        double d => d,
        long l => l,
        bool b => b ? 1 : 0,
        _ => null,
    };
}

public static class RbfDocument
{
    private const ushort Close = 0xffff;
    private const ushort TextToken = 0xfffd;
    private const ushort VersionToken = 0xfffb;

    public static bool Is(ReadOnlySpan<byte> data) => data.StartsWith("RBF0"u8);

    public static RbfElement Parse(ReadOnlySpan<byte> data)
    {
        if (!Is(data)) throw new RbfException("not RBF0", 0);
        var r = new Reader(data);
        var stack = new List<RbfElement>();
        RbfElement? root = null;
        while (r.Pos < data.Length)
        {
            ushort t = r.U16();
            if (t == Close)
            {
                if (stack.Count == 0) throw new RbfException("close without open element", r.Pos - 2);
                stack.RemoveAt(stack.Count - 1);
            }
            else if (t == TextToken)
            {
                int n = (int)r.U32();
                var bytes = r.Take(n);
                if (stack.Count == 0) throw new RbfException("text outside the root", r.Pos - n - 6);
                stack[^1].Text = bytes.ToArray();
            }
            else if (t == VersionToken)
            {
                if (r.Pos != 6) throw new RbfException("version token not at the start", r.Pos - 2);
                r.Wide = r.U16() >= 1;
            }
            else if (t >= 0xfff0)
            {
                throw new RbfException("unknown token", r.Pos - 2, t.ToString("x4"));
            }
            else
            {
                int type = t >> 12;
                var e = new RbfElement(r.Name(t & 0xfff));
                if (stack.Count == 0)
                {
                    if (root is not null) throw new RbfException("second root element", r.Pos - 2);
                    root = e;
                }
                else
                {
                    stack[^1].Children.Add(e);
                }
                if (type == 0)
                {
                    r.U32();
                    int count = r.U16();
                    for (int i = 0; i < count; i++)
                    {
                        ushort a = r.U16();
                        string attribute = r.Name(a & 0xfff);
                        e.Attributes.Add((attribute, r.Typed(a >> 12)));
                    }
                    stack.Add(e);
                }
                else
                {
                    e.Value = r.Typed(type);
                }
            }
        }
        if (stack.Count > 0) throw new RbfException("unclosed elements at end of file", r.Pos, $"{stack.Count} open");
        return root ?? throw new RbfException("no root element", r.Pos);
    }

    public static string ToXml(ReadOnlySpan<byte> data) => Convert(data).Xml;

    public static (string Xml, RbfStats Stats) Convert(ReadOnlySpan<byte> data)
    {
        if (!Is(data)) throw new RbfException("not RBF0", 0);
        var r = new Reader(data);
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        var stack = new List<Open>();
        var xmlNames = new List<string?>();
        ushort version = 0;
        string root = "";
        int roots = 0, elements = 0, values = 0, attributes = 0, texts = 0, hexTexts = 0, maxDepth = 0;

        while (r.Pos < data.Length)
        {
            ushort t = r.U16();
            if (t == Close)
            {
                if (stack.Count == 0) throw new RbfException("close without open element", r.Pos - 2);
                var top = stack[^1];
                stack.RemoveAt(stack.Count - 1);
                switch (top.State)
                {
                    case State.Empty: sb.Append("/>"); break;
                    case State.Text: sb.Append("</").Append(top.Name).Append('>'); break;
                    default: sb.Append('\n').Append(' ', 2 * stack.Count).Append("</").Append(top.Name).Append('>'); break;
                }
            }
            else if (t == TextToken)
            {
                int n = (int)r.U32();
                var bytes = r.Take(n);
                if (stack.Count == 0) throw new RbfException("text outside the root", r.Pos - n - 6);
                texts++;
                int depth = stack.Count;
                if (stack[^1].Content == "vec2v_array" && n % 16 == 0 && IsPointArray(bytes))
                {
                    if (stack[^1].State == State.Empty) sb.Append('>');
                    stack[^1] = stack[^1] with { State = State.Children };
                    for (int o = 0; o < n; o += 16)
                        sb.Append('\n').Append(' ', 2 * depth)
                            .Append(Number(BinaryPrimitives.ReadSingleLittleEndian(bytes[o..]))).Append(", ")
                            .Append(Number(BinaryPrimitives.ReadSingleLittleEndian(bytes[(o + 4)..])));
                    continue;
                }
                if (bytes.Length > 0 && bytes[^1] == 0) bytes = bytes[..^1];
                string text = Encoding.UTF8.GetString(bytes);
                if (HasControl(text))
                {
                    hexTexts++;
                    if (stack[^1].State == State.Empty) sb.Append(" encoding=\"hex\"");
                    OpenContent(sb, stack, true);
                    sb.Append(System.Convert.ToHexStringLower(bytes));
                }
                else
                {
                    OpenContent(sb, stack, true);
                    sb.Append(Escape(text));
                }
            }
            else if (t == VersionToken)
            {
                if (r.Pos != 6) throw new RbfException("version token not at the start", r.Pos - 2);
                version = r.U16();
                r.Wide = version >= 1;
            }
            else if (t >= 0xfff0)
            {
                throw new RbfException("unknown token", r.Pos - 2, t.ToString("x4"));
            }
            else
            {
                int type = t >> 12;
                string name = CachedName(xmlNames, t & 0xfff, r.Name(t & 0xfff));
                if (stack.Count == 0)
                {
                    if (++roots > 1) throw new RbfException("second root element", r.Pos - 2);
                    root = name;
                }
                else
                {
                    OpenContent(sb, stack, false);
                }
                if (type == 0)
                {
                    elements++;
                    r.U32();
                    int count = r.U16();
                    sb.Append('<').Append(name);
                    string? content = null;
                    for (int i = 0; i < count; i++)
                    {
                        ushort a = r.U16();
                        string attribute = CachedName(xmlNames, a & 0xfff, r.Name(a & 0xfff));
                        string value = r.Value(a >> 12);
                        attributes++;
                        if (attribute == "content") content = value;
                        sb.Append(' ').Append(attribute).Append("=\"").Append(Escape(value)).Append('"');
                    }
                    stack.Add(new Open(name, State.Empty, content));
                    maxDepth = Math.Max(maxDepth, stack.Count);
                }
                else
                {
                    values++;
                    if (type == 5)
                    {
                        var (x, y, z) = r.Vector();
                        sb.Append('<').Append(name).Append(" x=\"").Append(x).Append("\" y=\"").Append(y).Append("\" z=\"").Append(z).Append("\"/>");
                    }
                    else
                    {
                        sb.Append('<').Append(name).Append(" value=\"").Append(Escape(r.Value(type))).Append("\"/>");
                    }
                }
            }
        }
        if (stack.Count > 0) throw new RbfException("unclosed elements at end of file", r.Pos, $"{stack.Count} open");
        if (roots == 0) throw new RbfException("no root element", r.Pos);
        sb.Append('\n');
        return (sb.ToString(), new RbfStats(version, root, r.Names.Count, elements, values, attributes, texts, hexTexts, maxDepth));
    }

    private enum State { Empty, Text, Children }

    private readonly record struct Open(string Name, State State, string? Content);

    private static void OpenContent(StringBuilder sb, List<Open> stack, bool text)
    {
        if (stack.Count > 0)
        {
            var top = stack[^1];
            if (top.State == State.Empty)
            {
                sb.Append('>');
                stack[^1] = top with { State = text ? State.Text : State.Children };
            }
            else if (!text && top.State == State.Text)
            {
                stack[^1] = top with { State = State.Children };
            }
        }
        if (!text) sb.Append('\n').Append(' ', 2 * stack.Count);
    }

    private static bool IsPointArray(ReadOnlySpan<byte> b)
    {
        for (int o = 0; o < b.Length; o += 16)
            if (b.Slice(o + 8, 8).ContainsAnyExcept((byte)0)) return false;
        return true;
    }

    private static bool HasControl(string s)
    {
        foreach (char c in s)
            if (c < 0x20 && c is not ('\t' or '\n' or '\r')) return true;
        return false;
    }

    private static bool NeedsEscape(char c) => c is '&' or '<' or '>' or '"' || (c < 0x20 && c is not ('\t' or '\n' or '\r'));

    public static string Escape(string s)
    {
        int first = 0;
        while (first < s.Length && !NeedsEscape(s[first])) first++;
        if (first == s.Length) return s;
        var sb = new StringBuilder(s.Length + 16);
        sb.Append(s, 0, first);
        foreach (char c in s.AsSpan(first))
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                default:
                    if (c < 0x20 && c is not ('\t' or '\n' or '\r')) sb.Append("&#x").Append(((int)c).ToString("x")).Append(';');
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    private static string CachedName(List<string?> cache, int id, string name)
    {
        while (cache.Count <= id) cache.Add(null);
        return cache[id] ??= XmlName(name);
    }

    public static string XmlName(string n)
    {
        var sb = new StringBuilder(n.Length + 1);
        foreach (char c in n)
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ':' ? c : '_');
        if (sb.Length == 0 || !(char.IsAsciiLetter(sb[0]) || sb[0] == '_')) sb.Insert(0, '_');
        return sb.ToString();
    }

    public static string Number(double v) =>
        Math.Floor(v) == v && Math.Abs(v) < 1e15 ? v.ToString("0.0", CultureInfo.InvariantCulture) : v.ToString("R", CultureInfo.InvariantCulture);

    public static string Number(float v) =>
        MathF.Floor(v) == v && MathF.Abs(v) < 1e15f ? v.ToString("0.0", CultureInfo.InvariantCulture) : v.ToString("R", CultureInfo.InvariantCulture);

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _d = data;
        public int Pos = 4;
        public bool Wide;
        public List<string> Names = [];

        public ReadOnlySpan<byte> Take(int n)
        {
            if (n < 0 || Pos + (long)n > _d.Length) throw new RbfException("truncated", Pos, $"need {n} bytes");
            var s = _d.Slice(Pos, n);
            Pos += n;
            return s;
        }

        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

        public string Str16() => Encoding.UTF8.GetString(Take(U16()));

        public string Name(int id)
        {
            if (id == Names.Count) Names.Add(Str16());
            else if (id > Names.Count) throw new RbfException("name id out of order", Pos - 2, $"id {id}, {Names.Count} names defined");
            return Names[id];
        }

        public (string X, string Y, string Z) Vector()
        {
            float x = BitConverter.UInt32BitsToSingle(U32()), y = BitConverter.UInt32BitsToSingle(U32()), z = BitConverter.UInt32BitsToSingle(U32());
            return (Number(x), Number(y), Number(z));
        }

        public string Value(int type) => type switch
        {
            1 => Wide ? BinaryPrimitives.ReadInt64LittleEndian(Take(8)).ToString(CultureInfo.InvariantCulture) : ((int)U32()).ToString(CultureInfo.InvariantCulture),
            2 => "true",
            3 => "false",
            4 => Wide ? Number(BinaryPrimitives.ReadDoubleLittleEndian(Take(8))) : Number(BitConverter.UInt32BitsToSingle(U32())),
            5 => VectorText(),
            6 => Str16(),
            _ => throw new RbfException("unknown value type", Pos - 2, $"type {type}"),
        };

        public object Typed(int type) => type switch
        {
            1 => Wide ? BinaryPrimitives.ReadInt64LittleEndian(Take(8)) : (long)(int)U32(),
            2 => true,
            3 => false,
            4 => Wide ? BinaryPrimitives.ReadDoubleLittleEndian(Take(8)) : (double)BitConverter.UInt32BitsToSingle(U32()),
            5 => new System.Numerics.Vector3(BitConverter.UInt32BitsToSingle(U32()), BitConverter.UInt32BitsToSingle(U32()), BitConverter.UInt32BitsToSingle(U32())),
            6 => Str16(),
            _ => throw new RbfException("unknown value type", Pos - 2, $"type {type}"),
        };

        private string VectorText()
        {
            var (x, y, z) = Vector();
            return $"{x}, {y}, {z}";
        }
    }
}
