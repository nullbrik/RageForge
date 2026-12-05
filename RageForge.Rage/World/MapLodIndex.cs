/* RAGEFORGE - Map LOD Index */

using System.Numerics;

namespace RageForge.Rage.World;

public sealed record MapLodSummary(uint Name, uint Parent, Vector2 StreamMin, Vector2 StreamMax, byte[] Levels, int[] Parents, bool[] InParent)
{
    public int Count => Levels.Length;

    public int Level => Levels.Length == 0 ? 0 : Levels.Max();

    public bool Enabled { get; init; } = true;

    public static MapLodSummary Of(MapPlacements map, Func<Placement, bool> lodInParentMap) => new(
        map.Name,
        map.ParentName,
        new Vector2(map.StreamingMin.X, map.StreamingMin.Y),
        new Vector2(map.StreamingMax.X, map.StreamingMax.Y),
        [.. map.Placements.Select(p => (byte)MapLodIndex.LevelOf(p.Level))],
        [.. map.Placements.Select(p => p.LodParent)],
        [.. map.Placements.Select(lodInParentMap)]);
}

public sealed class MapLodIndex
{
    public const int MaxLevel = 5;

    private readonly MapLodSummary[] _maps;
    private readonly int[] _bases;
    private readonly int[] _parentMaps;
    private readonly int[] _parentIds;

    private MapLodIndex(MapLodSummary[] maps, int[] bases, int[] parentMaps, int[] parentIds, int linked, int orphans, int broken)
    {
        _maps = maps;
        _bases = bases;
        _parentMaps = parentMaps;
        _parentIds = parentIds;
        LinkedEntities = linked;
        OrphanEntities = orphans;
        BrokenLinks = broken;
    }

    public int MapCount => _maps.Length;
    public int EntityCount => _parentIds.Length;
    public int LinkedEntities { get; }
    public int OrphanEntities { get; }
    public int BrokenLinks { get; }

    public static int LevelOf(LodLevel level) => level switch
    {
        LodLevel.Lod => 1,
        LodLevel.Slod1 => 2,
        LodLevel.Slod2 => 3,
        LodLevel.Slod3 => 4,
        LodLevel.Slod4 => 5,
        _ => 0,
    };

    public static MapLodIndex Build(IReadOnlyList<MapLodSummary> maps)
    {
        var all = maps.ToArray();
        var bases = new int[all.Length];
        int total = 0;
        for (int i = 0; i < all.Length; i++)
        {
            bases[i] = total;
            total += all[i].Count;
        }
        var byName = new Dictionary<uint, int>();
        for (int i = 0; i < all.Length; i++)
            byName.TryAdd(all[i].Name, i);
        var parentMaps = new int[all.Length];
        for (int i = 0; i < all.Length; i++)
            parentMaps[i] = all[i].Parent != 0 && byName.TryGetValue(all[i].Parent, out int p) && p != i ? p : -1;
        var parentIds = new int[total];
        Array.Fill(parentIds, -1);
        int linked = 0, orphans = 0, broken = 0;
        for (int m = 0; m < all.Length; m++)
        {
            var map = all[m];
            for (int e = 0; e < map.Count; e++)
            {
                int at = map.Parents[e];
                if (at < 0)
                {
                    orphans++;
                    continue;
                }
                int owner = map.InParent[e] ? parentMaps[m] : m;
                if (owner < 0 || at >= all[owner].Count || all[owner].Levels[at] <= map.Levels[e])
                {
                    broken++;
                    continue;
                }
                parentIds[bases[m] + e] = bases[owner] + at;
                linked++;
            }
        }
        return new MapLodIndex(all, bases, parentMaps, parentIds, linked, orphans, broken);
    }

    public MapLodSummary Map(int map) => _maps[map];

    public int BaseOf(int map) => _bases[map];

    public int ParentOf(int id) => id >= 0 && id < _parentIds.Length ? _parentIds[id] : -1;

    public int LevelOfMap(int map) => _maps[map].Level;

    public int ParentMapOf(int map) => _parentMaps[map];

    public Vector2 CenterOfMap(int map) => (_maps[map].StreamMin + _maps[map].StreamMax) * 0.5f;

    public int EnabledMapCount => _maps.Count(m => m.Enabled);

    public List<int> MapsAt(Vector2 p, Func<int, bool>? accept = null)
    {
        var result = new List<int>();
        var seen = new HashSet<int>();
        for (int i = 0; i < _maps.Length; i++)
        {
            var m = _maps[i];
            if (m.Count == 0 || !m.Enabled || p.X < m.StreamMin.X || p.X > m.StreamMax.X || p.Y < m.StreamMin.Y || p.Y > m.StreamMax.Y || (accept is not null && !accept(i))) continue;
            for (int at = i; at >= 0 && seen.Add(at); at = _parentMaps[at])
                result.Add(at);
        }
        return result;
    }
}
