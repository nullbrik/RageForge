/* RAGEFORGE - Audio Bank And Stream Name Search */

using System.Collections.Concurrent;
using System.Text;

namespace RageForge.Gta6.Audio;

public static class AudioNames
{
    public static uint Step(uint h, string s)
    {
        foreach (char ch in s)
        {
            h += char.IsAsciiLetterUpper(ch) ? (uint)(ch + 32) : ch;
            h += h << 10;
            h ^= h >> 6;
        }
        return h;
    }

    public static uint Final(uint h)
    {
        h += h << 3;
        h ^= h >> 11;
        h += h << 15;
        return h;
    }

    public static uint Hash(string s) => Final(Step(0, s));

    private static bool IsIdentifier(string s)
    {
        if (s.Length == 0 || !(char.IsAsciiLetter(s[0]) || s[0] == '_')) return false;
        foreach (char c in s) if (!(char.IsAsciiLetterOrDigit(c) || c == '_')) return false;
        return true;
    }

    public static (List<string> Packs, List<string> Words) Vocabulary(string namesTsv, IEnumerable<string> extra)
    {
        var packs = new SortedSet<string>(StringComparer.Ordinal);
        var words = new SortedSet<string>(StringComparer.Ordinal);
        if (File.Exists(namesTsv))
            foreach (var line in File.ReadLines(namesTsv))
            {
                var p = line.Split('\t');
                if (p.Length != 3) continue;
                string l = p[2].ToLowerInvariant();
                if (p[1] == "audio" && l.Contains('.') && l.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.')) packs.Add(l);
                else if (IsIdentifier(l)) words.Add(l);
            }
        words.UnionWith(extra);
        return ([.. packs], [.. words]);
    }

    private static char Fold(char c)
    {
        const string L1 = "AAAAAAACEEEEIIIIDNOOOOOxOUUUUYTsaaaaaaaceeeeiiiidnooooo/ouuuuyty";
        const string EA = "AaAaAaCcCcCcCcDdDdEeEeEeEeEeGgGgGgGgHhHhIiIiIiIiIiJjJjKkkLlLlLlLlLlNnNnNnnNnOoOoOoOoRrRrRrSsSsSsSsTtTtTtUuUuUuUuUuUuWwYyYZzZzZzs";
        int u = c;
        if (u is >= 0xc0 and <= 0xff) return L1[u - 0xc0];
        if (u is >= 0x100 and <= 0x17f && u - 0x100 < EA.Length) return EA[u - 0x100];
        return c;
    }

    public static void TextWords(string plain, ISet<string> output)
    {
        var t = new string([.. plain.Select(c => char.ToLowerInvariant(Fold(c)))]);
        var parts = new List<string> { t };
        if (t.Contains(" - ")) parts.AddRange(t.Split(" - "));
        foreach (var p in parts)
            foreach (bool dropApostrophe in new[] { false, true })
            {
                var w = new StringBuilder();
                foreach (char c in p)
                {
                    if (dropApostrophe && c is '\'' or '’') continue;
                    if (char.IsAsciiLetterOrDigit(c)) w.Append(c);
                    else if (w.Length > 0 && w[^1] != '_') w.Append('_');
                }
                string s = w.ToString().TrimEnd('_');
                if (s.Length is >= 3 and <= 64 && s.Count(c => c == '_') <= 3) output.Add(s);
            }
    }

    public static string Stem(string name)
    {
        int n = name.Length;
        if (n > 3 && name[n - 3] == '_' && char.IsAsciiDigit(name[n - 2]) && char.IsAsciiDigit(name[n - 1])) return name[..(n - 3)];
        if (n > 2 && name[n - 2] == '_' && char.IsAsciiLetterLower(name[n - 1])) return name[..(n - 2)];
        return name;
    }

    public static SortedDictionary<ulong, SortedDictionary<uint, string>> FindStreamNames(IReadOnlyList<string> words, IReadOnlyDictionary<ulong, List<uint>> streams, ISet<uint> objects)
    {
        var byId = new Dictionary<uint, List<ulong>>();
        foreach (var (b, ids) in streams)
            foreach (uint s in ids)
            {
                if (!byId.TryGetValue(s & 0x1FFF_FFFF, out var l)) byId[s & 0x1FFF_FFFF] = l = [];
                l.Add(b);
            }
        var hits = new ConcurrentBag<(ulong Bank, uint Id, string Name)>();
        Parallel.ForEach(words.Where(w => objects.Contains(Hash(w))), w =>
        {
            void Hit(string name, uint h)
            {
                if (byId.TryGetValue(h & 0x1FFF_FFFF, out var bs))
                    foreach (ulong b in bs) hits.Add((b, h & 0x1FFF_FFFF, name));
            }
            uint h0 = Step(0, w);
            Hit(w, Final(h0));
            for (int n = 1; n <= 99; n++)
            {
                string suf = $"_{n:D2}";
                Hit(w + suf, Final(Step(h0, suf)));
            }
            for (char c = 'a'; c <= 'z'; c++)
            {
                string suf = $"_{c}";
                Hit(w + suf, Final(Step(h0, suf)));
            }
        });
        var raw = new SortedDictionary<ulong, SortedDictionary<uint, string>>();
        foreach (var (b, id, name) in hits.OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            if (!raw.TryGetValue(b, out var m)) raw[b] = m = [];
            m.TryAdd(id, name);
        }
        var result = new SortedDictionary<ulong, SortedDictionary<uint, string>>();
        foreach (var (b, m) in raw)
        {
            var perStem = m.Values.GroupBy(Stem).ToDictionary(g => g.Key, g => g.Count());
            var keep = new SortedDictionary<uint, string>(m.Where(x => perStem[Stem(x.Value)] >= 2).ToDictionary(x => x.Key, x => x.Value));
            if (keep.Count > 0) result[b] = keep;
        }
        return result;
    }

    public static Dictionary<uint, string> FindGroupNames(IReadOnlyList<string> packs, IReadOnlyList<string> words, ISet<uint> groups)
    {
        var result = new Dictionary<uint, string>();
        void Put(uint h, string n)
        {
            if (!groups.Contains(h)) return;
            if (!result.TryGetValue(h, out var o) || n.Length < o.Length || (n.Length == o.Length && string.CompareOrdinal(n, o) < 0)) result[h] = n;
        }
        var simple = words.Where(w => w.Length <= 24 && w.All(c => char.IsAsciiLetterLower(c) || c == '_')).ToList();
        foreach (var w in simple) Put(Hash(w), w);
        var prefixes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var p in packs)
        {
            if (!p.StartsWith("core.", StringComparison.Ordinal)) continue;
            string rest = p[5..];
            prefixes.Add(rest);
            for (int i = rest.IndexOf('.'); i >= 0; i = rest.IndexOf('.', i + 1)) prefixes.Add(rest[..i]);
        }
        foreach (var p in prefixes)
        {
            uint h0 = Step(0, p);
            Put(Final(h0), p);
            uint h1 = Step(h0, ".");
            foreach (var w in simple) Put(Final(Step(h1, w)), $"{p}.{w}");
        }
        return result;
    }

    private static string PackOf(string name) => name.Split('/')[0];

    public static SortedDictionary<ulong, (uint Container, string Name)> FindBankNames(IReadOnlyList<string> packs, IReadOnlyList<string> words, IReadOnlyDictionary<ulong, uint> banks,
        IReadOnlyDictionary<ulong, SortedDictionary<uint, string>> streamNames, IReadOnlyDictionary<uint, uint> groups, IReadOnlyDictionary<uint, string> groupNames)
    {
        var want = banks.Values.ToHashSet();
        var cand = new ConcurrentDictionary<uint, ConcurrentBag<string>>();
        Parallel.ForEach(packs, p =>
        {
            uint h0 = Step(Step(0, p), "/");
            foreach (var w in words)
            {
                uint h = Final(Step(h0, w));
                if (want.Contains(h)) cand.GetOrAdd(h, _ => []).Add($"{p}/{w}");
            }
        });
        var candidates = cand.ToDictionary(x => x.Key, x => x.Value.Order(StringComparer.Ordinal).ToList());
        var matched = banks.OrderBy(b => b.Key).Where(b => candidates.ContainsKey(b.Value)).Select(b => (Offset: b.Key, Hash: b.Value, Names: candidates[b.Value])).ToList();
        var output = new SortedDictionary<ulong, (uint, string)>();
        for (int i = 0; i < matched.Count; i++)
        {
            var near = new[] { i - 1, i + 1 }.Where(j => j >= 0 && j < matched.Count).Select(j => matched[j].Names.Select(PackOf).ToHashSet()).ToList();
            if (matched[i].Names.FirstOrDefault(n => near.Any(s => s.Contains(PackOf(n)))) is { } name)
                output[matched[i].Offset] = (matched[i].Hash, name);
        }
        foreach (var (off, h) in banks)
        {
            if (output.ContainsKey(off) || !streamNames.TryGetValue(off, out var sn)) continue;
            var parts = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var n in sn.Values)
            {
                var w = Stem(n).Split('_');
                for (int k = 1; k <= w.Length; k++)
                {
                    parts.Add(string.Join('_', w[..k]));
                    parts.Add(string.Join('_', w[^k..]));
                }
            }
            foreach (var p in packs)
            {
                uint h0 = Step(Step(0, p), "/");
                var hit = parts.FirstOrDefault(w => Final(Step(h0, w)) == h);
                if (hit is null) continue;
                output[off] = (h, $"{p}/{hit}");
                break;
            }
        }
        foreach (var (off, h, n) in PackSearch(packs, words, banks, groups, groupNames, output))
            output.TryAdd(off, (h, n));
        return output;
    }

    private static Dictionary<uint, string> GroupPacks(IReadOnlyList<string> packs, IReadOnlyDictionary<ulong, uint> banks, IReadOnlyDictionary<uint, uint> groups,
        IReadOnlyDictionary<uint, string> groupNames, IReadOnlyDictionary<ulong, (uint Container, string Name)> named)
    {
        var seen = new Dictionary<uint, Dictionary<string, int>>();
        foreach (var (off, (_, n)) in named)
            if (banks.TryGetValue(off, out uint c) && groups.TryGetValue(c, out uint g))
            {
                if (!seen.TryGetValue(g, out var m)) seen[g] = m = [];
                m[PackOf(n)] = m.GetValueOrDefault(PackOf(n)) + 1;
            }
        var result = new Dictionary<uint, string>();
        foreach (uint g in groups.Values.Distinct().Order())
        {
            string? fromNamed = null;
            if (seen.TryGetValue(g, out var m))
            {
                int all = m.Values.Sum();
                var best = m.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).First();
                if (best.Value * 10 >= all * 9) fromNamed = best.Key;
            }
            string? fromName = null;
            if (groupNames.TryGetValue(g, out var gn))
            {
                string full = "core." + gn;
                fromName = packs.Where(p => full == p || full.StartsWith(p + ".", StringComparison.Ordinal)).OrderByDescending(p => p.Length).FirstOrDefault();
            }
            if ((fromNamed ?? fromName) is { } pack) result[g] = pack;
        }
        return result;
    }

    private static List<(ulong, uint, string)> PackSearch(IReadOnlyList<string> packs, IReadOnlyList<string> words, IReadOnlyDictionary<ulong, uint> banks, IReadOnlyDictionary<uint, uint> groups,
        IReadOnlyDictionary<uint, string> groupNames, IReadOnlyDictionary<ulong, (uint Container, string Name)> named)
    {
        var gp = GroupPacks(packs, banks, groups, groupNames, named);
        var todo = new SortedDictionary<string, Dictionary<uint, ulong>>(StringComparer.Ordinal);
        foreach (var (off, h) in banks)
        {
            if (named.ContainsKey(off) || !groups.TryGetValue(h, out uint g) || !gp.TryGetValue(g, out var p)) continue;
            if (!todo.TryGetValue(p, out var m)) todo[p] = m = [];
            m[h] = off;
        }
        var sufs = new List<string>();
        for (int n = 0; n <= 99; n++) sufs.Add($"_{n:D2}");
        for (int n = 1; n <= 9; n++) sufs.Add($"_{n}");
        for (char c = 'a'; c <= 'z'; c++) sufs.Add($"_{c}");
        var output = new List<(ulong, uint, string)>();
        foreach (var (p, want) in todo)
        {
            uint h0 = Step(Step(0, p), "/");
            var hits = new ConcurrentBag<(uint Hash, string Word, int Suffix)>();
            Parallel.ForEach(words, w =>
            {
                uint hw = Step(h0, w);
                uint h = Final(hw);
                if (want.ContainsKey(h)) hits.Add((h, w, -1));
                for (int i = 0; i < sufs.Count; i++)
                {
                    h = Final(Step(hw, sufs[i]));
                    if (want.ContainsKey(h)) hits.Add((h, w, i));
                }
            });
            var ordered = hits.OrderBy(x => x.Word, StringComparer.Ordinal).ThenBy(x => x.Suffix).ToList();
            var done = new Dictionary<uint, string>();
            var plain = named.Values.Select(x => x.Name).Where(n => n.StartsWith(p + "/", StringComparison.Ordinal)).Select(n => n[(p.Length + 1)..]).ToHashSet();
            foreach (var (h, w, s) in ordered)
                if (s < 0)
                {
                    done.TryAdd(h, w);
                    plain.Add(w);
                }
            var perStem = ordered.Where(x => x.Suffix >= 0).GroupBy(x => x.Word).ToDictionary(g => g.Key, g => g.Select(x => x.Hash).ToHashSet());
            foreach (var (h, w, s) in ordered)
                if (s >= 0 && (perStem[w].Count >= 2 || plain.Contains(w)))
                    done.TryAdd(h, w + sufs[s]);
            foreach (var (h, n) in done) output.Add((want[h], h, $"{p}/{n}"));
        }
        return output;
    }
}
