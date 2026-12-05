/* RAGEFORGE - GTA V World */

using RageForge.Core.Hashing;
using RageForge.Gta5.Resources;
using RageForge.Rage.World;

namespace RageForge.Gta5.Maps;

public readonly record struct Gta5ModelSource(Gta5File File, uint Drawable);

public sealed class Gta5World
{
    private static readonly string[] Indexed = [".ydr", ".yft", ".ydd", ".ytd", ".ymap"];

    private readonly Dictionary<string, Dictionary<uint, Gta5File>> _files;
    private readonly Dictionary<uint, Gta5Archetype> _archetypes;
    private readonly Dictionary<uint, uint> _textureParents;

    private Gta5World(Dictionary<string, Dictionary<uint, Gta5File>> files, Dictionary<uint, Gta5Archetype> archetypes, Dictionary<uint, uint> textureParents, int unreadable, Gta5MapIndex index, IReadOnlyList<Gta5WaterArea> water)
    {
        Water = water;
        _files = files;
        _archetypes = archetypes;
        _textureParents = textureParents;
        UnreadableFiles = unreadable;
        Index = index;
    }

    private static readonly string[] ResidentDictionaries = ["mapdetail", "vehshare"];

    public Gta5MapIndex Index { get; }

    public IReadOnlyList<Gta5WaterArea> Water { get; }

    public IReadOnlyDictionary<string, RageForge.Core.Lighting.Timecycle> Weathers { get; private init; } = new Dictionary<string, RageForge.Core.Lighting.Timecycle>();

    public int ArchetypeCount => _archetypes.Count;
    public int TextureParentCount => _textureParents.Count;
    public int UnreadableFiles { get; }

    public static Gta5World Build(IEnumerable<Gta5File> files, IProgress<string>? progress = null, CancellationToken ct = default, bool dlc = false)
    {
        var all = files as IReadOnlyCollection<Gta5File> ?? files.ToList();
        bool Mapped(Gta5File f) => dlc || Gta5MapSelection.IsBase(f);
        var ordered = all.Where(f => !f.Entry.IsArchive).OrderBy(Priority).ToList();
        var index = Indexed.ToDictionary(e => e, _ => new Dictionary<uint, Gta5File>(), StringComparer.OrdinalIgnoreCase);
        foreach (var f in ordered)
            if (f.Entry.IsResource && index.TryGetValue(f.Entry.Extension, out var byHash))
                byHash[Joaat.Hash(Path.GetFileNameWithoutExtension(f.Entry.Name).ToLowerInvariant())] = f;

        var archetypes = new Dictionary<uint, Gta5Archetype>();
        var parents = new Dictionary<uint, uint>();
        int unreadable = 0, done = 0;
        var types = ordered.Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytyp" && Mapped(f)).ToList();
        foreach (var f in types)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var a in Gta5MapTypes.Read(f.ReadResource()).Archetypes)
                    archetypes[a.Name] = a;
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
            {
                unreadable++;
            }
            if (++done % 200 == 0)
                progress?.Report($"Reading map types {done:N0}/{types.Count:N0}...");
        }
        foreach (var f in ordered.Where(f => TextureParents.IsParentList(f.Entry.Name) && Mapped(f)).Reverse())
        {
            try
            {
                TextureParents.AddTo(parents, TextureParents.Read(f.Read()));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException or ArgumentException or IndexOutOfRangeException)
            {
                unreadable++;
            }
        }
        var maps = Gta5MapIndex.Build(dlc ? Gta5MapSelection.Active(all, progress) : Gta5MapSelection.Base(all), progress, ct);
        var hours = RageForge.Core.Lighting.Timecycle.DefaultHours;
        if (ordered.LastOrDefault(f => f.Entry.Name.Equals("time.xml", StringComparison.OrdinalIgnoreCase)
                && f.Path.Contains(@"\levels\gta5\", StringComparison.OrdinalIgnoreCase)) is { } timeFile)
        {
            try
            {
                hours = RageForge.Core.Lighting.Timecycle.ReadHours(timeFile.Read());
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException or ArgumentException)
            {
                unreadable++;
            }
        }
        var weathers = new Dictionary<string, RageForge.Core.Lighting.Timecycle>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in ordered.Where(f => f.Path.Contains(@"\data\timecycle\w_", StringComparison.OrdinalIgnoreCase) && f.Entry.Extension == ".xml"
                     && !Path.GetFileNameWithoutExtension(f.Entry.Name).EndsWith("_pc", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                weathers[Path.GetFileNameWithoutExtension(f.Entry.Name)[2..].ToUpperInvariant()] = RageForge.Core.Lighting.Timecycle.Read(f.Read(), hours);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException or ArgumentException)
            {
                unreadable++;
            }
        }
        var water = new List<Gta5WaterArea>();
        foreach (var f in ordered.Where(f => Gta5Water.IsWaterFile(f.Entry.Name) && f.Path.Contains(@"\levels\gta5\", StringComparison.OrdinalIgnoreCase))
                     .GroupBy(f => f.Entry.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()))
        {
            try
            {
                water.Add(Gta5Water.Read(f.Read()));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException or ArgumentException)
            {
                unreadable++;
            }
        }
        return new Gta5World(index, archetypes, parents, unreadable, maps, water) { Weathers = weathers };
    }

    public static int Priority(Gta5File f) =>
        f.IsLoose || f.Path.StartsWith(Gta5FileSystem.MountFolder + "\\", StringComparison.OrdinalIgnoreCase) ? 3
        : f.Path.StartsWith("update\\update", StringComparison.OrdinalIgnoreCase) ? 2
        : f.Path.StartsWith("update\\", StringComparison.OrdinalIgnoreCase) ? 1
        : 0;

    public Gta5File? File(uint hash, string extension) =>
        _files.TryGetValue(extension, out var byHash) ? byHash.GetValueOrDefault(hash) : null;

    public Gta5Archetype? Archetype(uint hash) => _archetypes.GetValueOrDefault(hash);

    public Gta5ModelSource? ModelOf(Gta5Archetype archetype)
    {
        if (archetype.DrawableDictionary != 0 && File(archetype.DrawableDictionary, ".ydd") is { } ydd)
            return new Gta5ModelSource(ydd, archetype.Name);
        if (File(archetype.Name, ".ydr") is { } ydr)
            return new Gta5ModelSource(ydr, 0);
        return File(archetype.Name, ".yft") is { } yft ? new Gta5ModelSource(yft, 0) : null;
    }

    public IEnumerable<Gta5File> ResidentTextureDictionaries()
    {
        foreach (var name in ResidentDictionaries)
            if (File(Joaat.Hash(name), ".ytd") is { } ytd)
                yield return ytd;
    }

    public Gta5File? HdTextures(Gta5File ytd) =>
        File(Joaat.Hash(Path.GetFileNameWithoutExtension(ytd.Entry.Name).ToLowerInvariant() + "+hi"), ".ytd");

    public IEnumerable<Gta5File> TextureDictionaries(uint dictionary)
    {
        foreach (var hash in TextureParents.Chain(_textureParents, dictionary))
            if (File(hash, ".ytd") is { } ytd)
                yield return ytd;
    }

    public List<Gta5MapEntity> Expand(IEnumerable<Gta5MapEntity> entities)
    {
        var list = new List<Gta5MapEntity>();
        foreach (var e in entities)
        {
            if (!e.IsInterior)
            {
                list.Add(e);
                continue;
            }
            if (Archetype(e.Archetype) is not { Kind: Gta5ArchetypeKind.Interior } mlo)
                continue;
            foreach (var child in mlo.Entities)
                list.Add(child.PlacedIn(e));
            foreach (var set in mlo.EntitySets.Where(s => e.EntitySets.Contains(s.Name)))
                foreach (var child in set.Entities)
                    list.Add(child.PlacedIn(e));
        }
        return list;
    }
}
