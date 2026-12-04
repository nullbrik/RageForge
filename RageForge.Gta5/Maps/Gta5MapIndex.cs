/* RAGEFORGE - GTA V Map Index */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta5.Resources;

namespace RageForge.Gta5.Maps;

public readonly record struct Gta5MapCell(int Level, int X, int Y);

public readonly record struct Gta5LodLight(Vector3 Position, uint Rgbi, Gta5LodLightInfo Info);

public sealed class Gta5MapIndex
{
    public const int MaxLevel = 4;
    public const float CellSize = 200f;
    private const long CachedEntities = 250_000;

    private readonly Map[] _maps;
    private readonly Dictionary<Gta5MapCell, int[]> _cells;
    private readonly LruCache<int, Gta5MapData?> _cache = new(CachedEntities, d => d is null ? 1 : d.Entities.Count + d.Grass.Sum(g => g.Instances.Length) / 8 + 1);

    private sealed class Map(Gta5File file, Gta5MapData data)
    {
        public Gta5File File { get; } = file;
        public uint Name { get; } = Joaat.Hash(Path.GetFileNameWithoutExtension(file.Entry.Name).ToLowerInvariant());
        public uint Parent { get; } = data.Parent;
        public int Count { get; } = data.Entities.Count;
        public byte[] Levels { get; } = [.. data.Entities.Select(e => (byte)LevelOf(e.LodLevel))];
        public int[] Parents { get; } = [.. data.Entities.Select(e => e.ParentIndex)];
        public bool[] InParent { get; } = [.. data.Entities.Select(e => e.IsLodInParentMap)];
        public int[] X { get; } = new int[data.Entities.Count];
        public int[] Y { get; } = new int[data.Entities.Count];
        public int[] ParentId { get; } = [.. data.Entities.Select(_ => -1)];
        public int Base { get; set; }
        public Gta5MapCell[] Grass { get; } = [.. data.Grass.Select(g => CellOf(0, g.Center))];
        public Gta5DistantLight[] Lights { get; } = [.. data.DistantLights];
        public Gta5LodLightInfo[] LodLights { get; } = [.. data.LodLights];
        public int GrassInstances { get; } = data.Grass.Sum(g => g.Instances.Length);
        public Vector2 StreamMin { get; } = new(data.StreamingMin.X, data.StreamingMin.Y);
        public Vector2 StreamMax { get; } = new(data.StreamingMax.X, data.StreamingMax.Y);
        public int Level { get; } = data.Entities.Count == 0 ? 0 : data.Entities.Max(e => LevelOf(e.LodLevel));
        public int ParentMap { get; set; } = -1;
    }

    private static Gta5MapCell CellOf(int level, Vector3 p)
    {
        float size = SizeOf(level);
        return new Gta5MapCell(level, (int)MathF.Floor(p.X / size), (int)MathF.Floor(p.Y / size));
    }

    private Gta5MapIndex(Map[] maps, Dictionary<Gta5MapCell, int[]> cells, int unreadable, int linked, int orphans, int broken)
    {
        _maps = maps;
        int total = 0;
        foreach (var m in maps)
        {
            m.Base = total;
            total += m.Count;
        }
        _parentIds = new int[total];
        foreach (var m in maps)
            Array.Copy(m.ParentId, 0, _parentIds, m.Base, m.Count);
        _cells = cells;
        DistantLights = [.. maps.SelectMany(m => m.Lights)];
        var byName = new Dictionary<uint, Map>();
        foreach (var m in maps)
            byName.TryAdd(m.Name, m);
        var slot = new Dictionary<Map, int>(maps.Length, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < maps.Length; i++)
            slot[maps[i]] = i;
        foreach (var m in maps)
            if (m.Parent != 0 && byName.TryGetValue(m.Parent, out var owner) && owner != m)
                m.ParentMap = slot[owner];
        var lodLights = new List<Gta5LodLight>();
        _lightRanges = new (int Start, int Count)[maps.Length];
        for (int k = 0; k < maps.Length; k++)
        {
            var m = maps[k];
            int start = lodLights.Count;
            if (m.LodLights.Length > 0 && byName.TryGetValue(m.Parent, out var parent))
                for (int i = 0; i < m.LodLights.Length && i < parent.Lights.Length; i++)
                    lodLights.Add(new Gta5LodLight(parent.Lights[i].Position, parent.Lights[i].Rgbi, m.LodLights[i]));
            _lightRanges[k] = (start, lodLights.Count - start);
        }
        LodLights = lodLights;
        UnreadableMaps = unreadable;
        LinkedEntities = linked;
        OrphanEntities = orphans;
        BrokenLinks = broken;
    }

    private readonly int[] _parentIds;
    private readonly (int Start, int Count)[] _lightRanges;

    public bool HasLodLights(int map) => map >= 0 && map < _lightRanges.Length && _lightRanges[map].Count > 0;

    public IEnumerable<Gta5LodLight> LodLightsOf(int map)
    {
        var (start, count) = _lightRanges[map];
        for (int i = 0; i < count; i++)
            yield return LodLights[start + i];
    }

    public int MapCount => _maps.Length;

    public int ParentOf(int id) => id >= 0 && id < _parentIds.Length ? _parentIds[id] : -1;
    public int EntityCount => _maps.Sum(m => m.Count);
    public int UnreadableMaps { get; }
    public int LinkedEntities { get; }
    public int OrphanEntities { get; }
    public int BrokenLinks { get; }
    public IReadOnlyCollection<Gta5MapCell> Cells => _cells.Keys;
    public IReadOnlyList<Gta5DistantLight> DistantLights { get; }

    public IReadOnlyList<Gta5LodLight> LodLights { get; }
    public int GrassBatchCount => _maps.Sum(m => m.Grass.Length);
    public long GrassInstanceCount => _maps.Sum(m => (long)m.GrassInstances);

    public IEnumerable<(Gta5File File, int Instances)> DensestGrass(int count) =>
        _maps.OrderByDescending(m => m.GrassInstances).Take(count).Select(m => (m.File, m.GrassInstances));

    public static float SizeOf(int level) => CellSize * (1 << level);

    public static int LevelOf(Gta5LodLevel level) => level switch
    {
        Gta5LodLevel.Lod => 1,
        Gta5LodLevel.Slod1 => 2,
        Gta5LodLevel.Slod2 => 3,
        Gta5LodLevel.Slod3 or Gta5LodLevel.Slod4 => 4,
        _ => 0,
    };

    public static Gta5MapIndex Build(IEnumerable<Gta5File> maps, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var files = maps.ToList();
        var read = new Map?[files.Count];
        int done = 0, unreadable = 0;
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) };
        Parallel.For(0, files.Count, options, i =>
        {
            try
            {
                var data = Gta5MapData.Read(files[i].ReadResource());
                var map = new Map(files[i], data);
                for (int e = 0; e < map.Count; e++)
                {
                    float size = SizeOf(map.Levels[e]);
                    map.X[e] = (int)MathF.Floor(data.Entities[e].Position.X / size);
                    map.Y[e] = (int)MathF.Floor(data.Entities[e].Position.Y / size);
                }
                read[i] = map;
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
            {
                Interlocked.Increment(ref unreadable);
            }
            int d = Interlocked.Increment(ref done);
            if (d % 500 == 0)
                progress?.Report($"Indexing map placements {d:N0}/{files.Count:N0}...");
        });
        var list = read.OfType<Map>().ToArray();
        var parentOf = new Dictionary<uint, Map>();
        foreach (var m in list)
            parentOf.TryAdd(m.Name, m);
        return Link(list, parentOf, unreadable, progress);
    }

    private static Gta5MapIndex Link(Map[] maps, Dictionary<uint, Map> byName, int unreadable, IProgress<string>? progress)
    {
        progress?.Report("Linking map levels of detail...");
        int Depth(Map m)
        {
            int depth = 0;
            var seen = new HashSet<uint>();
            for (var p = m; p.Parent != 0 && seen.Add(p.Name) && byName.TryGetValue(p.Parent, out var parent); p = parent)
                depth++;
            return depth;
        }

        int running = 0;
        var bases = new int[maps.Length];
        var position = new Dictionary<Map, int>(maps.Length, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < maps.Length; i++)
        {
            bases[i] = running;
            running += maps[i].Count;
            position[maps[i]] = i;
        }
        int linked = 0, orphans = 0, broken = 0;
        foreach (var map in maps.OrderBy(Depth))
        {
            var parent = map.Parent != 0 ? byName.GetValueOrDefault(map.Parent) : null;
            if (parent == map) parent = null;
            foreach (int e in Enumerable.Range(0, map.Count).OrderByDescending(e => map.Levels[e]))
            {
                if (map.Parents[e] < 0)
                {
                    orphans++;
                    continue;
                }
                if (!TryParent(map, parent, e, out Map? owner, out int at))
                {
                    broken++;
                    continue;
                }
                map.ParentId[e] = bases[position[owner]] + at;
                int shift = owner.Levels[at] - map.Levels[e];
                map.X[e] = Math.Clamp(map.X[e], owner.X[at] << shift, ((owner.X[at] + 1) << shift) - 1);
                map.Y[e] = Math.Clamp(map.Y[e], owner.Y[at] << shift, ((owner.Y[at] + 1) << shift) - 1);
                linked++;
            }
        }

        var cells = new Dictionary<Gta5MapCell, HashSet<int>>();
        for (int i = 0; i < maps.Length; i++)
            foreach (var cell in maps[i].Grass)
            {
                if (!cells.TryGetValue(cell, out var set))
                    cells[cell] = set = [];
                set.Add(i);
            }
        for (int i = 0; i < maps.Length; i++)
            for (int e = 0; e < maps[i].Count; e++)
            {
                var cell = new Gta5MapCell(maps[i].Levels[e], maps[i].X[e], maps[i].Y[e]);
                if (!cells.TryGetValue(cell, out var set))
                    cells[cell] = set = [];
                set.Add(i);
            }
        return new Gta5MapIndex(maps, cells.ToDictionary(kv => kv.Key, kv => kv.Value.Order().ToArray()), unreadable, linked, orphans, broken);
    }

    private static bool TryParent(Map map, Map? parent, int e, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Map? owner, out int at)
    {
        at = map.Parents[e];
        owner = map.InParent[e] ? parent : map;
        return owner is not null && at < owner.Count && owner.Levels[at] > map.Levels[e];
    }

    public List<int> MapsAt(Vector2 p)
    {
        var result = new List<int>();
        var seen = new HashSet<int>();
        for (int i = 0; i < _maps.Length; i++)
        {
            var m = _maps[i];
            if (p.X < m.StreamMin.X || p.X > m.StreamMax.X || p.Y < m.StreamMin.Y || p.Y > m.StreamMax.Y) continue;
            for (int at = i; at >= 0 && seen.Add(at); at = _maps[at].ParentMap)
                result.Add(at);
        }
        return result;
    }

    public int LevelOfMap(int map) => _maps[map].Level;

    public int ParentMapOf(int map) => _maps[map].ParentMap;

    public Vector2 CenterOfMap(int map) => (_maps[map].StreamMin + _maps[map].StreamMax) * 0.5f;

    public string NameOfMap(int map) => Path.GetFileNameWithoutExtension(_maps[map].File.Entry.Name);

    public List<(Gta5MapEntity Entity, int Id)> Placements(int map)
    {
        var list = new List<(Gta5MapEntity, int)>();
        if (map < 0 || map >= _maps.Length || Data(map) is not { } data) return list;
        int b = _maps[map].Base;
        for (int e = 0; e < data.Entities.Count && e < _maps[map].Count; e++)
            list.Add((data.Entities[e], b + e));
        return list;
    }

    public IReadOnlyList<Gta5GrassBatch> Grass(int map) => map >= 0 && map < _maps.Length && Data(map) is { } data ? data.Grass : [];

    public IEnumerable<Gta5MapCell> CellsWithin(int level, Vector2 p, float radius)
    {
        float size = SizeOf(level);
        int x0 = (int)MathF.Floor((p.X - radius) / size), x1 = (int)MathF.Floor((p.X + radius) / size);
        int y0 = (int)MathF.Floor((p.Y - radius) / size), y1 = (int)MathF.Floor((p.Y + radius) / size);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                var cell = new Gta5MapCell(level, x, y);
                if (_cells.ContainsKey(cell)) yield return cell;
            }
    }

    public List<Gta5MapEntity> Entities(Gta5MapCell cell, CancellationToken ct = default) => [.. Placements(cell, ct).Select(p => p.Entity)];

    public List<(Gta5MapEntity Entity, int Id)> Placements(Gta5MapCell cell, CancellationToken ct = default)
    {
        var list = new List<(Gta5MapEntity, int)>();
        if (!_cells.TryGetValue(cell, out var maps)) return list;
        foreach (int i in maps)
        {
            ct.ThrowIfCancellationRequested();
            if (Data(i) is not { } data) continue;
            var map = _maps[i];
            for (int e = 0; e < map.Count && e < data.Entities.Count; e++)
                if (map.Levels[e] == cell.Level && map.X[e] == cell.X && map.Y[e] == cell.Y)
                    list.Add((data.Entities[e], map.Base + e));
        }
        return list;
    }

    public List<Gta5GrassBatch> Grass(Gta5MapCell cell, CancellationToken ct = default)
    {
        var list = new List<Gta5GrassBatch>();
        if (cell.Level != 0 || !_cells.TryGetValue(cell, out var maps)) return list;
        foreach (int i in maps)
        {
            ct.ThrowIfCancellationRequested();
            var map = _maps[i];
            if (map.Grass.Length == 0 || Data(i) is not { } data) continue;
            for (int g = 0; g < map.Grass.Length && g < data.Grass.Count; g++)
                if (map.Grass[g] == cell)
                    list.Add(data.Grass[g]);
        }
        return list;
    }

    private Gta5MapData? Data(int i) => _cache.GetOrAdd(i, at =>
    {
        try
        {
            return Gta5MapData.Read(_maps[at].File.ReadResource());
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    });
}
