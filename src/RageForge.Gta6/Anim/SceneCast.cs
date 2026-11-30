/* RAGEFORGE - Scene Cast */

using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Peds;

namespace RageForge.Gta6.Anim;

public enum CastMatch
{
    Model,
    Wardrobe,
    Handle,
    None,
}

public sealed record CastMember(string Handle, SceneObject? Object, PedCharacter? Character, CastMatch Match);

public static class SceneCast
{
    public static List<SceneFile> LoadFiles(string root, IReadOnlyList<IndexEntry> index)
    {
        var files = new ConcurrentBag<SceneFile>();
        Parallel.ForEach(index.Where(e => e.Archive.StartsWith("pack/", StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Resource && e.Sub == "7a"), e =>
        {
            try
            {
                if (SceneFile.Parse(e.Load(Path.Combine(root, e.Archive), withGfx: false)) is { } f) files.Add(f);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return [.. files];
    }

    public static string SceneOf(string dictionary)
    {
        string scene = dictionary.StartsWith("cin@", StringComparison.OrdinalIgnoreCase) ? dictionary[4..] : dictionary;
        return scene;
    }

    public static string ParentScene(string scene)
    {
        int x = scene.LastIndexOf("_x", StringComparison.Ordinal);
        return x > 0 && x + 2 < scene.Length && scene[(x + 2)..].All(char.IsAsciiDigit) ? scene[..x] : scene;
    }

    public static string HandleOf(string clip)
    {
        int copy = clip.LastIndexOf('^');
        string handle = copy > 0 && clip[(copy + 1)..].All(char.IsAsciiDigit) ? clip[..copy] : clip;
        return handle.EndsWith("_face", StringComparison.OrdinalIgnoreCase) ? handle[..^5] : handle;
    }

    public static List<SceneObject> ObjectsOf(IEnumerable<SceneFile> files, string scene)
    {
        uint own = Joaat.Hash(scene), parent = Joaat.Hash(ParentScene(scene));
        return [.. files.Where(f => f.States.Contains(own) || f.States.Contains(parent)).SelectMany(f => f.Objects).Distinct()];
    }

    public static CastMember Resolve(string handle, IReadOnlyList<SceneObject> objects, IReadOnlyList<PedCharacter> library, ModelWardrobes? wardrobes = null)
    {
        uint key = Joaat.Hash(handle);
        var ped = objects.FirstOrDefault(o => o.Key == key && o.Kind == SceneObjectKind.Ped);
        if (ped is { Model: not 0 } && wardrobes?.Parts(ped.Model) is { Count: > 0 } parts)
            return new CastMember(handle, ped, new PedCharacter(handle, PedKind.Cutscene, string.Empty,
                [.. parts.Select(p => new PedPiece(p, ModelWardrobes.IsGarment(p.Name) ? PedSlot.Clothing : PedSlot.Part))]), CastMatch.Wardrobe);
        if (ped is { Model: not 0 } && library.FirstOrDefault(c => Murmur3.NameId(c.Name.ToLowerInvariant()) == ped.Model) is { } exact)
            return new CastMember(handle, ped, exact, CastMatch.Model);
        if (library.FirstOrDefault(c => c.Name.Equals("cs_" + handle, StringComparison.OrdinalIgnoreCase) || c.Name.Equals(handle, StringComparison.OrdinalIgnoreCase)) is { } named)
            return new CastMember(handle, ped, named, CastMatch.Handle);
        return new CastMember(handle, ped, null, CastMatch.None);
    }
}
