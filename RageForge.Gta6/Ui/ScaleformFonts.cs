/* RAGEFORGE - Scaleform Fonts */

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace RageForge.Gta6.Ui;

public enum SegmentKind : byte
{
    Move,
    Line,
    Quad,
}

public readonly record struct OutlineSegment(SegmentKind Kind, int X, int Y, int ControlX = 0, int ControlY = 0);

public sealed record FontGlyph(ushort Code, IReadOnlyList<IReadOnlyList<OutlineSegment>> Contours, int Advance);

public sealed record MovieFont(ushort Id, string Name, bool Bold, bool Italic, int Ascent, int Descent, int Leading, IReadOnlyList<FontGlyph> Glyphs);

public static class ScaleformFonts
{
    public const int Em = 1024 * 20;
    public const int UnitsPerEm = 2048;

    public static List<MovieFont> Read(ScaleformMovie movie)
    {
        var fonts = new List<MovieFont>();
        foreach (var tag in movie.Tags)
        {
            if (tag.Code != ScaleformMovie.TagDefineFont3) continue;
            try { fonts.Add(DefineFont3(movie.Tag(tag))); }
            catch (InvalidDataException) { }
        }
        return fonts;
    }

    public static MovieFont DefineFont3(ReadOnlySpan<byte> t)
    {
        if (t.Length < 5) throw new InvalidDataException("DefineFont3 truncated");
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(t);
        byte flags = t[2];
        int nameLength = t[4];
        if (5 + nameLength + 2 > t.Length) throw new InvalidDataException("DefineFont3 truncated");
        string name = Encoding.UTF8.GetString(t.Slice(5, nameLength)).TrimEnd('\0');
        int q = 5 + nameLength;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(t[q..]);
        q += 2;
        bool wide = (flags & 0x08) != 0;
        int table = q;
        static int OffsetAt(ReadOnlySpan<byte> t, int table, bool wide, int i)
        {
            int at = table + (wide ? 4 : 2) * i;
            if (at + (wide ? 4 : 2) > t.Length) throw new InvalidDataException("DefineFont3 offset table truncated");
            return wide ? (int)BinaryPrimitives.ReadUInt32LittleEndian(t[at..]) : BinaryPrimitives.ReadUInt16LittleEndian(t[at..]);
        }
        int codeTable = OffsetAt(t, table, wide, count);
        var shapes = new List<IReadOnlyList<IReadOnlyList<OutlineSegment>>>(count);
        for (int i = 0; i < count; i++)
            shapes.Add(Shape(t, table + OffsetAt(t, table, wide, i)));
        q = table + codeTable;
        bool wideCodes = (flags & 0x04) != 0;
        var codes = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            int at = q + (wideCodes ? 2 * i : i);
            if (at + (wideCodes ? 2 : 1) > t.Length) throw new InvalidDataException("DefineFont3 code table truncated");
            codes[i] = wideCodes ? BinaryPrimitives.ReadUInt16LittleEndian(t[at..]) : t[at];
        }
        q += wideCodes ? 2 * count : count;
        int ascent = 0, descent = 0, leading = 0;
        var advances = new int[count];
        if ((flags & 0x80) != 0 && q + 6 + 2 * count <= t.Length)
        {
            ascent = BinaryPrimitives.ReadUInt16LittleEndian(t[q..]);
            descent = BinaryPrimitives.ReadUInt16LittleEndian(t[(q + 2)..]);
            leading = BinaryPrimitives.ReadInt16LittleEndian(t[(q + 4)..]);
            for (int i = 0; i < count; i++) advances[i] = BinaryPrimitives.ReadInt16LittleEndian(t[(q + 6 + 2 * i)..]);
        }
        var glyphs = new List<FontGlyph>(count);
        for (int i = 0; i < count; i++) glyphs.Add(new FontGlyph(codes[i], shapes[i], advances[i]));
        return new MovieFont(id, name, (flags & 0x01) != 0, (flags & 0x02) != 0, ascent, descent, leading, glyphs);
    }

    public static List<IReadOnlyList<OutlineSegment>> Shape(ReadOnlySpan<byte> b, int at)
    {
        var bits = new BitCursor(b, at);
        int fillBits = (int)bits.Unsigned(4);
        int lineBits = (int)bits.Unsigned(4);
        int x = 0, y = 0;
        var contours = new List<List<OutlineSegment>>();
        while (true)
        {
            if (bits.Unsigned(1) == 0)
            {
                uint f = bits.Unsigned(5);
                if (f == 0) break;
                if ((f & 1) != 0)
                {
                    int n = (int)bits.Unsigned(5);
                    x = bits.Signed(n);
                    y = bits.Signed(n);
                    contours.Add([new OutlineSegment(SegmentKind.Move, x, y)]);
                }
                if ((f & 2) != 0) bits.Unsigned(fillBits);
                if ((f & 4) != 0) bits.Unsigned(fillBits);
                if ((f & 8) != 0) bits.Unsigned(lineBits);
                if ((f & 16) != 0) throw new InvalidDataException("glyph shape with new styles");
            }
            else
            {
                if (contours.Count == 0) contours.Add([new OutlineSegment(SegmentKind.Move, x, y)]);
                var current = contours[^1];
                bool straight = bits.Unsigned(1) == 1;
                int n = (int)bits.Unsigned(4) + 2;
                if (straight)
                {
                    int dx = 0, dy = 0;
                    if (bits.Unsigned(1) == 1) { dx = bits.Signed(n); dy = bits.Signed(n); }
                    else if (bits.Unsigned(1) == 1) dy = bits.Signed(n);
                    else dx = bits.Signed(n);
                    x += dx;
                    y += dy;
                    current.Add(new OutlineSegment(SegmentKind.Line, x, y));
                }
                else
                {
                    int cx = x + bits.Signed(n);
                    int cy = y + bits.Signed(n);
                    x = cx + bits.Signed(n);
                    y = cy + bits.Signed(n);
                    current.Add(new OutlineSegment(SegmentKind.Quad, x, y, cx, cy));
                }
            }
        }
        return [.. contours.Where(c => c.Count > 2)];
    }

    private static short Unit(int v) => (short)Math.Clamp((int)Math.Round(v * (double)UnitsPerEm / Em), short.MinValue, short.MaxValue);

    private sealed record TtGlyph(ushort Code, List<(short X, short Y, bool On)> Points, List<int> Ends, ushort Advance);

    private static TtGlyph Convert(FontGlyph g)
    {
        var points = new List<(short, short, bool)>();
        var ends = new List<int>();
        foreach (var c in g.Contours)
        {
            int start = points.Count;
            foreach (var s in c)
            {
                if (s.Kind == SegmentKind.Quad) points.Add((Unit(s.ControlX), Unit(-s.ControlY), false));
                points.Add((Unit(s.X), Unit(-s.Y), true));
            }
            if (points.Count - start > 1 && points[start] == points[^1]) points.RemoveAt(points.Count - 1);
            if (points.Count - start < 2) { points.RemoveRange(start, points.Count - start); continue; }
            ends.Add(points.Count - 1);
        }
        return new TtGlyph(g.Code, points, ends, (ushort)Math.Max(0, (int)Unit(g.Advance)));
    }

    private static void Be16(List<byte> o, int v) { o.Add((byte)(v >> 8)); o.Add((byte)v); }

    private static void Be32(List<byte> o, uint v) { o.Add((byte)(v >> 24)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 8)); o.Add((byte)v); }

    private static uint Checksum(IReadOnlyList<byte> d)
    {
        uint sum = 0;
        for (int i = 0; i < d.Count; i += 4)
        {
            uint w = 0;
            for (int k = 0; k < 4; k++) w = (w << 8) | (i + k < d.Count ? d[i + k] : 0u);
            sum += w;
        }
        return sum;
    }

    private static List<byte> NameTable(string family, string style)
    {
        string full = style == "Regular" ? family : $"{family} {style}";
        string post = new([.. full.Where(char.IsAsciiLetterOrDigit)]);
        (int Id, string Text)[] entries = [(1, family), (2, style), (3, full), (4, full), (6, post.Length > 0 ? post : "Font")];
        var strings = new List<byte>();
        var o = new List<byte>();
        Be16(o, 0);
        Be16(o, entries.Length);
        Be16(o, 6 + 12 * entries.Length);
        foreach (var (id, text) in entries)
        {
            var bytes = Encoding.BigEndianUnicode.GetBytes(text);
            foreach (int v in new[] { 3, 1, 0x409, id, bytes.Length, strings.Count }) Be16(o, v);
            strings.AddRange(bytes);
        }
        o.AddRange(strings);
        return o;
    }

    public static byte[] ToTrueType(MovieFont font)
    {
        var glyphs = new List<TtGlyph> { new(0xffff, [], [], (ushort)(UnitsPerEm / 2)) };
        glyphs.AddRange(font.Glyphs.GroupBy(g => g.Code).Select(g => g.First()).OrderBy(g => g.Code).Select(Convert));
        var glyf = new List<byte>();
        var loca = new List<uint>();
        int xMin = 0, yMin = 0, xMax = 0, yMax = 0, maxPoints = 0, maxContours = 0;
        bool any = false;
        var bounds = new List<(short XMin, short YMin, short XMax, short YMax)>();
        foreach (var g in glyphs)
        {
            loca.Add((uint)glyf.Count);
            if (g.Points.Count == 0) { bounds.Add((0, 0, 0, 0)); continue; }
            short gx0 = g.Points.Min(p => p.X), gy0 = g.Points.Min(p => p.Y), gx1 = g.Points.Max(p => p.X), gy1 = g.Points.Max(p => p.Y);
            bounds.Add((gx0, gy0, gx1, gy1));
            if (!any) (xMin, yMin, xMax, yMax, any) = (gx0, gy0, gx1, gy1, true);
            else (xMin, yMin, xMax, yMax) = (Math.Min(xMin, gx0), Math.Min(yMin, gy0), Math.Max(xMax, gx1), Math.Max(yMax, gy1));
            maxPoints = Math.Max(maxPoints, g.Points.Count);
            maxContours = Math.Max(maxContours, g.Ends.Count);
            Be16(glyf, g.Ends.Count);
            Be16(glyf, gx0); Be16(glyf, gy0); Be16(glyf, gx1); Be16(glyf, gy1);
            foreach (int e in g.Ends) Be16(glyf, e);
            Be16(glyf, 0);
            foreach (var p in g.Points) glyf.Add((byte)(p.On ? 1 : 0));
            short px = 0;
            foreach (var p in g.Points) { Be16(glyf, (short)(p.X - px)); px = p.X; }
            short py = 0;
            foreach (var p in g.Points) { Be16(glyf, (short)(p.Y - py)); py = p.Y; }
            while (glyf.Count % 4 != 0) glyf.Add(0);
        }
        loca.Add((uint)glyf.Count);

        int ascent = font.Ascent > 0 ? Unit(font.Ascent) : Math.Max(yMax, 0);
        int descent = font.Descent > 0 ? Unit(font.Descent) : Math.Max(-yMin, 0);
        int lineGap = Math.Max(0, (int)Unit(font.Leading));
        int maxAdvance = glyphs.Max(g => g.Advance);
        string style = font.Bold && font.Italic ? "Bold Italic" : font.Bold ? "Bold" : font.Italic ? "Italic" : "Regular";

        var head = new List<byte>();
        foreach (uint v in new uint[] { 0x0001_0000, 0x0001_0000, 0, 0x5F0F_3CF5 }) Be32(head, v);
        Be16(head, 0x000b);
        Be16(head, UnitsPerEm);
        for (int i = 0; i < 4; i++) Be32(head, 0);
        Be16(head, xMin); Be16(head, yMin); Be16(head, xMax); Be16(head, yMax);
        Be16(head, (font.Bold ? 1 : 0) | (font.Italic ? 2 : 0));
        Be16(head, 8);
        Be16(head, 2);
        Be16(head, 1);
        Be16(head, 0);

        var hhea = new List<byte>();
        Be32(hhea, 0x0001_0000);
        Be16(hhea, ascent); Be16(hhea, -descent); Be16(hhea, lineGap);
        Be16(hhea, maxAdvance);
        Be16(hhea, bounds.Count > 0 ? bounds.Min(b => b.XMin) : 0);
        Be16(hhea, glyphs.Zip(bounds).Min(z => z.First.Advance - z.Second.XMax));
        Be16(hhea, bounds.Count > 0 ? bounds.Max(b => b.XMax) : 0);
        Be16(hhea, 1); Be16(hhea, 0); Be16(hhea, 0);
        for (int i = 0; i < 5; i++) Be16(hhea, 0);
        Be16(hhea, glyphs.Count);

        var maxp = new List<byte>();
        Be32(maxp, 0x0001_0000);
        Be16(maxp, glyphs.Count);
        Be16(maxp, maxPoints);
        Be16(maxp, maxContours);
        Be16(maxp, 0); Be16(maxp, 0); Be16(maxp, 2);
        for (int i = 0; i < 8; i++) Be16(maxp, 0);

        var hmtx = new List<byte>();
        for (int i = 0; i < glyphs.Count; i++) { Be16(hmtx, glyphs[i].Advance); Be16(hmtx, bounds[i].XMin); }

        var runs = new List<(ushort Start, ushort End, int Delta)>();
        for (int i = 1; i < glyphs.Count; i++)
        {
            ushort code = glyphs[i].Code;
            if (code == 0xffff) continue;
            int delta = (i - code) & 0xffff;
            if (runs.Count > 0 && runs[^1].End + 1 == code && runs[^1].Delta == delta) runs[^1] = (runs[^1].Start, code, delta);
            else runs.Add((code, code, delta));
        }
        runs.Add((0xffff, 0xffff, 1));
        int segX2 = runs.Count * 2;
        int search = 2 << (int)Math.Floor(Math.Log2(runs.Count));
        var sub = new List<byte>();
        Be16(sub, 4); Be16(sub, 16 + 8 * runs.Count); Be16(sub, 0);
        Be16(sub, segX2); Be16(sub, search); Be16(sub, (int)Math.Log2(search / 2)); Be16(sub, segX2 - search);
        foreach (var r in runs) Be16(sub, r.End);
        Be16(sub, 0);
        foreach (var r in runs) Be16(sub, r.Start);
        foreach (var r in runs) Be16(sub, r.Delta);
        foreach (var _ in runs) Be16(sub, 0);
        var cmap = new List<byte>();
        Be16(cmap, 0); Be16(cmap, 1); Be16(cmap, 3); Be16(cmap, 1); Be32(cmap, 12);
        cmap.AddRange(sub);

        var codes = glyphs.Skip(1).Select(g => g.Code).Where(c => c != 0xffff).ToList();
        var os2 = new List<byte>();
        Be16(os2, 3);
        Be16(os2, glyphs.Count > 1 ? (int)glyphs.Skip(1).Average(g => g.Advance) : maxAdvance);
        Be16(os2, font.Bold ? 700 : 400);
        Be16(os2, 5);
        Be16(os2, 0);
        for (int i = 0; i < 10; i++) Be16(os2, i < 8 ? UnitsPerEm / 2 : UnitsPerEm / 20);
        Be16(os2, 0);
        for (int i = 0; i < 10; i++) os2.Add(0);
        for (int i = 0; i < 4; i++) Be32(os2, 0);
        os2.AddRange("NONE"u8.ToArray());
        Be16(os2, (font.Bold ? 0x20 : 0) | (font.Italic ? 0x01 : 0) | (!font.Bold && !font.Italic ? 0x40 : 0));
        Be16(os2, codes.Count > 0 ? codes.Min() : 0x20);
        Be16(os2, codes.Count > 0 ? codes.Max() : 0x7e);
        Be16(os2, ascent); Be16(os2, -descent); Be16(os2, lineGap);
        Be16(os2, Math.Max(ascent, yMax)); Be16(os2, Math.Max(descent, -yMin));
        Be32(os2, 1); Be32(os2, 0);
        Be16(os2, ascent / 2); Be16(os2, ascent * 7 / 10); Be16(os2, 0); Be16(os2, 0x20); Be16(os2, 2);

        var post = new List<byte>();
        Be32(post, 0x0003_0000);
        Be32(post, 0);
        Be16(post, -UnitsPerEm / 10);
        Be16(post, UnitsPerEm / 20);
        for (int i = 0; i < 5; i++) Be32(post, 0);

        var locaBytes = new List<byte>();
        foreach (uint v in loca) Be32(locaBytes, v);

        var tables = new SortedDictionary<string, List<byte>>(StringComparer.Ordinal)
        {
            ["OS/2"] = os2, ["cmap"] = cmap, ["glyf"] = glyf, ["head"] = head, ["hhea"] = hhea, ["hmtx"] = hmtx,
            ["loca"] = locaBytes, ["maxp"] = maxp, ["name"] = NameTable(font.Name.Length > 0 ? font.Name : $"font{font.Id}", style), ["post"] = post,
        };
        var output = new List<byte>();
        int count = tables.Count;
        int range = 16 << (int)Math.Floor(Math.Log2(count));
        Be32(output, 0x0001_0000);
        Be16(output, count); Be16(output, range); Be16(output, (int)Math.Log2(range / 16)); Be16(output, count * 16 - range);
        int offset = 12 + 16 * count;
        int headAt = 0;
        foreach (var (tag, data) in tables)
        {
            output.AddRange(Encoding.ASCII.GetBytes(tag));
            Be32(output, Checksum(data));
            Be32(output, (uint)offset);
            Be32(output, (uint)data.Count);
            if (tag == "head") headAt = offset;
            offset += (data.Count + 3) & ~3;
        }
        foreach (var data in tables.Values)
        {
            output.AddRange(data);
            while (output.Count % 4 != 0) output.Add(0);
        }
        uint adjust = 0xB1B0_AFBA - Checksum(output);
        var bytes = output.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(headAt + 8), adjust);
        return bytes;
    }

    public static JsonObject ToTypeface(MovieFont font)
    {
        const double resolution = 1000;
        double scale = resolution / Em;
        string N(double v) => Math.Round(v * scale).ToString(CultureInfo.InvariantCulture);
        var glyphs = new JsonObject();
        double xMin = 0, xMax = 0, yMin = 0, yMax = 0;
        foreach (var g in font.Glyphs.GroupBy(g => g.Code).Select(g => g.First()))
        {
            if (g.Code is 0xffff || char.IsSurrogate((char)g.Code)) continue;
            var sb = new StringBuilder();
            double gx0 = double.MaxValue, gx1 = double.MinValue;
            foreach (var c in g.Contours)
                foreach (var s in c)
                {
                    switch (s.Kind)
                    {
                        case SegmentKind.Move: sb.Append($"m {N(s.X)} {N(-s.Y)} "); break;
                        case SegmentKind.Line: sb.Append($"l {N(s.X)} {N(-s.Y)} "); break;
                        default: sb.Append($"q {N(s.X)} {N(-s.Y)} {N(s.ControlX)} {N(-s.ControlY)} "); break;
                    }
                    gx0 = Math.Min(gx0, s.X * scale);
                    gx1 = Math.Max(gx1, s.X * scale);
                    yMin = Math.Min(yMin, -s.Y * scale);
                    yMax = Math.Max(yMax, -s.Y * scale);
                }
            if (gx0 > gx1) gx0 = gx1 = 0;
            xMin = Math.Min(xMin, gx0);
            xMax = Math.Max(xMax, gx1);
            glyphs[((char)g.Code).ToString()] = new JsonObject
            {
                ["ha"] = Math.Round(g.Advance * scale),
                ["x_min"] = Math.Round(gx0),
                ["x_max"] = Math.Round(gx1),
                ["o"] = sb.ToString().TrimEnd(),
            };
        }
        return new JsonObject
        {
            ["glyphs"] = glyphs,
            ["familyName"] = font.Name,
            ["ascender"] = Math.Round(font.Ascent * scale),
            ["descender"] = -Math.Round(font.Descent * scale),
            ["underlinePosition"] = -Math.Round(resolution / 10),
            ["underlineThickness"] = Math.Round(resolution / 20),
            ["boundingBox"] = new JsonObject { ["yMin"] = Math.Round(yMin), ["xMin"] = Math.Round(xMin), ["yMax"] = Math.Round(yMax), ["xMax"] = Math.Round(xMax) },
            ["resolution"] = resolution,
            ["cssFontWeight"] = font.Bold ? "bold" : "normal",
            ["cssFontStyle"] = font.Italic ? "italic" : "normal",
        };
    }
}
