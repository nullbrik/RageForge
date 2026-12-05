/* RAGEFORGE - Sequence Block */

using System.Buffers.Binary;

namespace RageForge.Gta6.Anim;

public sealed record DecodedBlock(int Frames, float[][] Slots);

public static class SequenceBlock
{
    private const int HeaderSize = 0x20;
    private const int ClassCount = 11;
    private const int SuperFrames = 64;
    private const int Lanes = 8;

    public static uint Bits(ReadOnlySpan<byte> data, int bit, int count)
    {
        if (count <= 0 || bit < 0) return 0;
        ulong value = 0;
        int first = bit >> 3;
        for (int i = 0; i < 8 && first + i < data.Length; i++)
            value |= (ulong)data[first + i] << (8 * i);
        value >>= bit & 7;
        return count >= 32 ? (uint)value : (uint)(value & ((1UL << count) - 1));
    }

    public static DecodedBlock? Decode(byte[] page, int at, int trackCount)
    {
        if (at < 0 || at + HeaderSize > page.Length) return null;
        var head = page.AsSpan(at);
        int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
        int dataOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(head[0x0c..]);
        int indexEnd = (int)BinaryPrimitives.ReadUInt32LittleEndian(head[0x10..]);
        int frames = BinaryPrimitives.ReadUInt16LittleEndian(head[0x16..]);
        int stride = BinaryPrimitives.ReadUInt16LittleEndian(head[0x18..]);
        int frameBits = BinaryPrimitives.ReadUInt16LittleEndian(head[0x1c..]);
        if (head[0x1e] != ClassCount || size < 0 || dataOffset < 0 || at + HeaderSize + (long)size > page.Length) return null;
        var block = page.AsSpan(at, HeaderSize + size);

        long countsEnd = HeaderSize + (long)dataOffset + (long)frames * stride + 2 * ClassCount;
        if (countsEnd > block.Length) return null;
        int countsAt = (int)countsEnd - 2 * ClassCount;
        var slotsOf = new int[ClassCount][];
        int ip = countsAt + 2 * ClassCount;
        for (int c = 0; c < ClassCount; c++)
        {
            int n = BinaryPrimitives.ReadUInt16LittleEndian(block[(countsAt + 2 * c)..]);
            slotsOf[c] = new int[n];
            if (ip + 2L * n > block.Length) return null;
            for (int k = 0; k < n; k++) slotsOf[c][k] = BinaryPrimitives.ReadUInt16LittleEndian(block[(ip + 2 * k)..]);
            if (n > 0) ip += 2 * ((n + 3) & ~3);
        }
        if (ip != indexEnd) return null;

        int highest = slotsOf.SelectMany(x => x).DefaultIfEmpty(-1).Max();
        int slotCount = Math.Max(4 * trackCount, (highest + 4) & ~3);
        var slots = new float[slotCount][];
        for (int i = 0; i < slotCount; i++) slots[i] = new float[frames];

        int pos = HeaderSize;
        long fixedEnd = pos + 12L * slotsOf[0].Length + 12L * slotsOf[1].Length + 4L * slotsOf[2].Length + 12L * slotsOf[4].Length;
        if (fixedEnd > block.Length) return null;
        float F(int o) => BinaryPrimitives.ReadSingleLittleEndian(page.AsSpan(at + o));
        uint U(int o) => BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(at + o));
        void Fill(int slot, float value)
        {
            if (slot < slotCount) Array.Fill(slots[slot], value);
        }

        foreach (int s in slotsOf[0])
        {
            float x = F(pos), y = F(pos + 4), z = F(pos + 8);
            pos += 12;
            float w = MathF.Sqrt(MathF.Max(0f, 1f - (x * x + y * y + z * z)));
            Fill(s, x); Fill(s + 1, y); Fill(s + 2, z); Fill(s + 3, w);
        }
        foreach (int s in slotsOf[1])
        {
            for (int k = 0; k < 3; k++) Fill(s + k, F(pos + 4 * k));
            pos += 12;
        }
        foreach (int s in slotsOf[2])
        {
            Fill(s, F(pos));
            pos += 4;
        }
        var quantised = new (int Bits, float Scale, float Offset)[slotsOf[4].Length];
        for (int k = 0; k < quantised.Length; k++, pos += 12)
        {
            quantised[k] = ((int)U(pos), F(pos + 4), F(pos + 8));
            if (quantised[k].Bits is < 0 or > 32) return null;
        }
        long quantisedBits = 0;
        foreach (var entry in quantised) quantisedBits += entry.Bits;
        if (quantisedBits != frameBits) return null;
        var tables = new (int Bits, float[] Values)[slotsOf[5].Length];
        for (int k = 0; k < tables.Length; k++)
        {
            if (pos + 20L > block.Length) return null;
            int indexBits = (int)U(pos), valueBits = (int)U(pos + 4), words = (int)U(pos + 8);
            float scale = F(pos + 12), offset = F(pos + 16);
            if (indexBits is < 0 or > 32 || words < 0 || pos + 20 + 4L * words > block.Length) return null;
            var raw = block.Slice(pos + 20, 4 * words);
            int count = valueBits == 0 ? 0 : 32 * words / valueBits;
            if (count < 0) return null;
            var values = new float[count];
            for (int i = 0; i < values.Length; i++) values[i] = offset + Bits(raw, i * valueBits, valueBits) * scale;
            tables[k] = (indexBits, values);
            pos += 20 + 4 * words;
        }
        foreach (int s in slotsOf[10])
        {
            if (pos + 4L > block.Length) return null;
            int words = (int)U(pos);
            if (words < 0 || pos + 4L * words > block.Length || DeltaCurve(frames, block.Slice(pos, 4 * words)) is not { } curve) return null;
            if (s < slotCount) slots[s] = curve;
            pos += 4 * words;
        }
        if (pos != HeaderSize + dataOffset) return null;

        int rawBytes = 4 * slotsOf[3].Length;
        if (rawBytes > 0)
        {
            if (stride < rawBytes) return null;
            for (int f = 0; f < frames; f++)
            {
                int row = HeaderSize + dataOffset + f * stride;
                for (int k = 0; k < slotsOf[3].Length; k++)
                    if (slotsOf[3][k] < slotCount) slots[slotsOf[3][k]][f] = BinaryPrimitives.ReadSingleLittleEndian(block[(row + 4 * k)..]);
            }
        }

        if (quantised.Length + tables.Length > 0)
            for (int f = 0; f < frames; f++)
            {
                var frame = block.Slice(HeaderSize + dataOffset + f * stride + rawBytes, stride - rawBytes);
                int bit = 0;
                for (int k = 0; k < quantised.Length; k++)
                {
                    var (n, scale, offset) = quantised[k];
                    uint u = Bits(frame, bit, n);
                    bit += n;
                    if (slotsOf[4][k] < slotCount) slots[slotsOf[4][k]][f] = offset + u * scale;
                }
                for (int k = 0; k < tables.Length; k++)
                {
                    var (n, values) = tables[k];
                    int u = (int)Bits(frame, bit, n);
                    bit += n;
                    if (slotsOf[5][k] < slotCount && u < values.Length) slots[slotsOf[5][k]][f] = values[u];
                }
            }

        Span<float> q = stackalloc float[4];
        foreach (int s in slotsOf[7])
        {
            int b = s & ~3, missing = s & 3;
            if (b + 3 >= slotCount) continue;
            for (int f = 0; f < frames; f++)
            {
                q.Clear();
                int src = 0;
                float sum = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (i == missing) continue;
                    q[i] = slots[b + src][f];
                    sum += q[i] * q[i];
                    src++;
                }
                q[missing] = MathF.Sqrt(MathF.Max(0f, 1f - sum));
                Normalise(q);
                for (int i = 0; i < 4; i++) slots[b + i][f] = q[i];
            }
        }
        foreach (int s in slotsOf[8])
        {
            int b = s & ~3;
            if (b + 3 >= slotCount) continue;
            for (int f = 0; f < frames; f++)
            {
                for (int i = 0; i < 4; i++) q[i] = slots[b + i][f];
                Normalise(q);
                for (int i = 0; i < 4; i++) slots[b + i][f] = q[i];
            }
        }
        return new DecodedBlock(frames, slots);
    }

    private static void Normalise(Span<float> q)
    {
        float n = MathF.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
        if (n <= 1e-8f) return;
        for (int i = 0; i < 4; i++) q[i] /= n;
    }

    public static float[]? DeltaCurve(int frames, ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 16) return null;
        int words = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw);
        int offsetBits = raw[4], anchorBits = raw[5], laneWords = BinaryPrimitives.ReadUInt16LittleEndian(raw[6..]);
        float scale = BinaryPrimitives.ReadSingleLittleEndian(raw[8..]), offset = BinaryPrimitives.ReadSingleLittleEndian(raw[12..]);
        if (words < 4 || 4 * words > raw.Length || 4 + Lanes * laneWords > words) return null;
        int prefixWords = words - 4 - Lanes * laneWords;
        var prefix = raw.Slice(16, 4 * prefixWords);
        int laneBase = 16 + 4 * prefixWords;
        var lanes = new byte[Lanes][];
        for (int l = 0; l < Lanes; l++)
        {
            lanes[l] = new byte[4 * laneWords];
            for (int w = 0; w < laneWords; w++)
                raw.Slice(laneBase + 4 * (Lanes * w + l), 4).CopyTo(lanes[l].AsSpan(4 * w));
        }
        int supers = (frames + SuperFrames - 1) / SuperFrames;
        var anchors = new int[supers];
        for (int i = 0; i < supers; i++) anchors[i] = (int)Bits(prefix, supers * offsetBits + i * anchorBits, anchorBits);

        int top = 0;
        for (int i = prefix.Length - 1; i >= 0; i--)
            if (prefix[i] != 0)
            {
                top = 8 * i + 8 - System.Numerics.BitOperations.LeadingZeroCount((uint)prefix[i]) + 24;
                break;
            }
        int groups = Math.Max(0, (frames - 1 + 7) / 8);
        var widths = new List<int>(groups);
        for (int p = supers * (offsetBits + anchorBits); p < top;)
        {
            int zeros = 0;
            while (p < top && Bits(prefix, p, 1) == 0) { zeros++; p++; }
            if (p >= top) break;
            p++;
            widths.Add(zeros);
        }
        if (widths.Count != groups) return null;

        var deltas = new int[Lanes * groups];
        int bitPos = 0, d = 0;
        foreach (int width in widths)
        {
            for (int l = 0; l < Lanes; l++)
            {
                uint u = Bits(lanes[l], bitPos, width);
                deltas[d++] = (int)(u >> 1) ^ -(int)(u & 1);
            }
            bitPos += width;
        }
        var values = new float[frames];
        for (int sb = 0; sb < supers; sb++)
        {
            int start = SuperFrames * sb;
            int position = anchors[sb], velocity = 0;
            values[start] = offset + position * scale;
            for (int t = start + 1; t < Math.Min(frames, start + SuperFrames); t++)
            {
                velocity = unchecked(velocity + (t - 1 < deltas.Length ? deltas[t - 1] : 0));
                position = unchecked(position + velocity);
                values[t] = offset + position * scale;
            }
        }
        return values;
    }
}
