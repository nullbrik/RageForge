/* RAGEFORGE - GTA V Texture Dictionary */

namespace RageForge.Gta5.Resources;

public static class Gta5TextureDictionary
{
    public const int LegacyVersion = 13;
    private const int MaxTextures = 4096;

    public static List<Gta5Texture> Read(Rsc7Resource r)
    {
        if (r.Version != LegacyVersion)
            throw new NotSupportedException($"texture dictionary version {r.Version} not supported (expected {LegacyVersion}).");
        return Read(r, Rsc7Resource.SystemBase);
    }

    public static List<Gta5Texture> Read(Rsc7Resource r, ulong pointer)
    {
        ulong list = r.U64(pointer + 0x30);
        int count = r.U16(pointer + 0x38);
        if (count > MaxTextures)
            throw new InvalidDataException($"texture dictionary claims {count} textures.");
        var textures = new List<Gta5Texture>(count);
        for (int i = 0; i < count; i++)
        {
            ulong item = r.U64(list + (ulong)i * 8);
            if (item != 0)
                textures.Add(Gta5Texture.Read(r, item));
        }
        return textures;
    }
}
