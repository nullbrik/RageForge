/* RAGEFORGE - TTPF Store Commands */

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Ttpf;

static class TtpfCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["ttpf", "list", var store, "--json"] => ListJson(store),
        ["ttpf", "decode", var store, var outDir, ..] => Decode(store, outDir, args[4..]),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("  rageforge ttpf list <store.ttpf> --json            Every texture descriptor of a store as JSON");
        Console.WriteLine("  rageforge ttpf decode <store.ttpf> <outDir> [hash...] [--first N] [--all] [--mip M] [--all-slices] [--float] [--dds]");
        Console.WriteLine("                                                   Decode textures to <hash>_m<mip>[_s<slice>].png; --float adds the raw");
        Console.WriteLine("                                                   values of float formats as <hash>_m<mip>.f32, --dds the full texture");
        Console.WriteLine("                                                   (mips, array slices, cube faces, volume depth); --all writes index.json");
    }

    private static TtpfStore? Open(string path)
    {
        if (File.Exists(path)) return TtpfStore.Open(path);
        Console.Error.WriteLine($"File not found: {path}");
        return null;
    }

    private static JsonObject Describe(TtpfTexture t) => new()
    {
        ["hash"] = t.HashHex,
        ["width"] = t.Width,
        ["height"] = t.Height,
        ["format"] = t.FormatName,
        ["dxgi"] = t.DxgiFormat,
        ["kind"] = t.Kind,
        ["tile"] = t.TileMode,
        ["mips"] = t.Mips,
        ["slices"] = t.Slices,
        ["volume"] = t.IsVolume,
        ["virt"] = t.Virt,
        ["size"] = t.Size,
        ["decodable"] = t.Decodable,
    };

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static int ListJson(string path)
    {
        if (Open(path) is not { } store) return 1;
        var root = new JsonObject
        {
            ["store"] = Path.GetFileName(path),
            ["virt_size"] = store.VirtSize,
            ["textures"] = new JsonArray([.. store.Textures.Select(t => (JsonNode)Describe(t))]),
        };
        Console.WriteLine(root.ToJsonString(Indented));
        return 0;
    }

    private static int Decode(string path, string outDir, string[] options)
    {
        if (Open(path) is not { } store) return 1;
        uint mip = 0;
        int first = 0;
        bool all = false, allSlices = false, floats = false, dds = false;
        var hashes = new List<ulong>();
        for (int i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--all": all = true; break;
                case "--all-slices": allSlices = true; break;
                case "--float": floats = true; break;
                case "--dds": dds = true; break;
                case "--mip" when i + 1 < options.Length: mip = uint.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--first" when i + 1 < options.Length: first = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                default:
                    if (!ulong.TryParse(options[i].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? options[i][2..] : options[i], NumberStyles.HexNumber, null, out var h))
                    {
                        Console.Error.WriteLine($"unknown option {options[i]}");
                        return 1;
                    }
                    hashes.Add(h);
                    break;
            }
        }

        var byHash = store.Textures.GroupBy(t => t.Hash).ToDictionary(g => g.Key, g => g.First());
        var selection = new List<TtpfTexture>();
        foreach (var h in hashes)
        {
            if (!byHash.TryGetValue(h, out var t)) { Console.Error.WriteLine($"hash {h:x16} not in the store"); return 1; }
            selection.Add(t);
        }
        selection.AddRange(store.Textures.Take(first));
        if (all) selection = [.. store.Textures];
        if (selection.Count == 0) { Console.Error.WriteLine("Nothing to decode: give hashes, --first N or --all."); return 1; }

        Directory.CreateDirectory(outDir);
        var results = new ConcurrentBag<JsonObject>();
        void One(TtpfTexture t)
        {
            foreach (var r in DecodeOne(store, t, outDir, mip, allSlices, floats, dds, all))
                results.Add(r);
        }
        if (all) Parallel.ForEach(selection, One);
        else selection.ForEach(One);

        var ordered = results.OrderBy(r => (string?)r["hash"], StringComparer.Ordinal).ThenBy(r => r["slice"] is { } slice ? (long)slice.GetValue<uint>() : -1).ToList();
        int png = ordered.Count(r => r["png"] is not null);
        int partial = ordered.Count(r => r["png"] is not null && (bool?)r["partial"] == true);
        int bcpack = ordered.Count(r => (bool?)r["bcpack_only"] == true);
        int failed = ordered.Count(r => r["error"] is not null) - bcpack;
        if (all)
        {
            var index = new JsonObject
            {
                ["store"] = Path.GetFileName(path),
                ["textures"] = store.Textures.Count,
                ["written"] = png,
                ["complete"] = png - partial,
                ["partial"] = partial,
                ["bcpack_only"] = bcpack,
                ["failed"] = failed,
                ["results"] = new JsonArray([.. ordered]),
            };
            File.WriteAllText(Path.Combine(outDir, "index.json"), index.ToJsonString(Indented));
        }
        else
        {
            foreach (var r in ordered)
                Console.WriteLine(r.ToJsonString());
        }
        Console.WriteLine($"{png} PNG written to {Path.GetFullPath(outDir)} ({partial} partial, {bcpack} BCPack only, {failed} failed)");
        return failed > 0 ? 1 : 0;
    }

    private static List<JsonObject> DecodeOne(TtpfStore store, TtpfTexture t, string outDir, uint mip, bool allSlices, bool floats, bool dds, bool all)
    {
        var res = new List<JsonObject>();
        JsonObject Error(string message, bool bcpackOnly = false)
        {
            var e = Describe(t);
            e["error"] = message;
            if (bcpackOnly) e["bcpack_only"] = true;
            return e;
        }
        if (!t.Decodable) return [Error($"tile mode {t.TileMode} / {t.FormatName} not supported")];

        uint best;
        try
        {
            best = store.BestMip(t) ?? throw new NotSupportedException("all data in BCPack chunks that do not decode");
        }
        catch (NotSupportedException ex)
        {
            return [Error(ex.Message, all)];
        }

        try
        {
            var (data, undecoded) = store.ReadTexture(t);
            uint m = Math.Max(mip, best);
            var layout = t.Layout!;
            if (m >= layout.Mips.Length) return [Error($"mip {mip} out of range ({layout.Mips.Length} mips)")];
            uint slices = allSlices ? layout.SlicesAt((int)m) : 1;
            for (uint s = 0; s < slices; s++)
            {
                var image = TtpfDecoder.DecodeSlice(t, data, m, s);
                string name = allSlices && layout.SlicesAt((int)m) > 1 ? $"{t.HashHex}_m{m}_s{s}.png" : $"{t.HashHex}_m{m}.png";
                File.WriteAllBytes(Path.Combine(outDir, name), PngWriter.Write(image.Rgba, image.Width, image.Height));
                var r = Describe(t);
                r["png"] = name;
                r["mip"] = m;
                r["slice"] = s;
                r["w"] = image.Width;
                r["h"] = image.Height;
                r["undecoded_bytes"] = undecoded;
                r["partial"] = undecoded > 0;
                res.Add(r);
            }

            if (floats && t.Format.IsFloat())
            {
                var (values, channels, w, h, depth) = TtpfDecoder.DecodeFloats(store, t, m);
                var bytes = new byte[values.Length * 4];
                Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
                string name = $"{t.HashHex}_m{m}.f32";
                File.WriteAllBytes(Path.Combine(outDir, name), bytes);
                var r = Describe(t);
                r["f32"] = name;
                r["mip"] = m;
                r["w"] = w;
                r["h"] = h;
                r["depth"] = depth;
                r["channels"] = channels;
                r["layout"] = "little-endian f32; slices in order, rows top to bottom, channels interleaved";
                res.Add(r);
            }

            if (dds)
            {
                var levels = TtpfDecoder.ReadLevels(store, t);
                var shape = levels.Volume ? DdsShape.Volume : levels.Cube ? DdsShape.Cube : DdsShape.Texture2D;
                string name = $"{t.HashHex}.dds";
                File.WriteAllBytes(Path.Combine(outDir, name), DdsWriter.WriteDxgi(t.DxgiFormat, levels.Width, levels.Height, levels.Levels.Select(l => (IReadOnlyList<byte[]>)l).ToList(), shape));
                var r = Describe(t);
                r["dds"] = name;
                r["first_mip"] = levels.FirstMip;
                r["shape"] = shape.ToString();
                res.Add(r);
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException)
        {
            res.Add(Error(ex.Message));
        }
        return res;
    }
}
