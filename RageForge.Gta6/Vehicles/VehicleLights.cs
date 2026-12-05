/* RAGEFORGE - Vehicle Lights */

using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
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
        double speed = pattern.Speed > 0 && float.IsFinite(pattern.Speed) ? pattern.Speed : 1;
        double x = (seconds * speed - step.Offset) * PixelsPerSecond;
        x %= width;
        if (x < 0) x += width;
        return (float)(x / width);
    }

    public static ISirenVoice? Voice { get; set; }

    public static int Attach(IEnumerable<DecodedMesh> meshes, LightPattern pattern, LightAtlas atlas, Skeleton? skeleton)
    {
        var lamps = pattern.Lamps.Take(PaintFinish.MaxLamps).ToList();
        var index = new Dictionary<uint, int>();
        for (int i = 0; i < lamps.Count; i++) index.TryAdd(lamps[i].Bone, i);
        if (index.Count == 0) return 0;
        var finish = new PaintFinish { Painted = false, Lamps = t => [.. lamps.Select(l => atlas.Sample(pattern, l, t))] };
        int attached = 0;
        foreach (var m in meshes)
        {
            int n = m.Positions.Count;
            if (m.Joints is not { } joints || joints.Length != 4 * n || m.Weights is not { } weights || weights.Length != 4 * n) continue;
            List<Vec2>? channels = null;
            for (int v = 0; v < n; v++)
            {
                int best = 0;
                for (int k = 1; k < 4; k++)
                    if (weights[4 * v + k] > weights[4 * v + best]) best = k;
                int j = joints[4 * v + best];
                uint? tag = m.BonePalette is { } palette ? j < palette.Length ? palette[j] : null : skeleton is not null && j < skeleton.Bones.Count ? skeleton.Bones[j].NameHash : null;
                if (tag is not { } t || !index.TryGetValue(t, out int lamp)) continue;
                channels ??= [.. Enumerable.Repeat(new Vec2(0, 0), n)];
                channels[v] = new Vec2(-(lamp + 1), 0);
            }
            if (channels is null) continue;
            m.PaintChannels = channels;
            m.Paint = m.Paint is { Painted: true } painted ? painted with { Lamps = finish.Lamps } : finish;
            attached++;
        }
        return attached;
    }

    public IReadOnlyList<LightPattern> PackOf(VehicleData data, uint model)
    {
        var linked = For(data, model).Select(p => p.Name).ToHashSet();
        return [.. Packs.Where(p => p.Overlaps(linked)).SelectMany(p => p).Distinct().Where(Patterns.ContainsKey).Select(n => Patterns[n]).OrderBy(p => p.Name)];
    }
}

public interface ISirenVoice
{
    void Start(uint model, LightPattern pattern);

    void Stop(uint model);
}

public sealed class LightAtlas
{
    public const int LoopRow = 2;

    private readonly float[] _rgb;

    public int Width { get; }
    public int Height { get; }

    public LightAtlas(byte[] rgba, int width, int height)
    {
        Width = width;
        Height = height;
        _rgb = new float[3 * width * height];
        for (int i = 0; i < width * height && 4 * i + 2 < rgba.Length; i++)
            for (int k = 0; k < 3; k++)
            {
                float x = rgba[4 * i + k] / 255f;
                _rgb[3 * i + k] = x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
            }
    }

    public static LightAtlas? Load(TextureCatalog catalog, ulong clock) =>
        clock != 0 && catalog.Decode(clock) is { } t && t.Width > 0 ? new LightAtlas(t.Rgba, (int)t.Width, (int)t.Height) : null;

    public int Tracks => Height / VehicleLights.TrackPitch;

    public Vector3 Sample(uint track, double seconds, float speed, float offset)
    {
        if (track == 0 || Width == 0) return Vector3.Zero;
        long fromBottom = track * (long)VehicleLights.TrackPitch + LoopRow;
        if (fromBottom >= Height) return Vector3.Zero;
        int y = Height - 1 - (int)fromBottom;
        double s = speed > 0 && float.IsFinite(speed) ? speed : 1;
        double o = float.IsFinite(offset) ? offset : 0;
        double px = (seconds * s - o) * VehicleLights.PixelsPerSecond % Width;
        if (px < 0) px += Width;
        int x0 = (int)Math.Floor(px) % Width, x1 = (x0 + 1) % Width;
        float f = (float)(px - Math.Floor(px));
        var a = new Vector3(_rgb[3 * (y * Width + x0)], _rgb[3 * (y * Width + x0) + 1], _rgb[3 * (y * Width + x0) + 2]);
        var b = new Vector3(_rgb[3 * (y * Width + x1)], _rgb[3 * (y * Width + x1) + 1], _rgb[3 * (y * Width + x1) + 2]);
        return Vector3.Lerp(a, b, f);
    }

    public Vector3 Sample(LightPattern pattern, Lamp lamp, double seconds)
    {
        var result = Vector3.Zero;
        foreach (var step in lamp.Steps) result = Vector3.Max(result, Sample(step.Flash, seconds, pattern.Speed, step.Offset));
        return result;
    }

    public IReadOnlyList<(uint Bone, Vector3[] Frames)> Bake(LightPattern pattern, double seconds, int frames)
    {
        var result = new List<(uint, Vector3[])>();
        foreach (var lamp in pattern.Lamps)
        {
            var f = new Vector3[frames];
            for (int i = 0; i < frames; i++) f[i] = Sample(pattern, lamp, seconds * i / frames);
            result.Add((lamp.Bone, f));
        }
        return result;
    }
}
