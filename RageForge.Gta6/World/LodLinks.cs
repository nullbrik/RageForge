/* RAGEFORGE - LOD Links */

using System.Numerics;

namespace RageForge.Gta6.World;

public readonly record struct LodParent(int File, int Entity);

public static class LodLinks
{
    public static LodLevel? Up(LodLevel level) => level switch
    {
        LodLevel.Hd => LodLevel.Lod,
        LodLevel.Lod => LodLevel.Slod1,
        LodLevel.Slod1 => LodLevel.Slod2,
        LodLevel.Slod2 => LodLevel.Slod3,
        LodLevel.Slod3 => LodLevel.Slod4,
        _ => null,
    };

    public static LodParent?[][] Resolve(IReadOnlyList<MapPlacement> files)
    {
        var byName = new Dictionary<ulong, List<int>>();
        void Add(ulong key, int f)
        {
            if (key == 0) return;
            if (!byName.TryGetValue(key, out var list)) byName[key] = list = [];
            list.Add(f);
        }
        for (int f = 0; f < files.Count; f++)
        {
            Add(files[f].Name, f);
            Add(1UL << 63 | files[f].MapName, f);
        }
        var result = new LodParent?[files.Count][];
        for (int k = 0; k < files.Count; k++)
        {
            var kid = files[k];
            var links = result[k] = new LodParent?[kid.Entities.Count];
            var candidates = kid.ParentBlocks.Append(kid.ParentMapName == 0 ? 0 : 1UL << 63 | kid.ParentMapName)
                .SelectMany(key => key != 0 && byName.TryGetValue(key, out var list) ? list : []).Distinct().ToList();
            if (candidates.Count == 0) continue;
            var ranked = new List<(int File, int Score, double Distance)>();
            foreach (int p in candidates)
            {
                if (p == k) continue;
                int score = 0;
                double distance = 0;
                foreach (var e in kid.Entities)
                    if (Match(e, files[p]) is { } parent)
                    {
                        score++;
                        distance += Vector3.Distance(e.Position, parent.Position);
                    }
                if (score > 0) ranked.Add((p, score, distance / score));
            }
            ranked.Sort((x, y) => x.Score != y.Score ? y.Score.CompareTo(x.Score) : x.Distance.CompareTo(y.Distance));
            for (int i = 0; i < kid.Entities.Count; i++)
                foreach (var (p, _, _) in ranked)
                    if (Match(kid.Entities[i], files[p]) is not null)
                    {
                        links[i] = new LodParent(p, kid.Entities[i].LodParentIndex);
                        break;
                    }
        }
        return result;
    }

    private static MapEntity? Match(in MapEntity child, MapPlacement file)
    {
        int index = child.LodParentIndex;
        if (index < 0 || index >= file.Entities.Count) return null;
        var parent = file.Entities[index];
        if (child.HasLodLevel ? Up(child.Level) != parent.Level : !parent.IsLod) return null;
        return parent;
    }
}
