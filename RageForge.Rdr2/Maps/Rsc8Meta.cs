/* RAGEFORGE - RSC8 Meta */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Rage.Meta;
using RageForge.Rdr2.Resources;

namespace RageForge.Rdr2.Maps;

public readonly record struct Rsc8MetaField(uint Name, int Offset, byte Type, ushort Reference, uint TypeName);

public sealed record Rsc8MetaClass(uint Name, int Size, IReadOnlyList<Rsc8MetaField> Entries)
{
    public Rsc8MetaField? Field(uint name)
    {
        foreach (var e in Entries)
            if (e.Name == name && e.Name != Rsc8Meta.ArrayInfo)
                return e;
        return null;
    }
}

public sealed class Rsc8Meta : IMetaDocument
{
    public const uint Magic = 0x50524430;
    public const uint ArrayInfo = 0x100;
    public const byte StructureType = 0x05;
    public const byte PointerType = 0x07;
    public const byte ArrayType = 0x52;
    public const int ClassSize = 0x20;
    public const int FieldSize = 0x10;
    public const int BlockSize = 0x10;
    private const int MaxItems = 0x10000;

    private readonly Dictionary<uint, Rsc8MetaClass> _classes;

    private Rsc8Meta(Dictionary<uint, Rsc8MetaClass> classes, List<MetaBlock> blocks, int rootBlock)
    {
        _classes = classes;
        Blocks = blocks;
        RootBlock = rootBlock;
    }

    public IReadOnlyList<MetaBlock> Blocks { get; }
    public int RootBlock { get; }
    public IReadOnlyCollection<Rsc8MetaClass> Classes => _classes.Values;

    public static Rsc8Meta Read(Rsc8Resource r)
    {
        ulong root = Rsc8Resource.VirtualBase;
        if (r.U32(root + 0x10) != Magic)
            throw new InvalidDataException("not a meta resource.");
        int rootBlock = (int)r.U32(root + 0x20) - 1;
        int classCount = r.U16(root + 0x48);
        int blockCount = r.U16(root + 0x4C);
        if (classCount > MaxItems || blockCount > MaxItems)
            throw new InvalidDataException($"meta claims {classCount} classes and {blockCount} blocks.");
        var classes = new Dictionary<uint, Rsc8MetaClass>();
        ulong classList = r.U64(root + 0x28);
        for (int i = 0; i < classCount; i++)
        {
            ulong c = classList + (ulong)(i * ClassSize);
            uint name = r.U32(c);
            ulong entries = r.U64(c + 0x10);
            int size = (int)r.U32(c + 0x18);
            int count = r.U16(c + 0x1E);
            var fields = new Rsc8MetaField[count];
            for (int j = 0; j < count; j++)
            {
                var e = r.Span(entries + (ulong)(j * FieldSize), FieldSize);
                fields[j] = new Rsc8MetaField(
                    BinaryPrimitives.ReadUInt32LittleEndian(e),
                    BinaryPrimitives.ReadInt32LittleEndian(e[4..]),
                    e[8],
                    BinaryPrimitives.ReadUInt16LittleEndian(e[10..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(e[12..]));
            }
            classes[name] = new Rsc8MetaClass(name, size, fields);
        }
        var blocks = new List<MetaBlock>(blockCount);
        ulong blockList = r.U64(root + 0x38);
        for (int i = 0; i < blockCount; i++)
        {
            ulong b = blockList + (ulong)(i * BlockSize);
            uint type = r.U32(b);
            int length = (int)r.U32(b + 4);
            ulong data = r.U64(b + 8);
            blocks.Add(new MetaBlock(type, length > 0 && r.IsValid(data) ? r.Span(data, length).ToArray() : ReadOnlyMemory<byte>.Empty));
        }
        if (rootBlock < 0 || rootBlock >= blocks.Count)
            throw new InvalidDataException($"meta root block {rootBlock + 1} does not exist.");
        return new Rsc8Meta(classes, blocks, rootBlock);
    }

    public Rsc8MetaClass? Class(uint name) => _classes.GetValueOrDefault(name);

    public MetaStruct? Struct(uint name) => Class(name) is { } c
        ? new MetaStruct(c.Name, c.Size, [.. c.Entries.Where(e => e.Name != ArrayInfo).Select(e => new MetaMember(e.Name, e.Offset, e.Type, e.TypeName))])
        : null;

    public static MetaRef Decode(ulong reference) => new((int)(reference & 0xFFFF) - 1, (int)((reference >> 20) & 0xFFFFF));

    public MetaRef? Resolve(ulong reference)
    {
        var at = Decode(reference);
        return at.Block >= 0 && at.Block < Blocks.Count && at.Offset < Blocks[at.Block].Data.Length ? at : null;
    }

    public Rsc8MetaObject? Root => Object(new MetaRef(RootBlock, 0));

    public Rsc8MetaObject? Object(MetaRef at, Rsc8MetaClass? type = null)
    {
        if (at.Block < 0 || at.Block >= Blocks.Count) return null;
        type ??= Class(Blocks[at.Block].Struct);
        if (type is null || at.Offset < 0 || (long)at.Offset + type.Size > Blocks[at.Block].Data.Length) return null;
        return new Rsc8MetaObject(this, type, at);
    }
}

public readonly struct Rsc8MetaObject
{
    private readonly Rsc8Meta _meta;

    internal Rsc8MetaObject(Rsc8Meta meta, Rsc8MetaClass type, MetaRef at)
    {
        _meta = meta;
        Type = type;
        At = at;
    }

    public Rsc8MetaClass Type { get; }
    public MetaRef At { get; }

    public bool Has(uint field) => Type.Field(field) is not null;

    private ReadOnlySpan<byte> Field(uint field, int length)
    {
        if (Type.Field(field) is not { } f || f.Offset < 0 || (long)f.Offset + length > Type.Size) return default;
        return _meta.Blocks[At.Block].Data.Span.Slice(At.Offset + f.Offset, length);
    }

    public byte U8(uint field, byte fallback = 0) => Field(field, 1) is { Length: 1 } s ? s[0] : fallback;

    public uint U32(uint field, uint fallback = 0) => Field(field, 4) is { Length: 4 } s ? BinaryPrimitives.ReadUInt32LittleEndian(s) : fallback;

    public int I32(uint field, int fallback = 0) => Field(field, 4) is { Length: 4 } s ? BinaryPrimitives.ReadInt32LittleEndian(s) : fallback;

    public ulong U64(uint field) => Field(field, 8) is { Length: 8 } s ? BinaryPrimitives.ReadUInt64LittleEndian(s) : 0;

    public float F32(uint field, float fallback = 0) => Field(field, 4) is { Length: 4 } s ? BinaryPrimitives.ReadSingleLittleEndian(s) : fallback;

    public Vector3 Vec3(uint field) => Field(field, 12) is { Length: 12 } s
        ? new Vector3(BinaryPrimitives.ReadSingleLittleEndian(s), BinaryPrimitives.ReadSingleLittleEndian(s[4..]), BinaryPrimitives.ReadSingleLittleEndian(s[8..]))
        : Vector3.Zero;

    public Vector4 Vec4(uint field) => Field(field, 16) is { Length: 16 } s
        ? new Vector4(BinaryPrimitives.ReadSingleLittleEndian(s), BinaryPrimitives.ReadSingleLittleEndian(s[4..]),
            BinaryPrimitives.ReadSingleLittleEndian(s[8..]), BinaryPrimitives.ReadSingleLittleEndian(s[12..]))
        : Vector4.Zero;

    public Rsc8MetaObject? Struct(uint field)
    {
        if (Type.Field(field) is not { Type: Rsc8Meta.StructureType } f || _meta.Class(f.TypeName) is not { } type) return null;
        if (f.Offset < 0 || (long)f.Offset + type.Size > Type.Size) return null;
        return _meta.Object(new MetaRef(At.Block, At.Offset + f.Offset), type);
    }

    public byte[] Items(uint field, int size)
    {
        if (size <= 0 || Type.Field(field) is not { Type: Rsc8Meta.ArrayType }) return [];
        var array = Field(field, 12);
        if (array.Length < 12) return [];
        ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(array);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(array[8..]);
        if (count == 0 || pointer == 0) return [];
        var at = Rsc8Meta.Decode(pointer);
        if (at.Block < 0 || at.Block >= _meta.Blocks.Count || at.Offset < 0) return [];
        uint kind = _meta.Blocks[at.Block].Struct;
        var result = new byte[count * size];
        int done = 0, block = at.Block, offset = at.Offset;
        while (done < result.Length && block < _meta.Blocks.Count && _meta.Blocks[block].Struct == kind)
        {
            var data = _meta.Blocks[block].Data.Span;
            if (offset > data.Length) break;
            int take = Math.Min(result.Length - done, Math.Max(0, data.Length - offset) / size * size);
            data.Slice(offset, take).CopyTo(result.AsSpan(done));
            done += take;
            block++;
            offset = 0;
        }
        return done == result.Length ? result : result[..done];
    }

    public List<uint> U32s(uint field)
    {
        var bytes = Items(field, 4);
        var result = new List<uint>(bytes.Length / 4);
        for (int i = 0; i + 4 <= bytes.Length; i += 4)
            result.Add(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)));
        return result;
    }

    public List<Rsc8MetaObject> Objects(uint field)
    {
        var result = new List<Rsc8MetaObject>();
        if (Type.Field(field) is not { Type: Rsc8Meta.ArrayType } f || f.Reference >= Type.Entries.Count) return result;
        var element = Type.Entries[f.Reference];
        var array = Field(field, 12);
        if (array.Length < 12) return result;
        ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(array);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(array[8..]);
        if (count == 0 || pointer == 0) return result;
        var at = Rsc8Meta.Decode(pointer);
        if (at.Block < 0 || at.Block >= _meta.Blocks.Count) return result;
        if (element.Type == Rsc8Meta.PointerType)
        {
            var data = _meta.Blocks[at.Block].Data.Span;
            for (int i = 0; i < count && at.Offset + (i + 1) * 8 <= data.Length; i++)
                if (_meta.Resolve(BinaryPrimitives.ReadUInt64LittleEndian(data[(at.Offset + i * 8)..])) is { } target && _meta.Object(target) is { } o)
                    result.Add(o);
        }
        else if (element.Type == Rsc8Meta.StructureType && _meta.Class(element.TypeName) is { Size: > 0 } type)
        {
            int block = at.Block, offset = at.Offset;
            while (result.Count < count && block < _meta.Blocks.Count && _meta.Blocks[block].Struct == type.Name)
            {
                for (; offset + type.Size <= _meta.Blocks[block].Data.Length && result.Count < count; offset += type.Size)
                    result.Add(new Rsc8MetaObject(_meta, type, new MetaRef(block, offset)));
                block++;
                offset = 0;
            }
        }
        return result;
    }
}
