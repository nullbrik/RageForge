/* RAGEFORGE - PSO Access */

using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace RageForge.Gta6.World;

public static class PsoAccess
{
    public const uint PointerBlock = 7;
    private const byte StructType = 0x05;
    private const byte PointerType = 0x07;
    private const byte ShortArrayType = 0x52;
    private const byte CountFirstArrayType = 0x5c;
    private const byte StringPointerType = 0x42;
    private const byte InlineStringType = 0x44;
    private const int MaxItems = 100_000;

    public static int? Offset(PsoFile pso, uint structHash, uint member) =>
        pso.Structs.TryGetValue(structHash, out var s) ? s.OffsetOf(member) : null;

    public static int At(PsoFile pso, uint structHash, uint member, int fallback) => Offset(pso, structHash, member) ?? fallback;

    public static Vector3 V3(PsoFile pso, int o) => new(pso.F32(o), pso.F32(o + 4), pso.F32(o + 8));

    public static byte U8(PsoFile pso, int o) => o >= 0 && o < pso.Data.Length ? pso.Data[o] : (byte)0;

    public static List<(uint Struct, int At)> Array(PsoFile pso, int field, int stride, bool countFirst = false)
    {
        var result = new List<(uint, int)>();
        int count = countFirst ? (int)Math.Min(pso.U32(field), int.MaxValue) : pso.U16(field + 8);
        ulong reference = countFirst ? pso.U64(field + 8) : pso.U64(field);
        if (count <= 0 || count > MaxItems || pso.Locate(reference) is not { } target) return result;
        if (target.Struct == PointerBlock)
        {
            for (int k = 0; k < count; k++)
                if (pso.Locate(pso.U64(target.Offset + 8 * k)) is { } element) result.Add(element);
            return result;
        }
        if (stride <= 0 || target.Offset + (long)count * stride > pso.Data.Length) return result;
        for (int k = 0; k < count; k++) result.Add((target.Struct, target.Offset + k * stride));
        return result;
    }

    public static List<(uint Struct, int At)> Member(PsoFile pso, uint structHash, uint member, int obj)
    {
        if (!pso.Structs.TryGetValue(structHash, out var s)) return [];
        int index = -1;
        for (int i = 0; i < s.Members.Count; i++)
            if (s.Members[i].Name == member)
            {
                index = i;
                break;
            }
        if (index < 0) return [];
        var m = s.Members[index];
        byte type = (byte)m.Type;
        if (type is not (ShortArrayType or CountFirstArrayType)) return [];
        int element = (int)(m.Type >> 16);
        bool countFirst = type == CountFirstArrayType;
        if (element < 0 || element >= s.Members.Count) return Array(pso, obj + m.Offset, 0, countFirst);
        var e = s.Members[element];
        byte elementType = (byte)e.Type;
        int count = countFirst ? (int)Math.Min(pso.U32(obj + m.Offset), int.MaxValue) : pso.U16(obj + m.Offset + 8);
        ulong reference = countFirst ? pso.U64(obj + m.Offset + 8) : pso.U64(obj + m.Offset);
        var result = new List<(uint, int)>();
        if (count <= 0 || count > MaxItems || pso.Locate(reference) is not { } target) return result;
        if (elementType == PointerType || target.Struct == PointerBlock)
        {
            for (int k = 0; k < count; k++)
                if (pso.Locate(pso.U64(target.Offset + 8 * k)) is { } item) result.Add(item);
            return result;
        }
        if (elementType != StructType) return result;
        uint hash = e.Reference != 0 ? e.Reference : target.Struct;
        int size = pso.Structs.TryGetValue(hash, out var es) ? es.Size : 0;
        if (size <= 0 || target.Offset + (long)count * size > pso.Data.Length) return result;
        for (int k = 0; k < count; k++) result.Add((hash, target.Offset + k * size));
        return result;
    }

    public static int Count(PsoFile pso, uint structHash, uint member, int obj)
    {
        if (!pso.Structs.TryGetValue(structHash, out var s)) return 0;
        foreach (var m in s.Members)
            if (m.Name == member)
                return (byte)m.Type switch
                {
                    CountFirstArrayType => (int)Math.Min(pso.U32(obj + m.Offset), int.MaxValue),
                    ShortArrayType => pso.U16(obj + m.Offset + 8),
                    _ => 0,
                };
        return 0;
    }

    public static string? Text(PsoFile pso, uint structHash, uint member, int obj)
    {
        if (!pso.Structs.TryGetValue(structHash, out var s)) return null;
        foreach (var m in s.Members)
            if (m.Name == member)
                return (byte)m.Type switch
                {
                    InlineStringType => AtString(pso, obj + m.Offset),
                    StringPointerType => CString(pso, pso.Resolve(pso.U64(obj + m.Offset)), 4096),
                    _ => null,
                };
        return null;
    }

    public static string? AtString(PsoFile pso, int at)
    {
        if (at < 0 || at + 16 > pso.Data.Length) return null;
        byte last = pso.Data[at + 15];
        if ((last & 0x80) != 0)
        {
            int length = Math.Min(last & 0x7f, 15);
            return Clean(pso.Data.AsSpan(at, length));
        }
        return CString(pso, pso.Resolve(pso.U64(at)), Math.Max((int)pso.U16(at + 8), 1));
    }

    public static string? CString(PsoFile pso, int? at, int max)
    {
        if (at is not { } o || o < 0 || o >= pso.Data.Length) return null;
        return Clean(pso.Data.AsSpan(o, Math.Min(max, pso.Data.Length - o)));
    }

    private static string? Clean(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        if (end >= 0) bytes = bytes[..end];
        return bytes.Length == 0 ? null : Encoding.UTF8.GetString(bytes);
    }

    public static IReadOnlyDictionary<uint, PsoEnumValue[]> Enums(byte[] data)
    {
        var result = new Dictionary<uint, PsoEnumValue[]>();
        for (int o = 0; o + 8 <= data.Length;)
        {
            uint magic = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(o));
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(o + 4));
            if (size < 8 || o + (long)size > data.Length) break;
            if (magic == BinaryPrimitives.ReadUInt32BigEndian("LENM"u8)) ReadEnums(data.AsSpan(o + 8, size - 8), result);
            o += size;
        }
        return result;
    }

    private static void ReadEnums(ReadOnlySpan<byte> e, Dictionary<uint, PsoEnumValue[]> result)
    {
        var headers = new List<(uint Hash, int Count)>();
        int k = 0;
        while (k + 24 <= e.Length && IsMarker(e.Slice(k + 8, 8)))
        {
            headers.Add(((uint)BinaryPrimitives.ReadUInt64LittleEndian(e[k..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(e[(k + 16)..])));
            k += 24;
        }
        foreach (var (hash, count) in headers)
        {
            var values = new List<PsoEnumValue>(Math.Min(count, 4096));
            for (int i = 0; i < count && k + 16 <= e.Length; i++, k += 16)
                values.Add(new PsoEnumValue(BinaryPrimitives.ReadInt64LittleEndian(e[k..]), BinaryPrimitives.ReadUInt32LittleEndian(e[(k + 8)..])));
            result.TryAdd(hash, [.. values]);
        }
    }

    private static bool IsMarker(ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
            if (b != 0xee) return false;
        return true;
    }

    public static uint? EnumName(IReadOnlyDictionary<uint, PsoEnumValue[]> enums, uint enumHash, long value)
    {
        if (!enums.TryGetValue(enumHash, out var values)) return null;
        foreach (var v in values)
            if (v.Value == value) return v.Name;
        return null;
    }
}
