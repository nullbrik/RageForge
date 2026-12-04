/* RAGEFORGE - GTA V Texture Adapter */

using RageForge.Core.Hashing;
using RageForge.Core.Imaging;
using RageForge.Gta5.Resources;
using RageForge.Rage.Resources;
using RageForge.Rage.Textures;

namespace RageForge.Gta5.Adapters;

public sealed class Gta5TextureSource : ITextureSource
{
    private readonly Dictionary<TextureInfo, Gta5Texture> _owners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ulong, TextureInfo> _byHash = [];

    public Gta5TextureSource(IEnumerable<Gta5Texture> textures)
    {
        var list = new List<TextureInfo>();
        foreach (var t in textures)
        {
            var info = new TextureInfo(t.Name, Joaat.Hash(t.Name), t.Width, t.Height, Math.Max(t.Depth, 1), (int)t.Levels, t.Format, t.D3dFormat, t.FormatName);
            list.Add(info);
            _owners[info] = t;
            _byHash.TryAdd(info.Hash, info);
        }
        Textures = list;
    }

    public IReadOnlyList<TextureInfo> Textures { get; }

    public static Gta5TextureSource FromDictionary(IResource resource) =>
        new(Gta5TextureDictionary.Read(Gta5Adapters.Rsc7(resource)));

    public Gta5Texture TextureOf(TextureInfo texture) =>
        _owners.TryGetValue(texture, out var t) ? t : throw new ArgumentException($"{texture.Name} does not belong to this source.", nameof(texture));

    public TextureInfo? Find(ulong hash) => _byHash.GetValueOrDefault(hash);

    public DecodedImage? Decode(TextureInfo texture, uint maxDimension = 0)
    {
        var t = TextureOf(texture);
        return t.Decodable ? t.Decode(maxDimension) : null;
    }

    public TextureBlocks? ReadBlocks(TextureInfo texture, uint maxDimension = 0)
    {
        var t = TextureOf(texture);
        if (!t.Decodable || t.Depth > 1)
            return null;
        int level = t.LevelFor(maxDimension);
        return TextureBlocks.Create(t.Format, Math.Max(t.Width >> level, 1), Math.Max(t.Height >> level, 1), t.ReadLevels(level));
    }
}

public static class Gta5Adapters
{
    public static Rsc7Resource Rsc7(IResource resource) =>
        resource is Gta5Resource g ? g.Inner : throw new ArgumentException("not a GTA V resource.", nameof(resource));
}
