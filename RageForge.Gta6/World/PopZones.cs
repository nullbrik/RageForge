/* RAGEFORGE - Population Zones */

using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed record PopGroupModel(bool Flag0, byte Weight, uint Model, bool Flag28);

public sealed record PopGroupItem(uint Group, byte Weight, List<PopGroupModel> Models);

public sealed record PopGroupSlot(uint Name, uint Tag, byte[] Weights2h, byte[] Meta, bool Enabled, byte[] Overrides, List<PopGroupItem> Items);

public sealed record PopSchedule(int Index, uint Name, List<PopGroupSlot> Groups);

public sealed record ZoneModelSet(uint ModelSet, uint Weight, uint MinCount, uint MaxCount, uint Group, bool FlagA, bool FlagB);

public sealed record ZoneWindow(string Start, string End, uint Flags, uint Tag, uint DesiredCount, uint Density, uint[] Limits, List<ZoneModelSet> ModelSets);

public sealed record ZoneSchedule(int Index, uint Name, List<ZoneWindow> Windows);

public readonly record struct ZoneBudgetRule(uint Category, uint Min, uint Max);

public sealed record ZoneBudget(uint Name, uint LimitA, uint LimitB, float ScaleA, float ScaleB, List<ZoneBudgetRule> Rules);

public readonly record struct ScenarioManifestGroup(uint Name, bool FlagA, bool FlagB, bool FlagC);

public sealed record ScenarioManifest(string Entry, uint Name, int Version, List<ScenarioManifestGroup> Groups);

public sealed record GameShapeLayerRef(uint Group, uint Sub, uint Colour, bool Enabled, uint Name, string Path, uint Extra);

public sealed record GameShapeManifest(string Entry, uint Name, bool Enabled, List<GameShapeLayerRef> Layers);

public sealed class PopZones
{
    public const uint PopScheduleListStruct = 0x3ae4b192;
    public const uint ZoneModelSetRootStruct = 0x84ad3cfd;
    public const uint ScenarioManifestStruct = 0x54fa14df;
    public const uint GameShapeManifestStruct = 0xb00ffafc;

    public List<(string Entry, List<PopSchedule> Schedules)> PopSchedules { get; } = [];
    public List<(string Entry, List<ZoneSchedule> Zones, List<ZoneBudget> Budgets)> ZoneModelSets { get; } = [];
    public List<ScenarioManifest> ScenarioManifests { get; } = [];
    public List<GameShapeManifest> GameShapeManifests { get; } = [];
    public Dictionary<uint, PsoEnumValue[]> Enums { get; } = [];
    public int Scanned { get; init; }

    private static List<PopSchedule> ReadPopSchedules(PsoFile pso, int root)
    {
        var result = new List<PopSchedule>();
        foreach (var (_, s) in PsoAccess.Array(pso, root, 24))
        {
            var groups = new List<PopGroupSlot>();
            foreach (var (_, g) in PsoAccess.Array(pso, s + 8, 88, countFirst: true))
            {
                var items = new List<PopGroupItem>();
                foreach (var (_, i) in PsoAccess.Array(pso, g + 8, 56, countFirst: true))
                    items.Add(new PopGroupItem(pso.U32(i), PsoAccess.U8(pso, i + 4),
                        [.. PsoAccess.Array(pso, i + 8, 48, countFirst: true).Select(m => new PopGroupModel(PsoAccess.U8(pso, m.At) != 0, PsoAccess.U8(pso, m.At + 0x20), pso.U32(m.At + 0x24), PsoAccess.U8(pso, m.At + 0x28) != 0))]));
                groups.Add(new PopGroupSlot(pso.U32(g), pso.U32(g + 0x40), Bytes(pso, g + 0x48, 12), Bytes(pso, g + 0x44, 3), PsoAccess.U8(pso, g + 0x47) != 0,
                    [.. PsoAccess.Array(pso, g + 0x28, 24, countFirst: true).Select(o => PsoAccess.U8(pso, o.At + 0x10))], items));
            }
            result.Add(new PopSchedule(result.Count, pso.U32(s), groups));
        }
        return result;
    }

    private static byte[] Bytes(PsoFile pso, int at, int n) => at >= 0 && at + n <= pso.Data.Length ? pso.Data.AsSpan(at, n).ToArray() : new byte[n];

    private static (List<ZoneSchedule>, List<ZoneBudget>) ReadZoneModelSets(PsoFile pso, int root)
    {
        var zones = new List<ZoneSchedule>();
        foreach (var (_, z) in PsoAccess.Array(pso, root, 24))
        {
            var windows = new List<ZoneWindow>();
            foreach (var (_, w) in PsoAccess.Array(pso, z + 8, 104))
                windows.Add(new ZoneWindow(PsoAccess.AtString(pso, w) ?? "", PsoAccess.AtString(pso, w + 0x10) ?? "", pso.U32(w + 0x20), pso.U32(w + 0x24), pso.U32(w + 0x40), pso.U32(w + 0x44),
                    [pso.U32(w + 0x48), pso.U32(w + 0x4c), pso.U32(w + 0x50), pso.U32(w + 0x54)],
                    [.. PsoAccess.Array(pso, w + 0x30, 24).Select(m => new ZoneModelSet(pso.U32(m.At), pso.U32(m.At + 4), pso.U32(m.At + 8), pso.U32(m.At + 12), pso.U32(m.At + 16), PsoAccess.U8(pso, m.At + 20) != 0, PsoAccess.U8(pso, m.At + 21) != 0))]));
            zones.Add(new ZoneSchedule(zones.Count, pso.U32(z), windows));
        }
        var budgets = new List<ZoneBudget>();
        foreach (var (_, b) in PsoAccess.Array(pso, root + 0x10, 40))
            budgets.Add(new ZoneBudget(pso.U32(b), pso.U32(b + 0x18), pso.U32(b + 0x1c), pso.F32(b + 0x20), pso.F32(b + 0x24),
                [.. PsoAccess.Array(pso, b + 8, 12).Select(r => new ZoneBudgetRule(pso.U32(r.At), pso.U32(r.At + 4), pso.U32(r.At + 8)))]));
        return (zones, budgets);
    }

    private static ScenarioManifest ReadScenarioManifest(string entry, PsoFile pso, int root) =>
        new(entry, pso.U32(root), (int)pso.U32(root + 4),
            [.. PsoAccess.Array(pso, root + 8, 8, countFirst: true).Select(g => new ScenarioManifestGroup(pso.U32(g.At), PsoAccess.U8(pso, g.At + 4) != 0, PsoAccess.U8(pso, g.At + 5) != 0, PsoAccess.U8(pso, g.At + 6) != 0))]);

    private static GameShapeManifest ReadGameShapeManifest(string entry, PsoFile pso, int root) =>
        new(entry, pso.U32(root), PsoAccess.U8(pso, root + 0x18) != 0,
            [.. PsoAccess.Array(pso, root + 8, 280).Select(l => new GameShapeLayerRef(pso.U32(l.At), pso.U32(l.At + 4), pso.U32(l.At + 8), PsoAccess.U8(pso, l.At + 0x0c) != 0,
                pso.U32(l.At + 0x10), PsoAccess.CString(pso, l.At + 0x14, 256) ?? "", pso.U32(l.At + 0x114)))]);

    public static PopZones Load(IReadOnlyList<IndexEntry> index, string root)
    {
        var candidates = index.Where(e => e.Kind == Carve.ResourceKind.Pso && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        uint[] wanted = [PopScheduleListStruct, ZoneModelSetRootStruct, ScenarioManifestStruct, GameShapeManifestStruct];
        var found = new System.Collections.Concurrent.ConcurrentBag<(IndexEntry Entry, PsoFile Pso, uint Kind)>();
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (!wanted.Any(w => data.AsSpan().IndexOf(BitConverter.GetBytes(w)) >= 0) || PsoFile.Parse(data) is not { } pso) return;
                foreach (uint w in wanted)
                    if (pso.Structs.ContainsKey(w))
                    {
                        found.Add((e, pso, w));
                        break;
                    }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        var result = new PopZones { Scanned = candidates.Count };
        foreach (var (e, pso, kind) in found.OrderBy(f => f.Entry.Offset))
        {
            foreach (var (k, v) in PsoAccess.Enums(pso.Data)) result.Enums.TryAdd(k, v);
            int rootAt = pso.Objects(kind).DefaultIfEmpty(-1).First();
            if (rootAt < 0) continue;
            switch (kind)
            {
                case PopScheduleListStruct: result.PopSchedules.Add((e.Display, ReadPopSchedules(pso, rootAt))); break;
                case ZoneModelSetRootStruct:
                    var (zones, budgets) = ReadZoneModelSets(pso, rootAt);
                    result.ZoneModelSets.Add((e.Display, zones, budgets));
                    break;
                case ScenarioManifestStruct: result.ScenarioManifests.Add(ReadScenarioManifest(e.Display, pso, rootAt)); break;
                default: result.GameShapeManifests.Add(ReadGameShapeManifest(e.Display, pso, rootAt)); break;
            }
        }
        return result;
    }
}
