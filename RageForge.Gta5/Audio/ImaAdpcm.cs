/* RAGEFORGE - IMA ADPCM */

using System.Buffers.Binary;

namespace RageForge.Gta5.Audio;

public static class ImaAdpcm
{
    public const int FrameSize = 2048;
    private const int FrameHeader = 4;

    private static readonly int[] IndexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

    private static readonly int[] StepTable =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
        50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
        337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
        2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
        15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    ];

    public static short[] Decode(ReadOnlySpan<byte> data, int samples)
    {
        int frames = (data.Length + FrameSize - 1) / FrameSize;
        int capacity = Math.Min(samples, frames * (FrameSize - FrameHeader) * 2);
        var pcm = new short[Math.Max(capacity, 0)];
        int written = 0;
        for (int frame = 0; frame < frames && written < pcm.Length; frame++)
        {
            var f = data.Slice(frame * FrameSize, Math.Min(FrameSize, data.Length - frame * FrameSize));
            if (f.Length < FrameHeader) break;
            int index = Math.Clamp((int)f[0], 0, 88);
            int predictor = BinaryPrimitives.ReadInt16LittleEndian(f[2..]);
            for (int i = FrameHeader; i < f.Length && written < pcm.Length; i++)
            {
                pcm[written++] = Step(f[i] & 0xF, ref predictor, ref index);
                if (written < pcm.Length)
                    pcm[written++] = Step(f[i] >> 4, ref predictor, ref index);
            }
        }
        return written == pcm.Length ? pcm : pcm[..written];
    }

    private static short Step(int nibble, ref int predictor, ref int index)
    {
        int step = StepTable[index];
        int diff = ((nibble & 7) * 2 + 1) * step >> 3;
        predictor = Math.Clamp(predictor + ((nibble & 8) != 0 ? -diff : diff), short.MinValue, short.MaxValue);
        index = Math.Clamp(index + IndexTable[nibble], 0, 88);
        return (short)predictor;
    }
}
