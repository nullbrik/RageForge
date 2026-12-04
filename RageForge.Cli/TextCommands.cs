/* RAGEFORGE - Text And RBF Commands */

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Text;

static class TextCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["rbf", var file] when File.Exists(file) => RbfFile(file, null),
        ["rbf", var file, var output] when File.Exists(file) => RbfFile(file, output),
        ["rbf", var root, var name, ..] => RbfEntry(root, name, args.Length >= 4 ? args[3] : null),
        ["rbf-export", var root, var output] => RbfExport(root, output),
        ["text", var root, ..] => Text(root, args[2..]),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Text and binary XML:");
        Console.WriteLine("  rageforge rbf <file.rbf> [out.xml]                Convert an RBF0 binary XML file to XML");
        Console.WriteLine("  rageforge rbf <gameRoot> <name> [out.xml]         Convert an indexed RBF0 entry to XML");
        Console.WriteLine("  rageforge rbf-export <gameRoot> <outDir>          Convert every indexed RBF0 entry (+ index.jsonl)");
        Console.WriteLine("  rageforge text <gameRoot> [--archive a] [--label l|0xhash].. [--find s] [--plain] [--out dir] [--max n]");
        Console.WriteLine("                                                    Localised text tables: summary, lookup, search or JSON export");
    }

    private static List<IndexEntry>? Index(string root)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var all = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (all.Count > 0) return all;
        Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first.");
        return null;
    }

    private static int RbfFile(string file, string? output) => WriteRbf(File.ReadAllBytes(file), output);

    private static int RbfEntry(string root, string name, string? output)
    {
        if (Index(root) is not { } all) return 1;
        var rbf = all.Where(e => e.Kind == ResourceKind.Rbf).ToList();
        var hit = rbf.FirstOrDefault(e => e.Display.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? rbf.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? rbf.FirstOrDefault(e => $"{e.Archive}@{e.Offset:x}".Equals(name, StringComparison.OrdinalIgnoreCase));
        if (hit is null)
        {
            Console.Error.WriteLine($"'{name}' is not an indexed RBF entry ({rbf.Count:N0} RBF entries; name or archive@hexoffset).");
            return 1;
        }
        return WriteRbf(hit.ReadAll(Path.Combine(root, hit.Archive)), output);
    }

    private static int WriteRbf(byte[] data, string? output)
    {
        try
        {
            var (xml, st) = RbfDocument.Convert(data);
            if (output is null) Console.Write(xml);
            else File.WriteAllText(output, xml, new UTF8Encoding(false));
            Console.Error.WriteLine($"RBF v{st.Version}: root {st.Root}, {st.Names} names, {st.Elements} elements, {st.ValueElements} values, {st.Attributes} attributes, {st.Texts} texts ({st.HexTexts} hex), depth {st.MaxDepth}");
            return 0;
        }
        catch (RbfException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int RbfExport(string root, string output)
    {
        if (Index(root) is not { } all) return 1;
        var rbf = all.Where(e => e.Kind == ResourceKind.Rbf).ToList();
        var rows = new ConcurrentBag<(string Archive, ulong Offset, string Line, string? Error)>();
        int done = 0;
        Parallel.ForEach(rbf, e =>
        {
            var dir = Path.Combine(output, e.Archive.Replace(".rpf", "", StringComparison.OrdinalIgnoreCase));
            string file = $"{e.Offset:x}.xml";
            try
            {
                var (xml, st) = RbfDocument.Convert(e.ReadAll(Path.Combine(root, e.Archive)));
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, file), xml, new UTF8Encoding(false));
                rows.Add((e.Archive, e.Offset, JsonSerializer.Serialize(new { archive = e.Archive, offset = $"{e.Offset:x}", name = e.Display, file, root = st.Root, version = st.Version, elements = st.Elements + st.ValueElements }), null));
            }
            catch (Exception ex) when (ex is RbfException or IOException or InvalidDataException or InvalidOperationException)
            {
                string reason = ex is RbfException r ? r.Reason : ex.GetType().Name;
                rows.Add((e.Archive, e.Offset, JsonSerializer.Serialize(new { archive = e.Archive, offset = $"{e.Offset:x}", name = e.Display, error = ex.Message }), reason));
            }
            int n = Interlocked.Increment(ref done);
            if (n % 256 == 0) Console.Error.Write($"\r{n:N0}/{rbf.Count:N0}");
        });
        Directory.CreateDirectory(output);
        File.WriteAllLines(Path.Combine(output, "index.jsonl"), rows.OrderBy(r => r.Archive, StringComparer.Ordinal).ThenBy(r => r.Offset).Select(r => r.Line));
        Console.Error.WriteLine();
        Console.WriteLine($"{rows.Count(r => r.Error is null):N0} decoded, {rows.Count(r => r.Error is not null):N0} failed -> {output}");
        foreach (var g in rows.Where(r => r.Error is not null).GroupBy(r => r.Error).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Count(),6:N0}  {g.Key}");
        return 0;
    }

    private sealed record Table(IndexEntry Entry, SortedDictionary<uint, string> Strings);

    private static int Text(string root, string[] options)
    {
        if (Index(root) is not { } all) return 1;
        string archive = "data";
        string? find = null, output = null;
        bool plain = false;
        int max = 50;
        var labels = new List<string>();
        for (int i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--archive" when i + 1 < options.Length: archive = options[++i]; break;
                case "--label" when i + 1 < options.Length: labels.Add(options[++i]); break;
                case "--find" when i + 1 < options.Length: find = options[++i]; break;
                case "--out" when i + 1 < options.Length: output = options[++i]; break;
                case "--max" when i + 1 < options.Length && int.TryParse(options[i + 1], out var m): max = m; i++; break;
                case "--plain": plain = true; break;
                default: Console.Error.WriteLine($"Unknown option '{options[i]}'."); return 1;
            }
        }
        var candidates = all.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive.Contains(archive, StringComparison.OrdinalIgnoreCase)).ToList();
        var tables = new ConcurrentBag<Table>();
        int failed = 0;
        Parallel.ForEach(candidates, e =>
        {
            try
            {
                var r = RageResource.FromPages(e.ReadAll(Path.Combine(root, e.Archive)), []);
                if (!TextTable.Is(r)) return;
                if (TextTable.Parse(r) is { } s) tables.Add(new Table(e, s));
                else Interlocked.Increment(ref failed);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
                Interlocked.Increment(ref failed);
            }
        });
        var ordered = tables.OrderBy(t => t.Entry.Archive, StringComparer.Ordinal).ThenBy(t => t.Entry.Offset).ToList();
        string Show(string s) => plain ? TextTable.Plain(s) : s;
        Console.Error.WriteLine($"{ordered.Count:N0} text tables, {ordered.Sum(t => t.Strings.Count):N0} strings in archives matching '{archive}' ({candidates.Count:N0} meta resources scanned, {failed} failed)");

        if (labels.Count > 0)
        {
            foreach (var label in labels)
            {
                uint hash = label.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(label[2..], System.Globalization.NumberStyles.HexNumber, null, out var h) ? h : Joaat.Hash(label);
                Console.WriteLine($"{label} ({hash:x8})");
                foreach (var t in ordered)
                    if (t.Strings.TryGetValue(hash, out var s))
                        Console.WriteLine($"  {t.Entry.Archive}@{t.Entry.Offset:x}  {Show(s)}");
            }
            return 0;
        }
        if (find is not null)
        {
            var hits = ordered.SelectMany(t => t.Strings.Where(kv => kv.Value.Contains(find, StringComparison.OrdinalIgnoreCase)).Select(kv => (t, kv.Key, kv.Value)))
                .GroupBy(x => x.Key).ToList();
            foreach (var g in hits.Take(max))
            {
                var first = g.First();
                Console.WriteLine($"{g.Key:x8}  {Show(first.Value)}   ({g.Count()} table(s), first {first.t.Entry.Archive}@{first.t.Entry.Offset:x})");
            }
            Console.WriteLine(hits.Count > max ? $"{hits.Count:N0} labels match ({max} shown)" : $"{hits.Count:N0} labels match");
            return 0;
        }
        if (output is not null)
        {
            var lines = new List<string>();
            foreach (var t in ordered)
            {
                var dir = Path.Combine(output, t.Entry.Archive.Replace(".rpf", "", StringComparison.OrdinalIgnoreCase));
                Directory.CreateDirectory(dir);
                string file = $"{t.Entry.Offset:x}.json";
                var map = t.Strings.ToDictionary(kv => kv.Key.ToString("x8"), kv => kv.Value);
                File.WriteAllText(Path.Combine(dir, file), JsonSerializer.Serialize(new { archive = t.Entry.Archive, offset = $"{t.Entry.Offset:x}", key = "joaat(lowercase label)", strings = map }, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                string firstText = t.Strings.Values.FirstOrDefault(s => s.Length > 0) is { } f ? TextTable.Plain(f) : "";
                lines.Add(JsonSerializer.Serialize(new { archive = t.Entry.Archive, offset = $"{t.Entry.Offset:x}", file, strings = t.Strings.Count, first = firstText.Length > 80 ? firstText[..80] : firstText }));
            }
            Directory.CreateDirectory(output);
            File.WriteAllLines(Path.Combine(output, "index.jsonl"), lines);
            Console.WriteLine($"{ordered.Count:N0} tables, {ordered.Sum(t => t.Strings.Count):N0} strings -> {output}");
            return 0;
        }
        foreach (var t in ordered.Take(max))
        {
            string first = t.Strings.Values.FirstOrDefault(s => s.Length > 0) is { } f ? TextTable.Plain(f) : "";
            Console.WriteLine($"{t.Entry.Archive}@{t.Entry.Offset,-10:x} {t.Strings.Count,7:N0} strings   {(first.Length > 70 ? first[..70] : first)}");
        }
        return 0;
    }
}
