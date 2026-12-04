/* RAGEFORGE - Face Network Store */

using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Index;
using RageForge.Gta6.Rpf9;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed class FaceNetworkStore
{
    public const int MaxPipelineSize = 4096;

    private readonly string _root;
    private readonly Dictionary<ulong, List<(string Archive, TocFile File)>> _byId;
    private readonly Dictionary<ulong, List<(string Archive, TocFile File)>> _raw;
    private readonly ConcurrentDictionary<(string, long), FaceNetwork?> _nets = new();
    private readonly ConcurrentDictionary<ulong, HeadPipeline?> _pipelines = new();
    private readonly ConcurrentDictionary<uint, object?> _solvers = new();
    private readonly Lazy<Dictionary<uint, ulong>> _schemes;

    public int Files => _byId.Values.Sum(v => v.Count);

    private FaceNetworkStore(string root, Dictionary<ulong, List<(string, TocFile)>> byId, Dictionary<ulong, List<(string, TocFile)>> raw)
    {
        _root = root;
        _byId = byId;
        _raw = raw;
        _schemes = new Lazy<Dictionary<uint, ulong>>(IndexSchemes);
    }

    public static FaceNetworkStore Load(string root, IEnumerable<string> archives, string indexDir)
    {
        var byId = new Dictionary<ulong, List<(string, TocFile)>>();
        var raw = new Dictionary<ulong, List<(string, TocFile)>>();
        static void Add(Dictionary<ulong, List<(string, TocFile)>> map, ulong id, string a, TocFile f)
        {
            if (!map.TryGetValue(id, out var list)) map[id] = list = [];
            list.Add((a, f));
        }
        foreach (var a in archives.Distinct())
        {
            var path = Path.Combine(root, a);
            if (!File.Exists(path) || TocIndex.Load(TocIndex.CachePath(indexDir, a), new FileInfo(path)) is not { } toc) continue;
            foreach (var f in toc.Files)
            {
                if (f.Entry.FileId is not { } id) continue;
                if (f.Entry.ResourceType is FaceGraphs.GraphType or FaceGraphs.ConstantsType or ComputeScheme.ResourceType) Add(byId, id, a, f);
                else if (f.Entry.ResourceType is null && f.Entry.Unpacked <= MaxPipelineSize) Add(raw, id, a, f);
            }
        }
        return new FaceNetworkStore(root, byId, raw);
    }

    private byte[]? Read((string Archive, TocFile File) e, bool gfx)
    {
        try
        {
            using var s = Carve.RageResource.OpenShared(Path.Combine(_root, e.Archive));
            if (e.File.Entry.ResourceType is null) return Rpf9Toc.ReadFile(s, e.File.ArchiveBase, e.File.Entry, TocCipher.Current);
            var parts = Rpf9Toc.ReadParts(s, e.File.ArchiveBase, e.File.Entry, TocCipher.Current, gfx);
            return gfx ? parts.Second : parts.First;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    public bool Has(string name) => _byId.ContainsKey(Murmur3.NameId(name));

    public bool HasFile(ulong id) => _byId.ContainsKey(id);

    public List<FaceNetwork> Named(string name) => ByFile(Murmur3.NameId(name));

    public List<FaceNetwork> ByFile(ulong id)
    {
        if (!_byId.TryGetValue(id, out var files)) return [];
        var graphs = new List<(string Archive, TocFile File, FaceGraph Graph)>();
        var constants = new Dictionary<ulong, (string Archive, TocFile File)>();
        foreach (var (a, f) in files)
        {
            if (f.Entry.ResourceType == ComputeScheme.ResourceType || Read((a, f), false) is not { } sys) continue;
            if (FaceGraphs.Parse(sys) is { } g) graphs.Add((a, f, g));
            else if (FaceGraphs.ConstantsId(sys) is { } cid) constants.TryAdd(cid, (a, f));
        }
        var result = new List<FaceNetwork>();
        foreach (var (a, f, g) in graphs)
        {
            var net = _nets.GetOrAdd((a, f.Start), _ =>
            {
                if (!constants.TryGetValue(g.Id, out var c) || Read(c, true) is not { } gfx) return null;
                try
                {
                    return new FaceNetwork(g.Inputs, g.Outputs, FaceGraphs.Basis(g, gfx));
                }
                catch (InvalidDataException)
                {
                    return null;
                }
            });
            if (net is not null) result.Add(net);
        }
        return result;
    }

    public HeadPipeline? Pipeline(string head)
    {
        string h = head.ToLowerInvariant();
        return PipelineOf(Murmur3.NameId(h)) ?? (h.EndsWith("_full", StringComparison.Ordinal) ? PipelineOf(Murmur3.NameId(h[..^5])) : null);
    }

    private HeadPipeline? PipelineOf(ulong id) => _pipelines.GetOrAdd(id, key =>
    {
        if (!_raw.TryGetValue(key, out var files)) return null;
        foreach (var f in files)
            if (Read(f, false) is { } data && PsoFile.IsPso(data) && PsoFile.Parse(data) is { } pso && HeadPipeline.Parse(pso) is { } p)
                return p;
        return null;
    });

    public static IEnumerable<string> BespokeNames(string head, string model, bool lod1)
    {
        string h = head.ToLowerInvariant(), m = model.ToLowerInvariant(), suffix = lod1 ? "_lod1" : string.Empty;
        yield return $"{m}_{h}{suffix}";
        if (h.EndsWith("_full", StringComparison.Ordinal)) yield return $"{m}_{h[..^5]}{suffix}";
    }

    private string? Bespoke(string head, string? model, uint network, bool lod1)
    {
        if (model is null || network == 0) return null;
        return BespokeNames(head, model, lod1).FirstOrDefault(n => Joaat.Hash(n) == network && Has(n));
    }

    private bool? BaseOf(string head, string? model, HeadPipeline p)
    {
        if (p.BaseFemale is { } female) return female;
        if (Bespoke(head, model, p.Lod0.Network, false) is not null || p.Lod1 is { } l && Bespoke(head, model, l.Network, true) is not null) return null;
        return HeadPipeline.Gender(head);
    }

    public List<FaceNetwork> ForHead(string head, string? model = null)
    {
        var nets = Named(head);
        nets.AddRange(Named(head + "_lod1"));
        if (nets.Count == 0 && Pipeline(head) is { } p)
        {
            if (BaseOf(head, model, p) is { } female)
            {
                nets.AddRange(ByFile(female ? HeadPipeline.BaseFemaleFile0 : HeadPipeline.BaseMaleFile0));
                nets.AddRange(ByFile(female ? HeadPipeline.BaseFemaleFile1 : HeadPipeline.BaseMaleFile1));
            }
            else
            {
                if (Bespoke(head, model, p.Lod0.Network, false) is { } n0) nets.AddRange(Named(n0));
                if (p.Lod1 is { } l && Bespoke(head, model, l.Network, true) is { } n1) nets.AddRange(Named(n1));
            }
        }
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

    private Dictionary<uint, ulong> IndexSchemes()
    {
        var map = new Dictionary<uint, ulong>();
        foreach (var (id, files) in _byId)
            foreach (var f in files)
                if (f.File.Entry.ResourceType == ComputeScheme.ResourceType && Read(f, false) is { } sys && ComputeScheme.Parse(sys) is { } s)
                    map.TryAdd(s.Id, id);
        return map;
    }

    public IReadOnlyCollection<uint> Schemes => _schemes.Value.Keys;

    private (ComputeScheme Scheme, byte[] Graph, byte[] Constants)? Triple(uint schemeId, Func<byte[], bool> graph)
    {
        if (!_schemes.Value.TryGetValue(schemeId, out var id) || !_byId.TryGetValue(id, out var files)) return null;
        ComputeScheme? scheme = null;
        byte[]? g = null;
        var constants = new Dictionary<ulong, (string, TocFile)>();
        foreach (var f in files)
        {
            if (Read(f, false) is not { } sys) continue;
            if (f.File.Entry.ResourceType == ComputeScheme.ResourceType) scheme ??= ComputeScheme.Parse(sys) is { } s && s.Id == schemeId ? s : null;
            else if (FaceGraphs.ConstantsId(sys) is { } cid) constants.TryAdd(cid, f);
            else if (graph(sys)) g ??= sys;
        }
        if (scheme is null || g is null) return null;
        ulong gid = BitConverter.ToUInt64(g, 0x48);
        return constants.TryGetValue(gid, out var c) && Read(c, true) is { } gfx ? (scheme, g, gfx) : null;
    }

    public FaceSolver? Formula(uint schemeId) => schemeId == 0 ? null : _solvers.GetOrAdd(schemeId, id =>
        Triple(id, s => FaceFormula.IsFormula(s)) is { } t && FaceFormula.Parse(t.Graph, t.Constants) is { } f ? new FaceSolver(t.Scheme, f) : null) as FaceSolver;

    public MlpSolver? Neural(uint schemeId) => schemeId == 0 ? null : _solvers.GetOrAdd(schemeId ^ 0x80000000u, _ =>
        Triple(schemeId, s => FaceMlp.IsMlp(s)) is { } t && FaceMlp.Parse(t.Graph, t.Constants) is { } m ? new MlpSolver(t.Scheme, m) : null) as MlpSolver;

    public FaceSolver? SolverForHead(string head, bool lod1 = false, string? model = null)
    {
        if (Pipeline(head) is not { } p) return null;
        bool direct = Has(head) || Has(head + "_lod1");
        uint id = !direct && BaseOf(head, model, p) is not null ? lod1 ? HeadPipeline.BaseFormulaLod1 : HeadPipeline.BaseFormulaLod0 : p.For(lod1).Primary;
        return Formula(id);
    }

    public FaceSolver? SecondaryForHead(string head, bool lod1 = false) => Pipeline(head) is { } p ? Formula(p.For(lod1).Secondary) : null;

    public MlpSolver? NeuralForHead(string head, bool lod1 = false) => Pipeline(head) is { } p ? Neural(p.For(lod1).Neural) : null;
}
