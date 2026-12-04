/* RAGEFORGE - Cutscene Events */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Anim;

public sealed record SceneEvent(string Kind, uint Struct, float Start, float End, string? Entity)
{
    public string? CutName { get; init; }
    public string? ClipDictionary { get; init; }
    public string? ClipName { get; init; }
    public float? BlendIn { get; init; }
    public float? BlendOut { get; init; }
    public float? Rate { get; init; }
    public string? Sound { get; init; }
    public string? SoundKind { get; init; }
    public string? Channel { get; init; }
    public float[]? Position { get; init; }
    public float[]? Direction { get; init; }
    public string? Music { get; init; }
    public string? Mode { get; init; }
    public string? TargetSlot { get; init; }
    public string? Movie { get; init; }
    public float? MovieOffset { get; init; }
    public bool? Loop { get; init; }
    public string? TextureFile { get; init; }
    public float? RotationDegrees { get; init; }
    public string? TextureDictionary { get; init; }
    public string? Texture { get; init; }
    public string? Material { get; init; }
    public string? Colour { get; init; }
    public float? Intensity { get; init; }
    public float? FadeIn { get; init; }
    public float? FadeOut { get; init; }
    public string? Target { get; init; }
    public string? Label { get; init; }
    public string? Speaker { get; init; }
}

public sealed record SceneEvents(string File, IReadOnlyList<string> Scenes, IReadOnlyList<SceneEvent> Events)
{
    public IReadOnlyDictionary<string, int> Counts => Events.GroupBy(e => e.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());
}

public static class CutsceneEvents
{
    public const uint Section = 0x64e8ac67;
    public const uint SectionEvents = 0xdb012f3b;
    public const uint EventList = 0xeed7e46f;
    public const uint EventChildren = 0x88095688;
    public const uint EventStart = 0x929db78d;
    public const uint EventEnd = 0x2b30c60b;
    public const uint EntityMember = 0x395039a9;
    public const uint EntityStruct = 0xed16c5b0;
    public const uint EntityId = 0xc3c9224b;

    public const uint CameraCut = 0x275c0161;
    public const uint PlayCameraAnim = 0x4591b45b;
    public const uint PlayAnim = 0x0cb4f193;
    public const uint PlayFacialAnim = 0xf41a59b9;
    public const uint Subtitle = 0x2e338a28;
    public const uint AudioTrigger = 0xfb8e1394;
    public const uint Music = 0xc422913a;
    public const uint ScreenOverride = 0x1e27ae1b;
    public const uint ScreenOverrideData = 0xe9e8e1af;
    public const uint Light = 0xfc7e63d7;
    public const uint Fade = 0xfca61c6d;
    public const uint HideEntity = 0xa55010a3;
    public const uint FireWeapon = 0x9d90073c;

    private const uint CutName = 0x9ae694cf;
    private const uint ClipMember = 0xe71bd32a;
    private const uint ClipStruct = 0x24749343;
    private const uint ClipDict = 0x25de16df;
    private const uint ClipName = 0x24fc8f24;
    private const uint BlendIn = 0x5cd0ccd2;
    private const uint BlendOut = 0x393316d9;
    private const uint Rate = 0x7e68c088;
    private const uint SoundHash = 0x93ccb562;
    private const uint SoundKind = 0x916bc3cb;
    private const uint SoundChannel = 0x8c733d8d;
    private const uint SoundPosition = 0x0c928991;
    private const uint MusicHash = 0xfa288610;
    private const uint ScreenData = 0xd40d4130;
    private const uint MovieName = 0x2c1b548c;
    private const uint MovieOffset = 0x8bdef590;
    private const uint SlotWrap = 0xd565a11c;
    private const uint SlotStruct = 0x256af30f;
    private const uint SlotId = 0x1a3aa17a;
    private const uint DictionaryTexture = 0xe842b446;
    private const uint TextureFileHash = 0x495e253b;
    private const uint TextureRotation = 0x621b14c5;
    private const uint DictionaryAsset = 0x9ab2e19a;
    private const uint ScreenMaterial = 0x11867b6f;
    private const uint ShouldLoop = 0xeda004bc;
    private const uint LightPosition = 0x06fb02f2;
    private const uint LightDirection = 0xf9565146;
    private const uint FadeColour = 0x69d919fb;
    private const uint FadeInTime = 0x098ce013;
    private const uint FadeOutTime = 0x938693b5;
    private const uint WeaponTarget = 0x8138e2ac;
    private const uint WeaponTargetPosition = 0x2e034ec5;
    private const uint SubtitleLabel = 0x14ff380c;
    private const uint SubtitleSpeaker = 0x97bfdfda;

    private static readonly Dictionary<uint, string> Kinds = new()
    {
        [CameraCut] = "CameraCut", [PlayCameraAnim] = "PlayCameraAnim", [PlayAnim] = "PlayAnim", [PlayFacialAnim] = "PlayFacialAnim",
        [Subtitle] = "Subtitle", [AudioTrigger] = "AudioTrigger", [Music] = "Music", [ScreenOverride] = "ScreenOverride", [Light] = "Light",
        [Fade] = "Fade", [HideEntity] = "HideEntity", [FireWeapon] = "FireWeapon", [0xb87279b4] = "Tag", [0x0bf25e8e] = "Exposure",
        [0x9c569608] = "Conditional", [0x1c5972af] = "Variation", [0xd6f95e50] = "Breakout", [0xed02622f] = "SetString",
        [0x820d3c93] = "PedDamage", [0xceb6adc1] = "Decal", [0xf6ca727d] = "FixupEntity", [0x7fb1f489] = "Unload", [0xbbb072d1] = "SetInt",
    };

    public static string KindName(uint structName) => Kinds.TryGetValue(structName, out var n) ? n : structName.ToString("x8");

    public static List<(uint Struct, int Offset, float Delay)> Walk(SceneMeta m, int list, float delay = 0, int depth = 0, List<(uint, int, float)>? into = null, HashSet<int>? seen = null)
    {
        into ??= [];
        seen ??= [];
        if (depth >= 16 || !seen.Add(list) || m.PointerArray(EventList, list) is not var (count, at)) return into;
        for (int i = 0; i < count && at + 8 * (i + 1) <= m.Sys.Length; i++)
        {
            if (m.Pointer(at + 8 * i) is not var (h, e)) continue;
            into.Add((h, e, delay));
            if (m.Member(h, EventChildren) is { } children && (children.Type & 0xff) == 0x07 && m.Pointer(e + children.Offset) is var (lh, lo) && lh is EventList or 0)
                Walk(m, lo, delay + (m.F32(h, e, EventStart) ?? 0), depth + 1, into, seen);
        }
        return into;
    }

    public static SceneEvents Parse(string file, SceneMeta m, IReadOnlyList<string> scenes, IReadOnlyDictionary<uint, string> handles)
    {
        var raw = new List<(uint Struct, int Offset, float Delay)>();
        var seen = new HashSet<int>();
        if (m.Offset(Section, SectionEvents) is { } sectionEvents)
            foreach (var (_, h, p) in m.MapEntries())
                if (h == Section) Walk(m, p + sectionEvents, 0, 0, raw, seen);
        var events = new List<SceneEvent>();
        var done = new HashSet<int>();
        foreach (var (h, o, delay) in raw)
            if (done.Add(o)) events.Add(Decode(m, h, o, delay, handles));
        return new SceneEvents(file, scenes, [.. events.OrderBy(e => e.Start).ThenBy(e => e.Kind, StringComparer.Ordinal)]);
    }

    private static string? Entity(SceneMeta m, uint h, int o, uint member, IReadOnlyDictionary<uint, string> handles)
    {
        if (m.Member(h, member) is not { } mem) return null;
        uint sub = mem.Reference != 0 ? mem.Reference : EntityStruct;
        if (m.U32(sub, o + mem.Offset, EntityId) is not { } id || id == 0) return null;
        return handles.TryGetValue(id, out var n) ? n : id.ToString("x8");
    }

    private static string? Hash(uint? v) => v is { } x and not 0 ? x.ToString("x8") : null;

    private static float[]? Vec(Vector3? v) => v is { } x ? [x.X, x.Y, x.Z] : null;

    private static string Enum(SceneMeta m, uint h, int o, uint member)
    {
        if (m.Member(h, member) is not { } mem) return "0";
        uint v = m.Resource.U32(o + mem.Offset);
        if (mem.Reference != 0 && PlacementSchema.Enums(m.Resource).FirstOrDefault(e => e.Name == mem.Reference) is { Values: { } values })
        {
            foreach (var (name, value) in values)
                if ((uint)value == v) return Names.NameDictionary.Current.Lookup(name) ?? name.ToString("x8");
            if (v != 0 && values.Values.All(x => x > 0 && System.Numerics.BitOperations.IsPow2(x)))
            {
                var bits = values.Where(kv => (v & (uint)kv.Value) != 0).Select(kv => Names.NameDictionary.Current.Lookup(kv.Key) ?? kv.Key.ToString("x8")).ToList();
                if (bits.Count > 0) return string.Join('|', bits);
            }
        }
        return v.ToString();
    }

    private static SceneEvent Decode(SceneMeta m, uint h, int o, float delay, IReadOnlyDictionary<uint, string> handles)
    {
        var e = new SceneEvent(KindName(h), h, (m.F32(h, o, EventStart) ?? 0) + delay, (m.F32(h, o, EventEnd) ?? 0) + delay, Entity(m, h, o, EntityMember, handles));
        switch (h)
        {
            case CameraCut:
                return e with { CutName = (m.U32(h, o, CutName) ?? 0).ToString("x8") };
            case PlayAnim or PlayFacialAnim:
                {
                    string? dict = null, clip = null;
                    if (m.Member(h, ClipMember) is { } cm)
                    {
                        uint cs = cm.Reference != 0 ? cm.Reference : ClipStruct;
                        dict = Hash(m.U32(cs, o + cm.Offset, ClipDict));
                        clip = Hash(m.U32(cs, o + cm.Offset, ClipName));
                    }
                    return e with { ClipDictionary = dict, ClipName = clip, BlendIn = m.F32(h, o, BlendIn) ?? 0, BlendOut = m.F32(h, o, BlendOut) ?? 0, Rate = m.F32(h, o, Rate) ?? 1 };
                }
            case PlayCameraAnim:
                return e with { BlendIn = m.F32(h, o, BlendIn) ?? 0, BlendOut = m.F32(h, o, BlendOut) ?? 0, Rate = m.F32(h, o, Rate) ?? 1 };
            case AudioTrigger:
                return e with
                {
                    Sound = (m.U32(h, o, SoundHash) ?? 0).ToString("x8"), SoundKind = Enum(m, h, o, SoundKind), Channel = Enum(m, h, o, SoundChannel),
                    Position = Vec(m.Vec3(h, o, SoundPosition)) ?? [0, 0, 0],
                };
            case Music:
                return e with { Entity = null, Music = (m.U32(h, o, MusicHash) ?? 0).ToString("x8") };
            case ScreenOverride:
                {
                    if (m.Member(h, ScreenData) is not { } dm || m.Pointer(o + dm.Offset) is not var (dh, d)) return e with { Mode = "empty" };
                    uint s = dh != 0 ? dh : ScreenOverrideData;
                    string? movie = m.Text(s, d, MovieName);
                    ulong? file = m.U64(s, d, TextureFileHash) is { } f and not 0 ? f : null;
                    ulong? txd = m.U64(s, d, DictionaryAsset) is { } t and not 0 ? t : null;
                    uint? texture = m.U32(s, d, DictionaryTexture) is { } x and not 0 ? x : null;
                    string? slot = null;
                    if (m.Member(s, SlotWrap) is { } sm)
                        slot = Hash(m.U32(sm.Reference != 0 ? sm.Reference : SlotStruct, d + sm.Offset, SlotId));
                    string mode = movie is not null ? "movie" : file is not null ? "texture-file" : txd is not null || texture is not null ? "texture-dictionary" : "empty";
                    return e with
                    {
                        Mode = mode, TargetSlot = slot, Movie = movie,
                        MovieOffset = movie is null ? null : m.F32(s, d, MovieOffset), Loop = movie is null ? null : m.Bool(s, d, ShouldLoop),
                        TextureFile = file?.ToString("x16"), RotationDegrees = file is null ? null : m.F32(s, d, TextureRotation),
                        TextureDictionary = txd?.ToString("x16"), Texture = texture?.ToString("x8"), Material = Hash(m.U32(s, d, ScreenMaterial)),
                    };
                }
            case Light:
                return e with
                {
                    Position = Vec(m.Vec3(h, o, LightPosition)) ?? [0, 0, 0], Direction = Vec(m.Vec3(h, o, LightDirection)) ?? [0, 0, 0],
                    Colour = (m.U32(h, o, Joaat.Hash("colour")) ?? 0).ToString("x8"), Intensity = m.F32(h, o, Joaat.Hash("intensity")) ?? 0,
                };
            case Fade:
                return e with { Entity = null, Colour = (m.U32(h, o, FadeColour) ?? 0).ToString("x8"), FadeIn = m.F32(h, o, FadeInTime) ?? 0, FadeOut = m.F32(h, o, FadeOutTime) ?? 0 };
            case FireWeapon:
                return e with { Target = Entity(m, h, o, WeaponTarget, handles), Position = Vec(m.Vec3(h, o, WeaponTargetPosition)) ?? [0, 0, 0] };
            case Subtitle:
                return e with { Label = m.Text(h, o, SubtitleLabel), Speaker = Hash(m.U32(h, o, SubtitleSpeaker)) };
            default:
                return e;
        }
    }

    public static List<SceneEvents> Scan(string root, IReadOnlyList<IndexEntry> index, Cutscenes catalog, Func<string, bool>? filter = null)
    {
        var sceneNames = new Dictionary<uint, string>();
        var handles = new Dictionary<uint, string>();
        var dictionaries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in catalog.Dictionaries)
        {
            dictionaries.TryAdd(Joaat.Hash(d.Name.ToLowerInvariant()).ToString("x8"), d.Name);
            string scene = SceneCast.SceneOf(d.Name);
            if (Cutscenes.IsPart(scene)) scene = scene[..scene.LastIndexOf('-')];
            sceneNames.TryAdd(Joaat.Hash(scene), scene);
            sceneNames.TryAdd(Joaat.Hash(SceneCast.ParentScene(scene)), SceneCast.ParentScene(scene));
        }
        var bag = new ConcurrentBag<SceneEvents>();
        Parallel.ForEach(index.Where(e => e.Archive.StartsWith("pack/", StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Resource && e.Sub == "7a"), e =>
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                if (!SceneFile.Probe(r)) return;
                var m = new SceneMeta(r);
                var states = m.Reader.Objects(SceneFile.State).Select(o => m.Reader.U32(SceneFile.State, o, SceneFile.StateName) ?? 0).Where(h => h != 0).Distinct();
                var scenes = states.Select(h => sceneNames.TryGetValue(h, out var n) ? n : h.ToString("x8")).Order(StringComparer.Ordinal).ToList();
                string id = $"{e.Archive}@{e.Offset:x}";
                if (filter is not null && !filter(id) && !scenes.Any(filter)) return;
                var local = new Dictionary<uint, string>(handles);
                foreach (var (key, h, _) in m.MapEntries())
                    if (Names.NameDictionary.Current.Lookup(key) is { } n) local.TryAdd(key, n);
                var parsed = Parse(id, m, scenes, local);
                if (parsed.Events.Count == 0) return;
                bag.Add(parsed with { Events = [.. parsed.Events.Select(x => x.ClipDictionary is { } cd && dictionaries.TryGetValue(cd, out var dn) ? x with { ClipDictionary = dn } : x)] });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return [.. bag.OrderBy(s => s.File, StringComparer.Ordinal)];
    }
}
