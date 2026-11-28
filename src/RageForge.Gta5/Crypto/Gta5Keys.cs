/* RAGEFORGE - GTA V Keys */

using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace RageForge.Gta5.Crypto;

public sealed class Gta5Keys
{
    public const int NgKeyCount = 101;
    public const int NgKeyBytes = NgCipher.KeyWords * 4;
    private const int TableBytes = NgCipher.TableWords * 4;
    private const int LutBytes = 256;
    private const int AwcKeyBytes = 16;
    private const int MagicPlainSize = NgKeyCount * NgKeyBytes + TableBytes + LutBytes + AwcKeyBytes;
    private const int AesKeyBytes = 32;
    private const int SearchAlign = 8;

    private static ReadOnlySpan<byte> AesKeySha1 =>
        [0xA0, 0x79, 0x61, 0x28, 0xA7, 0x75, 0x72, 0x0A, 0xC2, 0x04, 0xD9, 0x81, 0x9F, 0x68, 0xC1, 0x72, 0xE3, 0x95, 0x2C, 0x6D];

    private readonly uint[] _ngKeys;
    private readonly uint[] _ngTables;
    private readonly byte[] _hashLut;
    private readonly uint[] _awcKey;
    private readonly byte[] _aesKey;

    private Gta5Keys(byte[] aesKey, uint[] ngKeys, uint[] ngTables, byte[] hashLut, uint[] awcKey)
    {
        _aesKey = aesKey;
        _ngKeys = ngKeys;
        _ngTables = ngTables;
        _hashLut = hashLut;
        _awcKey = awcKey;
    }

    public ReadOnlySpan<byte> AesKey => _aesKey;
    public ReadOnlySpan<uint> NgTables => _ngTables;
    public ReadOnlySpan<byte> HashLut => _hashLut;
    public ReadOnlySpan<uint> AwcKey => _awcKey;

    public ReadOnlySpan<uint> NgKey(int index) => _ngKeys.AsSpan(index * NgCipher.KeyWords, NgCipher.KeyWords);

    public ReadOnlySpan<uint> NgKeyFor(string name, uint length)
    {
        uint hash = Gta5Hash.Compute(name, _hashLut);
        return NgKey((int)((hash + length + 61u) % NgKeyCount));
    }

    public static Gta5Keys Load(string executablePath, string magicPath)
    {
        var aes = FindAesKey(executablePath)
            ?? throw new InvalidDataException($"No GTA V AES key found in {executablePath}.");
        return FromMagic(aes, Gta5MagicSource.Read(magicPath));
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

    public static Gta5Keys FromMagic(byte[] aesKey, byte[] magic)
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

        AesEcbInPlace(data, aesKey);

        byte[] plain;
        try
        {
            using var inflater = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflater.CopyTo(output);
            plain = output.ToArray();
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException("Magic data does not match this AES key.", e);
        }
        if (plain.Length < MagicPlainSize)
            throw new InvalidDataException($"Magic data is {plain.Length} bytes, expected {MagicPlainSize}.");

        int pos = 0;
        var ngKeys = Words(plain.AsSpan(pos, NgKeyCount * NgKeyBytes)); pos += NgKeyCount * NgKeyBytes;
        var tables = Words(plain.AsSpan(pos, TableBytes)); pos += TableBytes;
        var lut = plain.AsSpan(pos, LutBytes).ToArray(); pos += LutBytes;
        var awc = Words(plain.AsSpan(pos, AwcKeyBytes));
        return new Gta5Keys(aesKey, ngKeys, tables, lut, awc);
    }

    public static void AesEcbInPlace(Span<byte> data, ReadOnlySpan<byte> key)
    {
        int length = data.Length - data.Length % 16;
        if (length == 0)
            return;
        using var aes = Aes.Create();
        aes.Key = key.ToArray();
        var block = data[..length];
        aes.DecryptEcb(block, block, PaddingMode.None);
    }

    private static uint[] Words(ReadOnlySpan<byte> bytes)
    {
        var words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++)
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(i * 4, 4));
        return words;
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
