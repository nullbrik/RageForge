/* RAGEFORGE - Hair Lighting */

using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed record HairTable(float[] Values, int Channels, int Width, int Height, int Depth);

public sealed class HairLighting
{
    public const ulong FibreTable = 0xa08990fd0ae2b38e;
    public const ulong AzimuthTable = 0x325a463e5738bef9;
    public const ulong ReflectanceTable = 0xe928838e4c2cb253;
    public const ulong ColourTable = 0xfd954c597b21d41c;

    private HairLighting(HairTable fibre, HairTable azimuth, HairTable reflectance, HairTable colour)
    {
        Fibre = fibre;
        Azimuth = azimuth;
        Reflectance = reflectance;
        Colour = colour;
    }

    public HairTable Fibre { get; }
    public HairTable Azimuth { get; }
    public HairTable Reflectance { get; }
    public HairTable Colour { get; }

    public static HairLighting? Load(TextureCatalog catalog)
    {
        var tables = new[] { FibreTable, AzimuthTable, ReflectanceTable, ColourTable }.Select(h => catalog.DecodeFloats(h) is { } f
            ? new HairTable(f.Values, f.Channels, (int)f.Width, (int)f.Height, (int)f.Depth)
            : null).ToArray();
        if (tables.Any(t => t is null)) return null;
        return new HairLighting(tables[0]!, tables[1]!, tables[2]!, tables[3]!);
    }
}
