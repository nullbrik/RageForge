/* RAGEFORGE - Big Endian PSO */

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Meta;

public readonly record struct LegacyMember(uint Name, byte Type, byte Sub, ushort Offset, uint Reference);

public sealed record LegacyStruct(uint Name, int Size, IReadOnlyList<LegacyMember> Members);

public sealed class LegacyPso
{
    private const int MaxDepth = 16;
    private const int MaxItems = 50_000;

    public required byte[] Instances { get; init; }
    public required IReadOnlyList<(uint Hash, int Offset, int Size)> Blocks { get; init; }
    public required IReadOnlyDictionary<uint, LegacyStruct> Structs { get; init; }
    public required IReadOnlyDictionary<uint, PsoEnum> Enums { get; init; }
    public int? RootBlock { get; init; }

    public static Dictionary<string, (int Offset, int Length)> Sections(ReadOnlySpan<byte> d)
    {
        var map = new Dictionary<string, (int, int)>();
        for (int o = 0; o + 8 <= d.Length;)
        {
            int size = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(d[(o + 4)..]), int.MaxValue);
            if (size < 8 || o + (long)size > d.Length) break;
            map[Encoding.ASCII.GetString(d.Slice(o, 4))] = (o + 8, size - 8);
            o += size;
        }
        return map;
    }

    public static bool Is(ReadOnlySpan<byte> d)
    {
        if (!d.StartsWith("PSIN"u8)) return false;
        var s = Sections(d);
        return s.ContainsKey("PMAP") && s.ContainsKey("PSCH");
    }

    public static LegacyPso? Parse(byte[] d)
    {
        var sec = Sections(d);
        if (!sec.TryGetValue("PSIN", out var psin) || !sec.TryGetValue("PMAP", out var pmap) || !sec.TryGetValue("PSCH", out var psch)) return null;
        if (pmap.Length < 16 || psch.Length < 4) return null;
        var instances = d.AsSpan(psin.Offset - 8, psin.Length + 8).ToArray();
        var map = d.AsSpan(pmap.Offset, pmap.Length);
        int root = (int)BinaryPrimitives.ReadUInt32BigEndian(map);
        int count = BinaryPrimitives.ReadUInt16BigEndian(map[8..]);
        if (16 + count * 16 > map.Length) return null;
        var blocks = new List<(uint, int, int)>(count);
        for (int i = 0; i < count; i++)
        {
            var b = map[(16 + 16 * i)..];
            blocks.Add((BinaryPrimitives.ReadUInt32BigEndian(b), (int)BinaryPrimitives.ReadUInt32BigEndian(b[4..]), (int)BinaryPrimitives.ReadUInt32BigEndian(b[12..])));
        }

        var schema = d.AsSpan(psch.Offset, psch.Length);
        int entries = (int)BinaryPrimitives.ReadUInt32BigEndian(schema);
        if (4 + (long)entries * 8 > schema.Length) return null;
        var structs = new Dictionary<uint, LegacyStruct>();
        var enums = new Dictionary<uint, PsoEnum>();
        for (int i = 0; i < entries; i++)
        {
            uint hash = BinaryPrimitives.ReadUInt32BigEndian(schema[(4 + 8 * i)..]);
            int at = (int)BinaryPrimitives.ReadUInt32BigEndian(schema[(8 + 8 * i)..]) - 8;
            if (at < 0 || at + 4 > schema.Length) continue;
            if (schema[at] == 0 && at + 12 <= schema.Length)
            {
                int members = BinaryPrimitives.ReadUInt16BigEndian(schema[(at + 2)..]);
                int size = (int)BinaryPrimitives.ReadUInt32BigEndian(schema[(at + 4)..]);
                var list = new List<LegacyMember>(members);
                for (int k = 0; k < members && at + 12 + 12 * (k + 1) <= schema.Length; k++)
                {
                    var m = schema[(at + 12 + 12 * k)..];
                    list.Add(new LegacyMember(BinaryPrimitives.ReadUInt32BigEndian(m), m[4], m[5], BinaryPrimitives.ReadUInt16BigEndian(m[6..]), BinaryPrimitives.ReadUInt32BigEndian(m[8..])));
                }
                structs[hash] = new LegacyStruct(hash, size, list);
            }
            else if (schema[at] == 1)
            {
                int values = BinaryPrimitives.ReadUInt16BigEndian(schema[(at + 2)..]);
                var list = new List<PsoEnumValue>(values);
                for (int k = 0; k < values && at + 4 + 16 * (k + 1) <= schema.Length; k++)
                {
                    var v = schema[(at + 4 + 16 * k)..];
                    list.Add(new PsoEnumValue(BinaryPrimitives.ReadInt64BigEndian(v[8..]), BinaryPrimitives.ReadUInt32BigEndian(v)));
                }
                enums[hash] = new PsoEnum(hash, list);
            }
        }
        return new LegacyPso { Instances = instances, Blocks = blocks, Structs = structs, Enums = enums, RootBlock = root >= 1 && root <= blocks.Count ? root : null };
    }

    private uint U32(int o) => o >= 0 && o + 4 <= Instances.Length ? BinaryPrimitives.ReadUInt32BigEndian(Instances.AsSpan(o)) : 0;
    private ushort U16(int o) => o >= 0 && o + 2 <= Instances.Length ? BinaryPrimitives.ReadUInt16BigEndian(Instances.AsSpan(o)) : (ushort)0;
    private ulong U64(int o) => o >= 0 && o + 8 <= Instances.Length ? BinaryPrimitives.ReadUInt64BigEndian(Instances.AsSpan(o)) : 0;
    private float F32(int o) => BitConverter.UInt32BitsToSingle(U32(o));
    private byte U8(int o) => o >= 0 && o < Instances.Length ? Instances[o] : (byte)0;

    public (uint Struct, int Offset, int Remaining)? Pointer(int p)
    {
        if (p < 0 || p + 8 > Instances.Length) return null;
        uint w0 = BinaryPrimitives.ReadUInt32BigEndian(Instances.AsSpan(p));
        uint w1 = BinaryPrimitives.ReadUInt32LittleEndian(Instances.AsSpan(p + 4));
        if (w0 == 0 && w1 == 0) return null;
        int index = (int)(w0 & 0xfff) - 1;
        long offset = ((long)w1 << 12) | (w0 >> 20);
        if (index < 0 || index >= Blocks.Count) return null;
        var (hash, at, size) = Blocks[index];
        if (offset >= size || at + offset > Instances.Length) return null;
        return (hash, at + (int)offset, size - (int)offset);
    }

    private int ElementSize(LegacyMember e) => e.Type switch
    {
        <= 0x02 => 1,
        0x03 or 0x04 => 2,
        0x05 or 0x06 or 0x07 or 0x0e => 4,
        0x08 or 0x24 => 8,
        0x09 => 12,
        0x0a or 0x14 or 0x0d or 0x10 => 16,
        0x0b => e.Sub switch { 0x02 or 0x0e => 8, 0x03 => 16, _ => 4 },
        0x0c => e.Sub == 0 ? Structs.GetValueOrDefault(e.Reference)?.Size ?? 0 : 8,
        0x0f => e.Sub switch { 0x01 => 2, 0x02 => 1, 0x04 => 8, _ => 4 },
        0x13 => 64,
        _ => 0,
    };

    private string Text(int at, int max)
    {
        if (at < 0 || at >= Instances.Length) return "";
        int end = at, limit = (int)Math.Min(Instances.Length, (long)at + max);
        while (end < limit && Instances[end] != 0) end++;
        return Encoding.UTF8.GetString(Instances, at, end - at);
    }

    private JsonArray List(int count, Func<int, JsonNode?> item)
    {
        var list = new JsonArray();
        for (int i = 0; i < Math.Min(count, MaxItems); i++) list.Add(item(i));
        return list;
    }

    private JsonNode? Value(IReadOnlyList<LegacyMember> members, IReadOnlyList<LegacyMember>? parent, LegacyMember m, int p, int depth)
    {
        if (depth > MaxDepth || p < 0 || p >= Instances.Length) return null;
        switch (m.Type)
        {
            case 0x00: return U8(p) != 0;
            case 0x01: return (sbyte)U8(p);
            case 0x02: return U8(p);
            case 0x03: return (short)U16(p);
            case 0x04: return U16(p);
            case 0x05: return (int)U32(p);
            case 0x06: return U32(p);
            case 0x07: return F32(p);
            case 0x08: return new JsonArray(F32(p), F32(p + 4));
            case 0x09: return new JsonArray(F32(p), F32(p + 4), F32(p + 8));
            case 0x0a or 0x14: return new JsonArray(F32(p), F32(p + 4), F32(p + 8), F32(p + 12));
            case 0x13: return List(4, c => new JsonArray(F32(p + 16 * c), F32(p + 16 * c + 4), F32(p + 16 * c + 8)));
            case 0x24: return U64(p);
            case 0x0e:
                {
                    int v = (int)U32(p);
                    return PsoDocument.EnumName(Enums, m.Reference, v) is { } name ? name : v;
                }
            case 0x0f: return m.Sub switch { 0x01 => U16(p), 0x02 => U8(p), 0x04 => U64(p), _ => U32(p) };
            case 0x0b:
                switch (m.Sub)
                {
                    case 0x02: return Pointer(p) is var (_, so, rem) ? Text(so, Math.Min(rem, 4096)) : null;
                    case 0x03:
                        {
                            byte last = U8(p + 15);
                            if ((last & 0x80) != 0) return Text(p, Math.Min(last & 0x7f, 15));
                            int length = U16(p + 8);
                            return Pointer(p) is var (_, start, left) ? Text(start, Math.Min(Math.Min(left, length), 4096)) : null;
                        }
                    case 0x07 or 0x08 or 0x0a: return MetaJson.Hex(U32(p));
                    case 0x0e: return U64(p).ToString("x16", CultureInfo.InvariantCulture);
                    default: return null;
                }
            case 0x0c:
                switch (m.Sub)
                {
                    case 0x00: return Object(m.Reference, p, parent, depth + 1);
                    case 0x03 or 0x04:
                        return Pointer(p) is var (h, at, _) ? Object(m.Sub == 0x03 && m.Reference != 0 ? m.Reference : h, at, null, depth + 1) : null;
                    default: return null;
                }
            case 0x0d:
                {
                    int index = (int)(m.Reference & 0xffff);
                    var element = index < members.Count ? members[index] : parent is not null && index < parent.Count ? parent[index] : (LegacyMember?)null;
                    if (element is not { } el) return new JsonArray();
                    int size = ElementSize(el);
                    if (size == 0) return new JsonArray();
                    switch (m.Sub)
                    {
                        case 0x00:
                            {
                                int n = U16(p + 8);
                                return Pointer(p) is var (_, at, _) ? List(n, i => Value(members, parent, el, at + i * size, depth + 1)) : new JsonArray();
                            }
                        case 0x0a:
                            {
                                int n = (int)U32(p);
                                return Pointer(p + 8) is var (_, at, _) ? List(n, i => Value(members, parent, el, at + i * size, depth + 1)) : new JsonArray();
                            }
                        case 0x01 or 0x04:
                            return List((int)(m.Reference >> 16), i => Value(members, parent, el, p + i * size, depth + 1));
                        default: return new JsonArray();
                    }
                }
            case 0x10:
                switch (m.Sub)
                {
                    case 0x01:
                        {
                            int n = U16(p + 16);
                            if (Pointer(p + 8) is not var (h, at, _) || Structs.GetValueOrDefault(h) is not { Size: > 0 } entry) return new JsonArray();
                            var list = new JsonArray();
                            for (int i = 0; i < Math.Min(n, MaxItems); i++)
                                if (Object(h, at + i * entry.Size, members, depth + 1) is { } o) list.Add(o);
                            return list;
                        }
                    case 0x03:
                        {
                            int groups = (int)Math.Min(U32(p), 4096);
                            if (Pointer(p + 8) is not var (h, at, _) || Structs.GetValueOrDefault(h) is not { Size: > 0 } entry) return new JsonArray();
                            int groupSize = 16 + 16 * entry.Size;
                            var list = new JsonArray();
                            for (int g = 0; g < groups && at + (long)(g + 1) * groupSize <= Instances.Length; g++)
                            {
                                int go = at + g * groupSize;
                                for (int slot = 0; slot < 16; slot++)
                                {
                                    if (Instances[go + slot] >= 0x80 || Object(h, go + 16 + slot * entry.Size, members, depth + 1) is not { } o) continue;
                                    list.Add(new JsonObject { ["key"] = o[FieldNames.Of(MetaJson.MapKey)]?.DeepClone(), ["value"] = o[FieldNames.Of(MetaJson.MapValue)]?.DeepClone() });
                                }
                            }
                            return list;
                        }
                    default: return new JsonArray();
                }
            default: return null;
        }
    }

    public JsonObject? Object(uint name, int offset, IReadOnlyList<LegacyMember>? parent = null, int depth = 0)
    {
        if (!Structs.TryGetValue(name, out var def) || depth > MaxDepth || offset < 0 || offset + (long)def.Size > Instances.Length) return null;
        var node = new JsonObject { ["_struct"] = MetaJson.Hex(name) };
        foreach (var m in def.Members)
        {
            if (m.Name == 0x100) continue;
            node[FieldNames.Of(m.Name)] = Value(def.Members, parent, m, offset + m.Offset, depth);
        }
        return node;
    }

    public JsonObject ToJson()
    {
        var objects = new JsonObject();
        foreach (uint h in Blocks.Select(b => b.Hash).Where(Structs.ContainsKey).Distinct().Order())
        {
            int size = Structs[h].Size;
            if (size <= 0) continue;
            var list = new JsonArray();
            foreach (var (bh, at, length) in Blocks)
                if (bh == h)
                    for (int k = 0; k < length / size; k++)
                        if (Object(h, at + k * size) is { } o) list.Add(o);
            if (list.Count > 0) objects[MetaJson.Hex(h)] = list;
        }
        JsonNode? root = RootBlock is { } r ? Object(Blocks[r - 1].Hash, Blocks[r - 1].Offset) : null;
        var doc = new JsonObject { ["format"] = "big-endian", ["root"] = root, ["objects"] = objects };
        if (Enums.Count > 0) doc["enums"] = PsoDocument.EnumsJson(Enums.Values, false);
        return doc;
    }
}
