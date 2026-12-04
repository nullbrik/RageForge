/* RAGEFORGE - GTA VI Texture Adapter */

using RageForge.Core.Imaging;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Rage.Textures;

namespace RageForge.Gta6.Adapters;

public sealed class Gta6TextureSource : ITextureSource
{
    private readonly Dictionary<TextureInfo, (TtpfStore Store, TtpfTexture Texture)> _owners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TtpfTexture, TextureInfo> _infos = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ulong, TextureInfo> _byHash = [];
    private readonly TextureCatalog? _catalog;

    public Gta6TextureSource(IEnumerable<TtpfStore> stores, TextureCatalog? catalog = null)
    {
        _catalog = catalog;
        var list = new List<TextureInfo>();
        foreach (var store in stores)
            foreach (var t in store.Textures)
            {
                if (_infos.ContainsKey(t))
                    continue;
                var info = Info(t);
                list.Add(info);
                _infos[t] = info;
                _owners[info] = (store, t);
                _byHash.TryAdd(t.Hash, info);
            }
        Textures = list;
    }

    public Gta6TextureSource(TextureCatalog catalog) : this(catalog.Stores, catalog)
    {
    }

    public IReadOnlyList<TextureInfo> Textures { get; }

    public static TextureInfo Info(TtpfTexture t) =>
        new(null, t.Hash, t.Width, t.Height, t.Slices, (int)t.Mips, t.Format.ToTexel(), t.DxgiFormat, t.FormatName);

    public TextureInfo? Find(ulong hash)
    {
        if (_byHash.TryGetValue(hash, out var info))
            return info;
        return _catalog?.Find(hash) is { } aliased ? _infos.GetValueOrDefault(aliased) : null;
    }

    public DecodedImage? Decode(TextureInfo texture, uint maxDimension = 0)
    {
        var (store, t) = Owner(texture);
        try
        {
            var d = TtpfDecoder.Decode(store, t, maxDimension);
            return new DecodedImage(d.Rgba, d.Width, d.Height);
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public TextureBlocks? ReadBlocks(TextureInfo texture, uint maxDimension = 0)
    {
        var (store, t) = Owner(texture);
        try
        {
            return TtpfDecoder.ReadBlocks(store, t, maxDimension) is { } chain
                ? new TextureBlocks(chain.Format.ToTexel(), chain.Width, chain.Height, chain.Levels)
                : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private (TtpfStore Store, TtpfTexture Texture) Owner(TextureInfo texture) =>
        _owners.TryGetValue(texture, out var owner)
            ? owner
            : throw new ArgumentException($"texture 0x{texture.Hash:x16} does not belong to this source.", nameof(texture));
}
