/* RAGEFORGE - GTA VI Ped Kit */

using RageForge.Core.Hashing;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Export;

public sealed record PedBodyRigs(RigProgram? FemaleBody, RigProgram? FemaleGarment, RigProgram? MaleBody, RigProgram? MaleGarment, string? Xml, IReadOnlyList<BodyPreset> Presets);

public sealed class Gta6PedKit
{
    private readonly string _root;
    private readonly IReadOnlyList<IndexEntry> _index;
    private readonly Lazy<FacePresets> _faces;
    private readonly Lazy<Wardrobe?> _wardrobe;
    private readonly Lazy<ClothingLibrary?> _clothing;
    private readonly Lazy<HairLinks?> _hair;
    private readonly Lazy<SkinMaterials?> _skin;
    private readonly Lazy<PedBodyRigs?> _bodyRigs;
    private readonly Lazy<FaceNetworkStore?> _faceNetworks;
    private readonly Lazy<PedDecorations?> _decorations;
    private readonly Lazy<SkinOverlays?> _overlays;
    private readonly Lazy<PedStitches?> _stitches;
    private readonly Lazy<HairStrandTables?> _strandTables;
    private readonly Lazy<HairAssetSets?> _hairSets;
    private readonly Lazy<PartSkins?> _partSkins;

    public Gta6PedKit(string root, IReadOnlyList<IndexEntry> index, ModelWardrobes? wardrobes)
    {
        _root = root;
        _index = index;
        Wardrobes = wardrobes;
        Characters = wardrobes is null ? PedLibrary.Build(index) : PedLibrary.Build(index, wardrobes);
        _faces = new(() => Try(() => FacePresets.Load(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir)) ?? FacePresets.Empty);
        _wardrobe = new(() => Try(() => Wardrobe.Load(index, root)));
        _clothing = new(() => Try(() => ClothingLibrary.Load(root, index)));
        _hair = new(() => Try(() => HairLinks.Load(root, index, GameIndexer.DefaultIndexDir)));
        _skin = new(() => Try(() => SkinMaterials.Load(root, index)));
        _bodyRigs = new(() => Try<PedBodyRigs>(LoadBodyRigs));
        _faceNetworks = new(() => Try(() => FaceNetworkStore.Load(root, index.Select(e => e.Archive).Distinct().ToList(), GameIndexer.DefaultIndexDir)));
        _decorations = new(() => Try(() => PedDecorations.Load(root, index)));
        _overlays = new(() => Try(() => SkinOverlays.Load(root, index)));
        _stitches = new(() => Try(() => PedStitches.Load(root, index, GameIndexer.DefaultIndexDir)));
        _strandTables = new(() => Try(() => HairStrandTables.Load(root, index)));
        _hairSets = new(() => Try(() => HairAssetSets.Load(root, index, GameIndexer.DefaultIndexDir)));
        _partSkins = new(() => Try(() => PartSkins.Load(root, index)));
    }

    public string Root => _root;

    public IReadOnlyList<IndexEntry> Index => _index;

    public ModelWardrobes? Wardrobes { get; }

    public IReadOnlyList<PedCharacter> Characters { get; }

    public FacePresets Faces => _faces.Value;

    public PedBodyRigs? BodyRigs => _bodyRigs.Value;

    public FaceNetworkStore? FaceNetworks => _faceNetworks.Value;

    public static Gta6PedKit Load(string root, IReadOnlyList<IndexEntry> index) =>
        new(root, index, Try(() => ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir)));

    public PedCharacter? Find(string name) => PedLibrary.Find(Characters, name);

    public PedCharacter? OfWardrobe(IndexEntry wardrobe)
    {
        if (Wardrobes?.Models.FirstOrDefault(m => ReferenceEquals(m.Wardrobe, wardrobe)) is not { } model) return null;
        return Characters.FirstOrDefault(c => c.WardrobeId == model.Id);
    }

    public AssembledPed Assemble(PedCharacter character, TextureCatalog catalog) =>
        PedAssembler.Assemble(_root, character, catalog, character.Head is null ? FacePresets.Empty : _faces.Value, _wardrobe.Value, _clothing.Value, _hair.Value, _skin.Value,
            _decorations.Value, _overlays.Value, _stitches.Value, _strandTables.Value, _hairSets.Value, _partSkins.Value);

    public AssembledPed Assemble(PedCharacter character, TextureCatalog catalog, int lod)
    {
        if (lod <= 0) return Assemble(character, catalog);
        var pieces = character.Pieces.Select(p => LodCopy(p.Entry, lod) is { } copy ? p with { Entry = copy } : p).ToList();
        using (Drawable.UseLod(lod))
            return Assemble(character with { Pieces = pieces }, catalog);
    }

    public int LodCount(PedCharacter character) => character.Pieces.Select(p => LodChain(p.Entry).Count).DefaultIfEmpty(1).Max();

    public List<(IndexEntry Entry, int Slot, long Vertices)> LodChain(IndexEntry entry)
    {
        var chain = new List<(IndexEntry, int, long)>();
        foreach (var copy in _index.Where(e => e.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase) && e.Tag == entry.Tag && e.Kind == entry.Kind))
        {
            try
            {
                var r = copy.Load(Path.Combine(_root, copy.Archive), withGfx: true);
                var counts = Drawable.LodVertexCounts(r);
                bool any = false;
                for (int k = 0; k < counts.Count; k++)
                    if (counts[k] > 0) { chain.Add((copy, k, counts[k])); any = true; }
                if (!any) chain.Add((copy, 0, (long)copy.Size));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException)
            {
            }
        }
        return [.. chain.OrderByDescending(c => c.Item3).ThenByDescending(c => c.Item1.Size)];
    }

    private IndexEntry? LodCopy(IndexEntry entry, int lod)
    {
        var chain = LodChain(entry);
        if (chain.Count == 0) return null;
        var bySlot = chain.Where(c => c.Slot == lod).ToList();
        return bySlot.Count > 0 ? bySlot[0].Entry : chain[Math.Min(lod, chain.Count - 1)].Entry;
    }

    public List<(string Name, FaceTextures Textures)> HeadSkins(string headName)
    {
        var result = new List<(string, FaceTextures)>();
        var faces = _faces.Value;
        var (own, source) = faces.For(headName);
        if (own is { } o && source is not null) result.Add((source, o));
        if (FacePresets.HeadKey(headName) is not { } key) return result;
        foreach (var name in _index.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
            if (FacePresets.HeadKey(name) == key && faces.TryGet(Joaat.Hash(name), out var t) && !result.Exists(r => r.Item2 == t))
                result.Add((name, t));
        return result;
    }

    public List<Skeleton> Bodies() => Gta6ModelExporter.Bodies(_root, _index);

    private PedBodyRigs LoadBodyRigs()
    {
        var dict = BodyShapes.RigDictionary(_root, _index, GameIndexer.DefaultIndexDir);
        RigProgram? Rig(string path) => dict is not null && BodyShapes.DictionaryRig(dict, path) is { } b ? RigProgram.Parse(b) : null;
        var xml = BodyShapes.BodyTypeXml(_root, _index);
        return new PedBodyRigs(Rig(BodyShapes.FemaleBodyRig), Rig(BodyShapes.FemaleGarmentRig), Rig(BodyShapes.MaleBodyRig), Rig(BodyShapes.MaleGarmentRig), xml, xml is null ? [] : BodyShapes.Presets(xml));
    }

    private static T? Try<T>(Func<T?> load) where T : class
    {
        try { return load(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }
}
