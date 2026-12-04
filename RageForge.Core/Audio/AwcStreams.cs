/* RAGEFORGE - AWC Stream Descriptions */

using System.Buffers.Binary;

namespace RageForge.Core.Audio;

public enum AwcCodec
{
    Pcm16 = 0,
    Float32 = 2,
    Xma2 = 5,
    Opus = 11,
    Unknown = 255,
}

public sealed record AwcStream(int Index, uint Id, AwcCodec Codec, int Rate, uint Samples, int Channels, bool Music, AwcChunk? Data)
{
    public string Layout => Data is null ? "none" : Music ? "music" : Codec switch
    {
        AwcCodec.Opus => "opus",
        AwcCodec.Pcm16 => "pcm16",
        AwcCodec.Float32 => "float32",
        AwcCodec.Xma2 => "xma2",
        _ => "other",
    };
}

public static class AwcStreams
{
    public const int FormatSize = 32;

    public static List<AwcStream> Describe(byte[] data)
    {
        var result = new List<AwcStream>();
        if (AwcFile.Parse(data, data.Length) is not { } awc) return result;
        for (int i = 0; i < awc.Streams.Count; i++)
        {
            var chunks = awc.Streams[i];
            AwcChunk? body = null, format = null, music = null;
            foreach (var c in chunks)
            {
                if (c.Tag == AwcFile.TagData && c.Size > 0) body ??= c;
                else if (c.Tag == AwcFile.TagFormat && c.Size >= 10) format ??= c;
                else if (c.Tag == AwcFile.TagStreamFormat) music ??= c;
            }
            uint id = i < awc.Ids.Count ? awc.Ids[i] : 0;
            if (awc.Multichannel && music is { } m && m.Size >= 12)
            {
                var f = data.AsSpan(m.Offset, m.Size);
                int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(f[8..]);
                var codec = n > 0 && f.Length >= 12 + 16 ? (AwcCodec)f[12 + 12] : AwcCodec.Unknown;
                result.Add(new AwcStream(i, id, codec, 48000, 0, n, true, body));
                continue;
            }
            if (format is not { } fm)
            {
                result.Add(new AwcStream(i, id, AwcCodec.Unknown, 0, 0, 0, false, body));
                continue;
            }
            var fs = data.AsSpan(fm.Offset, fm.Size);
            uint samples = BinaryPrimitives.ReadUInt32LittleEndian(fs);
            int rate = BinaryPrimitives.ReadUInt16LittleEndian(fs[8..]);
            var kind = fs.Length >= FormatSize ? (AwcCodec)fs[0x1c] : AwcCodec.Unknown;
            int channels = fs.Length >= FormatSize ? fs[0x1d] : 1;
            if (kind == AwcCodec.Opus && body is { } b && b.Size > 2)
            {
                int len = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(b.Offset));
                if (len > 0 && b.Offset + 2 < data.Length) channels = (data[b.Offset + 2] & 0x04) != 0 ? 2 : 1;
            }
            result.Add(new AwcStream(i, id, Enum.IsDefined(kind) ? kind : AwcCodec.Unknown, kind == AwcCodec.Opus ? 48000 : rate, samples, Math.Max(1, channels), false, body));
        }
        return result;
    }

    public static List<ReadOnlyMemory<byte>> OpusPackets(byte[] data, AwcStream stream) =>
        stream.Data is { } d && stream.Codec == AwcCodec.Opus && !stream.Music ? AwcDecoder.PacketsOf(data.AsMemory(d.Offset, d.Size)) : [];

    public static DecodedAudio? DecodePcm(byte[] data, AwcStream stream)
    {
        if (stream.Data is not { } d || stream.Music || stream.Rate <= 0) return null;
        var body = data.AsSpan(d.Offset, d.Size);
        int ch = stream.Channels;
        if (stream.Codec == AwcCodec.Pcm16)
        {
            var s = new short[body.Length / 2 / ch * ch];
            for (int i = 0; i < s.Length; i++) s[i] = BinaryPrimitives.ReadInt16LittleEndian(body[(2 * i)..]);
            return new DecodedAudio(ch, stream.Rate, s);
        }
        if (stream.Codec == AwcCodec.Float32)
        {
            var s = new short[body.Length / 4 / ch * ch];
            for (int i = 0; i < s.Length; i++) s[i] = (short)Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(body[(4 * i)..]) * 32767f, -32768f, 32767f);
            return new DecodedAudio(ch, stream.Rate, s);
        }
        return null;
    }
}
