/* RAGEFORGE - Texel Decoder */

using System.Buffers.Binary;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;

namespace RageForge.Core.Imaging;

public static class TexelDecoder
{
    private static readonly BcDecoder Decoder = new();

    public static byte[] ToRgba(TexelFormat fmt, byte[] data, uint w, uint h)
    {
        int wu = (int)w, hu = (int)h;

        if (fmt == TexelFormat.Unknown)
            throw new NotSupportedException("unsupported texel format.");
        RequireBuffer(w, h, 4);
        if (fmt.FloatChannels() > 0)
            return DecodeFloat(fmt, data, wu, hu);
        if (fmt.BlockDim() == 1)
            return DecodeLinear(fmt, data, wu, hu);

        int bpe = (int)fmt.BytesPerElem();
        int needBlocks = (int)(DivCeil(w, 4) * DivCeil(h, 4));
        if (data.Length < needBlocks * bpe)
        {
            var padded = new byte[needBlocks * bpe];
            data.AsSpan().CopyTo(padded);
            data = padded;
        }

        if (fmt is TexelFormat.Bc6U or TexelFormat.Bc6S)
            return DecodeHdr(data, wu, hu, fmt == TexelFormat.Bc6S ? CompressionFormat.Bc6S : CompressionFormat.Bc6U);

        var cf = fmt switch
        {
            TexelFormat.Bc1 => CompressionFormat.Bc1WithAlpha,
            TexelFormat.Bc2 => CompressionFormat.Bc2,
            TexelFormat.Bc3 => CompressionFormat.Bc3,
            TexelFormat.Bc4 => CompressionFormat.Bc4,
            TexelFormat.Bc5 => CompressionFormat.Bc5,
            TexelFormat.Bc7 => CompressionFormat.Bc7,
            _ => CompressionFormat.Unknown,
        };

        var pixels = Decoder.DecodeRaw(data, wu, hu, cf);
        var rgba = new byte[wu * hu * 4];
        for (int i = 0; i < pixels.Length && i < wu * hu; i++)
        {
            var p = pixels[i];
            rgba[i * 4] = p.r;
            rgba[i * 4 + 1] = p.g;
            rgba[i * 4 + 2] = p.b;
            rgba[i * 4 + 3] = p.a;
        }
        return rgba;
    }

    private static byte[] DecodeHdr(byte[] data, int w, int h, CompressionFormat cf)
    {
        var px = Decoder.DecodeRawHdr(data, w, h, cf);
        int n = Math.Min(px.Length, w * h);
        float scale = Exposure(n, i => MathF.Max(px[i].r, MathF.Max(px[i].g, px[i].b)));
        var rgba = new byte[(long)w * h * 4];
        for (int i = 0; i < n; i++)
        {
            long o = (long)i * 4;
            rgba[o] = ToSrgb8(px[i].r * scale);
            rgba[o + 1] = ToSrgb8(px[i].g * scale);
            rgba[o + 2] = ToSrgb8(px[i].b * scale);
            rgba[o + 3] = 255;
        }
        return rgba;
    }

    public static (float[] Values, int Channels) ToFloats(TexelFormat fmt, ReadOnlySpan<byte> data, uint w, uint h)
    {
        int channels = fmt.FloatChannels();
        if (channels == 0)
            throw new NotSupportedException($"{fmt} is not a float format.");
        RequireBuffer(w, h, channels);
        long bpe = fmt.BytesPerElem();
        long n = (long)w * h;
        var values = new float[n * channels];
        for (long i = 0; i < n && (i + 1) * bpe <= data.Length; i++)
            for (int c = 0; c < channels; c++)
                values[i * channels + c] = FloatAt(fmt, data, i * bpe, c);
        return (values, channels);
    }

    private static float FloatAt(TexelFormat fmt, ReadOnlySpan<byte> b, long o, int c)
    {
        float v = fmt switch
        {
            TexelFormat.R32F or TexelFormat.Rgba32F => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(b[(int)(o + c * 4)..])),
            TexelFormat.R11G11B10F => SmallFloat(BinaryPrimitives.ReadUInt32LittleEndian(b[(int)o..]), c),
            _ => (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(b[(int)(o + c * 2)..])),
        };
        return float.IsNaN(v) ? 0f : v;
    }

    private static float SmallFloat(uint packed, int channel)
    {
        int shift = channel switch { 0 => 0, 1 => 11, _ => 22 };
        int mantissaBits = channel == 2 ? 5 : 6;
        uint bits = (packed >> shift) & ((1u << (mantissaBits + 5)) - 1);
        uint mantissa = bits & ((1u << mantissaBits) - 1);
        int exponent = (int)(bits >> mantissaBits);
        float fraction = mantissa / (float)(1 << mantissaBits);
        return exponent switch
        {
            0 => fraction * MathF.Pow(2f, -14),
            31 => mantissa == 0 ? float.PositiveInfinity : float.NaN,
            _ => (1f + fraction) * MathF.Pow(2f, exponent - 15),
        };
    }

    private static byte[] DecodeFloat(TexelFormat fmt, byte[] data, int w, int h)
    {
        var (values, channels) = ToFloats(fmt, data, (uint)w, (uint)h);
        int n = w * h;

        float Peak(int i)
        {
            float m = values[i * channels];
            for (int c = 1; c < Math.Min(channels, 3); c++)
                m = MathF.Max(m, values[i * channels + c]);
            return m;
        }

        float scale = Exposure(n, Peak);
        var rgba = new byte[(long)w * h * 4];
        for (int i = 0; i < n; i++)
        {
            long o = (long)i * 4;
            if (channels == 1)
            {
                rgba[o] = rgba[o + 1] = rgba[o + 2] = ToSrgb8(values[i] * scale);
            }
            else
            {
                rgba[o] = ToSrgb8(values[i * channels] * scale);
                rgba[o + 1] = ToSrgb8(values[i * channels + 1] * scale);
                rgba[o + 2] = channels > 2 ? ToSrgb8(values[i * channels + 2] * scale) : (byte)0;
            }
            rgba[o + 3] = 255;
        }
        return rgba;
    }

    private static float Exposure(int n, Func<int, float> peakAt)
    {
        int step = Math.Max(1, n / 65536);
        var samples = new List<float>(n / step + 1);
        for (int i = 0; i < n; i += step)
        {
            float m = peakAt(i);
            if (float.IsFinite(m)) samples.Add(m);
        }
        if (samples.Count == 0) return 1f;
        samples.Sort();
        float peak = samples[(int)((samples.Count - 1) * 0.995f)];
        return peak > 1f ? 1f / peak : 1f;
    }

    private static byte ToSrgb8(float v)
    {
        if (!float.IsFinite(v) || v <= 0f) return 0;
        if (v >= 1f) return 255;
        float s = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;
        return (byte)(s * 255f + 0.5f);
    }

    private static byte[] DecodeLinear(TexelFormat fmt, byte[] data, int wu, int hu)
    {
        int bpe = (int)fmt.BytesPerElem();
        var outBuf = new byte[wu * hu * 4];
        Array.Fill(outBuf, (byte)255);
        int texels = (int)Math.Min((long)wu * hu, ((long)data.Length + bpe - 1) / bpe);
        for (int i = 0; i < texels; i++)
        {
            int si = i * bpe;
            var o = outBuf.AsSpan(i * 4, 4);
            switch (fmt)
            {
                case TexelFormat.Rgba8:
                    if (si + 4 <= data.Length) data.AsSpan(si, 4).CopyTo(o);
                    break;
                case TexelFormat.Bgra8:
                    if (si + 4 <= data.Length)
                    {
                        o[0] = data[si + 2];
                        o[1] = data[si + 1];
                        o[2] = data[si];
                        o[3] = data[si + 3];
                    }
                    break;
                case TexelFormat.R8:
                    if (si < data.Length) { o[0] = o[1] = o[2] = data[si]; }
                    break;
                case TexelFormat.Rg8:
                    if (si + 2 <= data.Length) { o[0] = data[si]; o[1] = data[si + 1]; o[2] = 0; }
                    break;
                case TexelFormat.Rgba16:
                    if (si + 8 <= data.Length)
                    {
                        o[0] = data[si + 1];
                        o[1] = data[si + 3];
                        o[2] = data[si + 5];
                        o[3] = data[si + 7];
                    }
                    break;
                case TexelFormat.R16:
                    if (si + 2 <= data.Length) { o[0] = o[1] = o[2] = data[si + 1]; }
                    break;
                case TexelFormat.Rgb10A2:
                    if (si + 4 <= data.Length)
                    {
                        uint v = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(si));
                        o[0] = (byte)(v >> 2);
                        o[1] = (byte)(v >> 12);
                        o[2] = (byte)(v >> 22);
                        o[3] = (byte)((v >> 30) * 85);
                    }
                    break;
                case TexelFormat.A8:
                    if (si < data.Length) { o[0] = o[1] = o[2] = 255; o[3] = data[si]; }
                    break;
                case TexelFormat.Bgr5A1:
                    if (si + 2 <= data.Length)
                    {
                        int v = data[si] | data[si + 1] << 8;
                        o[0] = Expand5(v >> 10);
                        o[1] = Expand5(v >> 5);
                        o[2] = Expand5(v);
                        o[3] = (v & 0x8000) != 0 ? (byte)255 : (byte)0;
                    }
                    break;
                case TexelFormat.B5G6R5:
                    if (si + 2 <= data.Length)
                    {
                        int v = data[si] | data[si + 1] << 8;
                        o[0] = Expand5(v >> 11);
                        o[1] = (byte)(((v >> 5) & 0x3F) * 255 / 63);
                        o[2] = Expand5(v);
                    }
                    break;
            }
        }
        return outBuf;
    }

    private static byte Expand5(int v) => (byte)((v & 0x1F) * 255 / 31);

    private static uint DivCeil(uint a, uint b) => (a + b - 1) / b;

    private static void RequireBuffer(uint w, uint h, int perTexel)
    {
        if ((long)w * h * perTexel > Array.MaxLength)
            throw new InvalidDataException($"a {w}x{h} texture is too large to decode.");
    }
}
