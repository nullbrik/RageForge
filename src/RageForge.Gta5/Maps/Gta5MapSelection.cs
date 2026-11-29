/* RAGEFORGE - GTA V Map Selection */

using System.Xml;

namespace RageForge.Gta5.Maps;

public sealed record Gta5DlcContent(string Name, string Root, string Device, int Order, IReadOnlyList<string> DataFiles, IReadOnlyList<Gta5ChangeSet> ChangeSets);

public sealed record Gta5ChangeSet(IReadOnlyList<string> Enable, IReadOnlyList<string> Invalidate, IReadOnlyList<string> MapEnable);

public static class Gta5MapSelection
{
    public const string BrokenDlc = "patchday27ng";
    private const string DlcPatch = "update\\update.rpf\\dlc_patch\\";
    private const string Update = "update\\update.rpf\\";

    public static List<Gta5File> Active(IReadOnlyCollection<Gta5File> files, IProgress<string>? progress = null)
    {
        var containers = new Dictionary<string, List<Gta5File>>(StringComparer.OrdinalIgnoreCase);
        var loose = new List<Gta5File>();
        foreach (var f in files)
        {
            if (f.Entry.IsArchive || !f.Entry.IsResource || f.Entry.Extension != ".ymap") continue;
            if (f.IsLoose || f.Path.StartsWith(Gta5FileSystem.MountFolder + "\\", StringComparison.OrdinalIgnoreCase))
            {
                loose.Add(f);
                continue;
            }
            if (!containers.TryGetValue(f.Container, out var list))
                containers[f.Container] = list = [];
            list.Add(f);
        }
        progress?.Report("Reading DLC map changes...");
        var dlcs = Dlcs(files);
        var active = Resolve(containers.Keys, dlcs);
        var byName = new Dictionary<string, Gta5File>(StringComparer.OrdinalIgnoreCase);
        foreach (var container in active)
            foreach (var f in containers[container])
                byName[f.Entry.Name] = f;
        foreach (var f in loose)
            byName[f.Entry.Name] = f;
        return [.. byName.Values];
    }

    public static bool IsBase(Gta5File f) =>
        f.IsLoose || f.Path.StartsWith(Gta5FileSystem.MountFolder + "\\", StringComparison.OrdinalIgnoreCase) || !f.Path.StartsWith("update\\", StringComparison.OrdinalIgnoreCase);

    public static List<Gta5File> Base(IReadOnlyCollection<Gta5File> files)
    {
        var byName = new Dictionary<string, Gta5File>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files.Where(f => !f.Entry.IsArchive && f.Entry.IsResource && f.Entry.Extension == ".ymap" && IsBase(f)).OrderBy(Gta5World.Priority))
            byName[f.Entry.Name] = f;
        return [.. byName.Values];
    }

    public static List<string> Resolve(IEnumerable<string> containers, IReadOnlyList<Gta5DlcContent> dlcs)
    {
        var known = new HashSet<string>(containers, StringComparer.OrdinalIgnoreCase);
        var active = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        void Set(string key, string container)
        {
            if (!active.ContainsKey(key)) order.Add(key);
            active[key] = container;
        }

        foreach (var c in known.Where(c => BaseKey(c) is not null).OrderBy(c => c.StartsWith(Update, StringComparison.OrdinalIgnoreCase) ? 1 : 0))
            Set(BaseKey(c)!, c);

        var overlays = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var dlc in dlcs)
        {
            string device = dlc.Device.ToLowerInvariant() + ":\\";
            void Add(string file)
            {
                string path = Platform(file);
                if (!path.StartsWith(device, StringComparison.Ordinal)) return;
                string rel = path[device.Length..];
                if (Physical(dlc, rel, known) is not { } container) return;
                Set(path, container);
                if (!overlays.TryGetValue(rel, out var list))
                    overlays[rel] = list = [];
                list.Add(path);
            }
            void Invalidate(string file)
            {
                string path = Platform(file);
                if (overlays.Remove(path, out var list))
                    foreach (var key in list)
                        active.Remove(key);
                active.Remove(path);
            }

            foreach (var file in dlc.DataFiles)
                Add(file);
            foreach (var set in dlc.ChangeSets)
            {
                foreach (var file in set.Enable)
                    Add(file);
                foreach (var file in set.Invalidate)
                    Invalidate(file);
                foreach (var file in set.MapEnable)
                    Add(file);
            }
        }
        return [.. order.Where(active.ContainsKey).Select(k => active[k]).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public static string Platform(string file)
    {
        string p = file.Replace("%PLATFORM%", "x64", StringComparison.OrdinalIgnoreCase).Replace('/', '\\').ToLowerInvariant();
        return p.StartsWith("platform:\\", StringComparison.Ordinal) ? "x64\\" + p["platform:\\".Length..] : p;
    }

    public static string? BaseKey(string container)
    {
        string c = container.ToLowerInvariant();
        if (c.StartsWith(Update + "x64\\", StringComparison.Ordinal))
            return c[Update.Length..];
        int slash = c.IndexOf('\\');
        if (slash > 0 && c.StartsWith("x64", StringComparison.Ordinal) && c[..slash].EndsWith(".rpf", StringComparison.Ordinal) && !c[slash..].StartsWith("\\dlcpacks\\", StringComparison.Ordinal))
            return "x64" + c[slash..];
        return null;
    }

    private static string? Physical(Gta5DlcContent dlc, string rel, HashSet<string> known)
    {
        string patched = DlcPatch + dlc.Name + "\\" + rel;
        if (known.Contains(patched)) return patched;
        string packs = dlc.Root + "\\";
        string main = packs + "dlc.rpf\\" + rel;
        if (known.Contains(main)) return main;
        for (int i = 1; i <= 9; i++)
            if (known.Contains(packs + $"dlc{i}.rpf\\" + rel))
                return packs + $"dlc{i}.rpf\\" + rel;
        return null;
    }

    public static List<Gta5DlcContent> Dlcs(IReadOnlyCollection<Gta5File> files)
    {
        var byPath = new Dictionary<string, Gta5File>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
            if (!f.IsLoose && f.Entry.Extension == ".xml")
                byPath.TryAdd(f.Path, f);
        const string Setup = "\\dlc.rpf\\setup2.xml";
        var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in byPath.Keys.Where(p => p.EndsWith(Setup, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.StartsWith("update\\", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
        {
            string root = path[..^Setup.Length];
            int cut = root.LastIndexOf('\\');
            if (cut > 0 && root[..cut].EndsWith("\\dlcpacks", StringComparison.OrdinalIgnoreCase))
                roots[root[(cut + 1)..]] = root;
        }
        Gta5File? Patched(string dlc, string name) =>
            byPath.GetValueOrDefault(DlcPatch + dlc + "\\" + name) ?? (roots.TryGetValue(dlc, out var root) ? byPath.GetValueOrDefault(root + "\\dlc.rpf\\" + name) : null);

        var names = byPath.GetValueOrDefault(Update + "common\\data\\dlclist.xml") is { } list && Xml(list) is { } doc
            ? Items(doc.DocumentElement?["Paths"]).Select(DlcName).Where(n => n.Length > 0).ToList()
            : [.. roots.Keys.Select(k => k.ToLowerInvariant())];

        var dlcs = new List<(Gta5DlcContent Content, int Listed)>();
        foreach (var (name, listed) in names.Distinct().Select((n, i) => (n, i)))
        {
            if (name == BrokenDlc) continue;
            if (Patched(name, "setup2.xml") is not { } setupFile || Xml(setupFile)?.DocumentElement is not { } setup) continue;
            string device = setup["deviceName"]?.InnerText.Trim() ?? string.Empty;
            string dat = setup["datFile"]?.InnerText.Trim() is { Length: > 0 } d ? d : "content.xml";
            int order = int.TryParse(setup["order"]?.GetAttribute("value"), out int o) ? o : 0;
            if (device.Length == 0 || Patched(name, dat) is not { } contentFile || Xml(contentFile) is not { } content) continue;
            dlcs.Add((Parse(name, roots.GetValueOrDefault(name, string.Empty), device, order, content), listed));
        }
        return [.. dlcs.OrderBy(d => d.Content.Order).ThenBy(d => d.Listed).Select(d => d.Content)];
    }

    public static Gta5DlcContent Parse(string name, string packRoot, string device, int order, XmlDocument content)
    {
        var root = content.DocumentElement;
        var data = new List<string>();
        foreach (var item in Children(root?["dataFiles"]))
            if (item["fileType"]?.InnerText.Trim() == "RPF_FILE" && item["filename"]?.InnerText.Trim() is { Length: > 0 } file)
                data.Add(file);
        var sets = new List<Gta5ChangeSet>();
        foreach (var item in Children(root?["contentChangeSets"]))
        {
            var invalidate = new List<string>();
            var enable = new List<string>();
            foreach (var map in Children(item["mapChangeSetData"]))
            {
                invalidate.AddRange(Items(map["filesToInvalidate"]));
                enable.AddRange(Items(map["filesToEnable"]));
            }
            sets.Add(new Gta5ChangeSet(Items(item["filesToEnable"]).ToList(), invalidate, enable));
        }
        return new Gta5DlcContent(name, packRoot, device, order, data, sets);
    }

    private static string DlcName(string path)
    {
        var parts = path.Replace('\\', '/').TrimEnd('/').Split('/', ':');
        return parts.Length == 0 ? string.Empty : parts[^1].Trim().ToLowerInvariant();
    }

    private static IEnumerable<XmlElement> Children(XmlElement? parent) =>
        parent is null ? [] : parent.ChildNodes.OfType<XmlElement>();

    private static IEnumerable<string> Items(XmlElement? parent) =>
        Children(parent).Select(e => e.InnerText.Trim()).Where(t => t.Length > 0);

    private static XmlDocument? Xml(Gta5File file)
    {
        try
        {
            var doc = new XmlDocument();
            using var stream = new MemoryStream(file.Read());
            doc.Load(stream);
            return doc;
        }
        catch (Exception ex) when (ex is XmlException or IOException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }
}
