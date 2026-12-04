/* RAGEFORGE - Conversation Lines And Dialogue Links */

using System.Buffers.Binary;
using System.Text.Json.Nodes;
using RageForge.Core.Hashing;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Audio;

public sealed record ConversationLine(string Label, uint SubtitleKey, string Cue, uint Variation, string Wave, uint? Speaker, string? SpeakerGap)
{
    public uint StreamId => Joaat.Hash(Wave) & 0x1FFF_FFFF;
}

public sealed record DialogueAudio(string Archive, ulong Bank, int Stream, uint StreamId, string Wave);

public sealed record DialogueLink(uint SubtitleKey, string Label, uint? Speaker, DialogueAudio? Audio, string? Text, string? Issue);

public static class Dialogue
{
    public const string GapNoConversation = "line outside a conversation";
    public const string GapNoVoice = "several characters, line has no voice";
    public const string GapSlotUnknown = "several characters, speaker slot matches none of them";
    public const string GapVoiceUnknown = "several characters, voice in no single-speaker conversation";
    public const string GapVoiceElsewhere = "several characters, voice belongs to none of them";
    public const string GapVoiceShared = "several characters, voice used by more than one of them";
    public const int VoiceBankSupport = 2;

    private const uint FieldEntries = 0x53c6b42d;
    private const uint FieldLabel = 0x66fb3a21;
    private const uint FieldCharacters = 0x827f53fd;
    private const uint FieldVoice = 0x7f3eebb0;
    private const uint FieldSlot = 0xbd6915b4;
    private const uint FieldSpeakerSlot = 0x59519816;

    private static JsonNode? Get(JsonObject o, uint hash) => o[FieldNames.Of(hash)];
    private static JsonNode? Get(JsonObject o, string name) => o[FieldNames.Of(FieldNames.Hash(name))] ?? o[name];

    public static bool MayHoldConversations(ReadOnlySpan<byte> bytes)
    {
        Span<byte> h = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(h, FieldNames.Hash("Context"));
        return bytes.IndexOf(h) >= 0;
    }

    public static List<JsonObject> Roots(PsoFile pso)
    {
        var meta = new MetaJson(pso);
        var result = new List<JsonObject>();
        foreach (uint h in pso.Blocks.Select(b => b.Hash).Distinct())
            result.AddRange(meta.All(h));
        return result;
    }

    private sealed record RawLine(string Label, string Cue, uint Variation, uint? Voice, uint? Slot, List<(uint? Slot, uint Character)> Characters);

    private static void Walk(JsonNode? v, List<(uint?, uint)> characters, List<RawLine> output)
    {
        if (v is JsonArray a)
        {
            foreach (var x in a) Walk(x, characters, output);
            return;
        }
        if (v is not JsonObject o) return;
        if (Get(o, FieldCharacters) is JsonArray list)
        {
            characters = [];
            foreach (var c in list)
                if (c is JsonObject co && MetaJson.U(Get(co, "CharacterName")) is { } name)
                    characters.Add((MetaJson.U(Get(co, FieldSlot)), name));
        }
        if (Get(o, FieldEntries) is JsonArray entries && MetaJson.U(Get(o, "Variation")) is { } variation)
        {
            foreach (var e in entries)
            {
                if (e is not JsonObject eo) continue;
                string? label = Get(eo, FieldLabel)?.GetValueKind() == System.Text.Json.JsonValueKind.String ? Get(eo, FieldLabel)!.GetValue<string>() : null;
                string? cue = Get(eo, "Context")?.GetValueKind() == System.Text.Json.JsonValueKind.String ? Get(eo, "Context")!.GetValue<string>() : null;
                if (string.IsNullOrEmpty(label) || string.IsNullOrEmpty(cue) || variation == 0) continue;
                output.Add(new RawLine(label, cue, variation, MetaJson.U(Get(o, FieldVoice)), MetaJson.U(Get(o, FieldSpeakerSlot)), characters));
            }
        }
        string entriesKey = FieldNames.Of(FieldEntries);
        foreach (var (k, x) in o)
            if (k != entriesKey) Walk(x, characters, output);
    }

    public static List<ConversationLine> Lines(IEnumerable<JsonObject> files)
    {
        var raw = new List<RawLine>();
        foreach (var f in files) Walk(f, [], raw);
        static List<uint> Distinct(List<(uint?, uint)> c) => [.. c.Select(x => x.Item2).Distinct().Order()];
        var voices = new Dictionary<uint, SortedSet<uint>>();
        foreach (var r in raw)
            if (r.Voice is { } voice && Distinct(r.Characters) is [var one])
            {
                if (!voices.TryGetValue(voice, out var s)) voices[voice] = s = [];
                s.Add(one);
            }
        static string Key(RawLine r) => $"{r.Label.ToLowerInvariant()}\u0001{r.Cue.ToLowerInvariant()}\u0001{r.Variation}";
        var inConversation = raw.Where(r => r.Characters.Count > 0).Select(Key).ToHashSet();
        var seen = new HashSet<string>();
        var result = new List<ConversationLine>();
        foreach (var r in raw)
        {
            if (r.Characters.Count == 0 && inConversation.Contains(Key(r))) continue;
            var distinct = Distinct(r.Characters);
            (uint? speaker, string? gap) = distinct switch
            {
                [] => ((uint?)null, (string?)GapNoConversation),
                [var one] => (one, null),
                _ when r.Slot is not null => r.Characters.FirstOrDefault(c => c.Slot == r.Slot) is { Character: var ch } && r.Characters.Any(c => c.Slot == r.Slot) ? (ch, null) : (null, GapSlotUnknown),
                _ => r.Voice is not { } voice ? (null, GapNoVoice)
                    : !voices.TryGetValue(voice, out var set) ? (null, GapVoiceUnknown)
                    : set.Where(distinct.Contains).ToList() switch
                    {
                        [var one] => (one, null),
                        [] => (null, GapVoiceElsewhere),
                        _ => (null, GapVoiceShared),
                    },
            };
            if (!seen.Add($"{Key(r)}\u0001{speaker}")) continue;
            result.Add(new ConversationLine(r.Label, Joaat.Hash(r.Label), r.Cue, r.Variation, $"{r.Cue}_{r.Variation:D2}", speaker, gap));
        }
        return result;
    }

    public sealed class AudioSource
    {
        public required string Archive { get; init; }
        public required AudioBankIndex Banks { get; init; }
        public required SortedDictionary<ulong, Dictionary<uint, int>> Containers { get; init; }
        public required Dictionary<uint, Dictionary<uint, (uint Container, ushort Takes)>> Voices { get; init; }
        private Dictionary<uint, List<(ulong Bank, int Stream)>>? _byId;

        public Dictionary<uint, List<(ulong Bank, int Stream)>> ById
        {
            get
            {
                if (_byId is null)
                {
                    _byId = [];
                    foreach (var b in Banks.Banks)
                        for (int i = 0; i < b.Ids.Length; i++)
                        {
                            if (!_byId.TryGetValue(b.Ids[i], out var l)) _byId[b.Ids[i]] = l = [];
                            l.Add((b.Offset, i));
                        }
                }
                return _byId;
            }
        }

        public IEnumerable<uint> ContainersOf(ulong bank) => Containers.TryGetValue(bank, out var m) ? m.Keys : [];
    }

    public static (List<DialogueLink> Links, SortedDictionary<string, int> Counts) Link(IReadOnlyList<ConversationLine> lines, IReadOnlyList<AudioSource> sources)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(string k) => counts[k] = counts.GetValueOrDefault(k) + 1;
        var hits = lines.Select(l =>
        {
            for (int i = 0; i < sources.Count; i++)
                if (sources[i].ById.TryGetValue(l.StreamId, out var v)) return (Source: i, Candidates: v);
            return ((int Source, List<(ulong Bank, int Stream)> Candidates)?)null;
        }).ToList();
        var support = new Dictionary<(uint, int, uint), int>();
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Speaker is { } sp && hits[i] is { Candidates.Count: 1 } h)
                foreach (uint c in sources[h.Source].ContainersOf(h.Candidates[0].Bank))
                    support[(sp, h.Source, c)] = support.GetValueOrDefault((sp, h.Source, c)) + 1;

        (ulong, int)? SpeechVoice(ConversationLine l, int source, List<(ulong Bank, int Stream)> candidates)
        {
            int cut = l.Wave.LastIndexOf('_');
            if (l.Speaker is not { } sp || cut <= 0) return null;
            if (!sources[source].Voices.TryGetValue(sp, out var ctx) || !ctx.TryGetValue(SpeechMeta.ContextHash(l.Wave[..cut]), out var cv)) return null;
            var match = candidates.Where(c => sources[source].ContainersOf(c.Bank).Contains(cv.Container)).ToList();
            return match.Count == 1 ? match[0] : null;
        }
        (ulong, int)? VoiceBank(ConversationLine l, int source, List<(ulong Bank, int Stream)> candidates)
        {
            if (l.Speaker is not { } sp) return null;
            var score = candidates.Select(c => sources[source].ContainersOf(c.Bank).Select(x => support.GetValueOrDefault((sp, source, x))).DefaultIfEmpty(0).Max()).ToList();
            int best = score.Max();
            return best >= VoiceBankSupport && score.Count(s => s > 0) == 1 ? candidates[score.IndexOf(best)] : null;
        }

        var links = new List<DialogueLink>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            DialogueAudio? audio = null;
            string? issue = null;
            if (hits[i] is not { } h) issue = "wave in no audio bank";
            else
            {
                (ulong Bank, int Stream)? pick = null;
                if (h.Candidates.Count == 1) pick = h.Candidates[0];
                else if (SpeechVoice(l, h.Source, h.Candidates) is { } a) { pick = a; Count("from_speech_voice"); }
                else if (VoiceBank(l, h.Source, h.Candidates) is { } b) { pick = b; Count("from_speaker_lines"); }
                else if (sources[h.Source].Voices.Count > 0 && l.Speaker is { } sp && !sources[h.Source].Voices.ContainsKey(sp))
                    issue = "wave id in several banks, speaker has no speech voice (voice chosen at run time)";
                else issue = "wave id in several banks";
                if (pick is { } p)
                {
                    audio = new DialogueAudio(sources[h.Source].Archive, p.Bank, p.Stream, l.StreamId, l.Wave);
                    Count($"audio:{sources[h.Source].Archive}");
                }
            }
            if (issue is not null) Count($"issue:{issue}");
            if (l.Speaker is not null) Count("with_speaker");
            links.Add(new DialogueLink(l.SubtitleKey, l.Label, l.Speaker, audio, null, issue));
        }
        return (links, counts);
    }
}
