/* RAGEFORGE - TTPF Decoder */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Core.Imaging;

namespace RageForge.Gta6.Ttpf;

public readonly struct DecodedTexture
{
    public required byte[] Rgba { get; init; }
    public required uint Width { get; init; }
    public required uint Height { get; init; }
    public required uint Mip { get; init; }
    public ulong Key { get; init; }
    public MipChain? Blocks { get; init; }
}

public static class TtpfDecoder
{
    public static DecodedTexture Decode(TtpfStore store, TtpfTexture texture, uint maxDim)
    {
        var (data, mip) = Read(store, texture, maxDim);
        return DecodeSlice(texture, data, mip, 0);
    }

    public static DecodedTexture Decode(TtpfStore store, TtpfTexture texture) => Decode(store, texture, 0);

    public static DecodedTexture Decode(TtpfStore store, TtpfTexture texture, uint maxDim, bool withBlocks)
    {
        var (data, mip) = Read(store, texture, maxDim);
        if (!withBlocks || Blocks(texture, data, mip) is not { } chain)
            return DecodeSlice(texture, data, mip, 0);
        return new DecodedTexture
        {
            Rgba = ToRgba(chain.Format, chain.Levels[0], chain.Width, chain.Height),
            Width = chain.Width,
            Height = chain.Height,
            Mip = mip,
            Blocks = chain,
        };
    }

    public static MipChain? ReadBlocks(TtpfStore store, TtpfTexture texture, uint maxDim)
    {
        var (data, mip) = Read(store, texture, maxDim);
        return Blocks(texture, data, mip);
    }

    public static MipChain? Blocks(TtpfTexture texture, ReadOnlySpan<byte> data, uint mip)
    {
        var fmt = texture.Format;
        if (fmt.BlockDim() != 4 || fmt is TtpfFormat.Bc6U or TtpfFormat.Bc6S || texture.Layout is not { } layout)
            return null;
        if (!BitOperations.IsPow2(texture.Width) || !BitOperations.IsPow2(texture.Height) || mip >= layout.Mips.Length)
            return null;
        uint w = Math.Max(texture.Width >> (int)mip, 1), h = Math.Max(texture.Height >> (int)mip, 1);
        if (w % 4 != 0 || h % 4 != 0)
            return null;

        long bpe = fmt.BytesPerElem();
        var levels = new List<byte[]>();
        for (int m = (int)mip; m < layout.Mips.Length; m++)
        {
            long need = DivCeil(Math.Max(texture.Width >> m, 1), 4) * DivCeil(Math.Max(texture.Height >> m, 1), 4) * bpe;
            var place = layout.Mips[m];
            if ((long)place.Width * place.Height * bpe != need)
                break;
            levels.Add(layout.UntileSlice(data, m, 0));
        }
        return levels.Count == 0 ? null : new MipChain { Format = fmt, Width = w, Height = h, Levels = [.. levels] };
    }

    private static (byte[] Data, uint Mip) Read(TtpfStore store, TtpfTexture texture, uint maxDim)
    {
        if (!texture.Decodable || texture.Layout is not { } layout)
            throw new NotSupportedException($"tile mode {texture.TileMode} / format {texture.FormatName} not supported.");

        uint want = 0;
        if (maxDim != 0)
            while (want + 1 < layout.Mips.Length && Math.Max(texture.Width, texture.Height) >> (int)want > maxDim)
                want++;
        if (want != 0)
        {
            ulong needed = !layout.SliceMajor && layout.Slices == 1 ? layout.MipSpan((int)want).End : texture.Size;
            var (part, partSkipped) = store.ReadTexture(texture, needed);
            uint floor = partSkipped != 0 ? store.BestMip(texture) ?? want : 0;
            return (part, Math.Max(want, floor));
        }

        var (data, skipped) = store.ReadTexture(texture);
        uint mip = 0;
        if (skipped != 0)
        {
            mip = store.BestMip(texture)
                ?? throw new NotSupportedException($"{skipped} bytes in BCPack chunks, no mip outside them (Xbox hardware codec).");
        }
        return (data, mip);
    }

    public static DecodedTexture DecodeSlice(TtpfTexture texture, ReadOnlySpan<byte> data, uint mip, uint slice)
    {
        var fmt = texture.Format;
        if (fmt == TtpfFormat.Unknown)
            throw new NotSupportedException($"unsupported format {texture.FormatName}.");

        var layout = texture.Layout
            ?? throw new NotSupportedException($"tile mode {texture.TileMode} / {texture.FormatName} not supported.");
        if (mip >= layout.Mips.Length)
            throw new ArgumentOutOfRangeException(nameof(mip));
        if (slice >= layout.Slices)
            throw new ArgumentOutOfRangeException(nameof(slice));

        uint mw = Math.Max(texture.Width >> (int)mip, 1);
        uint mh = Math.Max(texture.Height >> (int)mip, 1);
        var linear = layout.UntileSlice(data, (int)mip, slice);

        return new DecodedTexture
        {
            Rgba = ToRgba(fmt, linear, mw, mh),
            Width = mw,
            Height = mh,
            Mip = mip,
        };
    }

    public static DecodedTexture DecodeSlice(TtpfStore store, TtpfTexture texture, uint slice)
    {
        var (data, mip) = Read(store, texture, 0);
        return DecodeSlice(texture, data, mip, slice);
    }

    public static (float[] Values, int Channels, uint Width, uint Height, uint Depth) DecodeFloats(TtpfStore store, TtpfTexture texture)
    {
        int channels = texture.Format switch { TtpfFormat.Rgba16F => 4, TtpfFormat.R16F => 1, _ => throw new NotSupportedException($"{texture.FormatName} is not a float format.") };
        var (data, mip) = Read(store, texture, 0);
        var layout = texture.Layout!;
        uint w = Math.Max(texture.Width >> (int)mip, 1), h = Math.Max(texture.Height >> (int)mip, 1);
        var values = new List<float>((int)(w * h * layout.Slices * channels));
        for (uint s = 0; s < layout.Slices; s++)
        {
            var linear = layout.UntileSlice(data, (int)mip, s);
            for (int k = 0; k + 1 < linear.Length && values.Count < (s + 1) * w * h * channels; k += 2)
                values.Add((float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(linear.AsSpan(k))));
        }
        return ([.. values], channels, w, h, layout.Slices);
    }

    public static byte[] ToRgba(TtpfFormat fmt, byte[] data, uint w, uint h) => TexelDecoder.ToRgba(fmt.ToTexel(), data, w, h);

    private static uint DivCeil(uint a, uint b) => (a + b - 1) / b;
}
