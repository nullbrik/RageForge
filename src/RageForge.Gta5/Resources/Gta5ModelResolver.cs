/* RAGEFORGE - GTA V Model Resolver */

namespace RageForge.Gta5.Resources;

public sealed record Gta5Part(Gta5Drawable Drawable, Gta5File From)
{
    public string Folder => Gta5ModelResolver.FolderOf(From);
}

public sealed class Gta5ModelResolver
{
    private const int MaxNeighbourDictionaries = 12;

    private readonly Gta5FileSystem _fs;
    private readonly ILookup<string, Gta5File> _dictionaries;
    private readonly Dictionary<string, List<Gta5Texture>?> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Gta5File>> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public Gta5ModelResolver(Gta5FileSystem fs, ILookup<string, Gta5File> dictionaries)
    {
        _fs = fs;
        _dictionaries = dictionaries;
    }

    public static ILookup<string, Gta5File> IndexDictionaries(IEnumerable<Gta5File> files) =>
        files.Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd")
            .ToLookup(f => Path.GetFileNameWithoutExtension(f.Entry.Name), StringComparer.OrdinalIgnoreCase);

    public static string FolderOf(Gta5File file) => file.Path[..file.Path.LastIndexOf('\\')];

    public static bool IsPed(Gta5File file) => file.Entry.Extension == ".yft" && Gta5Categorizer.IsPedModel(file.Path);

    public (List<Gta5Part> Parts, int Total) Load(Gta5File file)
    {
        if (IsPed(file))
        {
            var components = Components(file);
            if (components.Count > 0)
            {
                var chosen = components.GroupBy(c => c.Part.Slot)
                    .Select(g => g.OrderBy(c => c.Part.Variant).ThenBy(c => c.File.Entry.Name.Length).First().File);
                return (chosen.SelectMany(Read).ToList(), components.Count);
            }
            if (PedDictionary(file) is { } ydd)
            {
                var all = Read(ydd);
                return (DefaultOutfit(all), all.Count);
            }
        }
        var drawables = Read(file);
        return (DefaultOutfit(drawables), drawables.Count);
    }

    public List<Gta5Part> AllParts(Gta5File file)
    {
        if (IsPed(file))
        {
            var components = Components(file);
            if (components.Count > 0)
                return components.SelectMany(c => Read(c.File)).ToList();
            if (PedDictionary(file) is { } ydd)
                return Read(ydd);
        }
        return Read(file);
    }

    public List<Gta5File> PedFiles(Gta5File file)
    {
        string folder = FolderOf(file);
        string stem = Path.GetFileNameWithoutExtension(file.Entry.Name);
        string components = folder + "\\" + stem;
        string props = stem + "_p";
        if (file.IsLoose)
            return FilesIn(folder).Where(f => Path.GetFileNameWithoutExtension(f.Entry.Name).Equals(stem, StringComparison.OrdinalIgnoreCase))
                .Concat(FilesIn(components)).ToList();
        return _fs.Files.Where(f => !f.Entry.IsArchive && (
                (FolderOf(f).Equals(folder, StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(f.Entry.Name).Equals(stem, StringComparison.OrdinalIgnoreCase))
                || FolderOf(f).Equals(components, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileNameWithoutExtension(f.Entry.Name).Equals(props, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    public Gta5Texture? FindTexture(string name, Gta5Part part, Gta5File root) => FindTextureSource(name, part, root).Texture;

    public (Gta5Texture? Texture, Gta5File? Dictionary) FindTextureSource(string name, Gta5Part part, Gta5File root)
    {
        if (part.Drawable.Textures.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } embedded)
            return (embedded, null);
        var sameFolder = part.From.IsLoose
            ? FilesIn(part.Folder).Where(f => f.Entry.IsResource && Path.GetFileNameWithoutExtension(f.Entry.Name).Equals(name, StringComparison.OrdinalIgnoreCase))
            : _dictionaries[name].Where(f => FolderOf(f).Equals(part.Folder, StringComparison.OrdinalIgnoreCase));
        var hit = Lookup(sameFolder, name);
        if (hit.Texture is null) hit = Lookup(Sources(root), name);
        if (hit.Texture is null) hit = Lookup(_dictionaries[name], name);
        return hit;
    }

    public IEnumerable<Gta5File> FilesIn(string folder)
    {
        if (Path.IsPathRooted(folder) && Directory.Exists(folder))
            return Directory.EnumerateFiles(folder).Select(Gta5File.Loose).ToList();
        return _fs.Under(folder).Where(f => !f.Entry.IsArchive && FolderOf(f).Equals(folder, StringComparison.OrdinalIgnoreCase));
    }

    private List<(Gta5File File, (string Slot, int Variant) Part)> Components(Gta5File file)
    {
        string folder = FolderOf(file) + "\\" + Path.GetFileNameWithoutExtension(file.Entry.Name);
        return FilesIn(folder)
            .Where(f => f.Entry.IsResource && f.Entry.Extension == ".ydd")
            .Select(f => (File: f, Part: Gta5PedComponents.Parse(Path.GetFileNameWithoutExtension(f.Entry.Name))))
            .Where(c => c.Part is not null)
            .Select(c => (c.File, c.Part!.Value))
            .OrderBy(c => c.File.Entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private Gta5File? PedDictionary(Gta5File file)
    {
        string path = FolderOf(file) + Path.DirectorySeparatorChar + Path.GetFileNameWithoutExtension(file.Entry.Name) + ".ydd";
        return file.IsLoose ? (File.Exists(path) ? Gta5File.Loose(path) : null) : _fs.Find(path);
    }

    private static List<Gta5Part> Read(Gta5File file) =>
        Gta5Drawables.Read(file.ReadResource(), file.Entry.Extension).Select(d => new Gta5Part(d, file)).ToList();

    private static List<Gta5Part> DefaultOutfit(List<Gta5Part> parts)
    {
        var parsed = parts.Select(p => (Item: p, Part: Gta5PedComponents.Parse(p.Drawable.Name))).ToList();
        if (parsed.Count < 2 || parsed.Any(p => p.Part is null))
            return parts;
        return parsed.GroupBy(p => p.Part!.Value.Slot)
            .Select(g => g.MinBy(p => p.Part!.Value.Variant).Item)
            .ToList();
    }

    private List<Gta5File> Sources(Gta5File file)
    {
        lock (_gate)
        {
            if (_sources.TryGetValue(file.Path, out var cached))
                return cached;
        }
        var list = new List<Gta5File>();
        string stem = Path.GetFileNameWithoutExtension(file.Entry.Name);
        string baseName = stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase) ? stem[..^3] : stem;
        foreach (var name in new[] { stem, baseName, stem + "+hi", baseName + "+hi" }.Distinct(StringComparer.OrdinalIgnoreCase))
            list.AddRange(_dictionaries[name]);
        string folder = FolderOf(file);
        list.AddRange(FilesIn(folder).Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd").Take(MaxNeighbourDictionaries));
        if (Gta5Categorizer.Of(file.Path) == Gta5Category.Vehicles)
            list.AddRange(_dictionaries["vehshare"]);
        lock (_gate)
            _sources[file.Path] = list;
        return list;
    }

    public List<Gta5Texture> Dictionary(Gta5File file)
    {
        lock (_gate)
        {
            if (_loaded.TryGetValue(file.Path, out var cached))
                return cached ?? [];
        }
        List<Gta5Texture>? textures;
        try
        {
            textures = Gta5TextureDictionary.Read(file.ReadResource());
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException)
        {
            textures = null;
        }
        lock (_gate)
            _loaded[file.Path] = textures;
        return textures ?? [];
    }

    private (Gta5Texture? Texture, Gta5File? Dictionary) Lookup(IEnumerable<Gta5File> dictionaries, string name)
    {
        foreach (var file in dictionaries)
            if (Dictionary(file).FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit)
                return (hit, file);
        return (null, null);
    }
}
