/* RAGEFORGE - Story Commands */

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using RageForge.Core.Hashing;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;
using RageForge.Gta6.Story;

static class StoryCommands
{
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static readonly JsonSerializerOptions Line = new(Pretty) { WriteIndented = false };

    public static int? Run(string[] args) => args switch
    {
        ["cutscene-events", var root, var output, ..] => Guard(() => CutsceneEventsCommand(root, output, args.Length > 3 ? args[3] : null)),
        ["anim-scenes", var root, var output, ..] => Guard(() => AnimScenesCommand(root, output, args.Length > 3 ? args[3] : "anim.rpf")),
        ["move-networks", var root, var output, ..] => Guard(() => MoveNetworksCommand(root, output, args.Length > 3 ? args[3] : "anim.rpf")),
        ["recordings", var root, var output, ..] => Guard(() => RecordingsCommand(root, output, args.Length > 3 ? args[3] : StoryFlow.Archive)),
        ["story-layouts", var root, var output, ..] => Guard(() => StoryLayoutsCommand(root, output, args.Length > 3 ? args[3] : StoryLayouts.DefaultArchive)),
        ["story-names", var root, ..] => Guard(() => StoryNamesCommand(root, args.Contains("--tags"))),
        ["cutscenes", var root, ..] => Guard(() => CutscenesCommand(root, args.Skip(2).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)), Option(args, "--cast"))),
        ["clips", var root, var dictionary, ..] => Guard(() => ClipsCommand(root, dictionary, args.Length > 3 ? args[3] : null)),
        ["camera-lens", var root, var scene, var output] => Guard(() => CameraLensCommand(root, scene, output)),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Animation scenes and story:");
        Console.WriteLine("  rageforge cutscene-events <gameRoot> <outDir> [sceneRegex]  Timeline events of the cutscene scene files (cuts, clips, audio, music, screens, lights, fades, subtitles)");
        Console.WriteLine("  rageforge anim-scenes <gameRoot> <outDir> [archive]        Anim scene dictionaries, standalone scenes and streaming prefetch manifests (+ camera GeoJSON)");
        Console.WriteLine("  rageforge move-networks <gameRoot> <outDir> [archive]      Version 19 move networks: parameters, state machines, transitions, node graphs");
        Console.WriteLine("  rageforge recordings <gameRoot> <outDir> [archive]         Waypoint recordings and driving corridor splines (+ GeoJSON)");
        Console.WriteLine("  rageforge story-layouts <gameRoot> <outDir> [archive]      Mission layouts: per stage peds, vehicles, objects, markers, volumes, spheres");
        Console.WriteLine("  rageforge story-names <gameRoot> [--tags]                  Mission and arc names from the flow tags, story order and chapters from the flow graph");
        Console.WriteLine("  rageforge cutscenes <gameRoot> [nameRegex] [--cast regex]  Cutscene catalogue: scenes, section dictionaries, cast handles");
        Console.WriteLine("  rageforge clips <gameRoot> <dictionary> [clipRegex]        Clips of a clip dictionary (anim.rpf name or cin@scene)");
        Console.WriteLine("  rageforge camera-lens <gameRoot> <cin@scene> <out.json>    Camera clips of a scene sampled per frame with field of view, f-number and focus distance");
    }

    private static string? Option(string[] args, string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

    private static int Guard(Func<int> run)
    {
        try
        {
            return run();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or RegexParseException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static IReadOnlyList<IndexEntry>? Index(string root)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count > 0) return index;
        Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first.");
        return null;
    }

    private static void Write(string path, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Pretty), new UTF8Encoding(false));
    }

    private static void WriteLines<T>(string path, IEnumerable<T> rows) =>
        File.WriteAllLines(path, rows.Select(r => JsonSerializer.Serialize(r, Line)), new UTF8Encoding(false));

    private static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value, Pretty));

    private static Regex? Pattern(string? p) => p is null ? null : new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static int CutsceneEventsCommand(string root, string output, string? scene)
    {
        if (Index(root) is not { } index) return 1;
        var started = DateTime.UtcNow;
        var catalog = Cutscenes.Load(root, index, GameIndexer.DefaultIndexDir);
        var re = Pattern(scene);
        var scenes = CutsceneEvents.Scan(root, index, catalog, re is null ? null : re.IsMatch);
        var types = scenes.SelectMany(s => s.Events).GroupBy(e => e.Kind).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());
        var screens = scenes.SelectMany(s => s.Events).Where(e => e.Mode is not null).GroupBy(e => e.Mode!).ToDictionary(g => g.Key, g => g.Count());
        var totals = new { sceneFiles = scenes.Count, events = scenes.Sum(s => s.Events.Count), types = types.Count, screenModes = screens };
        string file = Path.Combine(output, "cutscene_events", "events.json");
        Write(file, new { totals, eventTypes = types, scenes = scenes.Select(s => new { file = s.File, scenes = s.Scenes, counts = s.Counts, events = s.Events }) });
        Print(new { ok = true, totals, topEventTypes = types.Take(15), file, seconds = (DateTime.UtcNow - started).TotalSeconds });
        return 0;
    }

    private static int AnimScenesCommand(string root, string output, string archive)
    {
        if (Index(root) is not { } index) return 1;
        var scan = AnimScenes.Scan(root, index, archive);
        string dir = Path.Combine(output, "anim_scenes");
        Directory.CreateDirectory(dir);
        WriteLines(Path.Combine(dir, "scenes.jsonl"), scan.Files);
        WriteLines(Path.Combine(dir, "prefetch.jsonl"), scan.Prefetches);
        var features = scan.Prefetches.Select(p => (p, coords: p.Sections.SelectMany(s => s.Steps).Where(s => s.Camera.Any(c => MathF.Abs(c) > 1e-4f) && s.Camera.All(float.IsFinite)).Select(s => s.Camera).ToList()))
            .Where(x => x.coords.Count > 0)
            .Select(x => new
            {
                type = "Feature",
                geometry = x.coords.Count == 1 ? (object)new { type = "Point", coordinates = x.coords[0] } : new { type = "LineString", coordinates = x.coords },
                properties = new { offset = x.p.Offset, scene = x.p.Scene, duration = x.p.Duration, sections = x.p.Sections.Count, steps = x.p.Sections.Sum(s => s.Steps.Count), uniqueAssets = x.p.UniqueAssets, balanced = x.p.Balanced, cameraPathLength = x.p.CameraPathLength },
            }).ToList();
        Write(Path.Combine(dir, "prefetch_cameras.geojson"), new { type = "FeatureCollection", features });
        var scenes = scan.Files.SelectMany(f => f.Scenes).ToList();
        var summary = new
        {
            archive,
            dictionaryFiles = scan.Files.Count(f => f.Kind == "dictionary"),
            dictionaryScenes = scan.Files.Where(f => f.Kind == "dictionary").Sum(f => f.Scenes.Count),
            standaloneScenes = scan.Files.Count(f => f.Kind == "scene"),
            scenes = scenes.Count,
            entities = scenes.Sum(s => s.Entities.Total),
            peds = scenes.Sum(s => s.Entities.Peds),
            objects = scenes.Sum(s => s.Entities.Objects),
            cameras = scenes.Sum(s => s.Entities.Cameras),
            vehicles = scenes.Sum(s => s.Entities.Vehicles),
            sections = scenes.Sum(s => s.Sections),
            events = scenes.Sum(s => s.Events),
            withOrigin = scenes.Count(s => s.Origin is not null),
            eventsByKind = scenes.SelectMany(s => s.EventsByKind).GroupBy(k => k.Key).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)),
            prefetchFiles = scan.Prefetches.Count,
            prefetchSections = scan.Prefetches.Sum(p => p.Sections.Count),
            prefetchSteps = scan.Prefetches.Sum(p => p.Sections.Sum(s => s.Steps.Count)),
            prefetchLoads = scan.Prefetches.Sum(p => p.ChannelLoads.Sum()),
            prefetchUnloads = scan.Prefetches.Sum(p => p.ChannelUnloads.Sum()),
            prefetchBalanced = scan.Prefetches.Count(p => p.Balanced),
            prefetchChannelLoads = AnimScenes.Channels.Select((c, i) => (c.Name, i)).ToDictionary(x => x.Name, x => scan.Prefetches.Sum(p => p.ChannelLoads[x.i])),
            prefetchCameraKm = Math.Round(scan.Prefetches.Sum(p => (double)p.CameraPathLength) / 1000, 2),
            failures = scan.Failures,
        };
        Write(Path.Combine(dir, "summary.json"), summary);
        Print(summary);
        return 0;
    }

    private static int MoveNetworksCommand(string root, string output, string archive)
    {
        if (Index(root) is not { } index) return 1;
        var dictionaries = new Dictionary<uint, string>();
        foreach (var d in AnimationCatalog.Load(root, index, GameIndexer.DefaultIndexDir).Dictionaries)
            dictionaries.TryAdd(Joaat.Hash(d.Name.ToLowerInvariant()), d.Name);
        var entries = index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Bin && e.Sub == MoveNetworks.SubTag).ToList();
        var files = new List<(IndexEntry Entry, MoveFile File)>();
        int failed = 0;
        foreach (var e in entries)
        {
            try
            {
                files.Add((e, MoveNetworks.Parse(e.ReadAll(Path.Combine(root, e.Archive)), dictionaries)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
                failed++;
            }
        }
        string dir = Path.Combine(output, "move_networks");
        Directory.CreateDirectory(dir);
        WriteLines(Path.Combine(dir, "networks.jsonl"), files.Select(f => new { archive = f.Entry.Archive, offset = $"{f.Entry.Offset:x}", f.File.Bytes, f.File.Networks }));
        var networks = files.SelectMany(f => f.File.Networks).ToList();
        var nodes = networks.SelectMany(n => n.Nodes).ToList();
        var summary = new
        {
            archive,
            files = entries.Count,
            parsed = files.Count,
            failed,
            bytes = files.Sum(f => (long)f.File.Bytes),
            networks = networks.Count,
            inlineSubnetworks = networks.Count - files.Count,
            requests = networks.Sum(n => n.Requests.Count),
            flags = networks.Sum(n => n.Flags.Count),
            parameters = networks.Sum(n => n.Parameters.Count),
            nodes = nodes.Count,
            stateMachines = nodes.Count(n => n.Type == 1),
            inlineStateMachines = nodes.Count(n => n.Type == 3),
            motionTrees = nodes.Count(n => n.Type == 22),
            transitions = nodes.Sum(n => n.Transitions.Count),
            entryRules = nodes.Sum(n => n.EntryRules.Count),
            signalBlocks = nodes.Sum(n => n.SignalBlocks ?? 0),
            staticClips = nodes.Count(n => n.Clip is { Source: not "param" }),
            parameterClips = nodes.Count(n => n.Clip is { Source: "param" }),
            namedClipDictionaries = nodes.Count(n => n.Clip?.DictionaryName is not null),
            edgeErrors = networks.Sum(n => n.EdgeErrors),
            nodeTypes = nodes.GroupBy(n => $"{n.Type}:{n.TypeName}").OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count()),
            parameterKinds = networks.SelectMany(n => n.Parameters).GroupBy(p => p.KindName).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count()),
        };
        Write(Path.Combine(dir, "summary.json"), summary);
        Print(summary);
        return 0;
    }

    private static int RecordingsCommand(string root, string output, string archive)
    {
        if (Index(root) is not { } index) return 1;
        var (waypoints, corridors) = Recordings.Scan(root, index, archive);
        string dir = Path.Combine(output, "recordings");
        Directory.CreateDirectory(dir);
        WriteLines(Path.Combine(dir, "waypoints.jsonl"), waypoints);
        WriteLines(Path.Combine(dir, "corridors.jsonl"), corridors);
        var features = new List<object>();
        foreach (var w in waypoints.Where(w => w.Waypoints.Count >= 2))
            features.Add(new { type = "Feature", geometry = new { type = "LineString", coordinates = w.Waypoints.Select(p => p.Position) }, properties = new { kind = "waypoint_recording", entry = w.Entry, routeFlags = w.RouteFlags, waypoints = w.Waypoints.Count, length = w.Length, maxSpeed = w.MaxSpeed } });
        foreach (var c in corridors)
            foreach (var s in c.Segments)
            {
                if (s.Slices.Count >= 2)
                {
                    features.Add(new { type = "Feature", geometry = new { type = "LineString", coordinates = s.Slices.Select(x => x.Center) }, properties = new { kind = "corridor_centerline", entry = c.Entry, segment = s.Name, slices = s.Slices.Count, length = s.Length, minWidth = s.MinWidth, maxWidth = s.MaxWidth, closed = c.Closed } });
                    var ring = s.Slices.Select(x => x.Left).Concat(s.Slices.Reverse().Select(x => x.Right)).Append(s.Slices[0].Left).ToList();
                    features.Add(new { type = "Feature", geometry = new { type = "Polygon", coordinates = new[] { ring } }, properties = new { kind = "corridor_ribbon", entry = c.Entry, segment = s.Name, slices = s.Slices.Count } });
                }
                foreach (var e in s.Events)
                    features.Add(new { type = "Feature", geometry = new { type = "Point", coordinates = e.Position }, properties = new { kind = "corridor_event", entry = c.Entry, segment = s.Name, eventKind = e.Kind, name = e.Name, sliceStart = e.SliceStart, sliceEnd = e.SliceEnd, speedLimit = e.SpeedLimit } });
            }
        Write(Path.Combine(dir, "recordings.geojson"), new { type = "FeatureCollection", features });
        var summary = new
        {
            archive,
            waypointRecordings = waypoints.Count,
            waypoints = waypoints.Sum(w => w.Waypoints.Count),
            assistPoints = waypoints.Sum(w => w.Assists.Count),
            waypointLength = Math.Round(waypoints.Sum(w => (double)w.Length), 1),
            corridorSplines = corridors.Count,
            corridorSegments = corridors.Sum(c => c.Segments.Count),
            corridorSlices = corridors.Sum(c => c.Segments.Sum(s => s.Slices.Count)),
            corridorEvents = corridors.Sum(c => c.Segments.Sum(s => s.Events.Count)),
            corridorLinks = corridors.Sum(c => c.Links.Count),
            corridorLength = Math.Round(corridors.Sum(c => (double)c.Length), 1),
            eventKinds = corridors.SelectMany(c => c.Segments).SelectMany(s => s.Events).GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count()),
        };
        Write(Path.Combine(dir, "summary.json"), summary);
        Print(summary);
        return 0;
    }

    private static Dictionary<uint, string> ModelNames(IReadOnlyList<IndexEntry> index)
    {
        var names = new Dictionary<uint, string>();
        foreach (var e in index)
        {
            if (e.Tag is not ("dr" or "ft" or "dd") || e.Name.Length < 2) continue;
            string low = e.Name.ToLowerInvariant();
            names.TryAdd(Joaat.Hash(low), low);
            foreach (var suffix in (string[])["_hi", "_mid"])
                if (low.EndsWith(suffix, StringComparison.Ordinal)) names.TryAdd(Joaat.Hash(low[..^suffix.Length]), low[..^suffix.Length]);
        }
        return names;
    }

    private static int StoryLayoutsCommand(string root, string output, string archive)
    {
        if (Index(root) is not { } index) return 1;
        var (layouts, scanned) = StoryLayouts.Scan(root, index, archive, ModelNames(index));
        string dir = Path.Combine(output, "story_layouts");
        Directory.CreateDirectory(dir);
        WriteLines(Path.Combine(dir, "layouts.jsonl"), layouts);
        var all = layouts.SelectMany(l => l.Placements).ToList();
        var summary = new
        {
            archive,
            psoScanned = scanned,
            layouts = layouts.Count,
            stages = layouts.Sum(l => l.Stages.Count),
            groups = layouts.Sum(l => l.Groups.Count),
            placements = all.GroupBy(p => p.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
            named = all.Where(p => p.ModelName is not null).GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => g.Count()),
            uniqueModels = all.Where(p => p.Model is not null and not "00000000").GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => g.Select(p => p.Model).Distinct().Count()),
            uniqueOutfits = all.Where(p => p.Outfit is not null).Select(p => p.Outfit).Distinct().Count(),
        };
        Write(Path.Combine(dir, "summary.json"), summary);
        Print(summary);
        return 0;
    }

    private static int StoryNamesCommand(string root, bool withTags)
    {
        if (Index(root) is not { } index) return 1;
        var catalog = Cutscenes.Load(root, index, GameIndexer.DefaultIndexDir);
        var missions = StoryFlow.MissionIds(catalog.Scenes.Select(SceneCast.SceneOf));
        var tags = StoryFlow.ReadTags(root, index);
        var names = StoryFlow.MatchNames(tags, missions);
        var entries = StoryFlow.ReadOrder(root, index);
        var order = entries is null ? null : StoryFlow.MatchOrder(entries, missions);
        Print(new
        {
            ok = true,
            missionsInScenes = missions.Count,
            tags = tags.Count,
            namedMissions = names.Missions.Count,
            namedArcs = names.Arcs.Count,
            flowEntries = entries?.Count,
            orderedMissions = order?.Sequence.Count,
            mainMissions = order?.MainCount,
            sideMissions = order?.SideCount,
            arcs = names.Arcs,
            missions = names.Missions,
            storyOrder = order?.Sequence.Select(m => new { m.Rank, m.MainRank, m.Chapter, m.ChapterLabel, m.Mission, m.Main, label = names.Label(m.Mission), m.Step, m.Depth, m.SubDepth }),
            flowTags = withTags ? tags : null,
        });
        return 0;
    }

    private static int CutscenesCommand(string root, string? name, string? cast)
    {
        if (Index(root) is not { } index) return 1;
        var catalog = Cutscenes.Load(root, index, GameIndexer.DefaultIndexDir);
        var re = Pattern(name);
        var castRe = Pattern(cast);
        var parts = catalog.Dictionaries.Where(d => Cutscenes.IsPart(d.Name)).ToList();
        var rows = new List<object>();
        foreach (var scene in catalog.Scenes.Where(s => re is null || re.IsMatch(s)))
        {
            var d = catalog.Dictionaries.First(x => x.Name.Equals(scene, StringComparison.OrdinalIgnoreCase));
            List<string>? handles = null;
            if (castRe is not null)
            {
                var clips = ClipDictionary.Parse(d.Entry.Load(Path.Combine(root, d.Entry.Archive), withGfx: false));
                handles = clips is null ? [] : [.. clips.Clips.Select(c => SceneCast.HandleOf(c.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
                if (!handles.Any(castRe.IsMatch)) continue;
            }
            var (mission, stage, number) = StoryFlow.MissionStage(SceneCast.SceneOf(scene));
            rows.Add(new
            {
                scene,
                mission,
                stage = stage switch { 0 => "intro", 2 => "outro", _ => "mid" },
                number,
                variantOf = SceneCast.ParentScene(SceneCast.SceneOf(scene)) is var p && p != SceneCast.SceneOf(scene) ? p : null,
                sections = parts.Count(x => x.Name.StartsWith(scene + "-", StringComparison.OrdinalIgnoreCase)),
                animations = d.Animations.Length,
                cast = handles,
            });
        }
        Print(new { ok = true, dictionaries = catalog.Dictionaries.Count, scenes = catalog.Scenes.Count(), matches = rows.Count, list = rows });
        return 0;
    }

    private static ClipDictionary? OpenDictionary(string root, IReadOnlyList<IndexEntry> index, string name)
    {
        if (name.StartsWith("cin@", StringComparison.OrdinalIgnoreCase))
            return Cutscenes.Load(root, index, GameIndexer.DefaultIndexDir).Open(name);
        var catalog = AnimationCatalog.Load(root, index, GameIndexer.DefaultIndexDir);
        return catalog.Dictionaries.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } d ? catalog.Open(d) : null;
    }

    private static int ClipsCommand(string root, string dictionary, string? filter)
    {
        if (Index(root) is not { } index) return 1;
        if (OpenDictionary(root, index, dictionary) is not { } dict)
        {
            Console.Error.WriteLine($"No clip dictionary '{dictionary}'.");
            return 1;
        }
        var re = Pattern(filter);
        var names = NameDictionary.Current;
        var clips = dict.Clips.Where(c => re is null || re.IsMatch(c.Name)).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(c =>
        {
            var tracks = c.Bindings.SelectMany(b => b.Animation.Tracks).Select(t => (t.Bone, t.Kind)).Distinct().ToList();
            return new
            {
                name = c.Name,
                hash = c.Hash.ToString("x8"),
                duration = c.Duration,
                bindings = c.Bindings.Count,
                sections = c.Bindings.Select(b => b.Offset).Distinct().Count(),
                missingWindows = c.Pending.Count,
                tracks = tracks.Count,
                bones = tracks.Where(t => t.Bone != 0).Select(t => t.Bone).Distinct().Count(),
                kinds = tracks.GroupBy(t => TrackKinds.Name(t.Kind)).ToDictionary(g => g.Key, g => g.Count()),
                facialControls = RageForge.Gta6.Peds.FacialControls.Of(c),
            };
        }).ToList();
        Print(new { ok = true, dictionary = dict.Name, clipCount = dict.Clips.Count, animations = dict.Animations.Count, matches = clips.Count, clips });
        return 0;
    }

    private static int CameraLensCommand(string root, string scene, string output)
    {
        if (Index(root) is not { } index) return 1;
        if (OpenDictionary(root, index, scene) is not { } dict)
        {
            Console.Error.WriteLine($"No clip dictionary '{scene}'.");
            return 1;
        }
        var cameras = new List<object>();
        foreach (var clip in dict.Clips.Where(ClipSampler.IsCamera))
        {
            var pose = ClipSampler.SampleTracks(clip, t => t.Kind is TrackKinds.CameraTranslation or TrackKinds.CameraRotation);
            var lens = ClipSampler.SampleLens(clip);
            var times = pose.Concat(lens).SelectMany(t => t.Times).Select(t => MathF.Round(t * 30) / 30).Distinct().Order().ToList();
            var position = pose.FirstOrDefault(t => t.Kind == TrackKinds.CameraTranslation);
            var rotation = pose.FirstOrDefault(t => t.Kind == TrackKinds.CameraRotation);
            var frames = times.Select(t =>
            {
                var l = ClipSampler.Lens(lens, t);
                var p = position is null ? (System.Numerics.Vector4?)null : ClipSampler.Evaluate(position, t);
                var q = rotation is null ? (System.Numerics.Vector4?)null : ClipSampler.Evaluate(rotation, t);
                return new
                {
                    time = t,
                    position = p is { } pv ? new[] { pv.X, pv.Y, pv.Z } : null,
                    rotation = q is { } qv ? new[] { qv.X, qv.Y, qv.Z, qv.W } : null,
                    fieldOfView = l?.FieldOfView,
                    fNumber = l?.FNumber,
                    focusDistance = l?.FocusDistance,
                };
            }).ToList();
            cameras.Add(new { clip = clip.Name, duration = clip.Duration, lensTracks = lens.Select(t => TrackKinds.Name(t.Kind)), frames });
        }
        Write(output, new { dictionary = dict.Name, cameras });
        Print(new { ok = true, dictionary = dict.Name, cameras = cameras.Count, file = output });
        return 0;
    }
}
