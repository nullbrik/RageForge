/* RAGEFORGE - Audio Commands */

using System.Text.Json;
using RageForge.Core.Audio;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;

static class AudioCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["audio", var root, var filter, ..] => List(root, filter, args.Length >= 4 && int.TryParse(args[3], out var n) ? n : 20),
        ["audio-export", var root, var filter, var output, ..] => Export(root, filter, output, args[4..]),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Audio:");
        Console.WriteLine("  rageforge audio <gameRoot> <filter> [n]           Audio banks: streams, ids, names, codecs, rates, durations");
        Console.WriteLine("  rageforge audio-export <gameRoot> <filter> <outDir> [--ogg|--wav|--raw] [--max n]");
        Console.WriteLine("                                                    Export streams: Ogg Opus remux (lossless), WAV (decoded) or raw bank");
    }

    private static List<IndexEntry>? Banks(string root, string filter, int max)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0) { Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first."); return null; }
        return [.. index.Where(e => e.Kind == ResourceKind.Audio && (filter == "*" || e.Display.Contains(filter, StringComparison.OrdinalIgnoreCase))).Take(max)];
    }

    private static string StreamName(AwcStream s) => NameDictionary.Current.LookupAudioId(s.Id) ?? $"{s.Id:x8}";

    private static int List(string root, string filter, int max)
    {
        if (Banks(root, filter, max) is not { } banks) return 1;
        foreach (var e in banks)
        {
            var data = e.ReadAll(Path.Combine(root, e.Archive));
            var streams = AwcStreams.Describe(data);
            Console.WriteLine($"{e.Display}  {e.Archive}@{e.Offset:x}  {streams.Count} streams");
            foreach (var s in streams)
            {
                double seconds = s.Rate > 0 && s.Samples > 0 ? s.Samples / (double)s.Rate / (s.Codec == AwcCodec.Opus ? s.Channels : 1) : 0;
                Console.WriteLine($"  {s.Index,3} {StreamName(s),-40} {s.Layout,-8} {s.Channels} ch {s.Rate,6} Hz {seconds,8:F2} s");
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
        if (Banks(root, filter, max) is not { } banks) return 1;
        Directory.CreateDirectory(output);
        var index = new List<string>();
        int files = 0;
        foreach (var e in banks)
        {
            var data = e.ReadAll(Path.Combine(root, e.Archive));
            string bank = RageForge.Gta5.Writers.GltfWriter.SafeName(e.Display);
            if (mode == "raw")
            {
                File.WriteAllBytes(Path.Combine(output, bank + ".awc"), data);
                files++;
                continue;
            }
            var streams = AwcStreams.Describe(data);
            var decoded = mode == "wav" ? AwcDecoder.Decode(data) : [];
            int decodedIndex = 0;
            foreach (var s in streams)
            {
                if (s.Data is null) continue;
                string name = RageForge.Gta5.Writers.GltfWriter.SafeName($"{bank}_{s.Index:D3}_{StreamName(s)}");
                string? file = null;
                if (mode == "ogg" && s.Codec == AwcCodec.Opus && !s.Music)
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
                index.Add(JsonSerializer.Serialize(new { bank = e.Display, archive = e.Archive, offset = $"{e.Offset:x}", stream = s.Index, id = $"{s.Id:x8}", name = NameDictionary.Current.LookupAudioId(s.Id), codec = s.Layout, channels = s.Channels, rate = s.Rate, samples = s.Samples, file }));
            }
        }
        if (index.Count > 0) File.WriteAllLines(Path.Combine(output, "index.jsonl"), index);
        Console.WriteLine($"{banks.Count} banks, {files} files -> {output}");
        return 0;
    }
}
