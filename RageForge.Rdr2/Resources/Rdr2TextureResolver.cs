/* RAGEFORGE - RDR2 Texture Resolver */

namespace RageForge.Rdr2.Resources;

public sealed class Rdr2TextureResolver
{
    private const int MaxFolderDictionaries = 48;
    private static readonly string[] HighSuffixes = ["+hidr", "+hi"];

    private readonly Rdr2FileSystem? _fs;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<Rdr2Texture>?> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private ILookup<string, Rdr2File>? _byStem;

    public Rdr2TextureResolver(Rdr2FileSystem? fs)
    {
        _fs = fs;
    }

    public static string BaseStem(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        foreach (var suffix in HighSuffixes)
            if (stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return stem[..^suffix.Length];
        return stem;
    }

    private ILookup<string, Rdr2File> ByStem()
    {
        lock (_gate)
            return _byStem ??= (_fs?.Files ?? [])
                .Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd")
                .ToLookup(f => BaseStem(f.Entry.Name), StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<Rdr2File> Candidates(Rdr2File model, IEnumerable<string> extraStems)
    {
        var list = new List<Rdr2File>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(Rdr2File f)
        {
            if (seen.Add(f.Path))
                list.Add(f);
        }
        var byStem = ByStem();
        foreach (var stem in extraStems.Prepend(BaseStem(model.Entry.Name)).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var f in byStem[stem].OrderByDescending(f => Path.GetFileNameWithoutExtension(f.Entry.Name).Length)
                         .ThenBy(f => f.Archive == model.Archive ? 0 : 1))
                Add(f);
        if (model.Archive is not null && model.Entry.Parent is { } folder)
            foreach (var sibling in folder.Children.Where(c => c.IsResource && c.Extension == ".ytd").Take(MaxFolderDictionaries))
                Add(new Rdr2File(model.Archive, sibling));
        return list;
    }

    public List<Rdr2Texture>? Dictionary(Rdr2File file)
    {
        lock (_gate)
            if (_dictionaries.TryGetValue(file.Path, out var cached))
                return cached;
        List<Rdr2Texture>? textures;
        try
        {
            textures = Rdr2TextureDictionary.Read(file.ReadResource());
        }
        catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or InvalidOperationException)
        {
            textures = null;
        }
        lock (_gate)
            _dictionaries[file.Path] = textures;
        return textures;
    }

    public Rdr2Texture? Find(string name, Rdr2Drawable drawable, Rdr2File model, IEnumerable<string>? extraStems = null)
    {
        if (drawable.EmbeddedTextures.FirstOrDefault(t => t.HasData && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } embedded)
            return embedded;
        foreach (var candidate in Candidates(model, extraStems ?? []))
            if (Dictionary(candidate)?.FirstOrDefault(t => t.HasData && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } found)
                return found;
        return null;
    }
}
