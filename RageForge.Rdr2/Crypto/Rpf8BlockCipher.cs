/* RAGEFORGE - RPF8 Block Cipher */

using System.Buffers.Binary;

namespace RageForge.Rdr2.Crypto;

public struct Rpf8Chain
{
    public ulong Low;
    public ulong High;
}

public sealed class Rpf8BlockCipher
{
    public const int BlockSize = 16;

    private readonly Rpf8TableSet _tables;
    private readonly ulong[] _keys;

    public Rpf8BlockCipher(Rpf8TableSet tables, ReadOnlySpan<ulong> keySet, ulong ivLow, ulong ivHigh)
    {
        if (keySet.Length < (Rpf8TableSet.Rounds + 1) * 2)
            throw new ArgumentException("An RPF8 key set needs 36 words.", nameof(keySet));
        _tables = tables;
        _keys = keySet.ToArray();
        InitialIv = new Rpf8Chain { Low = ivLow, High = ivHigh };
    }

    public Rpf8Chain InitialIv { get; }

    public void Decrypt(Span<byte> data)
    {
        var chain = InitialIv;
        Decrypt(data, ref chain);
    }

    public void Decrypt(Span<byte> data, ref Rpf8Chain chain)
    {
        int blocks = data.Length / BlockSize;
        for (int b = 0; b < blocks; b++)
        {
            var block = data.Slice(b * BlockSize, BlockSize);
            ulong nextLow = BinaryPrimitives.ReadUInt64LittleEndian(block);
            ulong nextHigh = BinaryPrimitives.ReadUInt64LittleEndian(block[8..]);
            DecryptBlock(block, chain.Low, chain.High);
            chain.Low = nextLow;
            chain.High = nextHigh;
        }
    }

    private void DecryptBlock(Span<byte> block, ulong ivLow, ulong ivHigh)
    {
        var t = _tables;
        ReadOnlySpan<ulong> init = t.Init;
        ulong low = 0, high = 0;
        for (int i = 0; i < 8; i++)
        {
            low ^= init[i * 256 + block[i]];
            high ^= init[(i + 8) * 256 + block[i + 8]];
        }

        ReadOnlySpan<ushort> contrib = t.Contrib;
        ReadOnlySpan<ulong> lookup = t.Lookup;
        ReadOnlySpan<uint> xor = t.Xor;
        ReadOnlySpan<byte> half = t.Half;
        ReadOnlySpan<ulong> keys = _keys;
        for (int r = 0; r < Rpf8TableSet.Rounds; r++)
        {
            ulong outLow = keys[(r + 1) * 2];
            ulong outHigh = keys[(r + 1) * 2 + 1];
            var roundLookup = lookup.Slice(r * Rpf8TableSet.LookupSize, Rpf8TableSet.LookupSize);
            for (int io = 0; io < 16; io++)
            {
                int slot = r * 16 + io;
                ulong s = half[slot] == 0 ? low : high;
                var c = contrib.Slice(slot * 8 * 256, 8 * 256);
                int index = (int)xor[slot]
                    ^ c[(int)(s & 0xFF)]
                    ^ c[256 + (int)((s >> 8) & 0xFF)]
                    ^ c[512 + (int)((s >> 16) & 0xFF)]
                    ^ c[768 + (int)((s >> 24) & 0xFF)]
                    ^ c[1024 + (int)((s >> 32) & 0xFF)]
                    ^ c[1280 + (int)((s >> 40) & 0xFF)]
                    ^ c[1536 + (int)((s >> 48) & 0xFF)]
                    ^ c[1792 + (int)(s >> 56)];
                ulong value = roundLookup[index];
                if (io < 8) outLow ^= value;
                else outHigh ^= value;
            }
            low = outLow;
            high = outHigh;
        }

        ReadOnlySpan<byte> end = t.EndContrib;
        ReadOnlySpan<byte> endTables = t.EndTables;
        ReadOnlySpan<byte> endXor = t.EndXor;
        for (int i = 0; i < 16; i++)
        {
            ulong s = i < 8 ? low : high;
            ulong iv = i < 8 ? ivLow : ivHigh;
            var e = end.Slice(i * 8 * 256, 8 * 256);
            int v = 0;
            for (int j = 0; j < 8; j++)
                v ^= e[j * 256 + (int)((s >> (8 * j)) & 0xFF)];
            block[i] = (byte)(endTables[i * 256 + (v ^ endXor[i])] ^ (byte)(iv >> (8 * (i & 7))));
        }
    }
}
