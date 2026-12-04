/* RAGEFORGE - Media Commands */

using System.Text.Json;
using RageForge.Core.Video;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

static class MediaCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["movies", var target, ..] => Movies(target, args[2..]),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Media:");
        Console.WriteLine("  rageforge movies <gameRoot|movies.rpf> [--filter s] [--out dir]");
        Console.WriteLine("                                                    Bink videos: headers, audio tracks, frame tables, .bk2 extraction");
    }

    private static int Movies(string target, string[] options)
    {
        string? filter = null, output = null;
        for (int i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--filter" when i + 1 < options.Length: filter = options[++i]; break;
                case "--out" when i + 1 < options.Length: output = options[++i]; break;
                default: Console.Error.WriteLine($"Unknown option '{options[i]}'."); return 1;
            }
        }
        string archive = Directory.Exists(target) ? Path.Combine(target, "movies.rpf") : target;
        if (!File.Exists(archive)) { Console.Error.WriteLine($"File not found: {archive}"); return 1; }
        var names = new Dictionary<long, string>();
        if (Directory.Exists(target))
            foreach (var e in GameIndexer.LoadCached(target, GameIndexer.DefaultIndexDir).Where(e => e.Kind == ResourceKind.Video && e.Archive.Equals("movies.rpf", StringComparison.OrdinalIgnoreCase)))
                names[(long)e.Offset] = e.Display;
        using var s = RageResource.OpenShared(archive);
        var movies = BinkHeader.Scan(s).Select(m => (m.Offset, m.Header, Name: names.GetValueOrDefault(m.Offset) ?? $"movie_{m.Offset:x}"))
            .Where(m => filter is null || m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        var index = new List<string>();
        foreach (var (offset, h, name) in movies)
        {
            string audio = h.Audio.Count == 0 ? "no audio" : string.Join(" ", h.Audio.Select(a => $"[{a.Id}: {a.SampleRate} Hz {(a.Stereo ? "stereo" : "mono")}]"));
            Console.WriteLine($"{offset,12:x}  {h.Signature}  {h.Width,4}x{h.Height,-4}  {h.Frames,6:N0} frames  {h.Fps,6:0.##} fps  {h.Seconds,7:F1} s  {h.Keyframes,5} keys  {(h.FrameTableComplete ? "table ok" : "table ?"),-8}  {h.Size / 1048576.0,8:F1} MB  {name}  {audio}");
            if (output is null) continue;
            string file = string.Join("_", name.Split(Path.GetInvalidFileNameChars())) is var n && n.EndsWith(".bk2", StringComparison.OrdinalIgnoreCase) ? n : $"{n}.{(h.IsBink2 ? "bk2" : "bik")}";
            Directory.CreateDirectory(output);
            using (var d = File.Create(Path.Combine(output, file)))
                BinkHeader.Extract(s, offset, h.Size, d);
            index.Add(JsonSerializer.Serialize(new { offset = $"{offset:x}", name, file, signature = h.Signature, width = h.Width, height = h.Height, frames = h.Frames, fps = h.Fps, seconds = h.Seconds, keyframes = h.Keyframes, frameTableOk = h.FrameTableComplete, size = h.Size, audio = h.Audio.Select(a => new { id = a.Id, rate = a.SampleRate, stereo = a.Stereo, flags = $"{a.Flags:x4}" }) }));
        }
        if (output is not null) File.WriteAllLines(Path.Combine(output, "index.jsonl"), index);
        Console.WriteLine($"{movies.Count:N0} videos, {movies.Sum(m => (double)m.Header.Size) / (1L << 30):F2} GB, {movies.Sum(m => m.Header.Seconds) / 60:F0} min" + (output is null ? "" : $" -> {output}"));
        return 0;
    }
}
