/* RAGEFORGE - Interior Reflection Probes */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed record PlacedInteriorProbe(uint Interior, string DefinitionFile, int InstanceIndex, ReflectionProbe Local, Vector3 Centre, Quaternion Rotation)
{
    public Vector3 HalfExtents => Local.HalfExtents;

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        Vector3 min = Centre, max = Centre;
        var h = Local.HalfExtents;
        for (int k = 0; k < 8; k++)
        {
            var c = Centre + Vector3.Transform(new Vector3((k & 1) != 0 ? h.X : -h.X, (k & 2) != 0 ? h.Y : -h.Y, (k & 4) != 0 ? h.Z : -h.Z), Rotation);
            min = Vector3.Min(min, c);
            max = Vector3.Max(max, c);
        }
        return (min, max);
    }
}

public sealed record InteriorProbeSet(IReadOnlyList<PlacedInteriorProbe> Placed, int Definitions, int UnplacedProbes, int SharedFiles);

public static class InteriorProbes
{
    public static PlacedInteriorProbe Place(uint interior, string file, int index, in ReflectionProbe probe, in InteriorInstance at)
    {
        var q = at.Rotation.LengthSquared() > 1e-12f ? Quaternion.Normalize(at.Rotation) : Quaternion.Identity;
        return new PlacedInteriorProbe(interior, file, index, probe, at.Position + Vector3.Transform(probe.Centre, q), Quaternion.Normalize(Quaternion.Concatenate(probe.Rotation, q)));
    }

    public static InteriorProbeSet Load(IReadOnlyList<IndexEntry> index, string gameRoot, string archive = "levels.rpf")
    {
        string path = Path.Combine(gameRoot, archive);
        var definitions = new System.Collections.Concurrent.ConcurrentBag<(uint Interior, string File, List<ReflectionProbe> Probes)>();
        var instances = new System.Collections.Concurrent.ConcurrentBag<InteriorInstance>();
        int shared = 0;
        var probeKey = BitConverter.GetBytes(WorldRecords.ProbeStruct);
        var instanceKey = BitConverter.GetBytes(MapPlacement.InteriorInstanceField);
        var metas = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)).ToList();
        Parallel.ForEach(metas, () => RageResource.OpenShared(path), (e, _, f) =>
        {
            try
            {
                var r = e.Load(f, false);
                var span = r.Sys.AsSpan();
                bool probes = span.IndexOf(probeKey) >= 0, placed = span.IndexOf(instanceKey) >= 0;
                if (!probes && !placed || MapPlacement.Parse(r) is not { } map) return f;
                foreach (var i in map.InteriorInstances) instances.Add(i);
                if (!probes || map.Interiors.Count == 0) return f;
                var local = WorldRecords.Probes(r).Where(p => p.InteriorLocal).ToList();
                if (local.Count == 0) return f;
                if (map.Interiors.Count > 1) Interlocked.Increment(ref shared);
                else definitions.Add((map.Interiors[0].Name, e.Display, local));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            return f;
        }, f => f.Dispose());
        var byInterior = instances.GroupBy(i => i.Archetype).ToDictionary(g => g.Key, g => g.ToList());
        var placedProbes = new List<PlacedInteriorProbe>();
        int unplaced = 0;
        foreach (var (interior, file, probes) in definitions.OrderBy(d => d.File, StringComparer.Ordinal))
        {
            if (!byInterior.TryGetValue(interior, out var list))
            {
                unplaced += probes.Count;
                continue;
            }
            for (int k = 0; k < list.Count; k++)
                foreach (var p in probes) placedProbes.Add(Place(interior, file, k, p, list[k]));
        }
        return new InteriorProbeSet(placedProbes, definitions.Count, unplaced, shared);
    }
}
