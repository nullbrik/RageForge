/* RAGEFORGE - RDR2 Texture */

using System.Buffers.Binary;
using RageForge.Core.Imaging;

namespace RageForge.Rdr2.Resources;

public enum Rdr2TextureDimension : byte
{
    Texture2D = 1,
    Cube = 2,
    Volume = 3,
}

public sealed class Rdr2Texture
{
    public const int BaseSize = 0x50;
    public const int FullSize = 0xB0;

    private readonly Rsc8Resource? _resource;
    private readonly ulong _data;

    private Rdr2Texture(Rsc8Resource? resource, ulong data)
    {
        _resource = resource;
        _data = data;
    }

    public required string Name { get; init; }
    public uint Flags { get; init; }
    public ushort Width { get; init; }
    public ushort Height { get; init; }
    public ushort Depth { get; init; }
    public Rdr2TextureDimension Dimension { get; init; }
    public byte Format { get; init; }
    public byte TileMode { get; init; }
    public byte Mips { get; init; }
    public uint BlockCount { get; init; }
    public uint BlockStride { get; init; }

    public bool HasData => _resource is not null && _data != 0 && _resource.IsValid(_data);
    public string FormatName => Rdr2TextureFormats.Name(Format);
    public TexelFormat Texel => Rdr2TextureFormats.Texel(Format);
    public bool Decodable => HasData && Texel != TexelFormat.Unknown && Width > 0 && Height > 0;
    public int Slices => Dimension == Rdr2TextureDimension.Cube ? Math.Max(6, (int)Depth) : Math.Max(1, (int)Depth);

    public static Rdr2Texture Read(Rsc8Resource r, ulong pointer)
    {
        var b = r.Span(pointer, BaseSize);
        ulong name = BinaryPrimitives.ReadUInt64LittleEndian(b[0x28..]);
        ulong data = BinaryPrimitives.ReadUInt64LittleEndian(b[0x38..]);
        return new Rdr2Texture(data != 0 ? r : null, data)
        {
            Name = r.String(name) ?? $"texture_{pointer:X}",
            BlockCount = BinaryPrimitives.ReadUInt32LittleEndian(b[0x08..]),
            BlockStride = BinaryPrimitives.ReadUInt32LittleEndian(b[0x0C..]),
            Flags = BinaryPrimitives.ReadUInt32LittleEndian(b[0x10..]),
            Width = BinaryPrimitives.ReadUInt16LittleEndian(b[0x18..]),
            Height = BinaryPrimitives.ReadUInt16LittleEndian(b[0x1A..]),
            Depth = BinaryPrimitives.ReadUInt16LittleEndian(b[0x1C..]),
            Dimension = (Rdr2TextureDimension)b[0x1E],
            Format = b[0x1F],
            TileMode = b[0x20],
            Mips = b[0x22],
        };
    }

    public long LevelSize(int level) =>
        Rdr2TextureFormats.LevelSize(Format, Math.Max(1u, (uint)Width >> level), Math.Max(1u, (uint)Height >> level));

    public long SliceSize
    {
        get
        {
            long total = 0;
            for (int m = 0; m < Math.Max(1, (int)Mips); m++)
                total += LevelSize(m);
            return total;
        }
    }

    public IReadOnlyList<byte[]> Levels(int slice = 0)
    {
        if (!HasData)
            throw new InvalidDataException($"{Name}: texture has no pixel data.");
        if (!Rdr2TextureFormats.IsKnown(Format))
            throw new NotSupportedException($"{Name}: unknown texture format 0x{Format:X2}.");
        var levels = new List<byte[]>();
        long offset = SliceSize * slice;
        for (int m = 0; m < Math.Max(1, (int)Mips); m++)
        {
            long size = LevelSize(m);
            if (size > int.MaxValue)
                break;
            var span = _resource!.SpanUpTo(_data + (ulong)offset, (int)size);
            if (span.Length < size)
                break;
            levels.Add(span.ToArray());
            offset += size;
        }
        if (levels.Count == 0)
            throw new InvalidDataException($"{Name}: pixel data runs past the resource.");
        return levels;
    }

    public DecodedImage Decode(uint maxSize = 0)
    {
        if (!Decodable)
            throw new NotSupportedException($"{Name}: format {FormatName} cannot be decoded.");
        var levels = Levels();
        int level = 0;
        while (maxSize > 0 && level + 1 < levels.Count && Math.Max(Width >> level, Height >> level) > maxSize)
            level++;
        uint w = Math.Max(1u, (uint)Width >> level), h = Math.Max(1u, (uint)Height >> level);
        return new DecodedImage(TexelDecoder.ToRgba(Texel, levels[level], w, h), w, h);
    }

    public override string ToString() => $"{Name} {Width}x{Height} {FormatName} mips {Mips}";
}

public static class Rdr2TextureDictionary
{
    public static List<Rdr2Texture> Read(Rsc8Resource r, ulong pointer = Rsc8Resource.VirtualBase)
    {
        var textures = new List<Rdr2Texture>();
        foreach (var p in Rsc8Arrays.Pointers(r, pointer + 0x30))
            if (r.IsValid(p))
                textures.Add(Rdr2Texture.Read(r, p));
        return textures;
    }

    public static List<uint> Hashes(Rsc8Resource r, ulong pointer = Rsc8Resource.VirtualBase) =>
        Rsc8Arrays.U32s(r, pointer + 0x20);
}

public static class Rsc8Arrays
{
    public static (ulong Pointer, int Count) Header(Rsc8Resource r, ulong at)
    {
        var b = r.Span(at, 12);
        return (BinaryPrimitives.ReadUInt64LittleEndian(b), BinaryPrimitives.ReadUInt16LittleEndian(b[8..]));
    }

    public static List<ulong> Pointers(Rsc8Resource r, ulong at)
    {
        var (pointer, count) = Header(r, at);
        var list = new List<ulong>(count);
        if (pointer == 0 || count == 0)
            return list;
        var b = r.Span(pointer, count * 8);
        for (int i = 0; i < count; i++)
            list.Add(BinaryPrimitives.ReadUInt64LittleEndian(b[(i * 8)..]));
        return list;
    }

    public static List<uint> U32s(Rsc8Resource r, ulong at)
    {
        var (pointer, count) = Header(r, at);
        var list = new List<uint>(count);
        if (pointer == 0 || count == 0)
            return list;
        var b = r.Span(pointer, count * 4);
        for (int i = 0; i < count; i++)
            list.Add(BinaryPrimitives.ReadUInt32LittleEndian(b[(i * 4)..]));
        return list;
    }
}
