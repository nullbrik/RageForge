/* RAGEFORGE - Skinning */

using System.Buffers.Binary;

namespace RageForge.Gta6.Model;

public static class Skinning
{
    public const uint JointsSlot = 8;
    public const uint WeightsSlot = 6;
    public const uint ExtraJointsSlot = 9;
    public const uint ExtraWeightsSlot = 7;

    public static (ushort[] Joints, byte[] Weights)? Decode(ReadOnlySpan<byte> blob, MeshBlobHeader h, int v)
    {
        if (v == 0 || Stream(h, JointsSlot) is not { } js) return null;
        int width = Width(h, js.Off, blob.Length, v);
        ushort[]? joints = Joints(blob, js.Off, js.Fmt, width, v);
        if (joints is null) return null;
        bool blend = js.Fmt is 0x25 or 0x8c or 0x4a || width is >= 4 and < 16;
        byte[] weights = new byte[4 * v];
        if (blend && Stream(h, WeightsSlot) is { Fmt: 0x26 } ws && ws.Off + 4 * v <= blob.Length)
            blob.Slice(ws.Off, 4 * v).CopyTo(weights);
        else
            for (int i = 0; i < v; i++) weights[4 * i] = 255;

        if (blend && Stream(h, ExtraWeightsSlot) is { Fmt: 0x26 } xw && xw.Off + 4 * v <= blob.Length
            && Stream(h, ExtraJointsSlot) is { } xj && (xj.Fmt == js.Fmt && js.Fmt is 0x25 or 0x8c)
            && Joints(blob, xj.Off, xj.Fmt, Width(h, xj.Off, blob.Length, v), v) is { } extra)
            Merge(joints, weights, extra, blob.Slice(xw.Off, 4 * v), v);
        return (joints, weights);
    }

    private static (int Off, uint Fmt)? Stream(MeshBlobHeader h, uint slot)
    {
        foreach (var (s, off, fmt) in h.Sections)
            if (s == slot) return ((int)off, fmt);
        return null;
    }

    private static int Width(MeshBlobHeader h, int off, int length, int v)
    {
        int next = length;
        foreach (var (_, o, _) in h.Sections)
            if (o > off && o < next) next = (int)o;
        return (next - off) / v;
    }

    private static ushort[]? Joints(ReadOnlySpan<byte> b, int off, uint fmt, int width, int v)
    {
        int stride = fmt switch
        {
            0x25 => 4,
            0x8c => 16,
            0x4a => 8,
            0x00 when width is >= 8 and < 16 => 8,
            0x00 when width is >= 4 and < 8 => 4,
            0x00 when width is >= 2 and < 4 => 2,
            0x00 when width == 1 => 1,
            _ => 0,
        };
        if (stride == 0 || off + (long)stride * v > b.Length) return null;
        var j = new ushort[4 * v];
        for (int i = 0; i < v; i++)
        {
            var e = b.Slice(off + stride * i, stride);
            switch (fmt, stride)
            {
                case (0x8c, _):
                    for (int k = 0; k < 4; k++) j[4 * i + k] = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(e[(4 * k)..]) & 0x0fff);
                    break;
                case (_, 8):
                    for (int k = 0; k < 4; k++) j[4 * i + k] = BinaryPrimitives.ReadUInt16LittleEndian(e[(2 * k)..]);
                    break;
                case (_, 4):
                    for (int k = 0; k < 4; k++) j[4 * i + k] = e[k];
                    break;
                case (_, 2):
                    j[4 * i] = BinaryPrimitives.ReadUInt16LittleEndian(e);
                    break;
                default:
                    j[4 * i] = e[0];
                    break;
            }
        }
        return j;
    }

    private static void Merge(ushort[] joints, byte[] weights, ushort[] extraJoints, ReadOnlySpan<byte> extraWeights, int v)
    {
        Span<(int W, ushort J)> all = stackalloc (int, ushort)[8];
        for (int i = 0; i < v; i++)
        {
            for (int k = 0; k < 4; k++)
            {
                all[k] = (weights[4 * i + k], joints[4 * i + k]);
                all[4 + k] = (extraWeights[4 * i + k], extraJoints[4 * i + k]);
            }
            all.Sort((a, b) => b.W.CompareTo(a.W));
            int sum = all[0].W + all[1].W + all[2].W + all[3].W;
            int given = 0;
            for (int k = 0; k < 4; k++)
            {
                int w = sum == 0 ? (k == 0 ? 255 : 0) : k < 3 ? all[k].W * 255 / sum : 255 - given;
                given += w;
                weights[4 * i + k] = (byte)w;
                joints[4 * i + k] = all[k].J;
            }
        }
    }
}
