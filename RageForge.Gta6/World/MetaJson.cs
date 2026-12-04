/* RAGEFORGE - Meta Json */

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace RageForge.Gta6.World;

public sealed class MetaJson
{
    public const uint MapKey = 0x6098a50e;
    public const uint MapValue = 0x063fa3f2;
    public const uint MapControl = 0xb8794c89;
    public const uint MapSlots = 0x93c495af;
    private const int MaxDepth = 16;

    private readonly byte[] _data;
    private readonly Func<uint, SchemaStruct?> _struct;
    private readonly Func<ulong, (uint Struct, int Offset)?> _locate;
    private readonly IReadOnlyList<(uint Hash, int Offset, int Size)> _blocks;

    public MetaJson(PsoFile pso)
    {
        _data = pso.Data;
        _struct = h => pso.Structs.GetValueOrDefault(h);
        _locate = pso.Locate;
        _blocks = [.. pso.Blocks.Select(b => (b.Hash, b.Offset, b.Size))];
    }

    public MetaJson(MetaReader meta)
    {
        _data = meta.Resource.Sys;
        _struct = meta.Struct;
        _locate = meta.TypedTarget;
        _blocks = [.. meta.Blocks.Select(b => (b.Hash, meta.Resource.SysOff(b.Ptr) ?? -1, (int)Math.Min(b.Size, int.MaxValue)))];
    }

    public byte[] Data => _data;

    public SchemaStruct? Struct(uint name) => _struct(name);

    public IEnumerable<int> Objects(uint name)
    {
        if (_struct(name) is not { Size: > 0 } def) yield break;
        foreach (var (hash, offset, size) in _blocks)
        {
            if (hash != name || offset < 0 || offset + (long)size > _data.Length) continue;
            for (int o = offset; o + def.Size <= offset + size; o += def.Size)
                yield return o;
        }
    }

    public IEnumerable<JsonObject> All(uint name)
    {
        foreach (int o in Objects(name))
            if (Object(name, o) is { } node) yield return node;
    }

    public JsonObject? Object(uint name, int offset, int depth = 0)
    {
        if (_struct(name) is not { } def || offset < 0 || offset + (long)def.Size > _data.Length) return null;
        var node = new JsonObject { ["_struct"] = Hex(name) };
        if (depth > MaxDepth) return node;
        foreach (var m in def.Members)
        {
            if (m.Name == 0x100) continue;
            node[FieldNames.Of(m.Name)] = Value(def, m, offset + m.Offset, depth);
        }
        return node;
    }

    private uint U32(int o) => o >= 0 && o + 4 <= _data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(o)) : 0;
    private ushort U16(int o) => o >= 0 && o + 2 <= _data.Length ? BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(o)) : (ushort)0;
    private ulong U64(int o) => o >= 0 && o + 8 <= _data.Length ? BinaryPrimitives.ReadUInt64LittleEndian(_data.AsSpan(o)) : 0;
    private float F32(int o) => BitConverter.UInt32BitsToSingle(U32(o));
    private byte U8(int o) => o >= 0 && o < _data.Length ? _data[o] : (byte)0;

    public static string Hex(uint v) => v.ToString("x8", CultureInfo.InvariantCulture);

    public static float Half(ushort h) => (float)BitConverter.UInt16BitsToHalf(h);

    private int ElementSize(SchemaMember element) => (element.Type & 0xff) switch
    {
        0x01 or 0x10 or 0x11 or 0x60 => 1,
        0x12 or 0x13 or 0x20 or 0x61 => 2,
        0x14 or 0x15 or 0x4a or 0x4d or 0x21 or 0x62 => 4,
        0x08 or 0x4f or 0x07 or 0x16 or 0x17 or 0x30 or 0x42 => 8,
        0x32 => 12,
        0x31 or 0x33 or 0x34 or 0x44 or 0x52 => 16,
        0x35 => 48,
        0x36 => 64,
        0x05 => _struct(element.Reference)?.Size ?? 0,
        _ => 0,
    };

    private JsonNode? Elements(SchemaStruct def, SchemaMember m, int at, int count, int depth)
    {
        int index = (int)(m.Type >> 16);
        if (index < 0 || index >= def.Members.Count) return new JsonArray();
        var element = def.Members[index];
        int size = ElementSize(element);
        if (size <= 0 || count is < 0 or > 100_000 || at < 0 || at + (long)count * size > _data.Length) return new JsonArray();
        var list = new JsonArray();
        for (int k = 0; k < count; k++) list.Add(Value(def, element, at + k * size, depth));
        return list;
    }

    private JsonNode? Value(SchemaStruct def, SchemaMember m, int p, int depth)
    {
        switch (m.Type & 0xff)
        {
            case 0x01: return U8(p) != 0;
            case 0x10: return (sbyte)U8(p);
            case 0x11 or 0x60: return U8(p);
            case 0x12: return (short)U16(p);
            case 0x13 or 0x61: return U16(p);
            case 0x14: return (int)U32(p);
            case 0x15 or 0x4a or 0x4d or 0x62: return U32(p);
            case 0x16: return (long)U64(p);
            case 0x17: return U64(p);
            case 0x20: return Half(U16(p));
            case 0x21: return F32(p);
            case 0x30: return new JsonArray(F32(p), F32(p + 4));
            case 0x32 or 0x33: return new JsonArray(F32(p), F32(p + 4), F32(p + 8));
            case 0x31 or 0x34: return new JsonArray(F32(p), F32(p + 4), F32(p + 8), F32(p + 12));
            case 0x08 or 0x4f: return U64(p).ToString("x16", CultureInfo.InvariantCulture);
            case 0x05: return Object(m.Reference, p, depth + 1);
            case 0x07:
                return _locate(U64(p)) is var (block, target) ? Object(m.Reference != 0 ? m.Reference : block, target, depth + 1) : null;
            case 0x5c: return _locate(U64(p + 8)) is var (_, a5c) ? Elements(def, m, a5c, (int)U32(p), depth) : new JsonArray();
            case 0x52: return _locate(U64(p)) is var (_, a52) ? Elements(def, m, a52, U16(p + 8), depth) : new JsonArray();
            case 0x50: return Elements(def, m, p, (int)m.Reference, depth);
            case 0x53:
                {
                    int index = (int)(m.Type >> 16);
                    int size = index >= 0 && index < def.Members.Count ? ElementSize(def.Members[index]) : 0;
                    int count = size > 0 ? (int)Math.Min(U32(p + (int)m.Reference * size), m.Reference) : 0;
                    return Elements(def, m, p, count, depth);
                }
            case 0x71:
                {
                    int n = U16(p + 16);
                    if (_locate(U64(p + 8)) is not var (h, at) || _struct(h) is not { Size: > 0 } entry || n > 100_000) return new JsonArray();
                    var list = new JsonArray();
                    for (int k = 0; k < n; k++) list.Add(Object(h, at + k * entry.Size, depth + 1));
                    return list;
                }
            case 0x73:
                {
                    int capacity = (int)U32(p);
                    if (U32(p + 4) == 0 || _locate(U64(p + 8)) is not var (h, at) || _struct(h) is not { Size: > 0 } entry || capacity > 200_000) return new JsonArray();
                    var key = MetaReader.Member(entry, MapKey) ?? (entry.Members.Count > 0 ? entry.Members[0] : null);
                    var list = new JsonArray();
                    for (int k = 0; k < capacity; k++)
                    {
                        int o = at + k * entry.Size;
                        if (o + entry.Size > _data.Length) break;
                        bool used = key is { } km ? (km.Type & 0xff) is 0x16 or 0x17 or 0x08 or 0x4f ? U64(o + km.Offset) != 0 : U32(o + km.Offset) != 0 : U32(o) != 0;
                        if (used && Object(h, o, depth + 1) is { } pair) list.Add(Pair(pair));
                    }
                    return list;
                }
            case 0x75:
                {
                    if (_locate(U64(p + 8)) is not var (h, at) || _struct(h) is not { Size: > 0 } group) return new JsonArray();
                    int groups = (int)Math.Clamp(U32(p), 1, 4096);
                    var list = new JsonArray();
                    for (int g = 0; g < groups && at + (long)(g + 1) * group.Size <= _data.Length; g++)
                    {
                        if (Object(h, at + g * group.Size, depth + 1) is not { } table) break;
                        if (table[FieldNames.Of(MapControl)] is not JsonArray control || table[FieldNames.Of(MapSlots)] is not JsonArray slots) break;
                        for (int k = 0; k < Math.Min(control.Count, slots.Count); k++)
                            if (control[k]?.GetValue<byte>() < 0x80 && slots[k] is JsonObject slot) list.Add(Pair(slot));
                    }
                    return list;
                }
            case 0x63 or 0x64 or 0x65 or 0x68:
                {
                    int word = (m.Type & 0xff) switch { 0x63 => 1, 0x64 => 2, 0x65 => 4, _ => 8 };
                    int bits = m.Reference == 0 ? 256 : (int)Math.Min(m.Reference, 4096);
                    int bytes = Math.Clamp((bits + word * 8 - 1) / (word * 8), 1, 64) * word;
                    var sb = new StringBuilder();
                    for (int k = bytes - 1; k >= 0; k--) sb.Append(U8(p + k).ToString("x2", CultureInfo.InvariantCulture));
                    return sb.ToString();
                }
            case 0x42: return _locate(U64(p)) is var (_, text) ? Text(text, 4096) : null;
            case 0x44:
                {
                    byte last = U8(p + 15);
                    if ((last & 0x80) != 0) return Text(p, Math.Min(last & 0x7f, 15));
                    return _locate(U64(p)) is var (_, s) ? Text(s, Math.Min((int)U16(p + 8), 65536)) : null;
                }
            default:
                return null;
        }
    }

    private static JsonObject Pair(JsonObject entry)
    {
        var key = entry[FieldNames.Of(MapKey)];
        var value = entry[FieldNames.Of(MapValue)];
        entry.Remove(FieldNames.Of(MapKey));
        entry.Remove(FieldNames.Of(MapValue));
        return new JsonObject { ["key"] = key, ["value"] = value };
    }

    private string Text(int at, int max)
    {
        if (at < 0 || at >= _data.Length) return "";
        int end = at, limit = (int)Math.Min(_data.Length, (long)at + max);
        while (end < limit && _data[end] != 0) end++;
        return Encoding.UTF8.GetString(_data, at, end - at);
    }

    public static long? Integer(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<uint>(out var a)) return a;
        if (v.TryGetValue<int>(out var b)) return b;
        if (v.TryGetValue<ushort>(out var c)) return c;
        if (v.TryGetValue<short>(out var d)) return d;
        if (v.TryGetValue<byte>(out var e)) return e;
        if (v.TryGetValue<sbyte>(out var f)) return f;
        if (v.TryGetValue<long>(out var g)) return g;
        if (v.TryGetValue<ulong>(out var h)) return (long)h;
        if (v.TryGetValue<bool>(out var i)) return i ? 1 : 0;
        return null;
    }

    public static uint? U(JsonNode? node) => Integer(node) is { } v ? (uint)v : null;

    public static float? F(JsonNode? node) => node is JsonValue v && v.TryGetValue<float>(out var f) ? f : Integer(node) is { } u ? u : null;

    public static ulong? U64Of(JsonNode? node) => node is JsonValue v && v.TryGetValue<ulong>(out var u) ? u : node is JsonValue s && s.TryGetValue<string>(out var t) && ulong.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : U(node);

    public static IEnumerable<JsonNode?> Items(JsonNode? node) => node is JsonArray a ? a : [];
}
