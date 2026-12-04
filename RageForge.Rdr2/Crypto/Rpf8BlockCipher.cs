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
        Span<byte> state = stackalloc byte[BlockSize];
        Span<byte> iv = stackalloc byte[BlockSize];
        int blocks = data.Length / BlockSize;
        for (int b = 0; b < blocks; b++)
        {
            var block = data.Slice(b * BlockSize, BlockSize);
            ulong nextLow = BinaryPrimitives.ReadUInt64LittleEndian(block);
            ulong nextHigh = BinaryPrimitives.ReadUInt64LittleEndian(block[8..]);
            BinaryPrimitives.WriteUInt64LittleEndian(iv, chain.Low);
            BinaryPrimitives.WriteUInt64LittleEndian(iv[8..], chain.High);
            DecryptBlock(block, state, iv);
            chain.Low = nextLow;
            chain.High = nextHigh;
        }
    }

    private void DecryptBlock(Span<byte> block, Span<byte> state, ReadOnlySpan<byte> iv)
    {
        var t = _tables;
        var init = t.Init;
        ulong low = 0, high = 0;
        for (int i = 0; i < 8; i++)
        {
            low ^= init[i * 256 + block[i]];
            high ^= init[(i + 8) * 256 + block[i + 8]];
        }
        BinaryPrimitives.WriteUInt64LittleEndian(state, low);
        BinaryPrimitives.WriteUInt64LittleEndian(state[8..], high);

        var contrib = t.Contrib;
        var lookup = t.Lookup;
        var xor = t.Xor;
        var half = t.Half;
        for (int r = 0; r < Rpf8TableSet.Rounds; r++)
        {
            ulong outLow = _keys[(r + 1) * 2];
            ulong outHigh = _keys[(r + 1) * 2 + 1];
            for (int io = 0; io < 16; io++)
            {
                int slot = r * 16 + io;
                int src = half[slot] * 8;
                int at = slot * 8 * 256;
                int index = (int)xor[slot];
                for (int j = 0; j < 8; j++)
                    index ^= contrib[at + j * 256 + state[src + j]];
                ulong value = lookup[r * Rpf8TableSet.LookupSize + index];
                if (io < 8) outLow ^= value;
                else outHigh ^= value;
            }
            BinaryPrimitives.WriteUInt64LittleEndian(state, outLow);
            BinaryPrimitives.WriteUInt64LittleEndian(state[8..], outHigh);
        }

        var end = t.EndContrib;
        var endTables = t.EndTables;
        var endXor = t.EndXor;
        for (int i = 0; i < 16; i++)
        {
            int src = i < 8 ? 0 : 8;
            int v = 0;
            for (int j = 0; j < 8; j++)
                v ^= end[(i * 8 + j) * 256 + state[src + j]];
            block[i] = (byte)(endTables[i * 256 + (v ^ endXor[i])] ^ iv[i]);
        }
    }
}
