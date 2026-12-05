/* RAGEFORGE - Audio Commands */

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using RageForge.Core.Audio;
using RageForge.Core.Hashing;
using RageForge.Gta6.Audio;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;
using RageForge.Gta6.Text;
using RageForge.Gta6.World;

static class AudioCommands
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals, WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    private static readonly JsonSerializerOptions Line = new() { IncludeFields = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static int? Run(string[] args) => args switch
    {
        ["audio", var root, var filter] => List(root, filter, 20),
        ["audio", var root, var filter, var count] when int.TryParse(count, out var n) => List(root, filter, n),
        ["audio-export", var root, var filter, var output, ..] => Export(root, filter, output, args[4..]),
        ["audio-meta", var root, ..] => Meta(root, args[2..]),
        ["audio-names", var root, ..] => Names(root, args[2..]),
        ["audio-systems", var root, var output, ..] => Systems(root, output, args[3..]),
        ["speech-meta", var root, var output, ..] => Speech(root, output, args[3..]),
        ["radio", var root, var output, ..] => Radio(root, output, args[3..]),
        ["vehicle-audio", var root, var output, ..] => Vehicles(root, output, args[3..]),
        ["dispatch", var root, var output, ..] => Dispatch(root, output, args[3..]),
        ["dialogue-links", var root, var output, ..] => DialogueLinks(root, output, args[3..]),
        ["scene-dialogue", var root, var input, var output, ..] => SceneDialogue(root, input, output, args[4..]),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Audio:");
        Console.WriteLine("  rageforge audio <gameRoot> <filter> [n]           Audio banks: streams, ids, names, codecs, rates, durations");
        Console.WriteLine("  rageforge audio-export <gameRoot> <filter> <outDir> [--ogg|--wav|--raw] [--max n]");
        Console.WriteLine("                                                    Export streams: Ogg Opus remux, WAV (decoded), XMA2 remux (.xma) or raw bank");
        Console.WriteLine("  rageforge audio-meta <gameRoot> [--archive a] [--out dir] [--rebuild]");
        Console.WriteLine("                                                    Decode audio metadata (sounds, game objects, speech, music...), link sounds to banks");
        Console.WriteLine("  rageforge audio-names <gameRoot> [--archive a]    Search bank and stream names (run audio-meta first)");
        Console.WriteLine("  rageforge audio-systems <gameRoot> <out.json> [--archive a]  Curves, categories, synths, mixer, config");
        Console.WriteLine("  rageforge speech-meta <gameRoot> <outDir> [--archive a]       Speech voices, contexts, variations, wave slots");
        Console.WriteLine("  rageforge radio <gameRoot> <out.json>             Radio stations, track lists, tracks, streams");
        Console.WriteLine("  rageforge vehicle-audio <gameRoot> <out.json> [model...]      Horn and siren sounds per vehicle");
        Console.WriteLine("  rageforge dispatch <gameRoot> <out.json> [--archive a]        Dispatch speech grammars");
        Console.WriteLine("  rageforge dialogue-links <gameRoot> <out.json> [--archive a]  Subtitle -> speaker -> audio stream links");
        Console.WriteLine("  rageforge scene-dialogue <gameRoot> <turns.json> <out.json> [--archive a]  Join scene turns with subtitles and streams");
    }

    private static List<IndexEntry>? LoadIndex(string root)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0) { Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first."); return null; }
        return index;
    }

    private static Dictionary<string, string>? Options(string[] options, params string[] flags)
    {
        var result = new Dictionary<string, string>();
        for (int i = 0; i < options.Length; i++)
        {
            if (!options[i].StartsWith("--", StringComparison.Ordinal)) { result[$"#{result.Count(k => k.Key.StartsWith('#'))}"] = options[i]; continue; }
            if (flags.Contains(options[i])) { result[options[i]] = "1"; continue; }
            if (i + 1 >= options.Length) { Console.Error.WriteLine($"Option '{options[i]}' needs a value."); return null; }
            result[options[i]] = result.TryGetValue(options[i], out var prev) ? prev + "\n" + options[i + 1] : options[i + 1];
            i++;
        }
        return result;
    }

    private static List<string> Archives(List<IndexEntry> index, Dictionary<string, string> o, string? fallback = null)
    {
        if (o.TryGetValue("--archive", out var a)) return [.. a.Split('\n')];
        if (fallback is not null) return [fallback];
        return [.. AudioWorkspace.AudioArchives(index)];
    }

    private static string StreamName(Dictionary<uint, string> names, uint id) =>
        names.GetValueOrDefault(id) ?? NameDictionary.Current.LookupAudioId(id) ?? $"{id:x8}";

    private static List<IndexEntry>? Banks(List<IndexEntry> index, string filter, int max)
    {
        string dir = GameIndexer.DefaultIndexDir;
        bool Match(IndexEntry e) => filter == "*" || e.Display.Contains(filter, StringComparison.OrdinalIgnoreCase) || e.Offset.ToString("x").Equals(filter, StringComparison.OrdinalIgnoreCase);
        var all = new List<IndexEntry>();
        var aliases = new HashSet<(string, ulong)>();
        foreach (var group in index.Where(e => e.Kind == ResourceKind.Audio).GroupBy(e => e.Archive, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Any(e => e.Toc is not null) || AudioBankIndex.Load(dir, group.Key) is not { } scanned) { all.AddRange(group); continue; }
            foreach (var e in group)
                if (Match(e)) aliases.Add((group.Key, e.Offset));
            var names = AudioWorkspace.LoadBankNames(dir, group.Key);
            foreach (var b in scanned.Banks)
                all.Add(new IndexEntry
                {
                    Archive = group.Key, Offset = b.Offset, Size = b.Size, Kind = ResourceKind.Audio, Sub = $"{b.Ids.Length}st",
                    Name = names.TryGetValue(b.Offset, out var n) ? n.Name : $"sound_{b.Offset:x}", Category = AssetCategory.Audio, Streams = [],
                });
        }
        return [.. all.Where(e => Match(e) || aliases.Contains((e.Archive, e.Offset))).Take(max)];
    }

    private static (Dictionary<uint, string> Streams, Dictionary<ulong, (uint, string)> Banks) NamesOf(string archive)
    {
        string dir = GameIndexer.DefaultIndexDir;
        return (AudioWorkspace.AllStreamNames(dir, archive, AudioBankIndex.Load(dir, archive)), AudioWorkspace.LoadBankNames(dir, archive));
    }

    private static int List(string root, string filter, int max)
    {
        if (LoadIndex(root) is not { } index) return 1;
        var cache = new Dictionary<string, (Dictionary<uint, string>, Dictionary<ulong, (uint, string)>)>();
        foreach (var e in Banks(index, filter, max)!)
        {
            if (!cache.TryGetValue(e.Archive, out var names)) cache[e.Archive] = names = NamesOf(e.Archive);
            var data = e.ReadAll(Path.Combine(root, e.Archive));
            var streams = AwcStreams.Describe(data);
            var embedded = AwcFile.Parse(data, data.Length) is { } awc ? AwcNames.Embedded(data, awc) : [];
            string bankName = names.Item2.TryGetValue(e.Offset, out var bn) ? $"  [{bn.Item2}]" : "";
            Console.WriteLine($"{e.Display}  {e.Archive}@{e.Offset:x}  {streams.Count} streams{bankName}");
            foreach (var s in streams)
            {
                double seconds = s.Rate > 0 && s.Samples > 0 ? s.Samples / (double)s.Rate / (s.Codec == AwcCodec.Opus ? s.Channels : 1) : 0;
                string name = embedded.GetValueOrDefault(s.Id) ?? StreamName(names.Item1, s.Id);
                Console.WriteLine($"  {s.Index,3} {name,-40} {s.Layout,-8} {s.Channels} ch {s.Rate,6} Hz {seconds,8:F2} s");
            }
        }
        return 0;
    }

    private static int Export(string root, string filter, string output, string[] options)
    {
        string mode = "ogg";
        int max = 50;
        for (int i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--ogg": mode = "ogg"; break;
                case "--wav": mode = "wav"; break;
                case "--raw": mode = "raw"; break;
                case "--max" when i + 1 < options.Length && int.TryParse(options[i + 1], out var m): max = m; i++; break;
                default: Console.Error.WriteLine($"Unknown option '{options[i]}'."); return 1;
            }
        }
        if (LoadIndex(root) is not { } all) return 1;
        var banks = Banks(all, filter, max)!;
        Directory.CreateDirectory(output);
        var index = new List<string>();
        var cache = new Dictionary<string, (Dictionary<uint, string>, Dictionary<ulong, (uint, string)>)>();
        int files = 0;
        foreach (var e in banks)
        {
            if (!cache.TryGetValue(e.Archive, out var names)) cache[e.Archive] = names = NamesOf(e.Archive);
            var data = e.ReadAll(Path.Combine(root, e.Archive));
            string bank = RageForge.Gta5.Writers.GltfWriter.SafeName(names.Item2.TryGetValue(e.Offset, out var bn) ? bn.Item2.Replace('/', '_') : e.Display);
            if (mode == "raw")
            {
                File.WriteAllBytes(Path.Combine(output, bank + ".awc"), data);
                files++;
                continue;
            }
            var streams = AwcStreams.Describe(data);
            var embedded = AwcFile.Parse(data, data.Length) is { } awc ? AwcNames.Embedded(data, awc) : [];
            var decoded = mode == "wav" ? AwcDecoder.Decode(data) : [];
            int decodedIndex = 0;
            foreach (var s in streams)
            {
                if (s.Data is null) continue;
                string streamName = embedded.GetValueOrDefault(s.Id) ?? StreamName(names.Item1, s.Id);
                string name = RageForge.Gta5.Writers.GltfWriter.SafeName($"{bank}_{s.Index:D3}_{streamName}");
                string? file = null;
                if (s.Codec == AwcCodec.Xma2 && !s.Music && s.Data is { } xd)
                {
                    if (Xma2Riff.Write(data.AsSpan(xd.Offset, xd.Size), s.Channels, s.Rate, s.Samples) is { } riff)
                    {
                        file = name + ".xma";
                        File.WriteAllBytes(Path.Combine(output, file), riff);
                    }
                }
                else if (mode == "ogg" && s.Codec == AwcCodec.Opus && !s.Music)
                {
                    var packets = AwcStreams.OpusPackets(data, s);
                    if (packets.Count == 0) continue;
                    long total = packets.Sum(p => (long)OggOpusWriter.PacketSamples(p.Span));
                    long declared = s.Samples / (uint)s.Channels;
                    int preSkip = declared > 0 && total - declared is >= 0 and < 5760 ? (int)(total - declared) : OggOpusWriter.DefaultPreSkip;
                    file = name + ".opus";
                    File.WriteAllBytes(Path.Combine(output, file), OggOpusWriter.Write(packets, s.Channels, preSkip: preSkip));
                }
                else if (mode == "ogg" && s.Codec is AwcCodec.Pcm16 or AwcCodec.Float32 && AwcStreams.DecodePcm(data, s) is { } pcm)
                {
                    file = name + ".wav";
                    File.WriteAllBytes(Path.Combine(output, file), RageForge.Gta5.Writers.WavWriter.Write(pcm));
                }
                else if (mode == "wav")
                {
                    if (s.Music)
                    {
                        while (decodedIndex < decoded.Count)
                        {
                            string stem = $"{name}_stem{decodedIndex}.wav";
                            File.WriteAllBytes(Path.Combine(output, stem), RageForge.Gta5.Writers.WavWriter.Write(decoded[decodedIndex++]));
                            files++;
                        }
                        continue;
                    }
                    if (s.Codec is AwcCodec.Opus or AwcCodec.Pcm16 or AwcCodec.Float32 && decodedIndex < decoded.Count)
                    {
                        file = name + ".wav";
                        File.WriteAllBytes(Path.Combine(output, file), RageForge.Gta5.Writers.WavWriter.Write(decoded[decodedIndex++]));
                    }
                }
                if (file is null) continue;
                files++;
                index.Add(JsonSerializer.Serialize(new { bank = e.Display, bank_name = bn.Item2, archive = e.Archive, offset = $"{e.Offset:x}", stream = s.Index, id = $"{s.Id:x8}", name = streamName, codec = s.Layout, channels = s.Channels, rate = s.Rate, samples = s.Samples, file }, Line));
            }
        }
        if (index.Count > 0) File.WriteAllLines(Path.Combine(output, "index.jsonl"), index);
        Console.WriteLine($"{banks.Count} banks, {files} files -> {output}");
        return 0;
    }

    private sealed record MetaEntry(IndexEntry Entry, AudioMetaFile File, IndexEntry? Stitched);

    private static List<MetaEntry> MetaFiles(string root, List<IndexEntry> index, string archive, Func<uint, bool>? schema = null, ISet<uint>? streams = null)
    {
        var same = index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Offset).ToList();
        var candidates = same.Where(e => AudioWorkspace.IsMetaCandidate(e) && (schema is null || schema(uint.Parse(e.Sub, System.Globalization.NumberStyles.HexNumber)))).ToList();
        var result = new ConcurrentBag<MetaEntry>();
        Parallel.ForEach(candidates, e =>
        {
            if (AudioWorkspace.ReadMeta(root, e, same, out var stitched) is not { } bytes) return;
            if (AudioMetaFile.Parse(bytes, streams) is { } m) result.Add(new MetaEntry(e, m, stitched));
        });
        return [.. result.OrderBy(x => x.Entry.Offset)];
    }

    private static int Meta(string root, string[] args)
    {
        if (Options(args, "--rebuild") is not { } o || LoadIndex(root) is not { } index) return 1;
        string dir = GameIndexer.DefaultIndexDir;
        foreach (var archive in Archives(index, o))
        {
            var bankIndex = o.ContainsKey("--rebuild") ? AudioBankIndex.Build(root, index, archive, Console.WriteLine) : AudioBankIndex.LoadOrBuild(root, dir, index, archive, Console.WriteLine);
            if (o.ContainsKey("--rebuild")) bankIndex.Save(dir);
            var idSets = bankIndex.IdSets().ToList();
            var known = idSets.SelectMany(b => b.Ids).ToHashSet();
            var files = MetaFiles(root, index, archive, null, known.Count > 0 ? known : null);
            var containers = new SortedDictionary<ulong, Dictionary<uint, int>>();
            var voices = new Dictionary<uint, SortedDictionary<uint, (uint, ushort)>>();
            var objects = new HashSet<uint>();
            var list = new List<BankListEntry>();
            var lines = new List<string>();
            string? outDir = o.TryGetValue("--out", out var od) ? Path.Combine(od, AudioBankIndex.Stem(archive)) : null;
            if (outDir is not null) Directory.CreateDirectory(outDir);
            var schemas = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int linkedWaves = 0, waves = 0;
            foreach (var (e, m, stitched) in files)
            {
                (int, int)? linked = null;
                if (m.Schema == AudioSchema.Sounds && idSets.Count > 0)
                {
                    linked = m.Link(idSets);
                    AudioBankList.AddContainers(m, containers);
                    linkedWaves += linked.Value.Item1;
                    waves += linked.Value.Item2;
                }
                if (AudioBankList.Read(m) is { } l) list.AddRange(l);
                if (SpeechMeta.Decode(m) is { } sp) foreach (var (k, v) in SpeechMeta.Voices(sp)) voices[k] = v;
                foreach (var x in m.Objects) objects.Add(x.Hash);
                string name = AudioSchema.Name(m.Schema);
                schemas[name] = schemas.GetValueOrDefault(name) + 1;
                string file = $"{e.Offset:x}.json";
                var row = new JsonObject
                {
                    ["entry"] = $"{e.Archive}@{e.Offset:x}",
                    ["file"] = file,
                    ["schema"] = m.Schema,
                    ["kind"] = name,
                    ["objects"] = m.Objects.Count,
                    ["table_counts"] = new JsonArray(m.TableCounts[0], m.TableCounts[1]),
                    ["classes"] = JsonSerializer.SerializeToNode(m.Classes().ToDictionary(x => x.Key.ToString(), x => x.Value)),
                };
                if (linked is { } lk) row["waves_linked"] = new JsonObject { ["in_bank"] = lk.Item1, ["waves"] = lk.Item2 };
                if (stitched is not null) row["stitched_with"] = $"{stitched.Offset:x}";
                lines.Add(row.ToJsonString());
                if (outDir is not null) File.WriteAllText(Path.Combine(outDir, file), MetaJsonOf(m).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            int fromList = 0;
            if (list.Count > 0)
            {
                var anchors = AudioBankList.Pick(containers);
                foreach (var (off, e) in AudioBankList.Align(list, bankIndex.Banks.Select(b => (b.Offset, b.Size)), anchors))
                    if (!containers.ContainsKey(off)) { containers[off] = new Dictionary<uint, int> { [e.Container] = 0 }; fromList++; }
            }
            AudioWorkspace.SaveContainers(dir, archive, containers);
            AudioWorkspace.SaveGroups(dir, archive, list.GroupBy(x => x.Container).ToDictionary(g => g.Key, g => g.First().Group));
            AudioWorkspace.SaveVoices(dir, archive, voices);
            AudioWorkspace.SaveObjects(dir, archive, objects);
            if (outDir is not null) File.WriteAllLines(Path.Combine(outDir, "index.jsonl"), lines);
            Console.WriteLine($"{archive}: {bankIndex.Banks.Count:N0} banks ({bankIndex.Banks.Sum(b => b.Ids.Length):N0} streams, {bankIndex.Banks.Sum(b => b.Names.Count):N0} stored names), {files.Count:N0} metadata files {string.Join(", ", schemas.Select(x => $"{x.Key} {x.Value}"))}");
            Console.WriteLine($"  waves linked {linkedWaves:N0}/{waves:N0}, banks with container {containers.Count:N0} ({fromList:N0} from the bank list of {list.Count:N0} entries), voices {voices.Count:N0}, object hashes {objects.Count:N0}");
        }
        return 0;
    }

    private static JsonObject MetaJsonOf(AudioMetaFile m)
    {
        var objs = new JsonArray();
        foreach (var x in m.Objects)
        {
            var j = new JsonObject { ["hash"] = AudioWorkspace.Hex(x.Hash), ["offset"] = x.Offset, ["size"] = x.Size, ["class"] = x.Class };
            if (x.Wave is { } w) j["wave"] = new JsonObject { ["container"] = AudioWorkspace.Hex(w.Container), ["stream"] = AudioWorkspace.Hex(w.Stream), ["bank"] = w.Bank?.ToString("x") };
            if (x.Children.Count > 0) j["children"] = new JsonArray([.. x.Children.Select(c => (JsonNode)AudioWorkspace.Hex(c))]);
            if (x.Refs.Count > 0) j["refs"] = new JsonArray([.. x.Refs.Select(c => (JsonNode)AudioWorkspace.Hex(c))]);
            if (x.Streams.Count > 0) j["streams"] = new JsonArray([.. x.Streams.Select(s => (JsonNode)new JsonArray(s.Bank.ToString("x"), AudioWorkspace.Hex(s.Stream)))]);
            if (x.Header is { } h) j["header"] = JsonSerializer.SerializeToNode(h);
            if (x.BodyAt >= 0) j["body"] = Convert.ToHexStringLower(m.Body(x)[x.BodyAt..]);
            if (x.Fields is { } f) j["fields"] = JsonSerializer.SerializeToNode(f);
            objs.Add(j);
        }
        return new JsonObject { ["schema"] = m.Schema, ["data_length"] = m.DataLength, ["table_counts"] = new JsonArray(m.TableCounts[0], m.TableCounts[1]), ["objects"] = objs };
    }

    private static HashSet<string> TextWords(string root, List<IndexEntry> index)
    {
        var cache = Path.Combine(AudioBankIndex.Folder(GameIndexer.DefaultIndexDir), "text_words.txt");
        if (File.Exists(cache)) return [.. File.ReadAllLines(cache)];
        var tables = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive.Equals("data.rpf", StringComparison.OrdinalIgnoreCase) && e.Size <= 64 << 20).ToList();
        var words = new ConcurrentDictionary<string, byte>();
        Parallel.ForEach(tables, e =>
        {
            try
            {
                var r = RageResource.FromPages(e.ReadAll(Path.Combine(root, e.Archive)), []);
                if (!TextTable.Is(r) || TextTable.Parse(r) is not { } t) return;
                var set = new HashSet<string>();
                foreach (var s in t.Values) if (s.Length <= 80) AudioNames.TextWords(TextTable.Plain(s), set);
                foreach (var w in set) words.TryAdd(w, 0);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { }
        });
        var sorted = words.Keys.Order(StringComparer.Ordinal).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        File.WriteAllLines(cache, sorted);
        Console.WriteLine($"text words: {sorted.Count:N0} from {tables.Count:N0} text tables");
        return [.. sorted];
    }

    private static int Names(string root, string[] args)
    {
        if (Options(args) is not { } o || LoadIndex(root) is not { } index) return 1;
        string dir = GameIndexer.DefaultIndexDir;
        var extra = TextWords(root, index);
        var (packs, words) = AudioNames.Vocabulary(NameDictionary.DefaultPath, extra);
        Console.WriteLine($"vocabulary: {packs.Count:N0} audio packs, {words.Count:N0} words");
        var allGroups = new Dictionary<uint, uint>();
        foreach (var archive in Archives(index, o))
        {
            if (AudioBankIndex.Load(dir, archive) is not { } banks || AudioWorkspace.LoadObjects(dir, archive) is not { } objects)
            {
                Console.Error.WriteLine($"{archive}: run 'rageforge audio-meta {root} --archive {archive}' first.");
                continue;
            }
            var containers = AudioBankList.Pick(AudioWorkspace.LoadContainers(dir, archive));
            var groups = AudioWorkspace.LoadGroups(dir, archive);
            foreach (var (c, g) in groups) allGroups.TryAdd(c, g);
            var rest = banks.Banks.ToDictionary(b => b.Offset, b => b.Ids.Where(i => !b.Names.ContainsKey(i)).ToList());
            var searched = AudioNames.FindStreamNames(words, rest, objects);
            int searchedCount = searched.Values.Sum(m => m.Count);
            foreach (var b in banks.Banks.Where(b => b.Names.Count > 0))
            {
                if (!searched.TryGetValue(b.Offset, out var m)) searched[b.Offset] = m = [];
                foreach (var (id, n) in b.Names) m[id] = n;
            }
            AudioWorkspace.SaveStreamNames(dir, archive, searched);
            var groupNames = AudioNames.FindGroupNames(packs, words, groups.Values.ToHashSet());
            var bankNames = AudioNames.FindBankNames(packs, words, containers, searched, groups, groupNames);
            AudioWorkspace.SaveBankNames(dir, archive, bankNames.Select(x => (x.Key, x.Value.Container, x.Value.Name)));
            Console.WriteLine($"{archive}: {banks.Banks.Count:N0} banks, {containers.Count:N0} with a container, {bankNames.Count:N0} named; stream names stored {banks.Banks.Sum(b => b.Names.Count):N0}, searched {searchedCount:N0} in {searched.Count:N0} banks; groups {groups.Values.Distinct().Count():N0}, named {groupNames.Count:N0}");
        }
        AudioWorkspace.SaveGroupNames(dir, AudioNames.FindGroupNames(packs, words, allGroups.Values.ToHashSet()));
        return 0;
    }

    private static void WriteJson(string path, object value)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } d) Directory.CreateDirectory(d);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json));
    }

    private static int Systems(string root, string output, string[] args)
    {
        if (Options(args) is not { } o || LoadIndex(root) is not { } index) return 1;
        var dump = new AudioSystemsDump();
        uint[] wanted = [AudioSchema.Curves, AudioSchema.Categories, AudioSchema.ModularSynth, AudioSchema.Mixer, AudioSchema.Config];
        foreach (var archive in Archives(index, o))
            foreach (var (_, m, _) in MetaFiles(root, index, archive, s => wanted.Contains(s)))
                dump.Add(m);
        WriteJson(output, dump);
        foreach (var (k, v) in dump.Summary) Console.WriteLine($"  {k,-32} {v:N0}");
        Console.WriteLine($"-> {output}");
        return 0;
    }

    private static int Speech(string root, string output, string[] args)
    {
        if (Options(args) is not { } o || LoadIndex(root) is not { } index) return 1;
        Directory.CreateDirectory(output);
        var reports = new List<object>();
        var voices = new List<object>();
        var exchanges = new List<object>();
        var variations = new List<object>();
        var lists = new List<object>();
        var refs = new List<object>();
        foreach (var archive in Archives(index, o))
        {
            foreach (var (e, m, _) in MetaFiles(root, index, archive, s => s == AudioSchema.Speech))
            {
                if (SpeechMeta.Decode(m) is not { } f) continue;
                string at = $"{e.Archive}@{e.Offset:x}";
                reports.Add(new
                {
                    entry = at, objects = f.Total, bank_refs = f.BankRefs.Count, voices = f.Voices.Count, extended_voices = f.Voices.Count(v => v.Extra.Count > 0),
                    voice_contexts = f.Voices.Sum(v => v.Contexts.Count), voice_takes = f.Voices.Sum(v => v.TotalTakes), context_voice_lists = f.ContextLists.Count,
                    variation_sets = f.Variations.Count, exchange_rules = f.Exchanges.Count, ref_lists = f.RefLists.Count, offset_tables = f.OffsetTables, other = f.Other,
                });
                foreach (var v in f.Voices)
                    voices.Add(new { entry = at, voice = AudioWorkspace.Hex(v.Voice), name = NameDictionary.Current.Lookup(v.Voice), takes = v.TotalTakes, contexts = v.Contexts.Select(c => new { context = AudioWorkspace.Hex(c.Context), bank_ref = c.BankRef, container = AudioWorkspace.Hex(c.Container), c.Takes }), extra = v.Extra.Select(x => new { context = AudioWorkspace.Hex(x.Context), x.Count }) });
                foreach (var x in f.Exchanges)
                    exchanges.Add(new { entry = at, key = AudioWorkspace.Hex(x.Key), voice = AudioWorkspace.Hex(x.SourceVoice), context = AudioWorkspace.Hex(x.SourceContext), targets = x.Targets.Select(Target) });
                foreach (var x in f.Variations)
                    variations.Add(new { entry = at, key = AudioWorkspace.Hex(x.Key), entries = x.Entries.Select(Target) });
                foreach (var x in f.ContextLists)
                    lists.Add(new { entry = at, key = AudioWorkspace.Hex(x.Key), voices = x.Voices });
                foreach (var x in f.RefLists)
                    refs.Add(new { entry = at, key = AudioWorkspace.Hex(x.Key), voice = AudioWorkspace.Hex(x.Voice), context = AudioWorkspace.Hex(x.Context), refs = x.Refs });
            }
            var same = index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind is ResourceKind.Text or ResourceKind.Bin && e.Size <= 256 * 1024).ToList();
            foreach (var e in same)
            {
                byte[] b;
                try { b = e.ReadAll(Path.Combine(root, e.Archive)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
                if (!SpeechMeta.IsWaveSlots(b)) continue;
                var slots = SpeechMeta.WaveSlots(b);
                WriteJson(Path.Combine(output, $"wave_slots_{AudioBankIndex.Stem(archive)}_{e.Offset:x}.json"), new
                {
                    entry = $"{e.Archive}@{e.Offset:x}", count = slots.Count,
                    prefixes = slots.GroupBy(s => string.Join('_', s.Split('_').Take(2))).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
                    slots,
                });
                Console.WriteLine($"  wave slots {e.Archive}@{e.Offset:x}: {slots.Count:N0}");
            }
        }
        WriteJson(Path.Combine(output, "speech_files.json"), reports);
        WriteJson(Path.Combine(output, "voices.json"), voices);
        WriteJson(Path.Combine(output, "exchanges.json"), exchanges);
        WriteJson(Path.Combine(output, "variations.json"), variations);
        WriteJson(Path.Combine(output, "context_voice_lists.json"), lists);
        WriteJson(Path.Combine(output, "ref_lists.json"), refs);
        Console.WriteLine($"{reports.Count} speech files: {voices.Count:N0} voices, {exchanges.Count:N0} exchange rules, {variations.Count:N0} variation sets, {lists.Count:N0} context lists, {refs.Count:N0} ref lists -> {output}");
        return 0;
    }

    private static object Target(SpeechTarget t) => new { voice = AudioWorkspace.Hex(t.Voice), context = AudioWorkspace.Hex(t.Context), variation = t.Variation };

    private static Dictionary<uint, string> LocalizedStrings(string root, List<IndexEntry> index, IEnumerable<uint> want, long minSize, bool everyArchive = false)
    {
        var set = want.ToHashSet();
        var hits = new ConcurrentBag<(string Archive, ulong Offset, uint Key, string Text)>();
        var tables = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && ((everyArchive && e.Archive.StartsWith("pack", StringComparison.OrdinalIgnoreCase)) || e.Archive.Equals("data.rpf", StringComparison.OrdinalIgnoreCase)) && (long)e.Size >= minSize && e.Size <= 64 << 20).ToList();
        Parallel.ForEach(tables, e =>
        {
            try
            {
                var r = RageResource.FromPages(e.ReadAll(Path.Combine(root, e.Archive)), []);
                if (!TextTable.Is(r) || TextTable.Parse(r) is not { } t) return;
                foreach (uint h in set) if (t.TryGetValue(h, out var s)) hits.Add((e.Archive, e.Offset, h, s));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { }
        });
        var result = new Dictionary<uint, string>();
        foreach (var (_, _, k, s) in hits.OrderBy(x => x.Archive, StringComparer.Ordinal).ThenBy(x => x.Offset))
            if (TextTable.Plain(s).Trim() is { Length: > 0 } p) result.TryAdd(k, p);
        return result;
    }

    private static int Radio(string root, string output, string[] args)
    {
        if (Options(args) is not { } o || LoadIndex(root) is not { } index) return 1;
        string archive = Archives(index, o, "audio.rpf")[0];
        string dir = GameIndexer.DefaultIndexDir;
        var bankIndex = AudioBankIndex.LoadOrBuild(root, dir, index, archive, Console.WriteLine);
        var idSets = bankIndex.IdSets().ToList();
        var known = idSets.SelectMany(b => b.Ids).ToHashSet();
        var files = MetaFiles(root, index, archive, s => s is AudioSchema.Music or AudioSchema.Sounds, known);
        var music = files.Where(f => f.File.Schema == AudioSchema.Music).MaxBy(f => f.File.Bytes.Length);
        var sounds = files.Where(f => f.File.Schema == AudioSchema.Sounds).MaxBy(f => f.File.Bytes.Length);
        if (music is null) { Console.Error.WriteLine($"No music metadata in {archive}."); return 1; }
        sounds?.File.Link(idSets);
        var packNames = new Dictionary<uint, string>();
        foreach (var e in index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Text && e.Size <= 256 * 1024))
        {
            try
            {
                var text = System.Text.Encoding.UTF8.GetString(e.ReadAll(Path.Combine(root, e.Archive)));
                if (text.Contains("RadioStation.", StringComparison.Ordinal))
                    foreach (var (k, v) in RadioCatalog.PackStationNames(text)) packNames.TryAdd(k, v);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { }
        }
        var display = LocalizedStrings(root, index, RadioCatalog.StationHashes(music.File), 512 * 1024);
        if (RadioCatalog.Build(music.File, sounds?.File, packNames, display) is not { } catalog) { Console.Error.WriteLine("Music metadata has no reference tables."); return 1; }
        WriteJson(output, new { archive, music = $"{music.Entry.Offset:x}", sounds = sounds is null ? null : $"{sounds.Entry.Offset:x}", summary = catalog.Summary, stations = catalog.Stations, orphan_tracklists = catalog.Orphans });
        foreach (var (k, v) in catalog.Summary) Console.WriteLine($"  {k,-24} {v:N0}");
        foreach (var s in catalog.Stations.Take(40))
            Console.WriteLine($"  {s.Hash} {s.DisplayName ?? s.Name ?? "?",-30} {s.TrackLists.Count,3} lists {s.TrackLists.Sum(t => t.Tracks.Count),5} tracks");
        Console.WriteLine($"-> {output}");
        return 0;
    }

    private static int Vehicles(string root, string output, string[] args)
    {
        if (Options(args) is not { } o || LoadIndex(root) is not { } index) return 1;
        string archive = Archives(index, o, "audio.rpf")[0];
        var files = MetaFiles(root, index, archive, s => s is AudioSchema.GameObjects or AudioSchema.Sounds);
        var models = o.Where(x => x.Key.StartsWith('#')).Select(x => x.Value.ToLowerInvariant()).ToList();
        var result = new Dictionary<uint, VehicleAudio>();
        foreach (var g in files.Where(f => f.File.Schema == AudioSchema.GameObjects))
        {
            var want = models.Count > 0 ? models.Select(Joaat.Hash) : VehicleSounds.AllVehicleModels(g.File);
            foreach (var (k, v) in VehicleSounds.Resolve(g.File, want)) result.TryAdd(k, v);
        }
        var roots = result.Values.SelectMany(v => v.HornSounds.Concat(v.SirenSounds)).Concat(VehicleSounds.ResidentSirens.Select(s => Joaat.Hash(s.Sound))).ToHashSet();
        var waves = new Dictionary<uint, List<(uint Container, uint Stream)>>();
        foreach (var s in files.Where(f => f.File.Schema == AudioSchema.Sounds))
            foreach (var (k, v) in s.File.TreeWaves(roots)) waves.TryAdd(k, v);
        var bankIndex = AudioBankIndex.Load(GameIndexer.DefaultIndexDir, archive);
        var where = new Dictionary<uint, ulong>();
        if (bankIndex is not null) foreach (var b in bankIndex.Banks) foreach (uint id in b.Ids) where.TryAdd(id, b.Offset);
        object Sound(uint h) => new { sound = AudioWorkspace.Hex(h), name = NameDictionary.Current.Lookup(h), waves = (waves.GetValueOrDefault(h) ?? []).Select(w => new { container = AudioWorkspace.Hex(w.Container), stream = AudioWorkspace.Hex(w.Stream), bank = where.TryGetValue(w.Stream, out var b) ? b.ToString("x") : null }) };
        var vehicles = result.OrderBy(x => x.Key).Select(x => new
        {
            model = AudioWorkspace.Hex(x.Key), name = models.FirstOrDefault(m => Joaat.Hash(m) == x.Key) ?? NameDictionary.Current.Lookup(x.Key, NameContext.Asset),
            horn_settings = x.Value.HornSettings is { } hs ? AudioWorkspace.Hex(hs) : null, horns = x.Value.HornSounds.Select(Sound),
            siren_settings = x.Value.SirenSettings is { } ss ? AudioWorkspace.Hex(ss) : null, sirens = x.Value.SirenSounds.Select(Sound),
        }).ToList();
        var resident = VehicleSounds.ResidentSirens.Select(s => new { label = s.Label, s.Sound, detail = Sound(Joaat.Hash(s.Sound)) }).ToList();
        WriteJson(output, new { archive, vehicles, resident_sirens = resident });
        Console.WriteLine($"{vehicles.Count} vehicles: {result.Values.Count(v => v.HornSettings is not null)} with a horn, {result.Values.Count(v => v.SirenSettings is not null)} with a siren pack; vehicles with a playable horn {result.Values.Count(v => v.HornSounds.Any(waves.ContainsKey))}, resident sirens with waves {resident.Count(r => waves.ContainsKey(Joaat.Hash(r.Sound)))}/{resident.Count} -> {output}");
        return 0;
    }

    private static int Dispatch(string root, string output, string[] args)
    {
        if (Options(args) is not { } o || LoadIndex(root) is not { } index) return 1;
        var grammars = new ConcurrentBag<DispatchGrammar>();
        int scanned = 0;
        foreach (var archive in Archives(index, o, "data.rpf"))
        {
            var psos = index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Pso).ToList();
            scanned += psos.Count;
            Parallel.ForEach(psos, e =>
            {
                try
                {
                    var bytes = e.ReadAll(Path.Combine(root, e.Archive));
                    if (bytes.AsSpan().IndexOf(BitConverter.GetBytes(DispatchGrammars.Root)) < 0) return;
                    if (PsoFile.Parse(bytes) is { } pso && DispatchGrammars.Decode(pso, $"{e.Archive}@{e.Offset:x}", e.Offset) is { } g) grammars.Add(g);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { }
            });
        }
        var list = grammars.OrderBy(g => g.Entry, StringComparer.Ordinal).ToList();
        var summary = new
        {
            pso_scanned = scanned, grammars = list.Count, slots = list.Sum(g => g.Slots.Count), rules = list.Sum(g => g.Rules.Count),
            lookup_tables = list.Sum(g => g.Rules.Count(r => r.IsLookup)), event_rules = list.Sum(g => g.Rules.Count(r => !r.IsLookup)),
            root_events = list.Sum(g => g.RootEvents.Count), templates = list.Sum(g => g.Templates), parts = list.Sum(g => g.Parts),
            lookup_entries = list.Sum(g => g.LookupEntries), lookup_keys_resolved = list.Sum(g => g.LookupResolved),
        };
        WriteJson(output, new { summary, grammars = list });
        Console.WriteLine(JsonSerializer.Serialize(summary, Json));
        foreach (var g in list.Take(5))
            foreach (var r in g.Rules.Where(r => !r.IsLookup).Take(3))
                Console.WriteLine($"  {r.Name}: {r.Lines.FirstOrDefault()?.Template}");
        Console.WriteLine($"-> {output}");
        return 0;
    }

    private static Dialogue.AudioSource? Source(string root, List<IndexEntry> index, string archive)
    {
        string dir = GameIndexer.DefaultIndexDir;
        if (!index.Any(e => e.Kind == ResourceKind.Audio && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase))) return null;
        return new Dialogue.AudioSource
        {
            Archive = archive,
            Banks = AudioBankIndex.LoadOrBuild(root, dir, index, archive, Console.WriteLine),
            Containers = AudioWorkspace.LoadContainers(dir, archive),
            Voices = AudioWorkspace.LoadVoices(dir, archive),
        };
    }

    private static int DialogueLinks(string root, string output, string[] args)
    {
        if (Options(args, "--no-text") is not { } o || LoadIndex(root) is not { } index) return 1;
        var archives = o.TryGetValue("--archive", out var a) ? a.Split('\n').ToList()
            : [.. index.Where(e => e.Kind == ResourceKind.Pso && e.Archive.StartsWith("pack", StringComparison.OrdinalIgnoreCase)).Select(e => e.Archive).Distinct().Order(StringComparer.Ordinal)];
        var audioArchives = AudioWorkspace.AudioArchives(index).ToList();
        var links = new List<object>();
        var summaries = new List<object>();
        var allLinks = new List<DialogueLink>();
        foreach (var archive in archives)
        {
            var roots = new ConcurrentBag<JsonObject>();
            int files = 0;
            Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Pso && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)), e =>
            {
                try
                {
                    var bytes = e.ReadAll(Path.Combine(root, e.Archive));
                    if (!Dialogue.MayHoldConversations(bytes) || PsoFile.Parse(bytes) is not { } pso) return;
                    Interlocked.Increment(ref files);
                    foreach (var r in Dialogue.Roots(pso)) roots.Add(r);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { }
            });
            var lines = Dialogue.Lines(roots);
            if (lines.Count == 0) continue;
            var order = new List<string> { archive };
            order.AddRange(audioArchives.Where(x => !x.Equals(archive, StringComparison.OrdinalIgnoreCase)));
            var sources = order.Select(x => Source(root, index, x)).OfType<Dialogue.AudioSource>().ToList();
            var (l, counts) = Dialogue.Link(lines, sources);
            allLinks.AddRange(l);
            var gaps = lines.Where(x => x.SpeakerGap is not null).GroupBy(x => x.SpeakerGap!).ToDictionary(g => g.Key, g => g.Count());
            summaries.Add(new { archive, conversation_files = files, lines = lines.Count, links = counts, no_speaker = gaps });
            Console.WriteLine($"{archive}: {files} conversation files, {lines.Count:N0} lines, {l.Count(x => x.Audio is not null):N0} with audio, {lines.Count(x => x.Speaker is not null):N0} with a speaker");
            foreach (var (k, v) in counts) Console.WriteLine($"  {k}: {v:N0}");
        }
        Dictionary<uint, string> texts = o.ContainsKey("--no-text") ? [] : LocalizedStrings(root, index, allLinks.Select(x => x.SubtitleKey).Distinct(), 0, true);
        foreach (var x in allLinks)
            links.Add(new
            {
                subtitle_key = AudioWorkspace.Hex(x.SubtitleKey), label = x.Label, text = texts.GetValueOrDefault(x.SubtitleKey),
                speaker = x.Speaker is { } s ? AudioWorkspace.Hex(s) : null, speaker_name = x.Speaker is { } s2 ? NameDictionary.Current.Lookup(s2) : null,
                audio = x.Audio is { } au ? new { au.Archive, bank_offset = au.Bank.ToString("x"), stream_index = au.Stream, stream_id = AudioWorkspace.Hex(au.StreamId), wave = au.Wave } : null,
                issue = x.Issue,
            });
        WriteJson(output, new { schema_version = 1, summaries, links });
        Console.WriteLine($"{links.Count:N0} links, {texts.Count:N0} subtitles found -> {output}");
        return 0;
    }

    private static int SceneDialogue(string root, string input, string output, string[] args)
    {
        if (Options(args) is not { } o || LoadIndex(root) is not { } index) return 1;
        var doc = JsonNode.Parse(File.ReadAllText(input));
        if (doc?["schema_version"]?.GetValue<int>() != 1 || doc["turns"] is not JsonArray turns) { Console.Error.WriteLine("Input needs schema_version 1 and a turns array."); return 1; }
        var keys = turns.Select(t => MetaJson.U(t?["subtitle_key"])).OfType<uint>().ToHashSet();
        var texts = LocalizedStrings(root, index, keys, 0, true);
        var sources = new Dictionary<string, Dialogue.AudioSource?>(StringComparer.OrdinalIgnoreCase);
        var scenes = new SortedDictionary<string, List<object>>(StringComparer.Ordinal);
        var issues = new List<object>();
        int rows = 0, audio = 0;
        for (int i = 0; i < turns.Count; i++)
        {
            var t = turns[i];
            string scene = t?["scene"]?.GetValue<string>() ?? "", speaker = t?["speaker"]?.GetValue<string>() ?? "";
            uint key = MetaJson.U(t?["subtitle_key"]) ?? 0, speakerHash = MetaJson.U(t?["speaker_hash"]) ?? 0;
            if (scene.Trim().Length == 0 || speaker.Trim().Length == 0 || speakerHash == 0) { issues.Add(new { turn = i + 1, reason = "turn needs a scene, a speaker label and a speaker hash" }); continue; }
            if (!texts.TryGetValue(key, out var text)) { issues.Add(new { turn = i + 1, reason = "subtitle not in the text tables" }); continue; }
            object? address = null;
            if (t?["audio"] is JsonObject a)
            {
                string archive = a["archive"]?.GetValue<string>() ?? "";
                ulong bank = (ulong)(MetaJson.Integer(a["bank_offset"]) ?? 0);
                int stream = (int)(MetaJson.Integer(a["stream_index"]) ?? -1);
                uint id = MetaJson.U(a["stream_id"]) ?? 0;
                if (!sources.TryGetValue(archive, out var src)) sources[archive] = src = Source(root, index, archive);
                var b = src?.Banks.Banks.FirstOrDefault(x => x.Offset == bank);
                if (b is null || stream < 0 || stream >= b.Ids.Length || b.Ids[stream] != id) issues.Add(new { turn = i + 1, reason = "audio address does not match the bank index" });
                else { address = new { archive, bank_offset = bank.ToString("x"), stream_index = stream, stream_id = AudioWorkspace.Hex(id) }; audio++; }
            }
            if (!scenes.TryGetValue(scene, out var list)) scenes[scene] = list = [];
            list.Add(new { speaker, speaker_hash = AudioWorkspace.Hex(speakerHash), subtitle_key = AudioWorkspace.Hex(key), text, audio = address });
            rows++;
        }
        if (rows == 0) { Console.Error.WriteLine("No usable dialogue rows."); return 1; }
        WriteJson(output, new { schema_version = 1, scenes });
        Console.WriteLine($"{scenes.Count} scenes, {rows} rows, {audio} audio links, {issues.Count} issues -> {output}");
        foreach (var x in issues.Take(20)) Console.WriteLine($"  {JsonSerializer.Serialize(x, Line)}");
        return 0;
    }
}
