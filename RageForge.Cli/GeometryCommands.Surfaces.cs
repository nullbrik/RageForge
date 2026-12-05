/* RAGEFORGE - Surface Inference Command */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;
using RageForge.Gta6.Carve;

static partial class GeometryCommands
{
    private const float LocateCell = 200f;

    private static List<T> Spread<T>(IReadOnlyList<T> items, int n) =>
        items.Count <= n ? [.. items] : [.. Enumerable.Range(0, n).Select(k => items[(int)((long)k * items.Count / n)])];

    private static ParallelOptions Workers => new() { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) };

    public static int Surfaces(string root, IReadOnlyList<IndexEntry> index, string output, bool rebuild)
    {
        var names = SurfaceNames.Load(index, root);
        var models = ModelNames(index);
        string Name(uint h) => models.TryGetValue(h, out var n) ? n : h.ToString("x8");

        var roads = new RoadRaster();
        var navs = index.Where(e => e.Kind == ResourceKind.RageObj && e.Archive.Equals("navmeshes.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        var polygons = new System.Collections.Concurrent.ConcurrentBag<Vector3[]>();
        int navDone = 0;
        Parallel.ForEach(navs, Workers, e =>
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                if (NavMesh.Probe(r) && NavMesh.Parse(r) is { } nav)
                    foreach (var p in nav.Polygons)
                        if (p.IsRoad && p.Vertices.All(v => v >= 0 && v < nav.Vertices.Length)) polygons.Add([.. p.Vertices.Select(v => nav.Vertices[v])]);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            int d = Interlocked.Increment(ref navDone);
            if (d % 1024 == 0) Progress("navmeshes", (d, navs.Count));
        });
        foreach (var p in polygons) roads.Fill(p);
        Console.Error.WriteLine();

        var points = new List<(Vector3 Position, int Kind, string Name, bool Track)>();
        var grass = GrassCatalogFor(root, index, rebuild);
        var entries = index.Where(e => e.Kind == ResourceKind.Resource).GroupBy(e => (e.Archive, e.Offset)).ToDictionary(g => g.Key, g => g.First());
        foreach (var group in Spread(grass.Rows, 2500).GroupBy(r => r.File))
        {
            var (archive, offset) = grass.Files[group.Key];
            if (!entries.TryGetValue((archive, offset), out var entry)) continue;
            try
            {
                var batches = GrassBatches.Read(entry.Load(Path.Combine(root, archive), withGfx: true));
                foreach (var row in group)
                    foreach (var b in batches.Where(b => b.Archetype == row.Archetype && b.Min == row.Min))
                        foreach (var i in Spread(b.Instances, 8)) points.Add((i.Position, 0, Name(b.Archetype), false));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { }
        }
        int plantPoints = points.Count;
        var maps = Spread(index.Where(e => e.Tag == "mp" && e.Kind == ResourceKind.Resource && e.HasBounds).ToList(), 1500);
        var propPoints = new System.Collections.Concurrent.ConcurrentBag<(Vector3, int, string, bool)>();
        Parallel.ForEach(maps, Workers, e =>
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: true);
                if (MapPlacement.Parse(r) is not { IsInterior: false } mp) return;
                var all = mp.Entities.Where(x => !x.IsLod).Concat(mp.HasPropBatches ? MapPlacement.PropInstances(r) : []);
                foreach (var g in all.GroupBy(x => x.Archetype))
                    foreach (var x in Spread(g.ToList(), 6)) propPoints.Add((x.Position, 1, Name(x.Archetype), false));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { }
        });
        points.AddRange(propPoints);
        int linkStart = points.Count;
        if (RoadNetwork.Load(index, root) is { } network)
        {
            var segments = network.Segments().Where(s => !s.From.Has(RoadNodeFlag.WaterNode) && !s.To.Has(RoadNodeFlag.WaterNode)).ToList();
            static bool Offroad(RoadNode n) => n.RoadClass == (byte)RoadClass.Offroad || n.Grip >= (byte)RoadGrip.OffroadHighGrip && n.Grip <= (byte)RoadGrip.OffroadVeryLowGrip;
            foreach (var (from, to, _) in Spread(segments, 20000))
                foreach (float t in new[] { 0.25f, 0.5f, 0.75f })
                    points.Add((Vector3.Lerp(from.Position, to.Position, t), 2, "link", Offroad(from) || Offroad(to)));
        }

        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i].Position;
            if (!float.IsFinite(p.X + p.Y + p.Z) || MathF.Abs(p.X) > 1e5f || MathF.Abs(p.Y) > 1e5f) continue;
            var key = ((int)MathF.Floor(p.X / LocateCell), (int)MathF.Floor(p.Y / LocateCell));
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = [];
            list.Add(i);
        }
        var bestDz = Enumerable.Repeat(double.MaxValue, points.Count).ToArray();
        var bestId = new ushort[points.Count];
        var locks = Enumerable.Range(0, 256).Select(_ => new Lock()).ToArray();
        var geometry = new Dictionary<ushort, SurfaceGeometry>();
        var gate = new Lock();
        var collisions = index.Where(e => e.Kind == ResourceKind.RageObj && e.Tag is null && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        int done = 0, sampled = 0, world = 0;
        Parallel.ForEach(Enumerable.Range(0, collisions.Count), Workers, k =>
        {
            var e = collisions[k];
            int d = Interlocked.Increment(ref done);
            if (d % 1024 == 0) Progress("collision", (d, collisions.Count));
            CollisionBounds? b;
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                b = CollisionBounds.Probe(r) ? CollisionBounds.Parse(r) : null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { return; }
            if (b is null || b.Positions.Count == 0) return;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var p in b.Positions) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            if (SurfaceInference.IsLocal(min, max)) return;
            Interlocked.Increment(ref world);
            int triangles = Math.Min(b.Indices.Count / 3, b.Surfaces.Count);
            if (k % 20 == 0)
            {
                var local = new Dictionary<ushort, SurfaceGeometry>();
                for (int t = 0; t < triangles; t++)
                    SurfaceInference.AddTriangle(local, b.Surfaces[t], b.Positions[(int)b.Indices[3 * t]], b.Positions[(int)b.Indices[3 * t + 1]], b.Positions[(int)b.Indices[3 * t + 2]], roads);
                foreach (var s in local.Values) s.Files = 1;
                lock (gate)
                    foreach (var (id, s) in local)
                    {
                        if (!geometry.TryGetValue(id, out var into)) geometry[id] = into = new SurfaceGeometry();
                        into.Merge(s);
                    }
                Interlocked.Increment(ref sampled);
            }
            var inside = new List<int>();
            for (int gx = (int)MathF.Floor(min.X / LocateCell); gx <= (int)MathF.Floor(max.X / LocateCell); gx++)
                for (int gy = (int)MathF.Floor(min.Y / LocateCell); gy <= (int)MathF.Floor(max.Y / LocateCell); gy++)
                    if (grid.TryGetValue((gx, gy), out var list))
                        foreach (int i in list)
                        {
                            var p = points[i].Position;
                            if (p.X >= min.X && p.X <= max.X && p.Y >= min.Y && p.Y <= max.Y && p.Z >= min.Z - 2 && p.Z <= max.Z + 2) inside.Add(i);
                        }
            if (inside.Count == 0) return;
            for (int t = 0; t < triangles; t++)
            {
                Vector3 a = b.Positions[(int)b.Indices[3 * t]], c1 = b.Positions[(int)b.Indices[3 * t + 1]], c2 = b.Positions[(int)b.Indices[3 * t + 2]];
                var n = Vector3.Cross(c1 - a, c2 - a);
                if (!(n.Z / (n.Length() + 1e-9f) > 0.5f)) continue;
                float x0 = MathF.Min(a.X, MathF.Min(c1.X, c2.X)), x1 = MathF.Max(a.X, MathF.Max(c1.X, c2.X));
                float y0 = MathF.Min(a.Y, MathF.Min(c1.Y, c2.Y)), y1 = MathF.Max(a.Y, MathF.Max(c1.Y, c2.Y));
                foreach (int i in inside)
                {
                    var p = points[i].Position;
                    if (p.X < x0 || p.X > x1 || p.Y < y0 || p.Y > y1) continue;
                    if (SurfaceInference.HeightAt(a, c1, c2, p.X, p.Y, 0) is not { } z) continue;
                    double dz = Math.Abs(z - p.Z);
                    if (dz >= 1) continue;
                    lock (locks[i & 255])
                        if (dz < bestDz[i]) { bestDz[i] = dz; bestId[i] = b.Surfaces[t]; }
                }
            }
        });
        Console.Error.WriteLine();

        var plants = new Dictionary<ushort, Dictionary<string, int>>();
        var props = new Dictionary<ushort, Dictionary<string, int>>();
        var links = new Dictionary<ushort, (int Links, int Track)>();
        int[] located = new int[3];
        for (int i = 0; i < points.Count; i++)
        {
            if (bestDz[i] == double.MaxValue) continue;
            var (_, kind, name, track) = points[i];
            ushort id = bestId[i];
            located[kind]++;
            if (kind == 2)
            {
                var l = links.GetValueOrDefault(id);
                links[id] = (l.Links + 1, l.Track + (track ? 1 : 0));
                continue;
            }
            var into = kind == 0 ? plants : props;
            if (!into.TryGetValue(id, out var counts)) into[id] = counts = [];
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }
        var categories = SurfaceInference.Infer(geometry, plants, props, links, SurfaceNames.Id("DEFAULT"));
        double covered = categories.Sum(c => c.AreaShare);
        Directory.CreateDirectory(output);
        using (var wFile = File.Create(Path.Combine(output, "surface_categories.json"))) using (var w = new Utf8JsonWriter(wFile, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("note", "Inferred categories. Round 1: geometry over every 20th world-space collision file and overlap with navmesh road polygons. Round 2: grass instances standing on the surface. Round 3: path-link density, off-road links, props standing on it, slope and height. Confidence high / medium / low.");
            w.WriteNumber("collision_files", world);
            w.WriteNumber("collision_files_sampled", sampled);
            w.WriteNumber("road_tiles", roads.Tiles);
            w.WriteNumber("plants", plantPoints);
            w.WriteNumber("plants_located", located[0]);
            w.WriteNumber("props", linkStart - plantPoints);
            w.WriteNumber("props_located", located[1]);
            w.WriteNumber("link_points", points.Count - linkStart);
            w.WriteNumber("link_points_located", located[2]);
            w.WriteNumber("area_covered", Math.Round(covered, 4));
            w.WriteStartObject("area_by_confidence");
            foreach (var g in categories.GroupBy(c => c.Confidence)) w.WriteNumber(g.Key, Math.Round(g.Sum(c => c.AreaShare), 4));
            w.WriteEndObject();
            w.WriteStartObject("surfaces");
            foreach (var c in categories)
            {
                w.WriteStartObject(c.Id.ToString("x4"));
                if (names.NameOf(c.Id) is { } known)
                {
                    w.WriteString("name", known);
                    w.WriteString("name_category", SurfaceNames.CategoryOf(known));
                }
                w.WriteString("category", c.Category);
                w.WriteString("confidence", c.Confidence);
                w.WriteNumber("round", c.Round);
                w.WriteStartObject("evidence");
                w.WriteNumber("area_share", Math.Round(c.AreaShare, 4));
                if (c.Geometry.RoadShare is { } rs) w.WriteNumber("road_share", Math.Round(rs, 2));
                w.WriteNumber("up", Math.Round(c.Geometry.UpShare, 2));
                w.WriteNumber("vertical", Math.Round(c.Geometry.VerticalShare, 2));
                w.WriteNumber("mean_z", Math.Round(c.Geometry.MeanZ, 1));
                w.WriteNumber("below_4m", Math.Round(c.Geometry.LowShare, 2));
                w.WriteNumber("files_sampled", c.Geometry.Files);
                w.WriteNumber("plants_sampled", c.PlantSamples);
                w.WriteNumber("props_sampled", c.PropSamples);
                w.WriteNumber("path_links_sampled", c.LinkSamples);
                w.WriteNumber("path_link_ratio", Math.Round(c.LinkRatio, 2));
                w.WriteNumber("offroad_link_share", Math.Round(c.TrackShare, 2));
                foreach (var (label, shares) in new[] { ("plant_families", c.Plants), ("prop_families", c.Props) })
                {
                    if (shares.Count == 0) continue;
                    w.WriteStartObject(label);
                    foreach (var (k, v) in shares.OrderByDescending(p => p.Value).Take(4)) w.WriteNumber(k, Math.Round(v, 2));
                    w.WriteEndObject();
                }
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        Console.WriteLine($"{world:N0} world collision files ({sampled:N0} sampled for geometry), {geometry.Count:N0} surface ids, {roads.Tiles:N0} road tiles; points located: plants {located[0]:N0}/{plantPoints:N0}, "
            + $"props {located[1]:N0}/{linkStart - plantPoints:N0}, links {located[2]:N0}/{points.Count - linkStart:N0}; {categories.Count:N0} ids categorised "
            + $"({string.Join(", ", categories.GroupBy(c => c.Confidence).Select(g => $"{g.Key} {g.Count()}"))}), {covered:P1} of sampled area -> {output}");
        return 0;
    }
}
