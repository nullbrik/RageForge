/* RAGEFORGE - RDR2 Keys */

using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace RageForge.Rdr2.Crypto;

public sealed class Rdr2Keys
{
    public const int KeySetCount = 166;
    public const int KeySetWords = 36;
    public const int KeySetBytes = KeySetWords * 8;
    public const int KeyBlockBytes = KeySetCount * KeySetBytes + 16;
    public const int PlainSize = KeyBlockBytes + Rpf8TableSet.Size;
    public const ushort PcPlatform = 'y';
    private const int AesKeyBytes = 32;
    private const int SearchAlign = 8;

    private static ReadOnlySpan<byte> AesKeySha1 =>
        [0xA0, 0x79, 0x61, 0x28, 0xA7, 0x75, 0x72, 0x0A, 0xC2, 0x04, 0xD9, 0x81, 0x9F, 0x68, 0xC1, 0x72, 0xE3, 0x95, 0x2C, 0x6D];

    private readonly ulong[] _keySets;
    private readonly Rpf8BlockCipher[] _ciphers;

    private Rdr2Keys(byte[] aesKey, ulong[] keySets, ulong ivLow, ulong ivHigh, Rpf8TableSet tables)
    {
        AesKey = aesKey;
        _keySets = keySets;
        IvLow = ivLow;
        IvHigh = ivHigh;
        Tables = tables;
        _ciphers = new Rpf8BlockCipher[KeySetCount];
        for (int i = 0; i < KeySetCount; i++)
            _ciphers[i] = new Rpf8BlockCipher(tables, keySets.AsSpan(i * KeySetWords, KeySetWords), ivLow, ivHigh);
    }

    public byte[] AesKey { get; }
    public ulong IvLow { get; }
    public ulong IvHigh { get; }
    public Rpf8TableSet Tables { get; }

    public static int KeyIndex(ushort platform, int tag)
    {
        if (platform != PcPlatform)
            throw new NotSupportedException($"RPF8 platform 0x{platform:X} is not the PC platform.");
        int index = tag switch
        {
            0xC0 => 163,
            0xC5 => 164,
            0xC6 => 165,
            _ => tag,
        };
        if (index < 0 || index >= KeySetCount)
            throw new InvalidDataException($"Unknown RPF8 key id 0x{tag:X2}.");
        return index;
    }

    public Rpf8BlockCipher Cipher(ushort platform, int tag) => _ciphers[KeyIndex(platform, tag)];

    public static Rdr2Keys Load(string executablePath, string magicPath)
    {
        var aes = FindAesKey(executablePath)
            ?? throw new InvalidDataException($"No RDR2 AES key found in {executablePath}.");
        return FromMagic(aes, File.ReadAllBytes(magicPath));
    }

    public static byte[]? FindAesKey(string executablePath)
    {
        var exe = File.ReadAllBytes(executablePath);
        const int chunk = 1 << 20;
        int chunks = (exe.Length + chunk - 1) / chunk;
        byte[]? found = null;
        Parallel.For(0, chunks, (c, state) =>
        {
            Span<byte> digest = stackalloc byte[20];
            long end = Math.Min((long)(c + 1) * chunk, exe.Length - AesKeyBytes + 1);
            for (long p = (long)c * chunk; p < end; p += SearchAlign)
            {
                SHA1.HashData(exe.AsSpan((int)p, AesKeyBytes), digest);
                if (digest.SequenceEqual(AesKeySha1))
                {
                    found = exe.AsSpan((int)p, AesKeyBytes).ToArray();
                    state.Stop();
                    return;
                }
            }
        });
        return found;
    }

    public static byte[] Unwrap(byte[] aesKey, byte[] magic)
    {
        if (aesKey.Length != AesKeyBytes)
            throw new ArgumentException("AES key must be 32 bytes.", nameof(aesKey));
        var data = (byte[])magic.Clone();
        var rng = new Random((int)Jenkins(aesKey));
        var noise = new byte[data.Length];
        for (int pass = 0; pass < 4; pass++)
        {
            rng.NextBytes(noise);
            for (int i = 0; i < data.Length; i++)
                data[i] -= noise[i];
        }

        int length = data.Length - data.Length % 16;
        if (length > 0)
        {
            using var aes = Aes.Create();
            aes.Key = aesKey;
            aes.DecryptEcb(data.AsSpan(0, length), data.AsSpan(0, length), PaddingMode.None);
        }

        try
        {
            using var inflater = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflater.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException("Magic data does not match this AES key.", e);
        }
    }

    public static Rdr2Keys FromMagic(byte[] aesKey, byte[] magic) => FromPlain(aesKey, Unwrap(aesKey, magic));

    public static Rdr2Keys FromPlain(byte[] aesKey, ReadOnlySpan<byte> plain)
    {
        if (plain.Length < PlainSize)
            throw new InvalidDataException($"RDR2 key data is {plain.Length} bytes, expected {PlainSize}.");
        var keySets = new ulong[KeySetCount * KeySetWords];
        for (int i = 0; i < keySets.Length; i++)
            keySets[i] = BinaryPrimitives.ReadUInt64LittleEndian(plain.Slice(i * 8, 8));
        int ivAt = KeySetCount * KeySetBytes;
        ulong ivLow = BinaryPrimitives.ReadUInt64LittleEndian(plain.Slice(ivAt, 8));
        ulong ivHigh = BinaryPrimitives.ReadUInt64LittleEndian(plain.Slice(ivAt + 8, 8));
        var tables = Rpf8TableSet.Read(plain.Slice(KeyBlockBytes, Rpf8TableSet.Size));
        return new Rdr2Keys(aesKey, keySets, ivLow, ivHigh, tables);
    }

    private static uint Jenkins(ReadOnlySpan<byte> data)
    {
        uint h = 0;
        foreach (byte b in data)
        {
            h += b;
            h += h << 10;
            h ^= h >> 6;
        }
        h += h << 3;
        h ^= h >> 11;
        h += h << 15;
        return h;
    }
}
