/* RAGEFORGE - Global Name Dictionary */

using System.Text;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Names;

public enum NameContext
{
    Any,
    Shader,
    Param,
    Field,
    Audio,
    Asset,
}

public readonly record struct NameCandidate(string Name, string Source, bool CaseSensitive);

public sealed class NameDictionary
{
    public const int Version = 1;

    private readonly Dictionary<uint, List<(string Name, string Source)>> _lower = [];
    private readonly Dictionary<uint, List<(string Name, string Source)>> _exact = [];

    public int Count => _lower.Count;
    public int ExactCount => _exact.Count;

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(GameIndexer.DefaultIndexDir)!, "names", "names.tsv");

    private static NameDictionary? _current;
    private static readonly Lock Gate = new();

    public static NameDictionary Current
    {
        get
        {
            if (Volatile.Read(ref _current) is { } current) return current;
            lock (Gate)
            {
                current = _current ?? Load(DefaultPath) ?? new NameDictionary();
                Volatile.Write(ref _current, current);
                return current;
            }
        }
    }

    public static void Reload()
    {
        lock (Gate)
            Volatile.Write(ref _current, null);
    }

    public static uint ExactHash(string s)
    {
        uint h = 0;
        foreach (char c in s)
        {
            h += c;
            h += h << 10;
            h ^= h >> 6;
        }
        h += h << 3;
        h ^= h >> 11;
        h += h << 15;
        return h;
    }

    public void Add(string name, string source)
    {
        Push(_lower, Joaat.Hash(name), name, source);
        if (name.Any(char.IsAsciiLetterUpper))
            Push(_exact, ExactHash(name), name, source);
    }

    private static void Push(Dictionary<uint, List<(string, string)>> map, uint hash, string name, string source)
    {
        if (!map.TryGetValue(hash, out var list)) map[hash] = list = [];
        foreach (var (n, s) in list)
            if (s == source && n.Equals(name, StringComparison.OrdinalIgnoreCase)) return;
        list.Add((name, source));
    }

    private static readonly string[] ParamOrder = ["derived", "shaders", "common", "index", "audio", "mounts"];
    private static readonly string[] AudioOrder = ["audio", "mounts", "common", "shaders", "index", "derived"];
    private static readonly string[] AssetOrder = ["index", "mounts", "common", "derived", "shaders", "audio"];
    private static readonly string[] DefaultOrder = ["common", "shaders", "derived", "index", "audio", "mounts"];

    private static string[] Order(NameContext ctx) => ctx switch
    {
        NameContext.Param => ParamOrder,
        NameContext.Audio => AudioOrder,
        NameContext.Asset => AssetOrder,
        _ => DefaultOrder,
    };

    public string? Lookup(uint hash, NameContext ctx = NameContext.Any)
    {
        if (ctx == NameContext.Field && _exact.TryGetValue(hash, out var exact) && Best(exact, ctx) is { } e) return e;
        return _lower.TryGetValue(hash, out var v) ? Best(v, ctx) : null;
    }

    public string Label(uint hash, NameContext ctx = NameContext.Any) => Lookup(hash, ctx) ?? $"0x{hash:x8}";

    private Dictionary<uint, string>? _audio;

    public string? LookupAudioId(uint id)
    {
        var map = _audio;
        if (map is null)
        {
            map = [];
            foreach (var (h, list) in _lower)
                if (Best(list, NameContext.Audio) is { } n) map.TryAdd(h & 0x1FFF_FFFF, n);
            _audio = map;
        }
        return map.TryGetValue(id & 0x1FFF_FFFF, out var name) ? name : null;
    }

    private static string? Best(List<(string Name, string Source)> v, NameContext ctx)
    {
        foreach (var src in Order(ctx))
            foreach (var (n, s) in v)
                if (s == src) return n;
        return v.Count > 0 ? v[0].Name : null;
    }

    public IEnumerable<NameCandidate> All(uint hash)
    {
        if (_lower.TryGetValue(hash, out var v))
            foreach (var (n, s) in v) yield return new NameCandidate(n, s, false);
        if (_exact.TryGetValue(hash, out var x))
            foreach (var (n, s) in x) yield return new NameCandidate(n, s, true);
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        w.WriteLine($"v{Version}");
        foreach (var (h, list) in _lower.OrderBy(k => k.Key))
            foreach (var (n, s) in list)
                w.WriteLine($"{h:x8}\t{s}\t{n}");
    }

    public static NameDictionary? Load(string path)
    {
        if (!File.Exists(path)) return null;
        var d = new NameDictionary();
        using var r = new StreamReader(path, Encoding.UTF8);
        if (r.ReadLine() != $"v{Version}") return null;
        while (r.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts.Length == 3) d.Add(parts[2], parts[1]);
        }
        return d;
    }

    public static bool IsIdentifier(ReadOnlySpan<byte> s) =>
        s.Length is >= 3 and <= 96 && (char.IsAsciiLetter((char)s[0]) || s[0] == '_') && !s.ContainsAnyExcept(IdentifierBytes);

    private static readonly System.Buffers.SearchValues<byte> IdentifierBytes =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_"u8);

    public static void Identifiers(ReadOnlySpan<byte> b, ISet<string> output)
    {
        int i = 0;
        while (i < b.Length)
        {
            int start = i;
            while (i < b.Length && IdentifierBytes.Contains(b[i])) i++;
            var w = b[start..i];
            if (IsIdentifier(w) && w.ContainsAnyInRange((byte)'A', (byte)'z'))
                output.Add(Encoding.ASCII.GetString(w));
            i++;
        }
    }

    public static void NulStrings(ReadOnlySpan<byte> b, ISet<string> output)
    {
        foreach (var range in b.Split((byte)0))
        {
            var seg = b[range];
            int start = seg.LastIndexOfAnyExcept(IdentifierBytes) + 1;
            var w = seg[start..];
            if (!IsIdentifier(w) || w.Length < 4 || !char.IsAsciiLetter((char)w[0])) continue;
            int letters = 0, digits = 0, upper = 0, lower = 0;
            foreach (byte c in w)
            {
                if (char.IsAsciiLetter((char)c)) letters++;
                if (char.IsAsciiDigit((char)c)) digits++;
                if (char.IsAsciiLetterUpper((char)c)) upper++;
                if (char.IsAsciiLetterLower((char)c)) lower++;
            }
            if (letters < 3) continue;
            bool tidy = w.Length >= 6 || digits == 0 && (upper == 0 || lower == 0 || !w[1..].ContainsAnyInRange((byte)'A', (byte)'Z'));
            if (tidy) output.Add(Encoding.ASCII.GetString(w));
        }
    }

    public static void DelimitedStrings(ReadOnlySpan<byte> b, ISet<string> output)
    {
        int last = -1;
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i] != 0) continue;
            if (last >= 0)
            {
                var w = b[(last + 1)..i];
                if (IsIdentifier(w) && w.Length >= 4 && CountLower(w) >= 3) output.Add(Encoding.ASCII.GetString(w));
            }
            last = i;
        }
    }

    private static int CountLower(ReadOnlySpan<byte> w)
    {
        int n = 0;
        foreach (byte c in w) if (char.IsAsciiLetterLower((char)c)) n++;
        return n;
    }

    private static bool PathChar(byte c) => IdentifierBytes.Contains(c) || c is (byte)'.' or (byte)'/' or (byte)'-' or (byte)'%' or (byte)'@';

    private static bool WordChar(byte c) => IdentifierBytes.Contains(c);

    public static void MountPaths(ReadOnlySpan<byte> b, ISet<string> output)
    {
        for (int i = 0; i + 1 < b.Length; i++)
        {
            int start, body;
            if (b[i] == ':' && b[i + 1] == '/')
            {
                int s = i;
                while (s > 0 && WordChar(b[s - 1])) s--;
                if (i - s is < 2 or > 24 || !char.IsAsciiLetter((char)b[s]) || (i + 2 < b.Length && b[i + 2] == '/')) continue;
                (start, body) = (s, i + 2);
            }
            else if (b[i] == '$' && b[i + 1] == '(')
            {
                int e = i + 2;
                while (e < b.Length && WordChar(b[e])) e++;
                if (e - i - 2 is < 2 or > 24 || e + 1 >= b.Length || b[e] != ')' || b[e + 1] != '/') continue;
                (start, body) = (i, e + 2);
            }
            else continue;
            int end = body;
            while (end < b.Length && PathChar(b[end])) end++;
            while (end > body && b[end - 1] is (byte)'.' or (byte)'/') end--;
            if (end > body) output.Add(Encoding.ASCII.GetString(b[start..end]));
        }
    }

    public static IEnumerable<string> PathNames(string path)
    {
        yield return path;
        string file = path[(path.LastIndexOf('/') + 1)..];
        int dot = file.LastIndexOf('.');
        if (dot > 0)
        {
            yield return path[..(path.Length - file.Length + dot)];
            yield return file;
        }
    }

    public static void DottedLines(ReadOnlySpan<byte> b, ISet<string> output)
    {
        foreach (var range in b.SplitAny("\r\n\0"u8))
        {
            var line = b[range].Trim((byte)' ');
            int parts = 1;
            bool ok = line.Length > 0;
            int partStart = 0;
            for (int i = 0; ok && i <= line.Length; i++)
            {
                if (i < line.Length && line[i] != '.')
                {
                    if (!WordChar(line[i])) ok = false;
                    continue;
                }
                var p = line[partStart..i];
                if (p.Length < 2 || !char.IsAsciiLetter((char)p[0])) ok = false;
                if (i < line.Length) parts++;
                partStart = i + 1;
            }
            if (ok && parts is >= 2 and <= 8) output.Add(Encoding.ASCII.GetString(line));
        }
    }

    public static NameDictionary Build(string gameRoot, IReadOnlyList<IndexEntry> index, Action<string>? progress = null)
    {
        var common = new HashSet<string>(StringComparer.Ordinal);
        var audio = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var shaders = new HashSet<string>(StringComparer.Ordinal);
        var assets = new HashSet<string>(StringComparer.Ordinal);

        foreach (var e in index)
        {
            if (!e.Name.StartsWith("0x", StringComparison.Ordinal) && !e.Name.Contains('_' + e.Offset.ToString("x"), StringComparison.Ordinal))
                assets.Add(e.Name);
        }

        void Harvest(string archive, HashSet<string> target, bool audioRules)
        {
            var path = Path.Combine(gameRoot, archive);
            if (!File.Exists(path)) return;
            var entries = index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind is ResourceKind.Xml or ResourceKind.Text or ResourceKind.Bin).ToList();
            progress?.Invoke($"{archive}: {entries.Count:N0} text and binary entries");
            var local = new System.Collections.Concurrent.ConcurrentBag<(HashSet<string> Words, HashSet<string> Paths)>();
            Parallel.ForEach(entries, () => (Words: new HashSet<string>(StringComparer.Ordinal), Paths: new HashSet<string>(StringComparer.Ordinal)), (e, _, acc) =>
            {
                byte[] b;
                try { b = e.ReadAll(path); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return acc; }
                if (audioRules && e.Kind == ResourceKind.Bin) NulStrings(b, acc.Words);
                else Identifiers(b, acc.Words);
                if (audioRules) DottedLines(b, acc.Words);
                MountPaths(b, acc.Paths);
                return acc;
            }, acc => local.Add(acc));
            foreach (var (w, p) in local)
            {
                target.UnionWith(w);
                paths.UnionWith(p);
            }
        }

        Harvest("common.rpf", common, false);
        Harvest("audio.rpf", audio, true);
        var shaderFile = Path.Combine(gameRoot, "shaders.rpf");
        if (File.Exists(shaderFile))
        {
            progress?.Invoke("shaders.rpf: NUL-delimited identifiers");
            using var f = RageResource.OpenShared(shaderFile);
            var buf = new byte[(4 << 20) + 128];
            int carry = 0;
            while (true)
            {
                int n = f.Read(buf, carry, 4 << 20);
                int len = carry + n;
                DelimitedStrings(buf.AsSpan(0, len), shaders);
                if (n == 0) break;
                int keep = Math.Min(len, 97);
                Buffer.BlockCopy(buf, len - keep, buf, 0, keep);
                carry = keep;
            }
        }

        var d = new NameDictionary();
        void AddAll(IEnumerable<string> names, string source)
        {
            foreach (var n in names.OrderBy(n => n.Any(char.IsAsciiLetterUpper)).ThenBy(n => n, StringComparer.Ordinal))
                d.Add(n, source);
        }
        AddAll(common, "common");
        AddAll(shaders, "shaders");
        AddAll(audio, "audio");
        AddAll(paths.SelectMany(PathNames).Distinct(), "mounts");
        AddAll(assets, "index");
        AddAll(Derived(assets), "derived");
        return d;
    }

    public static IEnumerable<string> Derived(IEnumerable<string> assetNames)
    {
        foreach (var n in assetNames)
        {
            int dot = n.LastIndexOf('.');
            if (dot > 0) yield return n[..dot];
            int slash = n.LastIndexOf('/');
            if (slash >= 0 && slash + 1 < n.Length) yield return n[(slash + 1)..];
        }
    }
}
