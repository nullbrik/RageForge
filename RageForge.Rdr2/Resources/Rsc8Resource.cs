/* RAGEFORGE - RSC8 Resource */

using System.Buffers.Binary;
using System.Text;
using RageForge.Rdr2.Rpf8;

namespace RageForge.Rdr2.Resources;

public sealed class Rsc8Resource
{
    public const ulong VirtualBase = 0x50000000;
    public const ulong PhysicalBase = 0x60000000;

    public Rsc8Resource(byte[] data, uint virtualFlags, uint physicalFlags)
    {
        Data = data;
        VirtualFlags = virtualFlags;
        PhysicalFlags = physicalFlags;
        VirtualSize = (int)Math.Min(virtualFlags & ~0xFu, (uint)data.Length);
    }

    public byte[] Data { get; }
    public uint VirtualFlags { get; }
    public uint PhysicalFlags { get; }
    public int VirtualSize { get; }
    public int Version => (int)((VirtualFlags & 0xF) << 4 | PhysicalFlags & 0xF);

    public static Rsc8Resource FromFile(byte[] file)
    {
        if (!Rsc8Header.TryRead(file, out var header))
            throw new InvalidDataException("not an RSC8 resource.");
        long expected = (long)(header.VirtualFlags & ~0xFu) + (header.PhysicalFlags & ~0xFu);
        if (file.Length - Rsc8Header.Size < expected)
            throw new InvalidDataException($"RSC8 file holds {file.Length - Rsc8Header.Size} bytes, expected {expected} (compressed resources are not supported).");
        return new Rsc8Resource(file[Rsc8Header.Size..], header.VirtualFlags, header.PhysicalFlags);
    }

    public byte[] ToFile()
    {
        var file = new byte[Rsc8Header.Size + Data.Length];
        Rsc8Header.Write(file, Version, VirtualFlags, PhysicalFlags);
        Data.CopyTo(file, Rsc8Header.Size);
        return file;
    }

    public int? Offset(ulong pointer)
    {
        if (pointer == 0)
            return null;
        long offset;
        if ((pointer & VirtualBase) == VirtualBase)
            offset = (long)(pointer & 0x0FFFFFFF);
        else if ((pointer & PhysicalBase) == PhysicalBase)
            offset = (long)(pointer & 0x1FFFFFFF) + VirtualSize;
        else
            return null;
        return offset < Data.Length ? (int)offset : null;
    }

    public bool IsValid(ulong pointer) => Offset(pointer) is not null;

    public ReadOnlySpan<byte> Span(ulong pointer, int length)
    {
        int offset = Offset(pointer) ?? throw new InvalidDataException($"invalid resource pointer 0x{pointer:x}.");
        if (length < 0 || offset + (long)length > Data.Length)
            throw new InvalidDataException($"resource read of {length} bytes at 0x{pointer:x} runs past the data.");
        return Data.AsSpan(offset, length);
    }

    public ReadOnlySpan<byte> SpanUpTo(ulong pointer, int length)
    {
        int offset = Offset(pointer) ?? throw new InvalidDataException($"invalid resource pointer 0x{pointer:x}.");
        return Data.AsSpan(offset, Math.Min(length, Data.Length - offset));
    }

    public byte U8(ulong pointer) => Span(pointer, 1)[0];
    public ushort U16(ulong pointer) => BinaryPrimitives.ReadUInt16LittleEndian(Span(pointer, 2));
    public uint U32(ulong pointer) => BinaryPrimitives.ReadUInt32LittleEndian(Span(pointer, 4));
    public ulong U64(ulong pointer) => BinaryPrimitives.ReadUInt64LittleEndian(Span(pointer, 8));
    public float F32(ulong pointer) => BinaryPrimitives.ReadSingleLittleEndian(Span(pointer, 4));

    public string? String(ulong pointer)
    {
        if (Offset(pointer) is not { } offset)
            return null;
        int end = Array.IndexOf(Data, (byte)0, offset);
        if (end < 0) end = Data.Length;
        return Encoding.ASCII.GetString(Data, offset, end - offset);
    }
}
