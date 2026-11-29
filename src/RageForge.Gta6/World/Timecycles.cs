/* RAGEFORGE - GTA VI Timecycles */

using System.Text;
using RageForge.Core.Lighting;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed class Timecycles
{
    public const string CommonArchive = "common.rpf";
    public const string Reference = "Sunny";

    public required IReadOnlyDictionary<string, Timecycle> Cycles { get; init; }

    public Timecycle? Sunny => Cycles.GetValueOrDefault(Reference);

    public static Timecycles Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var documents = new List<(string Root, byte[] Data)>();
        foreach (var e in index)
        {
            if (e.Kind != ResourceKind.Xml || !e.Archive.Equals(CommonArchive, StringComparison.OrdinalIgnoreCase)) continue;
            byte[] data;
            try { data = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
            string head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512));
            foreach (var root in new[] { "time_data", "timecycle_keyframe_data" })
                if (head.Contains('<' + root, StringComparison.Ordinal))
                    documents.Add((root, data));
        }
        var hours = documents.Where(d => d.Root == "time_data").Select(d => Timecycle.ReadHours(d.Data)).FirstOrDefault();
        var cycles = new Dictionary<string, Timecycle>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, data) in documents)
        {
            if (root != "timecycle_keyframe_data") continue;
            try
            {
                var cycle = Timecycle.Read(data, hours);
                cycles.TryAdd(cycle.Name, cycle);
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException) { }
        }
        return new Timecycles { Cycles = cycles };
    }
}
