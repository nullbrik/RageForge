/* RAGEFORGE - DDS Writer */

using System.Buffers.Binary;
using RageForge.Gta5.Resources;

namespace RageForge.Gta5.Writers;

public static class DdsWriter
{
    private const int HeaderSize = 128;
    private const int Dx10Size = 20;
    private const uint Dx10FourCc = 0x30315844;
    private const uint DxgiBc7 = 98;

    public static byte[] Write(Gta5Texture texture)
    {
        var pixel = PixelFormat(texture.D3dFormat)
            ?? throw new NotSupportedException($"{texture.Name}: format {texture.FormatName} cannot be written as DDS.");
        bool dx10 = texture.D3dFormat == Gta5TextureFormats.Bc7;
        var data = texture.ReadData((int)texture.Levels);
        var file = new byte[HeaderSize + (dx10 ? Dx10Size : 0) + data.Length];
        var h = file.AsSpan();

        BinaryPrimitives.WriteUInt32LittleEndian(h, 0x20534444);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], 124);
        uint flags = 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000;
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], flags);
        BinaryPrimitives.WriteUInt32LittleEndian(h[12..], texture.Height);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], texture.Width);
        BinaryPrimitives.WriteUInt32LittleEndian(h[20..], (uint)texture.LevelSize(0));
        BinaryPrimitives.WriteUInt32LittleEndian(h[28..], texture.Levels);

        BinaryPrimitives.WriteUInt32LittleEndian(h[76..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(h[80..], pixel.Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(h[84..], dx10 ? Dx10FourCc : pixel.FourCc);
        BinaryPrimitives.WriteUInt32LittleEndian(h[88..], pixel.Bits);
        BinaryPrimitives.WriteUInt32LittleEndian(h[92..], pixel.R);
        BinaryPrimitives.WriteUInt32LittleEndian(h[96..], pixel.G);
        BinaryPrimitives.WriteUInt32LittleEndian(h[100..], pixel.B);
        BinaryPrimitives.WriteUInt32LittleEndian(h[104..], pixel.A);
        BinaryPrimitives.WriteUInt32LittleEndian(h[108..], texture.Levels > 1 ? 0x401008u : 0x1000u);

        int offset = HeaderSize;
        if (dx10)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(h[128..], DxgiBc7);
            BinaryPrimitives.WriteUInt32LittleEndian(h[132..], 3);
            BinaryPrimitives.WriteUInt32LittleEndian(h[140..], 1);
            offset += Dx10Size;
        }
        data.CopyTo(file, offset);
        return file;
    }

    public static byte[] WriteDxgi(uint dxgi, uint width, uint height, IReadOnlyList<byte[]> levels) =>
        WriteDxgi(dxgi, width, height, levels.Select(l => (IReadOnlyList<byte[]>)[l]).ToList(), DdsShape.Texture2D);

    public static byte[] WriteDxgi(uint dxgi, uint width, uint height, IReadOnlyList<IReadOnlyList<byte[]>> levels, DdsShape shape)
    {
        if (levels.Count == 0 || levels[0].Count == 0) throw new InvalidDataException("no mip level to write.");
        int mips = levels.Count;
        uint slices = (uint)levels[0].Count;
        bool volume = shape == DdsShape.Volume;
        bool cube = shape == DdsShape.Cube && slices % 6 == 0;
        bool complex = mips > 1 || slices > 1;
        long size = HeaderSize + Dx10Size + levels.Sum(l => l.Sum(s => (long)s.Length));
        var file = new byte[size];
        var h = file.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(h, 0x20534444);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], 124);
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], 0x1u | 0x2 | 0x4 | 0x1000 | 0x80000 | (mips > 1 ? 0x20000u : 0) | (volume ? 0x800000u : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(h[12..], height);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], width);
        BinaryPrimitives.WriteUInt32LittleEndian(h[20..], (uint)levels[0][0].Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], volume ? slices : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(h[28..], (uint)mips);
        BinaryPrimitives.WriteUInt32LittleEndian(h[76..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(h[80..], 0x4);
        BinaryPrimitives.WriteUInt32LittleEndian(h[84..], Dx10FourCc);
        BinaryPrimitives.WriteUInt32LittleEndian(h[108..], 0x1000u | (mips > 1 ? 0x400000u : 0) | (complex ? 0x8u : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(h[112..], volume ? 0x200000u : cube ? 0xFE00u : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(h[128..], dxgi);
        BinaryPrimitives.WriteUInt32LittleEndian(h[132..], volume ? 4u : 3u);
        BinaryPrimitives.WriteUInt32LittleEndian(h[136..], cube ? 0x4u : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(h[140..], volume ? 1 : cube ? slices / 6 : slices);
        int offset = HeaderSize + Dx10Size;
        void Put(byte[] data)
        {
            data.CopyTo(file, offset);
            offset += data.Length;
        }
        if (volume)
        {
            foreach (var level in levels)
                foreach (var slice in level)
                    Put(slice);
        }
        else
        {
            for (int s = 0; s < slices; s++)
                foreach (var level in levels)
                    Put(level[s]);
        }
        return file;
    }

    private readonly record struct Pixel(uint Flags, uint FourCc, uint Bits, uint R, uint G, uint B, uint A);

    private static Pixel? PixelFormat(uint d3d) => d3d switch
    {
        Gta5TextureFormats.Dxt1 or Gta5TextureFormats.Dxt3 or Gta5TextureFormats.Dxt5
            or Gta5TextureFormats.Ati1 or Gta5TextureFormats.Ati2 or Gta5TextureFormats.Bc7 => new Pixel(0x4, d3d, 0, 0, 0, 0, 0),
        Gta5TextureFormats.A8R8G8B8 => new Pixel(0x41, 0, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        Gta5TextureFormats.X8R8G8B8 => new Pixel(0x40, 0, 32, 0xFF0000, 0xFF00, 0xFF, 0),
        Gta5TextureFormats.A8B8G8R8 => new Pixel(0x41, 0, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000),
        Gta5TextureFormats.R5G6B5 => new Pixel(0x40, 0, 16, 0xF800, 0x7E0, 0x1F, 0),
        Gta5TextureFormats.A1R5G5B5 => new Pixel(0x41, 0, 16, 0x7C00, 0x3E0, 0x1F, 0x8000),
        Gta5TextureFormats.A8 => new Pixel(0x2, 0, 8, 0, 0, 0, 0xFF),
        Gta5TextureFormats.L8 => new Pixel(0x20000, 0, 8, 0xFF, 0, 0, 0),
        _ => null,
    };
}

public enum DdsShape
{
    Texture2D,
    Cube,
    Volume,
}
