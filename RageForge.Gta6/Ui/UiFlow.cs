/* RAGEFORGE - UI Flow */

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace RageForge.Gta6.Ui;

public sealed record FlowLink(string? Key, string? Target, string? Type, bool? Immediate);

public sealed record FlowNode(string? Id, string? State, IReadOnlyList<FlowLink> Links, IReadOnlyList<FlowNode> Children)
{
    public int NodeCount => 1 + Children.Sum(c => c.NodeCount);
    public int LinkCount => Links.Count + Children.Sum(c => c.LinkCount);

    public IEnumerable<string> States() => (State is null ? [] : new[] { State }).Concat(Children.SelectMany(c => c.States()));
}

public sealed record FlowBlock(string Entry, string? Id, IReadOnlyList<string> EntryPoints, IReadOnlyList<string> ExitPoints, FlowNode? Root);

public sealed record UiScreen(string Entry, string? Name, string? ScreenId, string? InputContext, IReadOnlyList<string> Behaviors, IReadOnlyList<string> Bindings, int Children);

public sealed record UiMovieView(string Entry, string? Name, string? MovieFile, long? DrawPriority, bool? TopDraw);

public sealed record FeedbackRule(string? A, string? B, string? Sound);

public sealed record FeedbackContext(string Entry, string? Id, string? DefaultSoundSet, IReadOnlyList<FeedbackRule> Navigation, IReadOnlyList<FeedbackRule> Triggered);

public sealed record SubtitleCue(double Start, double Duration, string Label, string? Actor, long EventId, long ObjectId);

public sealed record MovieSubtitles(string Entry, string TextBlock, string? Movie, IReadOnlyList<SubtitleCue> Cues)
{
    public string ToSrt()
    {
        static string T(double s)
        {
            long ms = (long)Math.Round(Math.Max(0, s) * 1000);
            return $"{ms / 3_600_000:00}:{ms / 60_000 % 60:00}:{ms / 1000 % 60:00},{ms % 1000:000}";
        }
        var sb = new StringBuilder();
        for (int i = 0; i < Cues.Count; i++)
        {
            var c = Cues[i];
            double end = c.Duration > 0.05 ? c.Start + c.Duration
                : i + 1 < Cues.Count ? c.Start + Math.Clamp(Cues[i + 1].Start - c.Start, 0.5, 4.0)
                : c.Start + 2.0;
            sb.Append(CultureInfo.InvariantCulture, $"{i + 1}\n{T(c.Start)} --> {T(end)}\n");
            sb.Append(c.Actor is { } a ? $"[{a}] {c.Label}" : c.Label).Append("\n\n");
        }
        return sb.ToString();
    }
}

public sealed class UiFlowCatalog
{
    public List<FlowBlock> FlowBlocks { get; } = [];
    public List<UiScreen> Screens { get; } = [];
    public List<UiMovieView> MovieViews { get; } = [];
    public List<FeedbackContext> Feedback { get; } = [];
    public List<MovieSubtitles> Subtitles { get; } = [];
    public SortedDictionary<string, int> Roots { get; } = new(StringComparer.Ordinal);
    public int Documents { get; set; }

    public void Add(string entry, XElement root, IReadOnlyDictionary<string, string> movies)
    {
        Documents++;
        string tag = root.Name.LocalName;
        Roots[tag] = Roots.GetValueOrDefault(tag) + 1;
        switch (tag)
        {
            case "rage__fwuiFlowBlock": FlowBlocks.Add(UiFlow.Block(entry, root)); break;
            case "UIScreen": Screens.Add(UiFlow.Screen(entry, root)); break;
            case "UIMovieView": MovieViews.Add(new UiMovieView(entry, UiFlow.Text(root, "Name"), UiFlow.Text(root, "MovieFileName"), UiFlow.Long(root, "DrawPriority"), UiFlow.Bool(root, "TopDraw"))); break;
            case "uiFeedbackContext": Feedback.Add(UiFlow.Feedback(entry, root)); break;
            case "CMovieSubtitleContainer": Subtitles.Add(UiFlow.Subtitles(entry, root, movies)); break;
        }
    }

    public void Sort()
    {
        FlowBlocks.Sort((a, b) => string.CompareOrdinal(a.Id + a.Entry, b.Id + b.Entry));
        Screens.Sort((a, b) => string.CompareOrdinal(a.Name + a.Entry, b.Name + b.Entry));
        MovieViews.Sort((a, b) => string.CompareOrdinal(a.Name + a.Entry, b.Name + b.Entry));
        Feedback.Sort((a, b) => string.CompareOrdinal(a.Id + a.Entry, b.Id + b.Entry));
        Subtitles.Sort((a, b) => string.CompareOrdinal(a.TextBlock + a.Entry, b.TextBlock + b.Entry));
    }

    public JsonObject Summary() => new()
    {
        ["rbf_files"] = Documents,
        ["flow_blocks"] = FlowBlocks.Count,
        ["flow_nodes"] = FlowBlocks.Sum(b => b.Root?.NodeCount ?? 0),
        ["flow_links"] = FlowBlocks.Sum(b => b.Root?.LinkCount ?? 0),
        ["flow_state_types"] = FlowBlocks.SelectMany(b => b.Root?.States() ?? []).Distinct().Count(),
        ["screens"] = Screens.Count,
        ["movie_views"] = MovieViews.Count,
        ["unique_gfx_movies"] = MovieViews.Select(v => v.MovieFile?.ToLowerInvariant()).Where(v => v is not null).Distinct().Count(),
        ["feedback_contexts"] = Feedback.Count,
        ["feedback_navigation_rules"] = Feedback.Sum(f => f.Navigation.Count),
        ["feedback_trigger_rules"] = Feedback.Sum(f => f.Triggered.Count),
        ["subtitle_containers"] = Subtitles.Count,
        ["subtitle_cues"] = Subtitles.Sum(s => s.Cues.Count),
        ["subtitles_matched_to_movies"] = Subtitles.Count(s => s.Movie is not null),
    };

    public JsonObject ToJson()
    {
        var states = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in FlowBlocks.SelectMany(b => b.Root?.States() ?? [])) states[s] = states.GetValueOrDefault(s) + 1;
        return new JsonObject
        {
            ["summary"] = Summary(),
            ["rbf_root_counts"] = new JsonObject([.. Roots.Select(r => KeyValuePair.Create(r.Key, (JsonNode?)r.Value))]),
            ["flow_state_types"] = new JsonObject([.. states.Select(r => KeyValuePair.Create(r.Key, (JsonNode?)r.Value))]),
            ["flow_blocks"] = System.Text.Json.JsonSerializer.SerializeToNode(FlowBlocks),
            ["screens"] = System.Text.Json.JsonSerializer.SerializeToNode(Screens),
            ["movie_views"] = System.Text.Json.JsonSerializer.SerializeToNode(MovieViews),
            ["feedback_contexts"] = System.Text.Json.JsonSerializer.SerializeToNode(Feedback),
            ["movie_subtitles"] = System.Text.Json.JsonSerializer.SerializeToNode(Subtitles),
        };
    }
}

public static class UiFlow
{
    public static XElement? Child(XElement e, string tag) => e.Element(tag);

    public static string? Text(XElement e, string tag)
    {
        if (e.Element(tag) is not { } c) return null;
        if (c.Attribute("value") is { } v) return v.Value;
        if (c.HasElements) return null;
        string t = c.Value.Trim();
        return t.Length > 0 ? t : null;
    }

    public static string? Attr(XElement e, string name) => e.Attribute(name)?.Value;

    public static long? Long(XElement e, string tag) =>
        Text(e, tag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? (long)v : null;

    public static double? Double(XElement e, string tag) =>
        Text(e, tag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    public static bool? Bool(XElement e, string tag) => Text(e, tag)?.ToLowerInvariant() switch
    {
        "true" or "1" => true,
        "false" or "0" => false,
        _ => null,
    };

    private static List<string> Items(XElement root, string list) =>
        [.. (root.Element(list)?.Elements() ?? []).Select(i => i.HasElements ? Text(i, "ID") ?? Attr(i, "key") : i.Attribute("value")?.Value ?? (i.Value.Trim() is { Length: > 0 } t ? t : Attr(i, "key"))).OfType<string>()];

    public static FlowNode Node(XElement e)
    {
        var links = (e.Element("LinkMap")?.Elements() ?? []).Select(i => new FlowLink(Attr(i, "key"), Text(i, "TargetPath"), Text(i, "LinkType"), Bool(i, "Immediate"))).ToList();
        var children = (e.Element("Children")?.Elements() ?? []).Select(Node).ToList();
        return new FlowNode(Text(e, "ID"), e.Element("State") is { } st ? Attr(st, "type") : null, links, children);
    }

    public static FlowBlock Block(string entry, XElement root) =>
        new(entry, Text(root, "ID"), Items(root, "EntryPoints"), Items(root, "ExitPoints"), root.Element("FlowRoot") is { } fr ? Node(fr) : null);

    public static UiScreen Screen(string entry, XElement root) => new(
        entry,
        Text(root, "Name"),
        root.Element("Screen") is { } s ? Text(s, "ID") : null,
        Text(root, "InputContextType"),
        [.. (root.Element("BehaviorSet")?.Element("Behaviors")?.Elements() ?? []).Select(i => Attr(i, "type")).OfType<string>()],
        [.. (root.Element("BindingSet")?.Element("LinkRequests")?.Elements() ?? []).Select(i => Text(i, "MemberPath")).OfType<string>()],
        root.Element("Children")?.Elements().Count() ?? 0);

    public static FeedbackContext Feedback(string entry, XElement root) => new(
        entry,
        Text(root, "ID"),
        Text(root, "DefaultSoundSet"),
        [.. (root.Element("NavigationFeedbackList")?.Elements() ?? []).Select(i => new FeedbackRule(Text(i, "InputStyle"), Text(i, "Direction"), Text(i, "sound")))],
        [.. (root.Element("TriggeredFeedbackList")?.Elements() ?? []).Select(i => new FeedbackRule(Text(i, "trigger"), Text(i, "condition"), Text(i, "sound")))]);

    public static MovieSubtitles Subtitles(string entry, XElement root, IReadOnlyDictionary<string, string> movies)
    {
        string block = Text(root, "TextBlockName") ?? "";
        var args = (root.Element("pCutsceneEventArgsList")?.Elements() ?? [])
            .Select(i => (Label: Text(i, "cName") ?? "", Actor: Text(i, "m_cOptionalActor"), Duration: Double(i, "fSubtitleDuration") ?? 0)).ToList();
        var cues = new List<SubtitleCue>();
        foreach (var i in root.Element("pCutsceneEventList")?.Elements() ?? [])
        {
            long index = Long(i, "iEventArgsIndex") ?? -1;
            if (index < 0 || index >= args.Count || args[(int)index].Label.Length == 0) continue;
            var a = args[(int)index];
            cues.Add(new SubtitleCue(Double(i, "fTime") ?? 0, a.Duration, a.Label, a.Actor, Long(i, "iEventId") ?? 0, Long(i, "iObjectId") ?? 0));
        }
        cues.Sort((x, y) => x.Start.CompareTo(y.Start));
        return new MovieSubtitles(entry, block, movies.GetValueOrDefault(block.ToLowerInvariant()), cues);
    }

    public static Dictionary<string, string> MovieNames(IEnumerable<string> paths)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            string name = p.Replace('\\', '/');
            name = name[(name.LastIndexOf('/') + 1)..];
            string stem = Path.GetFileNameWithoutExtension(name);
            if (stem.Length > 0) map.TryAdd(stem.ToLowerInvariant(), p);
        }
        return map;
    }
}
