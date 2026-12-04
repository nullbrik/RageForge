/* RAGEFORGE - Audio Metadata References */

using System.Buffers.Binary;

namespace RageForge.Gta6.Audio;

public enum AudioRefKind : uint
{
    GameObject = 1,
    Sound = 2,
    Music = 4,
}

public sealed class AudioReferences
{
    public required HashSet<int> Internal { get; init; }
    public required List<(uint Hash, uint Kind)> External { get; init; }
    public required HashSet<int> ExternalAt { get; init; }

    public static AudioReferences? Read(AudioMetaFile m)
    {
        var b = m.Bytes;
        long p = m.IndexEnd;
        uint? U(long o) => o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)o)) : null;
        HashSet<int> Offsets(long at, int n)
        {
            var set = new HashSet<int>(n);
            for (int i = 0; i < n; i++)
                if (U(at + 4L * i) is { } f && f >= 8 && f - 8 + 4 <= m.DataLength) set.Add((int)(f - 8));
            return set;
        }
        HashSet<int> intern = [];
        int[] skip;
        if (m.Schema == AudioSchema.GameObjects) skip = [12, 4, 4, 4];
        else if (m.Schema == AudioSchema.Music)
        {
            if (U(p) is not { } c || p + 4 + 4L * c > b.Length) return null;
            intern = Offsets(p + 4, (int)c);
            p += 4 + 4L * c;
            skip = [4, 4];
        }
        else return null;
        for (int s = 0; s < skip.Length; s++)
        {
            if (U(p) is not { } c || p + 4 + (long)c * skip[s] > b.Length) return null;
            if (m.Schema == AudioSchema.GameObjects && s == 3) intern = Offsets(p + 4, (int)c);
            p += 4 + (long)c * skip[s];
        }
        if (U(p) is not { } en || p + 4 + 8L * en > b.Length) return null;
        var ext = new List<(uint, uint)>((int)en);
        for (int i = 0; i < en; i++) ext.Add((U(p + 4 + 8L * i)!.Value, U(p + 8 + 8L * i)!.Value));
        p += 4 + 8L * en;
        if (U(p) is not { } rn || p + 4 + 4L * rn > b.Length) return null;
        return new AudioReferences { Internal = intern, External = ext, ExternalAt = Offsets(p + 4, (int)rn) };
    }

    public (uint Hash, AudioRefKind Kind)? ExternalAtOffset(AudioMetaFile m, int dataOffset)
    {
        if (!ExternalAt.Contains(dataOffset) || dataOffset + 4 > m.DataLength) return null;
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(m.Data[dataOffset..]);
        return v < External.Count ? (External[(int)v].Hash, (AudioRefKind)External[(int)v].Kind) : null;
    }

    public int? Target(AudioMetaFile m, int dataOffset)
    {
        if (dataOffset < 0 || dataOffset + 4 > m.DataLength) return null;
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(m.Data[dataOffset..]);
        if (ExternalAt.Contains(dataOffset))
            return v < External.Count && m.ByHash.TryGetValue(External[(int)v].Hash, out int j) ? j : null;
        if (Internal.Contains(dataOffset)) return v < m.Objects.Count ? (int)v : null;
        return null;
    }

    public uint? TargetHash(AudioMetaFile m, int dataOffset)
    {
        if (dataOffset < 0 || dataOffset + 4 > m.DataLength) return null;
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(m.Data[dataOffset..]);
        if (ExternalAt.Contains(dataOffset)) return v < External.Count ? External[(int)v].Hash : null;
        if (Internal.Contains(dataOffset)) return v < m.Objects.Count ? m.Objects[(int)v].Hash : null;
        return null;
    }
}
