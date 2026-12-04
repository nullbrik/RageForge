/* RAGEFORGE - GTA VI Ped Kit */

using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public sealed class Gta6PedKit
{
    private readonly string _root;
    private readonly IReadOnlyList<IndexEntry> _index;
    private readonly Lazy<FacePresets> _faces;
    private readonly Lazy<Wardrobe?> _wardrobe;
    private readonly Lazy<ClothingLibrary?> _clothing;
    private readonly Lazy<HairLinks?> _hair;
    private readonly Lazy<SkinMaterials?> _skin;

    public Gta6PedKit(string root, IReadOnlyList<IndexEntry> index, ModelWardrobes? wardrobes)
    {
        _root = root;
        _index = index;
        Wardrobes = wardrobes;
        Characters = wardrobes is null ? PedLibrary.Build(index) : PedLibrary.Build(index, wardrobes);
        _faces = new(() => Try(() => FacePresets.Load(root, index)) ?? FacePresets.Empty);
        _wardrobe = new(() => Try(() => Wardrobe.Load(index, root)));
        _clothing = new(() => Try(() => ClothingLibrary.Load(root, index)));
        _hair = new(() => Try(() => HairLinks.Load(root, index, GameIndexer.DefaultIndexDir)));
        _skin = new(() => Try(() => SkinMaterials.Load(root, index)));
    }

    public ModelWardrobes? Wardrobes { get; }

    public IReadOnlyList<PedCharacter> Characters { get; }

    public static Gta6PedKit Load(string root, IReadOnlyList<IndexEntry> index) =>
        new(root, index, Try(() => ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir)));

    public PedCharacter? Find(string name) => PedLibrary.Find(Characters, name);

    public PedCharacter? OfWardrobe(IndexEntry wardrobe)
    {
        if (Wardrobes?.Models.FirstOrDefault(m => ReferenceEquals(m.Wardrobe, wardrobe)) is not { } model) return null;
        return Characters.FirstOrDefault(c => c.WardrobeId == model.Id);
    }

    public AssembledPed Assemble(PedCharacter character, TextureCatalog catalog) =>
        PedAssembler.Assemble(_root, character, catalog, character.Head is null ? FacePresets.Empty : _faces.Value, _wardrobe.Value, _clothing.Value, _hair.Value, _skin.Value);

    public List<Skeleton> Bodies() => Gta6ModelExporter.Bodies(_root, _index);

    private static T? Try<T>(Func<T> load) where T : class
    {
        try { return load(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }
}
