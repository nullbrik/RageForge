/* RAGEFORGE - Radio Stations And Tracks */

using System.Buffers.Binary;
using System.Text;
using RageForge.Core.Hashing;

namespace RageForge.Gta6.Audio;

public sealed record RadioTrack(string Hash, string Sound, uint? DurationMs, string? Title, List<string> Artists, List<(string Bank, string Stream)> Streams);

public sealed record RadioTrackList(string Hash, string? CategoryHash, string? Category, string? SoundSet, List<RadioTrack> Tracks);

public sealed record RadioStation(string Hash, string? Name, string? DisplayName, List<RadioTrackList> TrackLists, int CategoryRules, int ExtraRules);

public sealed class RadioCatalog
{
    public required List<RadioStation> Stations { get; init; }
    public required List<RadioTrackList> Orphans { get; init; }
    public required SortedDictionary<string, int> Summary { get; init; }

    public static Dictionary<uint, string> PackStationNames(string text)
    {
        var result = new Dictionary<uint, string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            int at = line.IndexOf("RadioStation.", StringComparison.Ordinal);
            if (at < 0) continue;
            var st = line[(at + "RadioStation.".Length)..].Trim();
            int end = st.Length;
            while (end > 0 && !char.IsAsciiLetterOrDigit(st[end - 1]) && st[end - 1] != '_') end--;
            st = st[..end];
            if (st.Length == 0) continue;
            string low = st.ToLowerInvariant();
            foreach (var cand in new[] { $"radio_{low}", low, $"radio_station_{low}", $"rs_{low}", $"{low}_fm", $"radio_{low}_fm", low.Replace("_", "") })
                result.TryAdd(Joaat.Hash(cand), cand);
        }
        return result;
    }

    public static IEnumerable<uint> StationHashes(AudioMetaFile music) => music.Objects.Where(o => o.Class == 16).Select(o => o.Hash);

    public static RadioCatalog? Build(AudioMetaFile music, AudioMetaFile? sounds, IReadOnlyDictionary<uint, string> packNames, IReadOnlyDictionary<uint, string> displayNames)
    {
        if (music.Schema != AudioSchema.Music || AudioReferences.Read(music) is not { } refs) return null;
        var streams = new Dictionary<uint, List<(string, string)>>();
        var durations = sounds?.StreamingDurations() ?? [];
        if (sounds is not null)
            foreach (var o in sounds.Objects)
                if (o.Streams.Count > 0) streams[o.Hash] = [.. o.Streams.Select(s => (s.Bank.ToString("x"), s.Stream.ToString("x8")))];
        var bytes = music.Bytes;
        int len = music.DataLength;
        uint? U(int o) => o >= 0 && o + 4 <= len ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8 + o)) : null;
        string? Ascii(int start, int max)
        {
            if (start < 0 || start + max > len) return null;
            var s = bytes.AsSpan(8 + start, max);
            int end = s.IndexOf((byte)0);
            if (end < 0) end = s.Length;
            if (end == 0) return null;
            foreach (byte c in s[..end]) if (c < 0x20 || c >= 0x7f) return null;
            return Encoding.ASCII.GetString(s[..end]);
        }
        var objs = music.Objects;
        string? Artist(int i) => objs[i].Class == 7 && objs[i].Size >= 69 ? Ascii(objs[i].Offset + 5, 64) : null;
        (string Title, List<string> Artists)? Song(int i)
        {
            var o = objs[i];
            if (o.Class != 12 || o.Size < 0x64 || Ascii(o.Offset + 0x0c, 64) is not { } title) return null;
            var artists = new List<string>();
            long n = U(o.Offset + 0x60) ?? 0;
            if (0x64 + 8 * n <= o.Size)
                for (int k = 0; k < n; k++)
                    if (refs.Target(music, o.Offset + 0x64 + 8 * k) is { } ai && Artist(ai) is { } a) artists.Add(a);
            return (title, artists);
        }
        RadioTrack? Track(int i)
        {
            var o = objs[i];
            if (o.Class != 15 || o.Size < 20 || refs.TargetHash(music, o.Offset + 0x0c) is not { } sound) return null;
            var song = refs.Target(music, o.Offset + 0x10) is { } si ? Song(si) : null;
            return new RadioTrack(o.Hash.ToString("x8"), sound.ToString("x8"), durations.TryGetValue(sound, out var ms) ? ms : null, song?.Title, song?.Artists ?? [], streams.GetValueOrDefault(sound) ?? []);
        }
        RadioTrackList? List(int i)
        {
            var o = objs[i];
            if (o.Class != 17 || o.Size < 0x4c) return null;
            uint? cat = refs.TargetHash(music, o.Offset + 0x08);
            var tracks = new List<RadioTrack>();
            string? set = null;
            if (refs.Target(music, o.Offset + 0x44) is { } setIndex && objs[setIndex] is { Class: 2, Size: >= 12 } so)
            {
                set = so.Hash.ToString("x8");
                long n = U(so.Offset + 8) ?? 0;
                if (12 + 4 * n <= so.Size)
                    for (int k = 0; k < n; k++)
                        if (refs.Target(music, so.Offset + 12 + 4 * k) is { } ti && Track(ti) is { } t) tracks.Add(t);
            }
            long direct = U(o.Offset + 0x48) ?? 0;
            if (0x4c + 4 * direct <= o.Size)
                for (int k = 0; k < direct; k++)
                    if (refs.Target(music, o.Offset + 0x4c + 4 * k) is { } ti && Track(ti) is { } t) tracks.Add(t);
            string? catName = cat == Joaat.Hash("radio_track_category_music") ? "radio_track_category_music" : null;
            return new RadioTrackList(o.Hash.ToString("x8"), cat?.ToString("x8"), catName, set, tracks);
        }

        var stations = new List<RadioStation>();
        var seen = new HashSet<int>();
        foreach (var o in objs)
        {
            if (o.Class != 16 || o.Size < 0x44) continue;
            long n1 = U(o.Offset + 0x3c) ?? 0;
            long p2 = 0x40 + 12 * n1;
            if (p2 + 4 > o.Size) continue;
            var lists = new List<RadioTrackList>();
            for (int i = 0; i < n1; i++)
                if (refs.Target(music, o.Offset + 0x40 + 12 * i) is { } tli && List(tli) is { } tl)
                {
                    seen.Add(tli);
                    lists.Add(tl);
                }
            long n2 = U(o.Offset + (int)p2) ?? 0;
            long p3 = p2 + 4 + 8 * n2;
            long n3 = p3 + 4 <= o.Size ? U(o.Offset + (int)p3) ?? 0 : 0;
            stations.Add(new RadioStation(o.Hash.ToString("x8"), packNames.GetValueOrDefault(o.Hash), displayNames.GetValueOrDefault(o.Hash), lists, (int)n2, (int)n3));
        }
        stations = [.. stations.OrderBy(s => s.DisplayName is null).ThenBy(s => s.Name is null).ThenBy(s => s.DisplayName, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal).ThenBy(s => s.Hash, StringComparer.Ordinal)];
        var orphans = new List<RadioTrackList>();
        for (int i = 0; i < objs.Count; i++)
            if (objs[i].Class == 17 && !seen.Contains(i) && List(i) is { } tl) orphans.Add(tl);
        var all = stations.SelectMany(s => s.TrackLists).Concat(orphans).SelectMany(t => t.Tracks).ToList();
        var summary = new SortedDictionary<string, int>(StringComparer.Ordinal)
        {
            ["stations"] = stations.Count,
            ["named_stations"] = stations.Count(s => s.Name is not null),
            ["localized_stations"] = stations.Count(s => s.DisplayName is not null),
            ["tracklists"] = stations.Sum(s => s.TrackLists.Count) + orphans.Count,
            ["orphan_tracklists"] = orphans.Count,
            ["unique_tracks"] = all.Select(t => t.Hash).Distinct().Count(),
            ["music_tracks"] = all.Where(t => t.Title is not null).Select(t => t.Hash).Distinct().Count(),
            ["song_metadata"] = objs.Count(o => o.Class == 12),
            ["artists"] = objs.Count(o => o.Class == 7),
            ["tracks_with_duration"] = all.Where(t => t.DurationMs is not null).Select(t => t.Hash).Distinct().Count(),
            ["tracks_with_streams"] = all.Where(t => t.Streams.Count > 0).Select(t => t.Hash).Distinct().Count(),
        };
        return new RadioCatalog { Stations = stations, Orphans = orphans, Summary = summary };
    }
}
