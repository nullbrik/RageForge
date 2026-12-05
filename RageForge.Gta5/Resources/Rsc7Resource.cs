/* RAGEFORGE - RSC7 Resource */

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using RageForge.Gta5.Rpf7;

namespace RageForge.Gta5.Resources;

public sealed class Rsc7Resource
{
    public const ulong SystemBase = 0x50000000;
    public const ulong GraphicsBase = 0x60000000;

    public Rsc7Resource(byte[] data, uint systemFlags, uint graphicsFlags)
    {
        SystemFlags = systemFlags;
        GraphicsFlags = graphicsFlags;
        Version = Rpf7ResourceFlags.Version(systemFlags, graphicsFlags);
        int systemSize = Math.Min(Rpf7ResourceFlags.PageSize(systemFlags), data.Length);
        System = new ArraySegment<byte>(data, 0, systemSize);
        Graphics = new ArraySegment<byte>(data, systemSize, data.Length - systemSize);
    }

    public uint SystemFlags { get; }
    public uint GraphicsFlags { get; }
    public int Version { get; }
    public ArraySegment<byte> System { get; }
    public ArraySegment<byte> Graphics { get; }

    public static Rsc7Resource FromEntry(Rpf7Archive archive, Rpf7Entry entry) =>
        new(archive.ReadResourceData(entry), entry.SystemFlags, entry.GraphicsFlags);

    public static Rsc7Resource FromFile(byte[] file)
    {
        if (file.Length < Rpf7ResourceFlags.HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(file) != Rpf7ResourceFlags.Rsc7Magic)
            throw new InvalidDataException("not an RSC7 resource.");
        uint sys = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8));
        uint gfx = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(12));
        long total = (long)Rpf7ResourceFlags.PageSize(sys) + Rpf7ResourceFlags.PageSize(gfx);
        if (total > Array.MaxLength)
            throw new InvalidDataException($"RSC7 resource claims {total} bytes.");
        int size = (int)total;
        var data = new byte[size];
        using var input = new MemoryStream(file, Rpf7ResourceFlags.HeaderSize, file.Length - Rpf7ResourceFlags.HeaderSize);
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        int read = 0;
        while (read < size && inflate.Read(data, read, size - read) is var n and > 0)
            read += n;
        if (read != size)
            throw new InvalidDataException($"RSC7 payload inflated to {read} bytes, expected {size}.");
        return new Rsc7Resource(data, sys, gfx);
    }

    public byte[] ToFile()
    {
        using var output = new MemoryStream();
        var header = new byte[Rpf7ResourceFlags.HeaderSize];
        Rpf7ResourceFlags.WriteHeader(header, SystemFlags, GraphicsFlags);
        output.Write(header);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(System);
            deflate.Write(Graphics);
        }
        return output.ToArray();
    }

    public bool TryResolve(ulong pointer, out ArraySegment<byte> block, out int offset)
    {
        offset = (int)(pointer & 0x0FFFFFFF);
        block = (pointer >> 28) switch
        {
            5 => System,
            6 => Graphics,
            _ => ArraySegment<byte>.Empty,
        };
        return block.Count > 0 && offset < block.Count;
    }

    public ReadOnlySpan<byte> Span(ulong pointer, int length)
    {
        if (!TryResolve(pointer, out var block, out int offset))
            throw new InvalidDataException($"invalid resource pointer 0x{pointer:x}.");
        return block.AsSpan(offset, Math.Min(length, block.Count - offset));
    }

    public ushort U16(ulong pointer) => BinaryPrimitives.ReadUInt16LittleEndian(Exact(pointer, 2));

    public uint U32(ulong pointer) => BinaryPrimitives.ReadUInt32LittleEndian(Exact(pointer, 4));

    public ulong U64(ulong pointer) => BinaryPrimitives.ReadUInt64LittleEndian(Exact(pointer, 8));

    private ReadOnlySpan<byte> Exact(ulong pointer, int length)
    {
        var span = Span(pointer, length);
        return span.Length == length ? span : throw new InvalidDataException($"resource read of {length} bytes at 0x{pointer:x} runs past its page.");
    }

    public byte U8(ulong pointer) => Span(pointer, 1)[0];

    public string? String(ulong pointer)
    {
        if (!TryResolve(pointer, out var block, out int offset))
            return null;
        var tail = block.AsSpan(offset);
        int end = tail.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? tail : tail[..end]);
    }
}
