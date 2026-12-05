/* RAGEFORGE - RDR2 Shader */

using System.Buffers.Binary;

namespace RageForge.Rdr2.Resources;

public enum Rdr2ParamType : byte
{
    Texture = 0,
    Uav = 1,
    Sampler = 2,
    Constant = 3,
}

public readonly record struct Rdr2ParamInfo(uint Name, uint Data)
{
    public Rdr2ParamType Type => (Rdr2ParamType)(Data & 3);
    public int SlotIndex => (int)((Data >> 2) & 0xFF);
    public int BufferIndex => (int)((Data >> 2) & 0x3F);
    public int Offset => (int)((Data >> 8) & 0xFFF);
    public int Length => (int)((Data >> 20) & 0xFFF);
}

public sealed record Rdr2ShaderTexture(uint Param, string Name);

public sealed class Rdr2Shader
{
    public const int Size = 0x40;
    public const int ThreadCopies = 4;

    public required uint NameHash { get; init; }
    public required byte DrawBucket { get; init; }
    public required IReadOnlyList<Rdr2ParamInfo> Params { get; init; }
    public required IReadOnlyList<Rdr2ShaderTexture> Textures { get; init; }
    public required IReadOnlyDictionary<uint, float[]> Constants { get; init; }

    public int Bucket => DrawBucket & 0x7F;
    public bool IsInstanced => (DrawBucket & 0x80) != 0;

    public string? Texture(uint param) => Textures.FirstOrDefault(t => t.Param == param)?.Name;

    public float[]? Constant(uint param) => Constants.TryGetValue(param, out var v) ? v : null;

    public static Rdr2Shader Read(Rsc8Resource r, ulong pointer)
    {
        var s = r.Span(pointer, Size);
        uint name = BinaryPrimitives.ReadUInt32LittleEndian(s);
        ulong parameters = BinaryPrimitives.ReadUInt64LittleEndian(s[0x08..]);
        ulong textureRefs = BinaryPrimitives.ReadUInt64LittleEndian(s[0x10..]);
        ulong paramData = BinaryPrimitives.ReadUInt64LittleEndian(s[0x20..]);
        byte bucket = s[0x39];

        var infos = new List<Rdr2ParamInfo>();
        var textures = new List<Rdr2ShaderTexture>();
        var constants = new Dictionary<uint, float[]>();
        if (r.IsValid(paramData))
        {
            var head = r.Span(paramData, 8);
            int buffers = head[0];
            int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            var list = r.Span(paramData + 8, Rdr2Drawable.ByteLength(count, 8));
            for (int i = 0; i < count; i++)
                infos.Add(new Rdr2ParamInfo(BinaryPrimitives.ReadUInt32LittleEndian(list[(i * 8)..]), BinaryPrimitives.ReadUInt32LittleEndian(list[(i * 8 + 4)..])));

            foreach (var info in infos)
            {
                switch (info.Type)
                {
                    case Rdr2ParamType.Texture when r.IsValid(textureRefs):
                        ulong tex = r.U64(textureRefs + (ulong)info.SlotIndex * 8);
                        if (r.IsValid(tex) && r.String(r.U64(tex + 0x28)) is { Length: > 0 } texName)
                            textures.Add(new Rdr2ShaderTexture(info.Name, texName));
                        break;
                    case Rdr2ParamType.Constant when r.IsValid(parameters) && info.BufferIndex < buffers && info.Length > 0:
                        ulong buffer = r.U64(parameters + (ulong)info.BufferIndex * 8);
                        if (!r.IsValid(buffer)) break;
                        var bytes = r.SpanUpTo(buffer + (ulong)info.Offset, info.Length);
                        var values = new float[bytes.Length / 4];
                        for (int k = 0; k < values.Length; k++)
                            values[k] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(k * 4)..]);
                        constants.TryAdd(info.Name, values);
                        break;
                }
            }
        }
        return new Rdr2Shader { NameHash = name, DrawBucket = bucket, Params = infos, Textures = textures, Constants = constants };
    }
}
