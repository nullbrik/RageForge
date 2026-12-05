/* RAGEFORGE - RDR2 Weathers */

using System.Xml;
using RageForge.Core.Lighting;

namespace RageForge.Rdr2.Maps;

public sealed record Rdr2Weathers(IReadOnlyList<string> Names, IReadOnlyDictionary<string, Timecycle> Cycles, int Unreadable)
{
    public static readonly Rdr2Weathers None = new([], new Dictionary<string, Timecycle>(), 0);

    public static bool IsTimeFile(Rdr2File f) =>
        f.Path.EndsWith(@"\data\levels\rdr3\time.xml", StringComparison.OrdinalIgnoreCase);

    public static bool IsWeatherFile(Rdr2File f) =>
        f.Path.EndsWith(@"\data\levels\rdr3\weather.xml", StringComparison.OrdinalIgnoreCase);

    public static bool IsCycleFile(Rdr2File f) =>
        f.Path.Contains(@"\data\timecycle\w_", StringComparison.OrdinalIgnoreCase) && f.Entry.Extension == ".xml";

    public static IReadOnlyList<(string Name, string File)> ReadTypes(byte[] weatherXml)
    {
        var doc = new XmlDocument();
        using (var stream = new MemoryStream(weatherXml))
            doc.Load(stream);
        var types = new List<(string, string)>();
        if (doc.DocumentElement?["WeatherTypes"] is not { } list) return types;
        foreach (var item in list.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "Item"))
        {
            string name = item["Name"]?.InnerText.Trim() ?? string.Empty;
            string file = item["TimeCycleFilename"]?.InnerText.Trim() ?? string.Empty;
            if (name.Length > 0 && file.Length > 0)
                types.Add((name, Path.GetFileNameWithoutExtension(file.Replace('/', '\\').Split('\\')[^1])));
        }
        return types;
    }

    public static Rdr2Weathers Read(IEnumerable<Rdr2File> files)
    {
        var all = files.Where(f => !f.Entry.IsDirectory && !f.Entry.IsArchive).ToList();
        int unreadable = 0;
        var hours = Timecycle.DefaultHours;
        if (Latest(all.Where(IsTimeFile)) is { } time)
        {
            try
            {
                hours = Timecycle.ReadHours(time.Read());
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException or ArgumentException)
            {
                unreadable++;
            }
        }
        var cycleFiles = new Dictionary<string, Rdr2File>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in all.Where(IsCycleFile).OrderBy(Priority).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            cycleFiles[Path.GetFileNameWithoutExtension(f.Entry.Name)] = f;
        IReadOnlyList<(string Name, string File)> types = [];
        if (Latest(all.Where(IsWeatherFile)) is { } weather)
        {
            try
            {
                types = ReadTypes(weather.Read());
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException or ArgumentException)
            {
                unreadable++;
            }
        }
        if (types.Count == 0)
            types = [.. cycleFiles.Keys.Order(StringComparer.OrdinalIgnoreCase).Select(k => (k[2..].ToUpperInvariant(), k))];
        var names = new List<string>();
        var cycles = new Dictionary<string, Timecycle>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, file) in types)
        {
            if (cycles.ContainsKey(name) || !cycleFiles.TryGetValue(file, out var source)) continue;
            try
            {
                cycles[name] = Timecycle.Read(source.Read(), hours);
                names.Add(name);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException or ArgumentException)
            {
                unreadable++;
            }
        }
        return new Rdr2Weathers(names, cycles, unreadable);
    }

    private static int Priority(Rdr2File f) => f.Path.StartsWith("update", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

    private static Rdr2File? Latest(IEnumerable<Rdr2File> files) =>
        files.OrderBy(Priority).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).LastOrDefault();
}
