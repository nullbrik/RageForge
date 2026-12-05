/* RAGEFORGE - RDR2 Level Files */

using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace RageForge.Rdr2.Maps;

public sealed record Rdr2LevelMeta(IReadOnlyList<string> Includes, IReadOnlyList<string> Archives);

public static class Rdr2LevelFiles
{
    public const string LevelMeta = @"data\levels\rdr3\rdr3.meta";

    private static readonly XNamespace XInclude = "http://www.w3.org/2001/XInclude";

    public static Rdr2LevelMeta Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var includes = doc.Descendants(XInclude + "include")
            .Where(e => e.Parent?.Attribute("dev_only")?.Value != "true")
            .Select(e => e.Attribute("href")?.Value)
            .OfType<string>()
            .Select(Relative)
            .ToList();
        var archives = doc.Descendants("dataFiles").Elements("Item")
            .Where(i => (string?)i.Element("fileType") == "RPF_FILE" && i.Element("disabled")?.Attribute("value")?.Value != "true")
            .Select(i => (string?)i.Element("filename"))
            .OfType<string>()
            .Select(Relative)
            .ToList();
        return new Rdr2LevelMeta(includes, archives);
    }

    public static string Relative(string path)
    {
        string p = path.Trim().Replace('/', '\\');
        int device = p.IndexOf(':');
        if (device >= 0) p = p[(device + 1)..];
        return p.TrimStart('\\').ToLowerInvariant();
    }

    public static string? LevelArchive(Rdr2File file)
    {
        if (file.IsLoose) return null;
        string container = file.Container;
        int slash = container.IndexOf('\\');
        if (slash < 0) return null;
        string inner = container[(slash + 1)..];
        int end = inner.IndexOf(".rpf", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? null : inner[..(end + 4)].ToLowerInvariant();
    }

    public static Dictionary<string, Rdr2File> DataFiles(IEnumerable<Rdr2File> files)
    {
        var metas = new Dictionary<string, Rdr2File>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files.Where(f => !f.Entry.IsArchive && !f.Entry.IsDirectory && f.Entry.Extension == ".meta")
                     .OrderBy(f => f.Path.StartsWith("update_", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                     .ThenByDescending(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            int at = f.Path.IndexOf(@"\data\", StringComparison.OrdinalIgnoreCase);
            if (at >= 0) metas.TryAdd(f.Path[(at + 1)..], f);
        }
        return metas;
    }

    public static HashSet<string>? EnabledArchives(IEnumerable<Rdr2File> files) => EnabledArchives(DataFiles(files));

    public static HashSet<string>? EnabledArchives(Dictionary<string, Rdr2File> metas)
    {
        if (!metas.ContainsKey(LevelMeta)) return null;
        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>([LevelMeta]);
        while (pending.Count > 0)
        {
            string name = pending.Pop();
            if (!seen.Add(name) || !metas.TryGetValue(name, out var file)) continue;
            Rdr2LevelMeta meta;
            try
            {
                meta = Parse(Encoding.UTF8.GetString(file.Read()));
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException or NotSupportedException)
            {
                continue;
            }
            foreach (string include in meta.Includes) pending.Push(include);
            foreach (string archive in meta.Archives) enabled.Add(archive);
        }
        return enabled;
    }
}
