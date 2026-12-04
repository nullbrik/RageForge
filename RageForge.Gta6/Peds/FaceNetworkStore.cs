/* RAGEFORGE - Face Network Store */

using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Index;
using RageForge.Gta6.Rpf9;

namespace RageForge.Gta6.Peds;

public sealed class FaceNetworkStore
{
    private readonly string _root;
    private readonly Dictionary<ulong, List<(string Archive, TocFile File)>> _byId;
    private readonly ConcurrentDictionary<(string, long), FaceNetwork?> _nets = new();

    public int Files => _byId.Values.Sum(v => v.Count);

    private FaceNetworkStore(string root, Dictionary<ulong, List<(string, TocFile)>> byId)
    {
        _root = root;
        _byId = byId;
    }

    public static FaceNetworkStore Load(string root, IEnumerable<string> archives, string indexDir)
    {
        var byId = new Dictionary<ulong, List<(string, TocFile)>>();
        foreach (var a in archives.Distinct())
        {
            var path = Path.Combine(root, a);
            if (!File.Exists(path) || TocIndex.Load(TocIndex.CachePath(indexDir, a), new FileInfo(path)) is not { } toc) continue;
            foreach (var f in toc.Files)
                if (f.Entry.ResourceType is FaceGraphs.GraphType or FaceGraphs.ConstantsType && f.Entry.FileId is { } id)
                {
                    if (!byId.TryGetValue(id, out var list)) byId[id] = list = [];
                    list.Add((a, f));
                }
        }
        return new FaceNetworkStore(root, byId);
    }

    public bool Has(string name) => _byId.ContainsKey(Murmur3.NameId(name));

    public List<FaceNetwork> Named(string name)
    {
        if (!_byId.TryGetValue(Murmur3.NameId(name), out var files)) return [];
        var graphs = new List<(string Archive, TocFile File, FaceGraph Graph)>();
        var constants = new Dictionary<ulong, (string Archive, TocFile File)>();
        foreach (var (a, f) in files)
        {
            byte[] sys;
            try
            {
                using var s = Carve.RageResource.OpenShared(Path.Combine(_root, a));
                sys = Rpf9Toc.ReadParts(s, f.ArchiveBase, f.Entry, TocCipher.Current, false).First;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException)
            {
                continue;
            }
            if (FaceGraphs.Parse(sys) is { } g) graphs.Add((a, f, g));
            else if (FaceGraphs.ConstantsId(sys) is { } id) constants.TryAdd(id, (a, f));
        }
        var result = new List<FaceNetwork>();
        foreach (var (a, f, g) in graphs)
        {
            var net = _nets.GetOrAdd((a, f.Start), _ =>
            {
                if (!constants.TryGetValue(g.Id, out var c)) return null;
                try
                {
                    using var s = Carve.RageResource.OpenShared(Path.Combine(_root, c.Archive));
                    var gfx = Rpf9Toc.ReadParts(s, c.File.ArchiveBase, c.File.Entry, TocCipher.Current).Second;
                    return new FaceNetwork(g.Inputs, g.Outputs, FaceGraphs.Basis(g, gfx));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException)
                {
                    return null;
                }
            });
            if (net is not null) result.Add(net);
        }
        return result;
    }

    public List<FaceNetwork> ForHead(string head)
    {
        var nets = Named(head);
        nets.AddRange(Named(head + "_lod1"));
        return [.. nets.Distinct().OrderBy(n => n.Outputs)];
    }

    public List<FaceNetwork> ForPart(string part)
    {
        var words = part.Split('_');
        for (int n = words.Length - 1; n >= 1; n--)
        {
            var nets = Named(string.Join('_', words[..n]));
            if (nets.Count > 0) return [.. nets.OrderByDescending(x => x.Outputs)];
        }
        return [];
    }
}
