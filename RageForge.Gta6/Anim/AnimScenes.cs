/* RAGEFORGE - Anim Scenes */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Anim;

public sealed record AnimSceneEntities(int Total, int Peds, int Objects, int Cameras, int Vehicles, int Other, IReadOnlyList<string> PedModels, IReadOnlyList<string> ObjectModels);

public sealed record AnimScene(string Key, uint Flags, float[]? Origin, AnimSceneEntities Entities, int Sections, int Events, IReadOnlyDictionary<string, int> EventsByKind, IReadOnlyList<string> ClipDictionaries);

public sealed record AnimSceneFile(string Archive, string Offset, string Kind, int Capacity, IReadOnlyList<AnimScene> Scenes);

public sealed record PrefetchStep(float[] Camera, float[] Forward, float[] Anchor, int[] Loads, int[] Unloads, int[] SubMaps);

public sealed record PrefetchSection(string Name, string Id, byte[] Flags, float Step, IReadOnlyList<PrefetchStep> Steps);

public sealed record PrefetchManifest(string Archive, string Offset, string Scene, float Duration, byte Flag, IReadOnlyList<PrefetchSection> Sections,
    long[] ChannelLoads, long[] ChannelUnloads, int UniqueAssets, float CameraPathLength)
{
    public bool Balanced => ChannelLoads.SequenceEqual(ChannelUnloads);
}

public sealed record AnimSceneScan(IReadOnlyList<AnimSceneFile> Files, IReadOnlyList<PrefetchManifest> Prefetches, int Failures);

public static class AnimScenes
{
    public const uint DictionaryRoot = 0x233fa41b;
    public const uint SceneRoot = 0x1ebddb5b;
    public const uint PrefetchRoot = 0xa6a75949;

    private const uint DictionaryScenes = 0x19d586ea;
    private const uint OriginWrap = 0xa176f880;
    private const uint OriginStruct = 0xe19e0658;
    private const uint OriginMatrix = 0x31e3ad46;
    private const uint EntitiesMap = 0xccab9307;
    private const uint SectionsMap = 0x32c69aae;
    private const uint EventListMember = 0xdb012f3b;
    private const uint Flags = 0x67d26872;
    private const uint Vehicle = 0xf27d3247;
    private const uint ClipMember = 0xe71bd32a;
    private const uint ClipStruct = 0x24749343;
    private const uint ClipDict = 0x25de16df;

    private const uint PrefetchScene = 0xc340e612;
    private const uint PrefetchDuration = 0x02e7454b;
    private const uint PrefetchFlag = 0x8e4c0510;
    private const uint PrefetchSections = 0x3e41095d;
    private const uint SectionStruct = 0x113a5d70;
    private const uint SectionSteps = 0x18fa1caf;
    private const uint SectionName = 0xacec22be;
    private const uint SectionId = 0xe30a73b2;
    private const uint SectionFlag0 = 0x19a0443f;
    private const uint SectionFlag1 = 0x6ad435d7;
    private const uint SectionStep = 0xdce5bcf1;
    private const uint StepStruct = 0x2014d6da;
    private const uint SubMapStruct = 0xaabdfed7;
    private const uint SubMapData = 0x39e17e90;
    private const uint CameraPosition = 0x15478380;
    private const uint CameraForward = 0x0c892ba1;
    private const uint AnchorPosition = 0xb6b23520;

    public static readonly (uint Load, uint Unload, int LoadAt, int UnloadAt, string Name)[] Channels =
    [
        (0x1381cf1a, 0xc9018a33, 0x000, 0x010, "drawables_world"),
        (0x041f6ccf, 0x9e911a52, 0x020, 0x030, "drawables_interior"),
        (0xf8f2abe2, 0x955135e7, 0x040, 0x050, "models_lod_veg"),
        (0x579d7c08, 0xecb77e16, 0x060, 0x070, "fragments_props"),
        (0x5e614001, 0x744a347c, 0x0e0, 0x0f0, "stream_4"),
        (0xfe44c2f4, 0x593db756, 0x100, 0x110, "stream_5"),
        (0xf656d6f4, 0xe2163ae0, 0x120, 0x130, "stream_6"),
        (0xa7a77e91, 0x06d6f79d, 0x140, 0x150, "stream_7"),
        (0x523b7dc8, 0x4dafe5b1, 0x160, 0x170, "stream_8"),
        (0xb7e72e26, 0xd0932605, 0x1a0, 0x1b0, "stream_9"),
    ];

    private static readonly (uint Member, int At)[] SubMaps = [(0xcb546daf, 0x080), (0x281e5c89, 0x098), (0x77265ee9, 0x0b0), (0x649c8a0a, 0x0c8)];

    public static (uint Hash, int Offset)? Root(SceneMeta m)
    {
        foreach (uint want in (uint[])[DictionaryRoot, PrefetchRoot, SceneRoot])
            if (m.FirstBlock(want) is { } at) return (want, at);
        return m.RootBlock();
    }

    private static bool Meaningful(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && (MathF.Abs(v.X) > 1e-4f || MathF.Abs(v.Y) > 1e-4f || MathF.Abs(v.Z) > 1e-4f);

    private static float[] Arr(Vector3 v) => [v.X, v.Y, v.Z];

    private static void WalkEvents(SceneMeta m, int list, int depth, HashSet<int> seen, Dictionary<string, int> kinds, HashSet<uint> dictionaries, ref int total)
    {
        if (depth > 16 || !seen.Add(list) || m.PointerArray(CutsceneEvents.EventList, list) is not var (count, at)) return;
        for (int i = 0; i < count && at + 8 * (i + 1) <= m.Sys.Length; i++)
        {
            if (m.Pointer(at + 8 * i) is not var (h, e)) continue;
            total++;
            string kind = CutsceneEvents.KindName(h);
            kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
            if (h is CutsceneEvents.PlayAnim or CutsceneEvents.PlayFacialAnim && m.Offset(h, ClipMember) is { } cm && m.Resource.U32(e + cm + (m.Offset(ClipStruct, ClipDict) ?? 0)) is var d and not 0)
                dictionaries.Add(d);
            if (m.Offset(h, CutsceneEvents.EventChildren) is { } child && m.Pointer(e + child) is var (ch, co) && ch == CutsceneEvents.EventList)
                WalkEvents(m, co, depth + 1, seen, kinds, dictionaries, ref total);
        }
    }

    public static AnimScene DecodeScene(SceneMeta m, int at, uint key)
    {
        var r = m.Resource;
        float[]? origin = null;
        if (m.Offset(SceneRoot, OriginWrap) is { } wrap)
        {
            int p = at + wrap + (m.Offset(OriginStruct, OriginMatrix) ?? 0x10) + 0x30;
            if (p + 12 <= m.Sys.Length && m.ReadVec3(p) is var o && Meaningful(o)) origin = Arr(o);
        }
        uint flags = m.Offset(SceneRoot, Flags) is { } fo ? r.U32(at + fo) : 0;
        int total = 0, peds = 0, objects = 0, cameras = 0, vehicles = 0, other = 0;
        var pedModels = new SortedSet<ulong>();
        var objectModels = new SortedSet<ulong>();
        if (m.Offset(SceneRoot, EntitiesMap) is { } eo)
            foreach (var (_, th, to) in m.SwissMap(at + eo))
            {
                total++;
                switch (th)
                {
                    case SceneFile.Ped:
                        peds++;
                        if (m.U64(SceneFile.Ped, to, SceneFile.PedModel) is { } pm and not 0) pedModels.Add(pm);
                        break;
                    case SceneFile.Prop:
                        objects++;
                        if (m.Offset(SceneFile.Prop, SceneFile.PropModel) is { } op && m.Pointer(to + op) is var (mh, mo) && mh == SceneFile.ModelRecord
                            && m.U64(SceneFile.ModelRecord, mo, SceneFile.ModelName) is { } id and not 0) objectModels.Add(id);
                        break;
                    case SceneFile.Camera: cameras++; break;
                    case Vehicle: vehicles++; break;
                    default: other++; break;
                }
            }
        var seen = new HashSet<int>();
        var kinds = new Dictionary<string, int>();
        var dictionaries = new HashSet<uint>();
        int events = 0, sections = 0;
        if (m.Offset(SceneRoot, EventListMember) is { } el) WalkEvents(m, at + el, 0, seen, kinds, dictionaries, ref events);
        if (m.Offset(SceneRoot, SectionsMap) is { } so)
        {
            int? sectionEvents = m.Offset(CutsceneEvents.Section, EventListMember);
            foreach (var (_, th, to) in m.SwissMap(at + so))
            {
                sections++;
                if (th == CutsceneEvents.Section && sectionEvents is { } se) WalkEvents(m, to + se, 0, seen, kinds, dictionaries, ref events);
            }
        }
        return new AnimScene(key.ToString("x8"), flags, origin,
            new AnimSceneEntities(total, peds, objects, cameras, vehicles, other, [.. pedModels.Select(x => x.ToString("x16"))], [.. objectModels.Select(x => x.ToString("x16"))]),
            sections, events, kinds.OrderBy(k => k.Key, StringComparer.Ordinal).ToDictionary(), [.. dictionaries.Order().Select(x => x.ToString("x8"))]);
    }

    public static AnimSceneFile? ParseScenes(string archive, ulong offset, SceneMeta m)
    {
        if (Root(m) is not var (h, at)) return null;
        var r = m.Resource;
        if (h == DictionaryRoot)
        {
            int mp = at + (m.Offset(DictionaryRoot, DictionaryScenes) ?? 0);
            if (mp + 16 > m.Sys.Length) return null;
            int capacity = (int)r.U32(mp), count = (int)r.U32(mp + 4);
            if (capacity > 200_000) return null;
            var scenes = new List<AnimScene>();
            if (count > 0 && m.Pointer(mp + 8) is var (eh, b) && m.Size(eh) is > 0 and var size)
            {
                int key = m.Offset(eh, SceneMeta.EntryKey) ?? 0, item = m.Offset(eh, SceneMeta.EntryItem) ?? 16;
                for (int i = 0; i < capacity && b + (i + 1L) * size <= m.Sys.Length; i++)
                    if (r.U32(b + i * size + key) is var k and not 0) scenes.Add(DecodeScene(m, b + i * size + item, k));
            }
            return new AnimSceneFile(archive, offset.ToString("x"), "dictionary", capacity, scenes);
        }
        if (h == SceneRoot)
        {
            uint first = m.Reader.Objects(SceneFile.State).Select(o => m.Reader.U32(SceneFile.State, o, SceneFile.StateName) ?? 0).FirstOrDefault();
            return new AnimSceneFile(archive, offset.ToString("x"), "scene", 1, [DecodeScene(m, at, first)]);
        }
        return null;
    }

    public static PrefetchManifest? ParsePrefetch(string archive, ulong offset, SceneMeta m)
    {
        if (Root(m) is not var (h, at) || h != PrefetchRoot) return null;
        var r = m.Resource;
        int Off(uint s, uint member, int fallback) => m.Offset(s, member) ?? fallback;
        uint scene = r.U32(at + Off(PrefetchRoot, PrefetchScene, 0));
        float duration = r.F32(at + Off(PrefetchRoot, PrefetchDuration, 4));
        byte flag = m.Sys[at + Off(PrefetchRoot, PrefetchFlag, 8)];
        int sectionsAt = at + Off(PrefetchRoot, PrefetchSections, 0x10);
        int sectionSize = m.Size(SectionStruct) is > 0 and var ss ? ss : 32, stepSize = m.Size(StepStruct) is > 0 and var st ? st : 496;
        int camAt = Off(StepStruct, CameraPosition, 0x1c0), fwdAt = Off(StepStruct, CameraForward, 0x1d0), anchorAt = Off(StepStruct, AnchorPosition, 0x1e0);
        int subData = Off(SubMapStruct, SubMapData, 8);
        var channelAt = Channels.Select(c => (Off(StepStruct, c.Load, c.LoadAt), Off(StepStruct, c.Unload, c.UnloadAt))).ToArray();
        var subAt = SubMaps.Select(s => Off(StepStruct, s.Member, s.At)).ToArray();
        var loads = new long[10];
        var unloads = new long[10];
        var assets = new HashSet<ulong>();
        float path = 0;
        Vector3? previous = null;
        var sections = new List<PrefetchSection>();
        int sectionCount = r.U16(sectionsAt + 8);
        if (sectionCount > 0 && m.Pointer(sectionsAt) is var (_, sb))
            for (int si = 0; si < sectionCount; si++)
            {
                int so = sb + si * sectionSize;
                if (so + sectionSize > m.Sys.Length) break;
                var steps = new List<PrefetchStep>();
                int stepsAt = so + Off(SectionStruct, SectionSteps, 0);
                int stepCount = r.U16(stepsAt + 8);
                if (stepCount > 0 && m.Pointer(stepsAt) is var (_, fb))
                    for (int fi = 0; fi < stepCount; fi++)
                    {
                        int fo = fb + fi * stepSize;
                        if (fo + stepSize > m.Sys.Length) break;
                        var cam = m.ReadVec3(fo + camAt);
                        if (Meaningful(cam))
                        {
                            if (previous is { } p && Vector3.Distance(p, cam) is var d && float.IsFinite(d)) path += d;
                            previous = cam;
                        }
                        var l = new int[10];
                        var u = new int[10];
                        for (int c = 0; c < 10; c++)
                        {
                            var (la, ua) = channelAt[c];
                            l[c] = r.U16(fo + la + 8);
                            u[c] = r.U16(fo + ua + 8);
                            loads[c] += l[c];
                            unloads[c] += u[c];
                            foreach (var (n, a) in (ReadOnlySpan<(int, int)>)[(l[c], la), (u[c], ua)])
                                if (n > 0 && m.Pointer(fo + a) is var (_, ab))
                                    for (int k = 0; k < n && ab + 8 * (k + 1) <= m.Sys.Length; k++)
                                        if (r.U64(ab + 8 * k) is var id and not 0) assets.Add(id);
                        }
                        steps.Add(new PrefetchStep(Arr(cam), Arr(m.ReadVec3(fo + fwdAt)), Arr(m.ReadVec3(fo + anchorAt)), l, u, [.. subAt.Select(s => m.SwissCount(fo + s + subData))]));
                    }
                sections.Add(new PrefetchSection(r.U32(so + Off(SectionStruct, SectionName, 0x10)).ToString("x8"), r.U32(so + Off(SectionStruct, SectionId, 0x14)).ToString("x8"),
                    [m.Sys[so + Off(SectionStruct, SectionFlag0, 0x18)], m.Sys[so + Off(SectionStruct, SectionFlag1, 0x19)]], r.F32(so + Off(SectionStruct, SectionStep, 0x1c)), steps));
            }
        return new PrefetchManifest(archive, offset.ToString("x"), scene.ToString("x8"), duration, flag, sections, loads, unloads, assets.Count, path);
    }

    public static AnimSceneScan Scan(string root, IReadOnlyList<IndexEntry> index, string archive)
    {
        var files = new ConcurrentBag<AnimSceneFile>();
        var prefetches = new ConcurrentBag<PrefetchManifest>();
        int failures = 0;
        Parallel.ForEach(index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Resource && e.Sub == "7a"), e =>
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                if (!SceneMeta.IsMeta(r)) return;
                var m = new SceneMeta(r);
                if (Root(m) is not var (h, _)) return;
                if (h is DictionaryRoot or SceneRoot)
                {
                    if (ParseScenes(e.Archive, e.Offset, m) is { } f) files.Add(f);
                    else Interlocked.Increment(ref failures);
                }
                else if (h == PrefetchRoot)
                {
                    if (ParsePrefetch(e.Archive, e.Offset, m) is { } p) prefetches.Add(p);
                    else Interlocked.Increment(ref failures);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
                Interlocked.Increment(ref failures);
            }
        });
        return new AnimSceneScan([.. files.OrderBy(f => Convert.ToUInt64(f.Offset, 16))], [.. prefetches.OrderBy(p => Convert.ToUInt64(p.Offset, 16))], failures);
    }
}
