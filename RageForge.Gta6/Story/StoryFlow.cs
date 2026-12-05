/* RAGEFORGE - Story Flow */

using System.Text;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Text;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Story;

public sealed record StoryNames(IReadOnlyDictionary<string, string> Arcs, IReadOnlyDictionary<string, string> Missions)
{
    public string? Label(string mission)
    {
        int cut = mission.LastIndexOf('_');
        string arc = cut > 0 ? mission[..cut] : mission;
        return (Arcs.GetValueOrDefault(arc), Missions.GetValueOrDefault(mission)) switch
        {
            ({ } a, { } m) => $"{a}: {m}",
            ({ } a, null) => a,
            (null, { } m) => m,
            _ => null,
        };
    }
}

public readonly record struct ContentNode(uint Id, uint Group, uint Type);

public sealed class FlowGraph
{
    public int Root { get; init; }
    public List<int> Nodes { get; } = [];
    public Dictionary<int, List<int>> Edges { get; } = [];
    public Dictionary<int, List<Guid>> Contents { get; } = [];
    public SortedDictionary<int, int> Chapters { get; } = [];
}

public readonly record struct FlowEntry(uint Id, uint Group, uint Type, bool Main, int Chapter, int Step, int Depth, int SubDepth);

public sealed record MissionOrder(string Mission, int? MainRank, int Rank, int Chapter, bool Main, int Step, int Depth, int SubDepth)
{
    public string ChapterLabel => StoryFlow.ChapterLabel(Chapter);
}

public sealed record StoryOrder(IReadOnlyList<MissionOrder> Sequence)
{
    public int MainCount => Sequence.Count(m => m.Main);
    public int SideCount => Sequence.Count(m => !m.Main);
}

public static class StoryFlow
{
    public const string Archive = "pack/story000/story000.rpf";
    public const uint ContentNodeStruct = 0x199c43cd;
    public const uint FlowRoot = 0xbddc5950;
    public const uint MainMission = 0x303b6e25;

    private const uint NodeUuid = 0xe30a73b2;
    private const uint NodeId = 0xf8628ad3;
    private const uint NodeGroup = 0xcf0f5c35;
    private const uint NodeType = 0xf60c0503;
    private const uint RootNode = 0x671d4ee2;
    private const uint NodesMap = 0xe492ee45;
    private const uint NodeProperties = 0xeab9e422;
    private const uint MapControl = 0xb8794c89;
    private const uint MapSlots = 0x93c495af;
    private const uint EntryKey = 0x6098a50e;
    private const uint EntryValue = 0x063fa3f2;
    private const uint PortsContainer = 0xd9000d42;
    private const uint PortsMap = 0xdfa67420;
    private const uint PortActivate = 0x50c89589;
    private const uint HashProperties = 0x16262cbf;
    private const uint UuidProperties = 0xb35dbac1;
    private const ulong MaxRuleFile = 1 << 20;
    private const ulong MaxFlowFile = 16 << 20;

    public static string ChapterLabel(int chapter) => chapter == 0 ? "Prologue" : $"Chapter {chapter}";

    public static (string Mission, int Stage, ulong Number) MissionStage(string name)
    {
        var t = name.ToLowerInvariant().Split('_');
        static ulong Num(string s)
        {
            var digits = new string([.. s.SkipWhile(c => !char.IsAsciiDigit(c)).TakeWhile(char.IsAsciiDigit)]);
            return ulong.TryParse(digits, out var v) ? v : 0;
        }
        static (int, ulong)? Stage(string w)
        {
            int cut = w.IndexOfAny("0123456789".ToCharArray());
            string head = cut < 0 ? w : w[..cut], tail = cut < 0 ? "" : w[cut..];
            bool tailOk = tail.Length == 0 || tail.TrimStart("0123456789".ToCharArray()).All(char.IsAsciiLetterLower);
            return head switch
            {
                "intro" when tail.Length == 0 => (0, 0),
                "int" when tailOk => (0, Num(w)),
                "mcs" or "rs" when tail.Length > 0 && tailOk => (1, Num(w)),
                "ext" when tailOk => (2, Num(w)),
                _ => null,
            };
        }
        for (int i = 2; i < Math.Min(t.Length, 5); i++)
            if (Stage(t[i]) is var (r, n)) return (string.Join('_', t[..i]), r, n);
        return (string.Join('_', t[..Math.Min(t.Length, 2)]), 1, 0);
    }

    public static List<string> MissionIds(IEnumerable<string> scenes) =>
        [.. scenes.Select(s => MissionStage(s).Mission).Distinct().Order(StringComparer.Ordinal)];

    public static SortedSet<string> FlowTags(string text)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        int i = 0;
        while (i < text.Length && text.IndexOf("Flow", i, StringComparison.Ordinal) is var s and >= 0)
        {
            int e = s;
            while (e < text.Length && (char.IsAsciiLetterOrDigit(text[e]) || text[e] == '_')) e++;
            bool boundary = s == 0 || !(char.IsAsciiLetterOrDigit(text[s - 1]) || text[s - 1] == '_');
            if (boundary && e > s + 4 && char.IsAsciiLetterUpper(text[s + 4])) found.Add(text[s..e]);
            i = Math.Max(e, s + 4);
        }
        return found;
    }

    public static List<string> Words(string s)
    {
        var words = new List<StringBuilder>();
        for (int i = 0; i < s.Length; i++)
        {
            bool up = char.IsAsciiLetterUpper(s[i]);
            bool starts = i == 0
                || up && (char.IsAsciiLetterLower(s[i - 1]) || char.IsAsciiDigit(s[i - 1]))
                || up && char.IsAsciiLetterUpper(s[i - 1]) && i + 1 < s.Length && char.IsAsciiLetterLower(s[i + 1]);
            if (starts || words.Count == 0) words.Add(new StringBuilder());
            words[^1].Append(s[i]);
        }
        return [.. words.Select(w => w.ToString())];
    }

    private static bool ShortForm(string shortForm, string full)
    {
        string s = shortForm.ToLowerInvariant(), l = full.ToLowerInvariant();
        if (s.Length == 0 || l.Length == 0 || s[0] != l[0]) return false;
        int at = 0;
        foreach (char c in s)
        {
            int k = l.IndexOf(c, at);
            if (k < 0) return false;
            at = k + 1;
        }
        return true;
    }

    private static int? WordsSpanned(string shortForm, IReadOnlyList<string> words, int from)
    {
        if (!ShortForm(shortForm, string.Concat(words.Skip(from)))) return null;
        var letters = words.Skip(from).SelectMany((w, i) => w.ToLowerInvariant().Select(c => (i, c))).ToList();
        int at = 0, last = 0;
        foreach (char c in shortForm.ToLowerInvariant())
        {
            while (at < letters.Count && letters[at].c != c) at++;
            if (at >= letters.Count) return null;
            last = letters[at].i;
            at++;
        }
        return last + 1;
    }

    private static List<string>? MissionWords(string tag)
    {
        if (!tag.StartsWith("Flow", StringComparison.Ordinal)) return null;
        string body = tag[4..];
        if (body.EndsWith("AICondition", StringComparison.Ordinal)) body = body[..^11];
        string? stripped = null;
        foreach (var suffix in (string[])["Completed", "Complete", "Completet"])
            if (body.EndsWith(suffix, StringComparison.Ordinal)) { stripped = body[..^suffix.Length]; break; }
        if (stripped is null) return null;
        var w = Words(stripped);
        return w.Count >= 2 ? w : null;
    }

    private sealed record Fit(string Id, List<string> Words, int ArcMin, int Start, int Span);

    public static StoryNames MatchNames(IReadOnlyList<string> tags, IReadOnlyList<string> missions)
    {
        var all = new SortedSet<string>(missions, StringComparer.Ordinal);
        bool IsArc(string m) => all.GetViewBetween(m, m + "￿").Any(n => n.Length > m.Length && n[m.Length] == '_');
        var ids = all.Where(m => m.Contains('_') && !IsArc(m)).ToList();
        var seen = new HashSet<string>();
        var fits = new List<Fit>();
        foreach (var t in tags)
        {
            if (MissionWords(t) is not { } w || !seen.Add(string.Join(' ', w))) continue;
            var found = new List<Fit>();
            foreach (var id in ids)
            {
                int cut = id.LastIndexOf('_');
                string arc = id[..cut].Replace("_", ""), shortForm = id[(cut + 1)..];
                int j = Enumerable.Range(1, w.Count - 1).FirstOrDefault(k => ShortForm(arc, string.Concat(w.Take(k))));
                if (j == 0) continue;
                (int K, int N)? best = null;
                for (int k = j; k < w.Count; k++)
                    if (WordsSpanned(shortForm, w, k) is { } n && (best is null || n < best.Value.N || n == best.Value.N && k > best.Value.K)) best = (k, n);
                if (best is { } b) found.Add(new Fit(id, w, j, b.K, b.N));
            }
            if (found.Count == 0) continue;
            int min = found.Min(f => f.Span);
            found.RemoveAll(f => f.Span != min);
            if (found.Count == 1) fits.AddRange(found);
        }
        var perId = fits.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.Count());
        fits.RemoveAll(f => perId[f.Id] != 1);
        var arcs = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var named = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in fits.GroupBy(f => f.Id[..f.Id.LastIndexOf('_')]).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var fs = group.ToList();
            int lo = fs.Max(f => f.ArcMin), hi = fs.Min(f => f.Start);
            List<int> split;
            if (fs.Count == 1) split = [fs[0].Start];
            else
            {
                int shared = 0;
                while (shared < fs[0].Words.Count && fs.All(f => shared < f.Words.Count && f.Words[shared] == fs[0].Words[shared])) shared++;
                int j = Math.Min(shared, hi);
                split = j >= lo ? [.. Enumerable.Repeat(j, fs.Count)] : [.. fs.Select(f => f.ArcMin)];
            }
            var votes = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < fs.Count; i++)
            {
                named[fs[i].Id] = string.Join(' ', fs[i].Words.Skip(split[i]));
                string a = string.Join(' ', fs[i].Words.Take(split[i]));
                votes[a] = votes.GetValueOrDefault(a) + 1;
            }
            if (votes.Count > 0) arcs[group.Key] = votes.OrderByDescending(v => v.Value).ThenBy(v => v.Key, StringComparer.Ordinal).First().Key;
        }
        return new StoryNames(arcs, named);
    }

    private static int? Field(PsoFile p, uint structName, uint member) => p.Structs.TryGetValue(structName, out var d) ? d.OffsetOf(member) : null;

    private static (int Offset, uint Reference)? FieldRef(PsoFile p, uint structName, uint member)
    {
        if (!p.Structs.TryGetValue(structName, out var d)) return null;
        foreach (var m in d.Members)
            if (m.Name == member) return (m.Offset, m.Reference);
        return null;
    }

    private static List<int> IntArray(PsoFile p, int at)
    {
        int n = (int)p.U32(at + 4);
        var list = new List<int>();
        if (n is <= 0 or > 100_000 || p.Locate(p.U64(at + 8)) is not var (_, b) || b + 4L * n > p.Data.Length) return list;
        for (int i = 0; i < n; i++) list.Add((int)p.U32(b + 4 * i));
        return list;
    }

    private static List<(uint Struct, int Offset)> Map(PsoFile p, int at)
    {
        int n = p.U16(at + 16);
        var list = new List<(uint, int)>();
        if (n is <= 0 or > 100_000 || p.Locate(p.U64(at + 8)) is not var (h, b) || !p.Structs.TryGetValue(h, out var d) || d.Size <= 0 || b + (long)n * d.Size > p.Data.Length) return list;
        for (int i = 0; i < n; i++) list.Add((h, b + i * d.Size));
        return list;
    }

    private static Guid? Uuid(PsoFile p, int at) => at >= 0 && at + 16 <= p.Data.Length ? new Guid(p.Data.AsSpan(at, 16)) : null;

    public static Dictionary<Guid, ContentNode>? ParseCatalog(PsoFile p)
    {
        if (!p.Structs.TryGetValue(ContentNodeStruct, out var def) || def.Size < 0x20) return null;
        if (def.OffsetOf(NodeUuid) is not { } u || def.OffsetOf(NodeId) is not { } i || def.OffsetOf(NodeGroup) is not { } g || def.OffsetOf(NodeType) is not { } t) return null;
        var map = new Dictionary<Guid, ContentNode>();
        foreach (int o in p.Objects(ContentNodeStruct))
            if (Uuid(p, o + u) is { } id) map[id] = new ContentNode(p.U32(o + i), p.U32(o + g), p.U32(o + t));
        return map.Count > 0 ? map : null;
    }

    public static FlowGraph? ParseGraph(PsoFile p)
    {
        var root = p.Blocks.FirstOrDefault(b => b.Hash == FlowRoot && b.Offset >= 0);
        if (root.Hash != FlowRoot) return null;
        int ro = root.Offset;
        if (Field(p, FlowRoot, RootNode) is not { } rootNode || Field(p, FlowRoot, NodesMap) is not { } nodesMap || FieldRef(p, FlowRoot, NodeProperties) is not var (propsAt, propsStruct)) return null;
        int groups = (int)p.U32(ro + nodesMap);
        if (p.Locate(p.U64(ro + nodesMap + 8)) is not var (groupHash, mapBase) || !p.Structs.TryGetValue(groupHash, out var group)) return null;
        if (group.OffsetOf(MapControl) is not { } controlAt || group.Members.FirstOrDefault(m => m.Name == MapSlots) is not { Name: MapSlots } slots) return null;
        if (group.Size <= 0 || controlAt < 0 || controlAt + 16 > group.Size) return null;
        int elementIndex = (int)(slots.Type >> 16);
        if (elementIndex >= group.Members.Count || !p.Structs.TryGetValue(group.Members[elementIndex].Reference, out var slot)) return null;
        if (slot.OffsetOf(EntryKey) is not { } keyAt || FieldRef(p, slot.Name, EntryValue) is not var (valueAt, nodeStruct)) return null;
        if (FieldRef(p, nodeStruct, PortsContainer) is not var (portsAt, portsStruct) || Field(p, portsStruct, PortsMap) is not { } portsMapAt) return null;
        var graph = new FlowGraph { Root = (int)p.U32(ro + rootNode) };
        for (int g = 0; g < groups; g++)
        {
            int go = mapBase + g * group.Size;
            if (go + group.Size > p.Data.Length) break;
            for (int s = 0; s < 16; s++)
            {
                if (p.Data[go + controlAt + s] >= 0x80) continue;
                int so = go + slots.Offset + s * slot.Size;
                if (so + slot.Size > p.Data.Length) continue;
                int id = (int)p.U32(so + keyAt);
                int node = so + valueAt;
                graph.Nodes.Add(id);
                var targets = new List<int>();
                foreach (var (entryStruct, entry) in Map(p, node + portsAt + portsMapAt))
                    if (FieldRef(p, entryStruct, EntryValue) is var (pv, pvStruct) && Field(p, pvStruct, PortActivate) is { } act)
                        targets.AddRange(IntArray(p, entry + pv + act));
                graph.Edges[id] = targets;
            }
        }
        if (graph.Nodes.Count == 0) return null;
        var chapterHashes = Enumerable.Range(1, 20).ToDictionary(k => Joaat.Hash($"FlowChapter{k}"), k => k);
        IEnumerable<(int Node, int Value)> Properties(uint member)
        {
            if (Field(p, propsStruct, member) is not { } at) yield break;
            foreach (var (outerStruct, outer) in Map(p, ro + propsAt + at))
            {
                if (Field(p, outerStruct, EntryValue) is not { } ov) continue;
                foreach (var (innerStruct, inner) in Map(p, outer + ov))
                    if (Field(p, innerStruct, EntryKey) is { } ik && Field(p, innerStruct, EntryValue) is { } iv)
                        yield return ((int)p.U32(inner + ik), inner + iv);
            }
        }
        foreach (var (node, at) in Properties(HashProperties))
            if (chapterHashes.TryGetValue(p.U32(at), out int chapter)) graph.Chapters.TryAdd(chapter, node);
        foreach (var (node, at) in Properties(UuidProperties))
            if (Uuid(p, at) is { } u)
            {
                if (!graph.Contents.TryGetValue(node, out var list)) graph.Contents[node] = list = [];
                list.Add(u);
            }
        return graph;
    }

    private static List<List<int>> Components(int n, List<int>[] adjacency)
    {
        int counter = 0;
        var index = Enumerable.Repeat(-1, n).ToArray();
        var low = new int[n];
        var onStack = new bool[n];
        var stack = new Stack<int>();
        var result = new List<List<int>>();
        var calls = new Stack<(int V, int Edge)>();
        for (int start = 0; start < n; start++)
        {
            if (index[start] >= 0) continue;
            index[start] = low[start] = counter++;
            stack.Push(start);
            onStack[start] = true;
            calls.Push((start, 0));
            while (calls.Count > 0)
            {
                var (v, edge) = calls.Pop();
                if (edge < adjacency[v].Count)
                {
                    calls.Push((v, edge + 1));
                    int w = adjacency[v][edge];
                    if (index[w] < 0)
                    {
                        index[w] = low[w] = counter++;
                        stack.Push(w);
                        onStack[w] = true;
                        calls.Push((w, 0));
                    }
                    else if (onStack[w] && index[w] < low[v]) low[v] = index[w];
                    continue;
                }
                if (calls.Count > 0 && low[v] < low[calls.Peek().V]) low[calls.Peek().V] = low[v];
                if (low[v] == index[v])
                {
                    var component = new List<int>();
                    int w;
                    do
                    {
                        w = stack.Pop();
                        onStack[w] = false;
                        component.Add(w);
                    }
                    while (w != v);
                    result.Add(component);
                }
            }
        }
        return result;
    }

    public static List<FlowEntry> Order(IReadOnlyDictionary<Guid, ContentNode> catalog, FlowGraph graph)
    {
        var dense = new Dictionary<int, int>();
        foreach (int id in graph.Nodes) dense.TryAdd(id, dense.Count);
        int n = dense.Count;
        if (!dense.TryGetValue(graph.Root, out int rootIndex)) return [];
        var adjacency = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        foreach (var (from, targets) in graph.Edges)
            if (dense.TryGetValue(from, out int u))
                foreach (int to in targets)
                    if (dense.TryGetValue(to, out int v)) adjacency[u].Add(v);
        var components = Components(n, adjacency);
        var componentOf = new int[n];
        for (int c = 0; c < components.Count; c++)
            foreach (int v in components[c]) componentOf[v] = c;
        var dag = components.Select(_ => new SortedSet<int>()).ToArray();
        for (int u = 0; u < n; u++)
            foreach (int v in adjacency[u])
                if (componentOf[u] != componentOf[v]) dag[componentOf[u]].Add(componentOf[v]);
        var reachable = new bool[components.Count];
        var queue = new Queue<int>([componentOf[rootIndex]]);
        reachable[componentOf[rootIndex]] = true;
        while (queue.TryDequeue(out int c))
            foreach (int d in dag[c])
                if (!reachable[d]) { reachable[d] = true; queue.Enqueue(d); }
        var indegree = new int[components.Count];
        for (int c = 0; c < components.Count; c++)
            if (reachable[c])
                foreach (int d in dag[c])
                    if (reachable[d]) indegree[d]++;
        var topo = new List<int>();
        queue = new Queue<int>(Enumerable.Range(0, components.Count).Where(c => reachable[c] && indegree[c] == 0));
        while (queue.TryDequeue(out int c))
        {
            topo.Add(c);
            foreach (int d in dag[c])
                if (reachable[d] && --indegree[d] == 0) queue.Enqueue(d);
        }
        var hasMain = new bool[components.Count];
        foreach (var (id, uuids) in graph.Contents)
            if (dense.TryGetValue(id, out int u) && uuids.Any(x => catalog.TryGetValue(x, out var cn) && cn.Type == MainMission)) hasMain[componentOf[u]] = true;
        var step = new int[components.Count];
        var depth = new int[components.Count];
        foreach (int c in topo)
        {
            int w = hasMain[c] ? 1 : 0;
            foreach (int d in dag[c])
            {
                step[d] = Math.Max(step[d], step[c] + w);
                depth[d] = Math.Max(depth[d], depth[c] + 1);
            }
        }
        var subDepth = new int[n];
        foreach (var component in components.Where(c => c.Count > 1))
        {
            var set = component.ToHashSet();
            var entries = new SortedSet<int>();
            for (int u = 0; u < n; u++)
                if (!set.Contains(u))
                    foreach (int v in adjacency[u])
                        if (set.Contains(v)) entries.Add(v);
            var distance = entries.ToDictionary(e => e, _ => 0);
            var bfs = new Queue<int>(entries);
            while (bfs.TryDequeue(out int u))
                foreach (int v in adjacency[u])
                    if (set.Contains(v) && distance.TryAdd(v, distance[u] + 1)) bfs.Enqueue(v);
            foreach (int v in component) subDepth[v] = distance.TryGetValue(v, out int dd) ? dd : int.MaxValue;
        }
        var bounds = graph.Chapters.Where(kv => dense.ContainsKey(kv.Value) && reachable[componentOf[dense[kv.Value]]])
            .Select(kv => (Step: step[componentOf[dense[kv.Value]]], Depth: depth[componentOf[dense[kv.Value]]], Chapter: kv.Key)).Order().ToList();
        int ChapterOf(int s, int d)
        {
            int chapter = 0;
            foreach (var b in bounds)
                if (s > b.Step || s == b.Step && d >= b.Depth) chapter = b.Chapter;
            return chapter;
        }
        var result = new HashSet<FlowEntry>();
        foreach (var (id, uuids) in graph.Contents)
        {
            if (!dense.TryGetValue(id, out int u) || !reachable[componentOf[u]]) continue;
            int c = componentOf[u];
            foreach (var x in uuids)
                if (catalog.TryGetValue(x, out var cn))
                    result.Add(new FlowEntry(cn.Id, cn.Group, cn.Type, cn.Type == MainMission, ChapterOf(step[c], depth[c]), step[c], depth[c], subDepth[u]));
        }
        return [.. result.OrderBy(e => !e.Main).ThenBy(e => e.Chapter).ThenBy(e => e.Step).ThenBy(e => e.Depth).ThenBy(e => e.SubDepth).ThenBy(e => e.Id).ThenBy(e => e.Group)];
    }

    public static StoryOrder MatchOrder(IReadOnlyList<FlowEntry> entries, IReadOnlyList<string> missions)
    {
        string[] branches = ["_a", "_b", "_c", "_d", "_1", "_2", "_3", "_4"];
        var byId = entries.ToLookup(e => e.Id);
        var byGroup = entries.Where(e => e.Group != 0 && e.Group != e.Id).ToLookup(e => e.Group);
        static (bool, int, int, int, int, int) Key(FlowEntry e, int source) => (!e.Main, source, e.Chapter, e.Step, e.Depth, e.SubDepth);
        FlowEntry? Best(uint h) =>
            byId[h].Select(e => (e, k: Key(e, 0))).Concat(byGroup[h].Select(e => (e, k: Key(e, 1)))).OrderBy(x => x.k).Select(x => (FlowEntry?)x.e).FirstOrDefault();
        var matched = new List<(string Id, FlowEntry E)>();
        var seen = new HashSet<string>();
        foreach (var m in missions)
        {
            string id = m.ToLowerInvariant();
            if (!seen.Add(id)) continue;
            var hit = Best(Joaat.Hash(id)) ?? branches.Select(b => Best(Joaat.Hash(id + b))).Where(e => e is not null)
                .OrderBy(e => (!e!.Value.Main, e.Value.Chapter, e.Value.Step, e.Value.Depth, e.Value.SubDepth)).FirstOrDefault();
            if (hit is { } e) matched.Add((id, e));
        }
        matched.Sort((a, b) => (!a.E.Main, a.E.Chapter, a.E.Step, a.E.Depth, a.E.SubDepth).CompareTo((!b.E.Main, b.E.Chapter, b.E.Step, b.E.Depth, b.E.SubDepth)) is var c and not 0 ? c : string.CompareOrdinal(a.Id, b.Id));
        var sequence = new List<MissionOrder>();
        int main = 0;
        for (int i = 0; i < matched.Count; i++)
        {
            var (id, e) = matched[i];
            sequence.Add(new MissionOrder(id, e.Main ? ++main : null, i + 1, e.Chapter, e.Main, e.Step, e.Depth, e.SubDepth));
        }
        return new StoryOrder(sequence);
    }

    private static IEnumerable<IndexEntry> Protected(IReadOnlyList<IndexEntry> index, ResourceKind kind, ulong max) =>
        index.Where(e => e.Archive.Equals(Archive, StringComparison.OrdinalIgnoreCase) && e.Kind == kind && e.Toc is { Entry.Crypto: not null } && e.Size <= max);

    public static List<string> ReadTags(string root, IReadOnlyList<IndexEntry> index)
    {
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var e in Protected(index, ResourceKind.Rbf, MaxRuleFile))
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (RbfDocument.Is(data)) tags.UnionWith(FlowTags(RbfDocument.ToXml(data)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or RbfException or InvalidOperationException or ArgumentException)
            {
            }
        }
        return [.. tags];
    }

    public static List<FlowEntry>? ReadOrder(string root, IReadOnlyList<IndexEntry> index)
    {
        Dictionary<Guid, ContentNode>? catalog = null;
        FlowGraph? graph = null;
        foreach (var e in Protected(index, ResourceKind.Pso, MaxFlowFile))
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (!PsoFile.IsPso(data) || PsoFile.Parse(data) is not { } p) continue;
                if (catalog is null && p.Structs.ContainsKey(ContentNodeStruct)) catalog = ParseCatalog(p);
                if (graph is null && p.Structs.ContainsKey(FlowRoot)) graph = ParseGraph(p);
                if (catalog is not null && graph is not null) break;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
            }
        }
        return catalog is not null && graph is not null ? Order(catalog, graph) : null;
    }
}
