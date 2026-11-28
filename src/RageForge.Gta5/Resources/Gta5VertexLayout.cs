/* RAGEFORGE - GTA V Vertex Layout */

namespace RageForge.Gta5.Resources;

public enum Gta5VertexSemantic
{
    Position,
    BlendWeights,
    BlendIndices,
    Normal,
    Colour0,
    Colour1,
    TexCoord0,
    TexCoord1,
    TexCoord2,
    TexCoord3,
    TexCoord4,
    TexCoord5,
    TexCoord6,
    TexCoord7,
    Tangent,
    Binormal,
}

public enum Gta5VertexType : byte
{
    Nothing = 0,
    Half2 = 1,
    Float = 2,
    Half4 = 3,
    FloatUnk = 4,
    Float2 = 5,
    Float3 = 6,
    Float4 = 7,
    UByte4 = 8,
    Colour = 9,
    Dec3N = 10,
}

public sealed class Gta5VertexLayout
{
    private readonly int[] _offsets = new int[16];
    private readonly Gta5VertexType[] _types = new Gta5VertexType[16];

    public Gta5VertexLayout(uint flags, ulong types, int stride)
    {
        Flags = flags;
        Types = types;
        Stride = stride;
        int offset = 0;
        for (int i = 0; i < 16; i++)
        {
            _offsets[i] = -1;
            if ((flags & (1u << i)) == 0) continue;
            var type = (Gta5VertexType)((types >> (i * 4)) & 0xF);
            _types[i] = type;
            _offsets[i] = offset;
            offset += Size(type);
        }
        PackedSize = offset;
    }

    public uint Flags { get; }
    public ulong Types { get; }
    public int Stride { get; }
    public int PackedSize { get; }

    public static Gta5VertexLayout Read(Rsc7Resource r, ulong pointer) =>
        new(r.U32(pointer), r.U64(pointer + 8), r.U16(pointer + 4));

    public static int Size(Gta5VertexType type) => type switch
    {
        Gta5VertexType.Half2 or Gta5VertexType.Float or Gta5VertexType.UByte4 or Gta5VertexType.Colour or Gta5VertexType.Dec3N => 4,
        Gta5VertexType.Half4 or Gta5VertexType.Float2 => 8,
        Gta5VertexType.Float3 => 12,
        Gta5VertexType.Float4 => 16,
        _ => 0,
    };

    public bool Has(Gta5VertexSemantic s) => _offsets[(int)s] >= 0;

    public int Offset(Gta5VertexSemantic s) => _offsets[(int)s];

    public Gta5VertexType Type(Gta5VertexSemantic s) => _types[(int)s];
}
