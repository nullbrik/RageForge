/* RAGEFORGE - GTA V AWC */

using System.Buffers.Binary;
using RageForge.Core.Audio;

namespace RageForge.Gta5.Audio;

public enum Gta5AwcCodec : byte
{
    Pcm = 0,
    Adpcm = 4,
}

public sealed record Gta5AwcTrack(uint Id, Gta5AwcCodec Codec, int SampleRate, DecodedAudio Audio, int Group = -1);

public static class Gta5Awc
{
    public const uint Magic = 0x54414441;
    public const byte TagData = 0x55;
    public const byte TagFormat = 0xFA;
    public const byte TagStreamFormat = 0x48;

    private const int FlagChunkIndices = 0x1;
    private const int FlagDataEncrypted = 0x2;
    private const int FlagMultichannel = 0x4;
    private const int FlagBlocksEncrypted = 0x8;
    private const int FrameSize = 2048;
    private const int MaxStreams = 4096;

    private readonly record struct Chunk(byte Tag, int Offset, int Size);

    public static bool IsEncrypted(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic;

    public static List<Gta5AwcTrack> Decode(byte[] file, ReadOnlySpan<uint> key)
    {
        var data = (byte[])file.Clone();
        if (IsEncrypted(data))
        {
            if (data.Length % 4 != 0)
                throw new InvalidDataException("AWC is neither plain nor decryptable.");
            Gta5AwcCipher.Decrypt(data, key);
            if (IsEncrypted(data))
                throw new InvalidDataException("AWC magic not found after decryption.");
        }

        var b = data.AsSpan();
        if (b.Length < 16)
            throw new InvalidDataException("AWC header is truncated.");
        int flags = BinaryPrimitives.ReadUInt16LittleEndian(b[6..]);
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[8..]);
        if (count <= 0 || count > MaxStreams)
            throw new InvalidDataException($"AWC claims {count} streams.");
        int pos = 16 + ((flags & FlagChunkIndices) != 0 ? count * 2 : 0);
        if (pos + count * 4 > b.Length)
            throw new InvalidDataException("AWC stream table runs past the file.");

        var ids = new uint[count];
        var chunkCounts = new int[count];
        for (int i = 0; i < count; i++)
        {
            uint info = BinaryPrimitives.ReadUInt32LittleEndian(b[pos..]);
            ids[i] = info & 0x1FFFFFFF;
            chunkCounts[i] = (int)(info >> 29);
            pos += 4;
        }

        if (pos + 8L * chunkCounts.Sum() > b.Length)
            throw new InvalidDataException("AWC chunk table runs past the file.");
        var streams = new List<(uint Id, List<Chunk> Chunks)>(count);
        for (int i = 0; i < count; i++)
        {
            var chunks = new List<Chunk>(chunkCounts[i]);
            for (int k = 0; k < chunkCounts[i]; k++)
            {
                ulong v = BinaryPrimitives.ReadUInt64LittleEndian(b[pos..]);
                pos += 8;
                var c = new Chunk((byte)(v >> 56), (int)(v & 0x0FFFFFFF), (int)((v >> 28) & 0x0FFFFFFF));
                if ((long)c.Offset + c.Size > data.Length)
                    throw new InvalidDataException("AWC chunk outside the file.");
                chunks.Add(c);
            }
            streams.Add((ids[i], chunks));
        }

        bool wholeEncrypted = IsEncrypted(file);
        var tracks = new List<Gta5AwcTrack>();
        int group = 0;
        foreach (var (id, chunks) in streams)
        {
            var body = chunks.FirstOrDefault(c => c.Tag == TagData);
            if (body.Size == 0) continue;

            if ((flags & FlagMultichannel) != 0 && chunks.FirstOrDefault(c => c.Tag == TagStreamFormat) is { Size: >= 12 } sf)
            {
                tracks.AddRange(DecodeMultichannel(data, sf, body, (flags & FlagBlocksEncrypted) != 0 && !wholeEncrypted, key, group++));
                continue;
            }
            if (chunks.FirstOrDefault(c => c.Tag == TagFormat) is not { Size: >= 20 } fc)
                continue;
            var f = b.Slice(fc.Offset, fc.Size);
            int samples = (int)BinaryPrimitives.ReadUInt32LittleEndian(f);
            int rate = BinaryPrimitives.ReadUInt16LittleEndian(f[8..]);
            var codec = (Gta5AwcCodec)f[19];
            var payload = data.AsSpan(body.Offset, body.Size).ToArray();
            if ((flags & FlagDataEncrypted) != 0 && !wholeEncrypted)
                Gta5AwcCipher.Decrypt(payload, key);
            if (ToPcm(payload, codec, samples) is { } pcm)
                tracks.Add(new Gta5AwcTrack(id, codec, rate, new DecodedAudio(1, rate, pcm)));
        }
        return tracks;
    }

    private static IEnumerable<Gta5AwcTrack> DecodeMultichannel(byte[] data, Chunk format, Chunk body, bool encrypted, ReadOnlySpan<uint> key, int group)
    {
        var f = data.AsSpan(format.Offset, format.Size);
        int blockCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(f);
        int blockSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(f[4..]);
        int channels = (int)BinaryPrimitives.ReadUInt32LittleEndian(f[8..]);
        if (channels <= 0 || channels > 64 || format.Size < 12 + channels * 16 || blockSize <= 0)
            throw new InvalidDataException("invalid AWC stream format.");

        var formats = new (uint Id, int Samples, int Rate, Gta5AwcCodec Codec)[channels];
        for (int c = 0; c < channels; c++)
        {
            var e = f[(12 + c * 16)..];
            formats[c] = (BinaryPrimitives.ReadUInt32LittleEndian(e), (int)BinaryPrimitives.ReadUInt32LittleEndian(e[4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(e[10..]), (Gta5AwcCodec)e[12]);
        }

        var streams = new MemoryStream[channels];
        for (int c = 0; c < channels; c++)
            streams[c] = new MemoryStream();

        for (int blk = 0; blk < blockCount; blk++)
        {
            int start = blk * blockSize;
            int length = Math.Min(blockSize, body.Size - start);
            if (length <= 0) break;
            var block = data.AsSpan(body.Offset + start, length).ToArray();
            if (encrypted)
                Gta5AwcCipher.Decrypt(block, key);

            if (channels * 24 > block.Length)
                throw new InvalidDataException("AWC block truncated.");
            var frames = new int[channels];
            long pos = 0;
            for (int c = 0; c < channels; c++)
            {
                frames[c] = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan((int)pos + 4));
                if (frames[c] < 0)
                    throw new InvalidDataException("AWC block claims a negative frame count.");
                pos += 24;
            }
            for (int c = 0; c < channels; c++)
                pos += frames[c] * 4L;
            pos += (FrameSize - pos % FrameSize) % FrameSize;
            for (int c = 0; c < channels; c++)
            {
                long bytes = frames[c] * (long)FrameSize;
                if (pos + bytes > block.Length)
                    throw new InvalidDataException("AWC block truncated.");
                streams[c].Write(block, (int)pos, (int)bytes);
                pos += bytes;
            }
        }

        var tracks = new List<Gta5AwcTrack>(channels);
        for (int c = 0; c < channels; c++)
        {
            var (id, samples, rate, codec) = formats[c];
            if (ToPcm(streams[c].ToArray(), codec, samples) is { } pcm)
                tracks.Add(new Gta5AwcTrack(id, codec, rate, new DecodedAudio(1, rate, pcm), group));
        }
        return tracks;
    }

    private static short[]? ToPcm(byte[] payload, Gta5AwcCodec codec, int samples) => codec switch
    {
        Gta5AwcCodec.Pcm => Pcm16(payload, samples),
        Gta5AwcCodec.Adpcm => ImaAdpcm.Decode(payload, samples),
        _ => null,
    };

    private static short[] Pcm16(byte[] payload, int samples)
    {
        int n = Math.Min(samples, payload.Length / 2);
        var pcm = new short[n];
        for (int i = 0; i < n; i++)
            pcm[i] = BinaryPrimitives.ReadInt16LittleEndian(payload.AsSpan(i * 2));
        return pcm;
    }

    public static List<DecodedAudio> Pair(List<Gta5AwcTrack> tracks)
    {
        var result = new List<DecodedAudio>();
        foreach (var g in tracks.Select((t, i) => (Track: t, Index: i)).GroupBy(x => x.Track.Group < 0 ? -1 - x.Index : x.Track.Group, x => x.Track))
        {
            var items = g.ToList();
            if (items.Count == 2 && items[0].Group >= 0 && items[0].SampleRate == items[1].SampleRate)
                result.Add(Interleave(items[0].Audio.Samples, items[1].Audio.Samples, items[0].SampleRate));
            else
                result.AddRange(items.Select(t => t.Audio));
        }
        return result;
    }

    private static DecodedAudio Interleave(short[] l, short[] r, int rate)
    {
        int n = Math.Min(l.Length, r.Length);
        var stereo = new short[n * 2];
        for (int i = 0; i < n; i++)
        {
            stereo[i * 2] = l[i];
            stereo[i * 2 + 1] = r[i];
        }
        return new DecodedAudio(2, rate, stereo);
    }
}
