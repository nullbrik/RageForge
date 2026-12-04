/* RAGEFORGE - RDR2 Vertex Format */

using System.Buffers.Binary;
using System.Numerics;

namespace RageForge.Rdr2.Resources;

public enum Rdr2VertexType : byte
{
    None = 0,
    Float4 = 2,
    Float3 = 6,
    Half4 = 10,
    Float2 = 16,
    Dec3N = 24,
    Rgba8Unorm = 28,
    Rgba8Uint = 30,
    Half2 = 34,
}

public static class Rdr2VertexSlot
{
    public const int Count = 52;
    public const int Position = 0;
    public const int Normal = 4;
    public const int Tangent = 8;
    public const int Binormal = 12;
    public const int BlendWeight = 16;
    public const int BlendIndices = 20;
    public const int Colour = 24;
    public const int TexCoord = 28;
    public const int TexCoordCount = 24;

    public static string Name(int slot) => slot switch
    {
        < 4 => $"POSITION{Suffix(slot)}",
        < 8 => $"NORMAL{Suffix(slot - 4)}",
        < 12 => $"TANGENT{Suffix(slot - 8)}",
        < 16 => $"BINORMAL{Suffix(slot - 12)}",
        < 20 => $"BLENDWEIGHT{Suffix(slot - 16)}",
        < 24 => $"BLENDINDICES{Suffix(slot - 20)}",
        < 28 => $"COLOR{slot - 24}",
        < Count => $"TEXCOORD{slot - 28}",
        _ => $"SLOT{slot}",
    };

    private static string Suffix(int i) => i == 0 ? "" : i.ToString();
}

public sealed class Rdr2VertexFormat
{
    public const int Size = 316;

    public Rdr2VertexFormat(uint[] offsets, byte[] sizes, Rdr2VertexType[] types, uint data)
    {
        Offsets = offsets;
        Sizes = sizes;
        Types = types;
        Data = data;
    }

    public uint[] Offsets { get; }
    public byte[] Sizes { get; }
    public Rdr2VertexType[] Types { get; }
    public uint Data { get; }

    public bool IsSoa => (Data & 1) != 0;
    public int Stride => (int)((Data >> 2) & 0xFF);
    public int VertexCount => (int)(Data >> 10);

    public static Rdr2VertexFormat Parse(ReadOnlySpan<byte> b)
    {
        if (b.Length < Size)
            throw new InvalidDataException("vertex format is shorter than 316 bytes.");
        var offsets = new uint[Rdr2VertexSlot.Count];
        var sizes = new byte[Rdr2VertexSlot.Count];
        var types = new Rdr2VertexType[Rdr2VertexSlot.Count];
        for (int i = 0; i < Rdr2VertexSlot.Count; i++)
        {
            offsets[i] = BinaryPrimitives.ReadUInt32LittleEndian(b[(i * 4)..]);
            sizes[i] = b[208 + i];
            types[i] = (Rdr2VertexType)b[260 + i];
        }
        return new Rdr2VertexFormat(offsets, sizes, types, BinaryPrimitives.ReadUInt32LittleEndian(b[312..]));
    }

    public bool Has(int slot) => Types[slot] != Rdr2VertexType.None;

    public int FirstPresent(int slot, int count)
    {
        for (int i = slot; i < slot + count; i++)
            if (Has(i))
                return i;
        return -1;
    }

    public static int ElementSize(Rdr2VertexType type) => type switch
    {
        Rdr2VertexType.Float4 => 16,
        Rdr2VertexType.Float3 => 12,
        Rdr2VertexType.Half4 or Rdr2VertexType.Float2 => 8,
        Rdr2VertexType.Dec3N or Rdr2VertexType.Rgba8Unorm or Rdr2VertexType.Rgba8Uint or Rdr2VertexType.Half2 => 4,
        _ => 0,
    };

    public static Vector4 Decode(Rdr2VertexType type, ReadOnlySpan<byte> e) => type switch
    {
        Rdr2VertexType.Float4 => new Vector4(F(e, 0), F(e, 4), F(e, 8), F(e, 12)),
        Rdr2VertexType.Float3 => new Vector4(F(e, 0), F(e, 4), F(e, 8), 0),
        Rdr2VertexType.Half4 => new Vector4(H(e, 0), H(e, 2), H(e, 4), H(e, 6)),
        Rdr2VertexType.Float2 => new Vector4(F(e, 0), F(e, 4), 0, 0),
        Rdr2VertexType.Dec3N => Dec3N(BinaryPrimitives.ReadUInt32LittleEndian(e)),
        Rdr2VertexType.Rgba8Unorm => new Vector4(e[0] / 255f, e[1] / 255f, e[2] / 255f, e[3] / 255f),
        Rdr2VertexType.Rgba8Uint => new Vector4(e[0], e[1], e[2], e[3]),
        Rdr2VertexType.Half2 => new Vector4(H(e, 0), H(e, 2), 0, 0),
        _ => Vector4.Zero,
    };

    public static Vector4 Dec3N(uint u) => new(Signed10(u), Signed10(u >> 10), Signed10(u >> 20), (u >> 30) == 3 ? -1f : u >> 30);

    private static float Signed10(uint v)
    {
        v &= 0x3FF;
        return (v & 0x200) != 0 ? (v & 0x1FF) / 511f : -((~v) & 0x1FF) / 511f;
    }

    private static float F(ReadOnlySpan<byte> e, int o) => BinaryPrimitives.ReadSingleLittleEndian(e[o..]);

    private static float H(ReadOnlySpan<byte> e, int o) => (float)BinaryPrimitives.ReadHalfLittleEndian(e[o..]);
}
