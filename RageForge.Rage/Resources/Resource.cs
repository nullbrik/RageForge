/* RAGEFORGE - Resource */

using System.Buffers.Binary;
using System.Text;

namespace RageForge.Rage.Resources;

public interface IResource
{
    int? Version { get; }
    ReadOnlyMemory<byte> System { get; }
    ReadOnlyMemory<byte> Graphics { get; }
}

public enum ResourcePage : byte
{
    None,
    System,
    Graphics,
}

public static class ResourcePointer
{
    public const ulong SystemBase = 0x50000000;
    public const ulong GraphicsBase = 0x60000000;
    private const ulong OffsetMask = 0x0FFFFFFF;

    public static ResourcePage PageOf(ulong pointer) => (pointer >> 28) switch
    {
        5 => ResourcePage.System,
        6 => ResourcePage.Graphics,
        _ => ResourcePage.None,
    };

    public static int OffsetOf(ulong pointer) => (int)(pointer & OffsetMask);

    public static ulong ToSystem(int offset) => SystemBase | ((ulong)offset & OffsetMask);

    public static ulong ToGraphics(int offset) => GraphicsBase | ((ulong)offset & OffsetMask);
}

public sealed class ResourcePages : IResource
{
    public ResourcePages(byte[] system, byte[] graphics, int? version = null)
    {
        System = system;
        Graphics = graphics;
        Version = version;
    }

    public int? Version { get; }
    public ReadOnlyMemory<byte> System { get; }
    public ReadOnlyMemory<byte> Graphics { get; }

    public static ResourcePages FromContiguous(byte[] data, int systemSize, int? version = null)
    {
        if (systemSize < 0 || systemSize > data.Length)
            throw new InvalidDataException($"system size {systemSize} is outside the {data.Length}-byte resource.");
        return new ResourcePages(data[..systemSize], data[systemSize..], version);
    }
}

public static class ResourceReader
{
    private const int MaxStringLength = 4096;

    public static bool TryResolve(this IResource resource, ulong pointer, int length, out ReadOnlySpan<byte> span)
    {
        span = default;
        var page = ResourcePointer.PageOf(pointer) switch
        {
            ResourcePage.System => resource.System.Span,
            ResourcePage.Graphics => resource.Graphics.Span,
            _ => default,
        };
        int offset = ResourcePointer.OffsetOf(pointer);
        if (length < 0 || page.IsEmpty || (long)offset + length > page.Length)
            return false;
        span = page.Slice(offset, length);
        return true;
    }

    public static ReadOnlySpan<byte> Span(this IResource resource, ulong pointer, int length) =>
        resource.TryResolve(pointer, length, out var span)
            ? span
            : throw new InvalidDataException($"resource pointer 0x{pointer:x} with {length} bytes is outside its page.");

    public static byte U8(this IResource resource, ulong pointer) => resource.Span(pointer, 1)[0];

    public static ushort U16(this IResource resource, ulong pointer) => BinaryPrimitives.ReadUInt16LittleEndian(resource.Span(pointer, 2));

    public static uint U32(this IResource resource, ulong pointer) => BinaryPrimitives.ReadUInt32LittleEndian(resource.Span(pointer, 4));

    public static ulong U64(this IResource resource, ulong pointer) => BinaryPrimitives.ReadUInt64LittleEndian(resource.Span(pointer, 8));

    public static float F32(this IResource resource, ulong pointer) => BinaryPrimitives.ReadSingleLittleEndian(resource.Span(pointer, 4));

    public static string? CString(this IResource resource, ulong pointer)
    {
        if (!resource.TryResolve(pointer, 0, out _))
            return null;
        var page = ResourcePointer.PageOf(pointer) == ResourcePage.System ? resource.System.Span : resource.Graphics.Span;
        var tail = page[ResourcePointer.OffsetOf(pointer)..];
        int end = tail.IndexOf((byte)0);
        if (end < 0)
            end = tail.Length;
        return Encoding.ASCII.GetString(tail[..Math.Min(end, MaxStringLength)]);
    }
}
