/* RAGEFORGE - Vehicle Lights */

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record LampStep(float Offset, uint Flash);

public sealed record Lamp(uint Bone, IReadOnlyList<LampStep> Steps);

public sealed record LightPattern(uint Name, uint Slot, float Speed, ulong Clock, IReadOnlyList<Lamp> Lamps);

public sealed class VehicleLights
{
    public const uint PatternStruct = 0x0f93517e;
    public const uint PatternLamps = 0xd3d4919b;
    public const uint PatternSpeed = 0x699dd4d9;
    public const uint PatternClock = 0x1b953013;
    public const uint LampBone = 0x395039a9;
    public const uint LampSteps = 0xa478703e;
    public const uint StepOffset = 0xa13c79ef;
    private static readonly uint[] StepFlash = [0x5b92fa4b, 0xfc46055f];
    public const uint PartStruct = 0x0caef606;
    public const uint PartList = 0x61e1e572;
    public const uint LinkStruct = 0xda592d57;
    public const uint LinkPatterns = 0x1ff6a884;
    public const int TrackPitch = 12;
    public const double PixelsPerSecond = 30.0;

    public required IReadOnlyDictionary<uint, LightPattern> Patterns { get; init; }
    public required IReadOnlyDictionary<uint, uint[]> Parts { get; init; }
    public required IReadOnlyDictionary<uint, uint[]> Links { get; init; }
    public required IReadOnlyList<HashSet<uint>> Packs { get; init; }

    private static string K(uint h) => FieldNames.Of(h);
    private static string K(string name) => FieldNames.Of(FieldNames.Hash(name));

    public static LightPattern ReadPattern(JsonObject o)
    {
        var lamps = MetaJson.Items(o[K(PatternLamps)]).OfType<JsonObject>().Select(l => new Lamp(MetaJson.U(l[K(LampBone)]) ?? 0,
            [.. MetaJson.Items(l[K(LampSteps)]).OfType<JsonObject>().Select(s => new LampStep(MetaJson.F(s[K(StepOffset)]) ?? 0,
                StepFlash.Select(h => MetaJson.U(s[K(h)])).FirstOrDefault(x => x is not null) ?? 0))])).ToList();
        return new LightPattern(MetaJson.U(o[K("name")]) ?? 0, MetaJson.U(o[K("slot")]) ?? 0, MetaJson.F(o[K(PatternSpeed)]) ?? 1f, MetaJson.U64Of(o[K(PatternClock)]) ?? 0, lamps);
    }

    public static VehicleLights Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var patterns = new ConcurrentDictionary<uint, LightPattern>();
        var parts = new ConcurrentDictionary<uint, uint[]>();
        var links = new ConcurrentDictionary<uint, uint[]>();
        var packs = new ConcurrentBag<HashSet<uint>>();
        byte[] marker = BitConverter.GetBytes(PatternStruct), link = BitConverter.GetBytes(LinkStruct);
        Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive is "packs.rpf" or "data.rpf"), e =>
        {
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                if (r.Sys.AsSpan().IndexOf(marker) < 0 && r.Sys.AsSpan().IndexOf(link) < 0) return;
                var json = new MetaJson(new MetaReader(r));
                var own = new HashSet<uint>();
                foreach (var o in json.All(PatternStruct))
                {
                    var p = ReadPattern(o);
                    patterns.TryAdd(p.Name, p);
                    own.Add(p.Name);
                }
                foreach (var o in json.All(PartStruct))
                {
                    var list = MetaJson.Items(o[K(PartList)]).Select(MetaJson.U).OfType<uint>().ToArray();
                    if (list.Length > 0 && MetaJson.U(o[K("name")]) is { } name) parts.TryAdd(name, list);
                }
                foreach (var o in json.All(LinkStruct))
                {
                    var list = MetaJson.Items(o[K(LinkPatterns)]).Select(MetaJson.U).OfType<uint>().ToArray();
                    if (list.Length > 0 && MetaJson.U(o[K("name")]) is { } name) links.TryAdd(name, list);
                }
                if (e.Archive == "packs.rpf" && own.Count > 0) packs.Add(own);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or FormatException) { }
        });
        return new VehicleLights { Patterns = patterns, Parts = parts, Links = links, Packs = [.. packs] };
    }

    public List<LightPattern> For(VehicleData data, uint model)
    {
        var names = new HashSet<uint>();
        foreach (var c in data.ConfigurationsOf(model))
            foreach (uint part in c.Parts)
                if (Parts.TryGetValue(part, out var mods))
                    foreach (uint m in mods)
                        if (Links.TryGetValue(m, out var list))
                            names.UnionWith(list);
        return [.. names.Where(Patterns.ContainsKey).Select(n => Patterns[n]).OrderBy(p => p.Name)];
    }

    public static float Phase(LightPattern pattern, LampStep step, double seconds, int width = 256)
    {
        double x = (seconds * pattern.Speed + step.Offset) * PixelsPerSecond;
        return (float)(x % width / width);
    }
}
