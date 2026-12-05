/* RAGEFORGE - GTA V Texture */

using RageForge.Core.Imaging;

namespace RageForge.Gta5.Resources;

public sealed class Gta5Texture
{
    public const int BlockLength = 0x90;

    private readonly Rsc7Resource _resource;

    private Gta5Texture(Rsc7Resource resource, string name, uint width, uint height, uint depth, uint stride, uint format, uint levels, ulong dataPointer)
    {
        _resource = resource;
        Name = name;
        Width = width;
        Height = height;
        Depth = depth;
        Stride = stride;
        D3dFormat = format;
        Levels = Math.Max(levels, 1);
        DataPointer = dataPointer;
    }

    public string Name { get; }
    public uint Width { get; }
    public uint Height { get; }
    public uint Depth { get; }
    public uint Stride { get; }
    public uint D3dFormat { get; }
    public uint Levels { get; }
    public ulong DataPointer { get; }
    public TexelFormat Format => Gta5TextureFormats.ToTexel(D3dFormat);
    public string FormatName => Gta5TextureFormats.Name(D3dFormat);
    public bool Decodable => Format != TexelFormat.Unknown && Width > 0 && Height > 0;

    public static Gta5Texture Read(Rsc7Resource r, ulong pointer)
    {
        var name = r.String(r.U64(pointer + 0x28)) ?? string.Empty;
        return new Gta5Texture(r, name,
            r.U16(pointer + 0x50), r.U16(pointer + 0x52), r.U16(pointer + 0x54), r.U16(pointer + 0x56),
            r.U32(pointer + 0x58), r.U8(pointer + 0x5D), r.U64(pointer + 0x70));
    }

    public long LevelSize(int level) => Format.LevelSize(Width >> level, Height >> level);

    public long DataSize()
    {
        long total = 0;
        for (int i = 0; i < Levels; i++)
            total += LevelSize(i);
        return total;
    }

    public byte[] ReadData(int levels)
    {
        long size = 0;
        for (int i = 0; i < Math.Min(levels, (int)Levels); i++)
            size += LevelSize(i);
        var data = new byte[size];
        var available = _resource.Span(DataPointer, (int)size);
        available.CopyTo(data);
        return data;
    }

    public int LevelFor(uint maxDim)
    {
        int level = 0;
        if (maxDim > 0)
            while (level + 1 < Levels && Math.Max(Width >> level, Height >> level) > maxDim)
                level++;
        return level;
    }

    public byte[][] ReadLevels(int first)
    {
        first = Math.Clamp(first, 0, (int)Levels - 1);
        ulong at = DataPointer;
        for (int i = 0; i < first; i++)
            at += (ulong)LevelSize(i);
        uint largest = Math.Max(Math.Max(Width >> first, Height >> first), 1);
        int complete = 1 + (int)Math.Log2(largest);
        var levels = new byte[Math.Min((int)Levels - first, complete)][];
        for (int i = 0; i < levels.Length; i++)
        {
            long size = LevelSize(first + i);
            levels[i] = _resource.Span(at, (int)size).ToArray();
            at += (ulong)size;
        }
        return levels;
    }

    public bool CanReplace =>Gta5TextureEncoder.CanEncode(Format) && Depth <= 1;

    public void Replace(byte[] rgba)
    {
        if (!CanReplace)
            throw new NotSupportedException($"{Name}: format {FormatName} cannot be replaced.");
        var data = Gta5TextureEncoder.Encode(Format, rgba, Width, Height, (int)Levels);
        if (data.Length != DataSize())
            throw new InvalidDataException($"{Name}: encoded {data.Length} bytes, the texture holds {DataSize()}.");
        if (!_resource.TryResolve(DataPointer, out var block, out int offset) || offset + data.Length > block.Count)
            throw new InvalidDataException($"{Name}: pixel data is outside the resource.");
        data.CopyTo(block.AsSpan(offset));
    }

    public DecodedImage Decode() => Decode(0);

    public DecodedImage Decode(uint maxDim)
    {
        if (!Decodable)
            throw new NotSupportedException($"{Name}: format {FormatName} not supported.");
        int level = LevelFor(maxDim);
        long skip = 0;
        for (int i = 0; i < level; i++)
            skip += LevelSize(i);
        uint w = Math.Max(Width >> level, 1), h = Math.Max(Height >> level, 1);
        var data = new byte[LevelSize(level)];
        _resource.Span(DataPointer + (ulong)skip, data.Length).CopyTo(data);
        return new DecodedImage(TexelDecoder.ToRgba(Format, data, w, h), w, h);
    }
}
