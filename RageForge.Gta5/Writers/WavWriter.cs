/* RAGEFORGE - WAV Writer */

using System.Buffers.Binary;
using RageForge.Core.Audio;

namespace RageForge.Gta5.Writers;

public static class WavWriter
{
    public static byte[] Write(DecodedAudio audio)
    {
        int dataBytes = audio.Samples.Length * 2;
        var wav = new byte[44 + dataBytes];
        var s = wav.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], 36 + dataBytes);
        "WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(s[22..], (short)audio.Channels);
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], audio.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], audio.SampleRate * audio.Channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], (short)(audio.Channels * 2));
        BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);
        "data"u8.CopyTo(s[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[40..], dataBytes);
        for (int i = 0; i < audio.Samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(s[(44 + i * 2)..], audio.Samples[i]);
        return wav;
    }
}
