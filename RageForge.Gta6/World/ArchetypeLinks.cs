/* RAGEFORGE - Archetype Links */

using System.Numerics;
using System.Text.Json;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public readonly record struct ArchetypeBox(uint Name, Vector3 Min, Vector3 Max, uint Dictionary);

public sealed record ArchetypeLink(uint Archetype, string? Name, string? NameSource, string? Archive, ulong Offset, string Match, int Candidates);

public sealed record ArchetypeLinkStats(int Archetypes, int Unresolved, int CandidateDrawables, int ByBox, int ByBoxAndName, int Ambiguous, int Degenerate, int NamesGuessed, int ByName);

public static class ArchetypeLinks
{
    public const string FileName = "archetype_links.json";
    public const float Tolerance = 0.03f;

    public static string PathIn(string indexDir) => Path.Combine(indexDir, FileName);

    public static List<ArchetypeBox> Boxes(RageResource r)
    {
        var result = new List<ArchetypeBox>();
        if (MapPlacement.ReadFields(r) is not { } fields || !fields.TryGetValue(ArchetypeDefs.Field, out var f) || f.Size == 0 || f.Size % ArchetypeDefs.RecordSize != 0)
            return result;
        for (int b = f.Offset; b + ArchetypeDefs.RecordSize <= f.Offset + f.Size; b += ArchetypeDefs.RecordSize)
            result.Add(new ArchetypeBox(r.U32(b + 0x74), new Vector3(r.F32(b + 0x40), r.F32(b + 0x44), r.F32(b + 0x48)),
                new Vector3(r.F32(b + 0x4c), r.F32(b + 0x50), r.F32(b + 0x54)), r.U32(b + 0x7c)));
        return result;
    }

    public static (Vector3 Min, Vector3 Max)? DrawableBounds(RageResource r, bool fragment)
    {
        if (fragment && r.SysOff(r.U64(0x18)) is { } inner && BoundsAt(r, inner) is { } b) return b;
        return BoundsAt(r, 0);
    }

    private static (Vector3 Min, Vector3 Max)? BoundsAt(RageResource r, int o)
    {
        if (o + 0x4c > r.Sys.Length) return null;
        var min = new Vector3(r.F32(o + 0x30), r.F32(o + 0x34), r.F32(o + 0x38));
        var max = new Vector3(r.F32(o + 0x40), r.F32(o + 0x44), r.F32(o + 0x48));
        static bool Sane(float v) => float.IsFinite(v) && MathF.Abs(v) < 1e5f && (v == 0 || MathF.Abs(v) > 1e-20f);
        if (!Sane(min.X) || !Sane(min.Y) || !Sane(min.Z) || !Sane(max.X) || !Sane(max.Y) || !Sane(max.Z)) return null;
        var size = max - min;
        if (size.X < 0 || size.Y < 0 || size.Z < 0 || MathF.Max(size.X, MathF.Max(size.Y, size.Z)) <= 1e-3f) return null;
        return (min, max);
    }

    public static bool Close(Vector3 aMin, Vector3 aMax, Vector3 bMin, Vector3 bMax, float tolerance = Tolerance)
    {
        var d = Vector3.Max(Vector3.Abs(aMin - bMin), Vector3.Abs(aMax - bMax));
        return d.X < tolerance && d.Y < tolerance && d.Z < tolerance;
    }

    public static IEnumerable<string> Guesses(IEnumerable<string> knownNames)
    {
        var suffixes = new List<string> { string.Empty };
        foreach (char c in "abcdefghijkl")
        {
            suffixes.Add($"_{c}");
            suffixes.Add(c.ToString());
        }
        for (int i = 0; i <= 40; i++)
        {
            suffixes.Add($"_{i:00}");
            suffixes.Add($"_{i}");
            suffixes.Add($"{i:00}");
            suffixes.Add($"{i}");
            foreach (char c in "abcd") suffixes.Add($"_{i:00}{c}");
        }
        suffixes.AddRange(["_hd", "_lod", "_slod", "_dtl", "_shell", "_main", "_base", "_ground", "_grnd", "_terrain", "_detail", "_decal", "_dec", "_struct", "_structure", "_bld", "_building"]);
        var stems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in knownNames)
        {
            string s = name.ToLowerInvariant();
            for (int k = 0; k < 4; k++)
            {
                stems.Add(s);
                int cut = s.LastIndexOf('_');
                if (cut <= 0) break;
                s = s[..cut];
            }
        }
        foreach (var stem in stems)
            foreach (var suffix in suffixes)
                yield return stem + suffix;
    }

    public static (List<ArchetypeLink> Links, ArchetypeLinkStats Stats) Build(IReadOnlyList<IndexEntry> index, string gameRoot, IProgress<(int Done, int Total)>? progress = null)
    {
        var models = ModelLookup.Build(index, applyLinks: false).Models;
        var archetypeNames = index.Where(e => e.Archetypes is not null).SelectMany(e => e.Archetypes!).Select(a => a.Name).ToHashSet();
        var unresolved = archetypeNames.Where(h => !models.ContainsKey(h)).ToHashSet();
        var boxes = new Dictionary<uint, ArchetypeBox>();
        var sources = index.Where(e => e.Archetypes is { } defs && defs.Any(d => unresolved.Contains(d.Name))).ToList();
        foreach (var e in sources)
        {
            try
            {
                foreach (var box in Boxes(e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false)))
                    if (unresolved.Contains(box.Name)) boxes.TryAdd(box.Name, box);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
            }
        }

        var candidates = index.Where(e => e.Kind == ResourceKind.RageObj && e.Tag is "dr" or "ft" && !archetypeNames.Contains(Joaat.Hash(e.Name))).ToList();
        var drawn = new System.Collections.Concurrent.ConcurrentBag<(IndexEntry Entry, Vector3 Min, Vector3 Max)>();
        int done = 0;
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                if (DrawableBounds(e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false), e.Tag == "ft") is { } b) drawn.Add((e, b.Min, b.Max));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            int d = Interlocked.Increment(ref done);
            if (d % 512 == 0 || d == candidates.Count) progress?.Report((d, candidates.Count));
        });
        var draws = drawn.OrderBy(d => d.Entry.Archive, StringComparer.Ordinal).ThenBy(d => d.Entry.Offset).ToList();
        var buckets = new Dictionary<int, List<int>>();
        for (int i = 0; i < draws.Count; i++)
        {
            int key = (int)MathF.Floor(draws[i].Min.X * 4f);
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = [];
            list.Add(i);
        }

        var guessed = new Dictionary<uint, string>();
        foreach (var guess in Guesses(index.Where(e => e.Tag is "dr" or "ft" or "dd").Select(e => e.Name)))
        {
            uint h = Joaat.Hash(guess);
            if (unresolved.Contains(h)) guessed.TryAdd(h, guess);
        }
        var byName = index.Where(e => e.Tag is "dr" or "ft").GroupBy(e => Joaat.Hash(e.Name)).ToDictionary(g => g.Key, g => g.MaxBy(e => e.Size)!);

        var links = new List<ArchetypeLink>();
        int byBox = 0, byBoxAndName = 0, ambiguous = 0, degenerate = 0, byNameOnly = 0;
        foreach (uint h in unresolved.Order())
        {
            guessed.TryGetValue(h, out var name);
            string? nameSource = name is null ? null : "joaat of a known model name stem plus a suffix";
            if (name is not null && byName.TryGetValue(h, out var named))
            {
                links.Add(new ArchetypeLink(h, name, nameSource, named.Archive, named.Offset, "guessed name equals a drawable name", 1));
                byNameOnly++;
                continue;
            }
            if (!boxes.TryGetValue(h, out var box))
            {
                links.Add(new ArchetypeLink(h, name, nameSource, null, 0, "none (no archetype definition read)", 0));
                continue;
            }
            var size = box.Max - box.Min;
            if (size.X * size.Y * size.Z < 0.01f)
            {
                links.Add(new ArchetypeLink(h, name, nameSource, null, 0, "none (degenerate bounding box)", 0));
                degenerate++;
                continue;
            }
            int key = (int)MathF.Floor(box.Min.X * 4f);
            var hits = new List<int>();
            for (int k = key - 1; k <= key + 1; k++)
                if (buckets.TryGetValue(k, out var list))
                    hits.AddRange(list.Where(i => Close(draws[i].Min, draws[i].Max, box.Min, box.Max)));
            if (hits.Count == 1)
            {
                var e = draws[hits[0]].Entry;
                links.Add(new ArchetypeLink(h, name, nameSource, e.Archive, e.Offset, "bounding box (unique)", 1));
                byBox++;
            }
            else if (hits.Count > 1 && name is not null && hits.Where(i => Shares(draws[i].Entry.Name, name)).ToList() is [var only])
            {
                var e = draws[only].Entry;
                links.Add(new ArchetypeLink(h, name, nameSource, e.Archive, e.Offset, "bounding box and name stem", hits.Count));
                byBoxAndName++;
            }
            else
            {
                links.Add(new ArchetypeLink(h, name, nameSource, null, 0, hits.Count > 1 ? "bounding box (ambiguous, not linked)" : "none", hits.Count));
                if (hits.Count > 1) ambiguous++;
            }
        }
        return (links, new ArchetypeLinkStats(archetypeNames.Count, unresolved.Count, draws.Count, byBox, byBoxAndName, ambiguous, degenerate, guessed.Count, byNameOnly));
    }

    private static bool Shares(string drawable, string guess)
    {
        int cut = guess.LastIndexOf('_');
        return cut > 0 && drawable.StartsWith(guess[..cut], StringComparison.OrdinalIgnoreCase);
    }

    public static void Save(string path, IReadOnlyList<ArchetypeLink> links, ArchetypeLinkStats stats)
    {
        using var stream = File.Create(path);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        w.WritePropertyName("stats");
        JsonSerializer.Serialize(w, stats);
        w.WriteStartObject("links");
        foreach (var l in links)
        {
            w.WriteStartObject(l.Archetype.ToString("x8"));
            if (l.Name is not null) w.WriteString("name", l.Name);
            if (l.NameSource is not null) w.WriteString("name_source", l.NameSource);
            if (l.Archive is not null)
            {
                w.WriteString("archive", l.Archive);
                w.WriteString("offset", l.Offset.ToString("x"));
            }
            w.WriteString("match", l.Match);
            w.WriteNumber("candidates", l.Candidates);
            w.WriteEndObject();
        }
        w.WriteEndObject();
        w.WriteEndObject();
    }

    public static Dictionary<uint, (string Archive, ulong Offset)> Load(string path)
    {
        var result = new Dictionary<uint, (string, ulong)>();
        if (!File.Exists(path)) return result;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            if (!doc.RootElement.TryGetProperty("links", out var links)) return result;
            foreach (var p in links.EnumerateObject())
                if (uint.TryParse(p.Name, System.Globalization.NumberStyles.HexNumber, null, out uint h)
                    && p.Value.TryGetProperty("archive", out var a) && a.GetString() is { } archive
                    && p.Value.TryGetProperty("offset", out var o) && ulong.TryParse(o.GetString(), System.Globalization.NumberStyles.HexNumber, null, out ulong offset))
                    result[h] = (archive, offset);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }
        return result;
    }

    public static void Apply(Dictionary<uint, ModelRef> models, IReadOnlyCollection<IndexEntry> all, string path)
    {
        var links = Load(path);
        if (links.Count == 0) return;
        var wanted = links.Values.ToHashSet();
        var entries = all.Where(e => wanted.Contains((e.Archive, e.Offset))).GroupBy(e => (e.Archive, e.Offset)).ToDictionary(g => g.Key, g => g.First());
        foreach (var (hash, at) in links)
            if (entries.TryGetValue(at, out var e)) models.TryAdd(hash, new ModelRef(e, null));
    }
}
