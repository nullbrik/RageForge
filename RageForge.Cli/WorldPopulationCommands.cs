/* RAGEFORGE - World Population Commands */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;
using RageForge.Gta6.World;

static partial class WorldLayerCommands
{
    private static Func<string, IReadOnlyList<IndexEntry>, string, int>? PopulationCommand(string[] args) => args[0] switch
    {
        "navmesh" => (root, index, output) => NavMeshes(root, index, output, Area(args, 3), args.Contains("--roads")),
        "pavement" => (root, index, output) => PavementLayer(root, index, output, Area(args, 3)),
        "schedules" => (root, index, output) => Schedules(root, index, output, Area(args, 3)),
        "popzones" => PopZoneTables,
        "scenarios" => (root, index, output) => Scenarios(root, index, output, Area(args, 3)),
        "cover-points" => (root, index, output) => Cover(root, index, output, Area(args, 3)),
        "car-parks" => (root, index, output) => CarParkLayer(root, index, output, Area(args, 3)),
        "elevators" => (root, index, output) => ElevatorLayer(root, index, output, Area(args, 3)),
        "sector-grid" => SectorGrids,
        _ => null,
    };

    public static void PrintPopulationUsage()
    {
        Console.WriteLine("  rageforge navmesh <game> <out> [x y r] [--roads]  navigation tiles, polygon flags; GLB of the walkable surface inside the area");
        Console.WriteLine("  rageforge pavement <game> <out> [x y r]       pedestrian network: nodes, links with widths, density and flags, cross-tile stitches");
        Console.WriteLine("  rageforge schedules <game> <out> [x y r]      ped schedule packs: volumes, routes, task groups, time-of-day blocks");
        Console.WriteLine("  rageforge popzones <game> <out>               population schedules, zone model sets, scenario manifest, game shape layer manifests");
        Console.WriteLine("  rageforge scenarios <game> <out> [x y r]      scenario points with flags and extensions, chains with edges, clusters");
        Console.WriteLine("  rageforge cover-points <game> <out> [x y r]   cover regions, points with flag census, cover swap manifest");
        Console.WriteLine("  rageforge car-parks <game> <out> [x y r]      car parks with bay strips and arcs, entrances, vehicle weights, density profiles");
        Console.WriteLine("  rageforge elevators <game> <out> [x y r]      elevator cars, shafts and stops");
        Console.WriteLine("  rageforge sector-grid <game> <out>            the eight sector grids of levels.rpf (cells and map groups)");
    }

    private static readonly Dictionary<uint, string> ScenarioFlagNames = new[]
    {
        "IgnoreMaxInRange", "NoSpawn", "StationaryReactions", "OnlySpawnInSameInterior", "SpawnedPedIsArrestable", "ActivateVehicleSiren", "AggressiveVehicleDriving",
        "LandVehicleOnArrival", "IgnoreThreatsIfLosNotClear", "EventsInRadiusTriggerDisputes", "AerialVehiclePoint", "TerritorialScenario", "EndScenarioIfPlayerWithinRadius",
        "EventsInRadiusTriggerThreatResponse", "TaxiPlaneOnGround", "FlyOffToOblivion", "InWater", "AllowInvestigation", "OpenDoor", "PreciseUseTime", "NoRespawnUntilStreamedOut",
        "NoVehicleSpawnMaxDistance", "ExtendedRange", "ShortRange", "HighPriority", "IgnoreLoitering", "UseSearchlight", "ResetNoCollisionOnCleanUp", "CheckCrossedArrivalPlane",
        "UseVehicleFrontForArrival", "IgnoreWeatherRestrictions",
    }.ToDictionary(NameDictionary.ExactHash);

    private static bool Within((Vector2 Centre, float Radius)? area, Vector3 p) => area is not { } a || Vector2.Distance(new Vector2(p.X, p.Y), a.Centre) <= a.Radius;

    private static void Json(string path, Action<Utf8JsonWriter> body)
    {
        using var jsonFile = File.Create(path);
        using var json = new Utf8JsonWriter(jsonFile, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        body(json);
        json.WriteEndObject();
    }

    private static void Name(Utf8JsonWriter w, string field, uint hash)
    {
        WorldLayer.Hash(w, field, hash);
        if (hash != 0 && NameDictionary.Current.Lookup(hash) is { } name) w.WriteString(field + "_name", name);
    }

    private static void Histogram<TKey>(Utf8JsonWriter w, string name, IEnumerable<TKey> keys, Func<TKey, string> label) where TKey : notnull
    {
        w.WriteStartObject(name);
        foreach (var g in keys.GroupBy(k => k).OrderByDescending(g => g.Count()).ThenBy(g => label(g.Key), StringComparer.Ordinal))
            w.WriteNumber(label(g.Key), g.Count());
        w.WriteEndObject();
    }

    private static IEnumerable<int> Bits(ulong mask)
    {
        for (int b = 0; b < 64; b++)
            if ((mask >> b & 1) != 0) yield return b;
    }

    private static void BitCensus(Utf8JsonWriter w, string name, IEnumerable<ulong> masks, IReadOnlyDictionary<uint, PsoEnumValue[]>? enums, uint enumHash)
    {
        var counts = new SortedDictionary<int, long>();
        foreach (ulong m in masks)
            foreach (int b in Bits(m)) counts[b] = counts.GetValueOrDefault(b) + 1;
        w.WriteStartArray(name);
        foreach (var (bit, count) in counts)
        {
            w.WriteStartObject();
            w.WriteNumber("bit", bit);
            w.WriteNumber("count", count);
            if (enums is not null && PsoAccess.EnumName(enums, enumHash, bit) is { } h)
            {
                WorldLayer.Hash(w, "name_hash", h);
                if (NameDictionary.Current.Lookup(h) is { } n) w.WriteString("name", n);
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static int NavMeshes(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area, bool roadsOnly)
    {
        var candidates = index.Where(e => e.Archive.Equals("navmeshes.rpf", StringComparison.OrdinalIgnoreCase) && e.Kind is RageForge.Gta6.Carve.ResourceKind.Resource or RageForge.Gta6.Carve.ResourceKind.RageObj);
        var tiles = Scan(root, candidates, r => NavMesh.Probe(r) ? NavMesh.Parse(r) : null);
        if (tiles.Count == 0)
        {
            Console.Error.WriteLine("No navigation mesh tiles found in navmeshes.rpf.");
            return 1;
        }
        var flags = new Dictionary<uint, long>();
        var meshes = new WorldMeshes();
        int inArea = 0;
        using (var layer = new WorldLayer(output, "navmesh_tiles"))
            foreach (var (entry, mesh) in tiles)
            {
                foreach (var (f, n) in mesh.FlagCounts()) flags[f] = flags.GetValueOrDefault(f) + n;
                var centre = (mesh.Min + mesh.Max) / 2;
                bool inside = area is { } a && MathF.Max(MathF.Abs(centre.X - a.Centre.X) - (mesh.Max.X - mesh.Min.X) / 2, 0) is var dx
                    && MathF.Max(MathF.Abs(centre.Y - a.Centre.Y) - (mesh.Max.Y - mesh.Min.Y) / 2, 0) is var dy && dx * dx + dy * dy <= a.Radius * a.Radius;
                if (area is not null && !inside) continue;
                layer.Polygon([new(mesh.Min.X, mesh.Min.Y, mesh.Min.Z), new(mesh.Max.X, mesh.Min.Y, mesh.Min.Z), new(mesh.Max.X, mesh.Max.Y, mesh.Min.Z), new(mesh.Min.X, mesh.Max.Y, mesh.Min.Z)], w =>
                {
                    w.WriteString("kind", "navmesh_tile");
                    w.WriteString("entry", entry.Display);
                    w.WriteNumber("area_id", mesh.AreaId);
                    w.WriteString("content_flags", mesh.ContentFlags.ToString("x8"));
                    w.WriteNumber("vertices", mesh.Vertices.Length);
                    w.WriteNumber("polygons", mesh.Polygons.Length);
                    w.WriteNumber("road_polygons", mesh.RoadPolygons);
                    WorldLayer.Number(w, "z_min", mesh.Min.Z);
                    WorldLayer.Number(w, "z_max", mesh.Max.Z);
                });
                if (!inside) continue;
                inArea++;
                foreach (var p in mesh.Polygons)
                {
                    if (roadsOnly && !p.IsRoad) continue;
                    string material = p.IsRoad ? "nav_road" : $"nav_{p.Flags:x8}";
                    var colour = p.IsRoad ? ((byte)90, (byte)90, (byte)96) : Colour(material);
                    meshes.Polygon(material, colour, [.. p.Vertices.Select(v => mesh.Vertices[v])]);
                }
            }
        bool glb = area is not null && meshes.Write(Path.Combine(output, "navmesh.glb"));
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("tiles", tiles.Count);
            w.WriteNumber("vertices", tiles.Sum(t => (long)t.Value.Vertices.Length));
            w.WriteNumber("polygons", tiles.Sum(t => (long)t.Value.Polygons.Length));
            w.WriteNumber("road_polygons", tiles.Sum(t => (long)t.Value.RoadPolygons));
            WorldLayer.Vector(w, "world_min", tiles.Select(t => t.Value.Min).Aggregate(Vector3.Min));
            WorldLayer.Vector(w, "world_max", tiles.Select(t => t.Value.Max).Aggregate(Vector3.Max));
            w.WriteStartObject("polygon_flags");
            foreach (var (f, n) in flags.OrderByDescending(kv => kv.Value)) w.WriteNumber(f.ToString("x8"), n);
            w.WriteEndObject();
        });
        Console.WriteLine($"{tiles.Count:N0} navmesh tiles, {tiles.Sum(t => (long)t.Value.Polygons.Length):N0} polygons ({tiles.Sum(t => (long)t.Value.RoadPolygons):N0} road), {flags.Count:N0} flag values"
            + (glb ? $", {inArea:N0} tiles and {meshes.Triangles:N0} triangles in navmesh.glb" : "") + $" -> {output}");
        return 0;
    }

    public static int PavementLayer(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        var pavement = Pavement.Load(index, root);
        if (pavement.Regions.Count == 0)
        {
            Console.Error.WriteLine("No pavement regions found in levels.rpf.");
            return 1;
        }
        var positions = pavement.Positions();
        var nodes = pavement.Regions.SelectMany(r => r.Nodes).Where(n => Within(area, n.Position)).ToList();
        var links = pavement.Regions.SelectMany(r => r.Links)
            .Where(l => area is null || positions.TryGetValue(l.Source, out var a) && Within(area, a) || positions.TryGetValue(l.Target, out var b) && Within(area, b)).ToList();
        double length = 0;
        int resolved = 0, crossResolved = 0;
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "pavement_links"))
            foreach (var l in links)
            {
                if (!positions.TryGetValue(l.Source, out var a) || !positions.TryGetValue(l.Target, out var b)) continue;
                resolved++;
                if (l.CrossRegion) crossResolved++;
                length += Vector3.Distance(a, b);
                layer.Line([a, b], w =>
                {
                    w.WriteString("kind", "pavement_link");
                    w.WriteString("from", $"{l.Source.Region}:{l.Source.Index}");
                    w.WriteString("to", $"{l.Target.Region}:{l.Target.Index}");
                    w.WriteNumber("width_left", l.WidthLeft);
                    w.WriteNumber("width_right", l.WidthRight);
                    w.WriteNumber("ped_density", l.PedDensity);
                    w.WriteString("flags", l.Flags.ToString("x8"));
                    w.WriteString("direction_flags", l.DirectionFlags.ToString("x"));
                    w.WriteBoolean("cross_region", l.CrossRegion);
                    WorldLayer.Number(w, "length", Vector3.Distance(a, b));
                });
                if (area is null) continue;
                var along = b - a;
                if (along.LengthSquared() < 1e-4f) continue;
                var side = Vector3.Normalize(Vector3.Cross(along, Vector3.UnitZ));
                float left = MathF.Max(l.WidthLeft, 1) * 0.5f, right = MathF.Max(l.WidthRight, 1) * 0.5f;
                meshes.Polygon("pavement", (200, 190, 160), [a - side * right, b - side * right, b + side * left, a + side * left]);
            }
        using (var layer = new WorldLayer(output, "pavement_nodes"))
            foreach (var n in nodes)
                layer.Point(n.Position, w =>
                {
                    w.WriteString("kind", "pavement_node");
                    w.WriteString("address", $"{n.Address.Region}:{n.Address.Index}");
                    w.WriteNumber("heading", n.Heading);
                    w.WriteNumber("heading_length", n.HeadingLength);
                    w.WriteString("flags", n.Flags.ToString("x"));
                    w.WriteNumber("links", n.Links.Length);
                });
        using (var layer = new WorldLayer(output, "pavement_regions"))
            foreach (var r in pavement.Regions)
            {
                var (min, max) = r.Tile;
                if (area is { } a && (a.Centre.X + a.Radius < min.X || a.Centre.X - a.Radius > max.X || a.Centre.Y + a.Radius < min.Y || a.Centre.Y - a.Radius > max.Y)) continue;
                layer.Polygon([new(min.X, min.Y, 0), new(max.X, min.Y, 0), new(max.X, max.Y, 0), new(min.X, max.Y, 0)], w =>
                {
                    w.WriteString("kind", "pavement_region");
                    w.WriteString("entry", r.Entry);
                    w.WriteNumber("region", r.Id);
                    w.WriteNumber("nodes", r.Nodes.Count);
                    w.WriteNumber("links", r.Links.Count);
                    w.WriteNumber("cross_region_links", r.Links.Count(l => l.CrossRegion));
                });
            }
        bool glb = area is not null && meshes.Write(Path.Combine(output, "pavement.glb"));
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("psos_scanned", pavement.Scanned);
            w.WriteNumber("regions", pavement.Regions.Count);
            w.WriteNumber("nodes", nodes.Count);
            w.WriteNumber("links", links.Count);
            w.WriteNumber("cross_region_links", links.Count(l => l.CrossRegion));
            w.WriteNumber("cross_region_resolved", crossResolved);
            w.WriteNumber("length_km", Math.Round(length / 1000, 3));
            if (links.Count > 0)
            {
                w.WriteNumber("width_left_max", links.Max(l => l.WidthLeft));
                w.WriteNumber("width_right_max", links.Max(l => l.WidthRight));
            }
            Histogram(w, "ped_density", links.Select(l => l.PedDensity), d => d.ToString());
            BitCensus(w, "node_flag_bits", nodes.Select(n => (ulong)n.Flags), pavement.Enums, Pavement.NodeFlagsEnum);
            BitCensus(w, "link_flag_bits", links.Select(l => (ulong)l.Flags), pavement.Enums, Pavement.LinkFlagsEnum);
            BitCensus(w, "direction_flag_bits", links.Select(l => (ulong)l.DirectionFlags), pavement.Enums, Pavement.DirectionFlagsEnum);
        });
        Console.WriteLine($"{pavement.Regions.Count:N0} pavement regions ({pavement.Scanned:N0} PSO files scanned), {nodes.Count:N0} nodes, {links.Count:N0} links ({resolved:N0} placed, {links.Count(l => l.CrossRegion):N0} across regions, {crossResolved:N0} of them stitched), {length / 1000:N1} km"
            + (glb ? $", {meshes.Triangles:N0} triangles in pavement.glb" : "") + $" -> {output}");
        return 0;
    }

    private static Vector3[] VolumeOutline(ScheduleVolume v)
    {
        var half = new Vector3(MathF.Abs(v.Scale.X), MathF.Abs(v.Scale.Y), MathF.Abs(v.Scale.Z)) / 2;
        if (v.Type is "Sphere" or "Cylinder")
            return [.. Enumerable.Range(0, 16).Select(k => v.Position + new Vector3(half.X * MathF.Cos(k * MathF.Tau / 16), half.Y * MathF.Sin(k * MathF.Tau / 16), 0))];
        return WorldRecords.Rectangle(v.Position, v.Scale.X, v.Scale.Y, v.Orientation.Z);
    }

    public static int Schedules(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        var (packs, psos, rbfs) = PedSchedules.Load(index, root);
        if (packs.Count == 0)
        {
            Console.Error.WriteLine("No ped schedule packs found in levels.rpf.");
            return 1;
        }
        var schedules = packs.SelectMany(p => p.Schedules.Select(s => (Pack: p, Schedule: s)))
            .Where(x => area is null || x.Schedule.Volumes.SelectMany(g => g.Volumes).Any(v => Within(area, v.Position)) || x.Schedule.Routes.Any(r => Within(area, r.Start) || Within(area, r.End))).ToList();
        var tasks = schedules.SelectMany(x => x.Schedule.TaskGroups.SelectMany(g => g.Tasks)).ToList();
        using (var lines = new StreamWriter(Path.Combine(output, "packs.jsonl")))
            foreach (var p in packs)
                lines.WriteLine(JsonSerializer.Serialize(p, JsonOptions));
        int volumes = 0, routes = 0;
        using (var layer = new WorldLayer(output, "schedule_volumes"))
            foreach (var (pack, s) in schedules)
                foreach (var g in s.Volumes)
                    foreach (var v in g.Volumes)
                    {
                        if (!Within(area, v.Position)) continue;
                        volumes++;
                        layer.Polygon(VolumeOutline(v), w =>
                        {
                            w.WriteString("kind", "schedule_volume");
                            w.WriteString("pack", pack.Name);
                            w.WriteString("schedule", s.Name);
                            w.WriteString("group", g.Name);
                            w.WriteString("volume_type", v.Type);
                            w.WriteBoolean("pen", v.Pen);
                            WorldLayer.Vector(w, "scale", v.Scale);
                        });
                    }
        using (var layer = new WorldLayer(output, "schedule_routes"))
            foreach (var (pack, s) in schedules)
                foreach (var r in s.Routes.Concat(pack.SharedRoutes))
                {
                    if (!Within(area, r.Start) && !Within(area, r.End)) continue;
                    routes++;
                    layer.Line([r.Start, r.End], w =>
                    {
                        w.WriteString("kind", "schedule_route");
                        w.WriteString("pack", pack.Name);
                        w.WriteString("schedule", s.Name);
                        w.WriteString("route", r.Name);
                        if (r.VehicleSet is { } set) w.WriteString("vehicle_set", set);
                    });
                }
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("psos_scanned", psos);
            w.WriteNumber("rbfs_scanned", rbfs);
            w.WriteNumber("packs", packs.Count);
            w.WriteNumber("packs_pso", packs.Count(p => p.Format == "pso"));
            w.WriteNumber("packs_rbf", packs.Count(p => p.Format == "rbf"));
            w.WriteNumber("schedules", schedules.Count);
            w.WriteNumber("volume_groups", schedules.Sum(x => x.Schedule.Volumes.Count));
            w.WriteNumber("volumes", schedules.Sum(x => x.Schedule.Volumes.Sum(g => g.Volumes.Count)));
            w.WriteNumber("routes", schedules.Sum(x => x.Schedule.Routes.Count));
            w.WriteNumber("task_groups", schedules.Sum(x => x.Schedule.TaskGroups.Count));
            w.WriteNumber("tasks", tasks.Count);
            w.WriteNumber("time_blocks", schedules.Sum(x => x.Schedule.TimeBlocks.Count));
            Histogram(w, "volume_types", schedules.SelectMany(x => x.Schedule.Volumes.SelectMany(g => g.Volumes)).Select(v => v.Type), k => k);
            Histogram(w, "task_types", tasks.Select(t => t.Type), k => k);
            Histogram(w, "ped_roles", tasks.Where(t => t.PedRole is not null).Select(t => t.PedRole!), k => k);
            Histogram(w, "priorities", tasks.Where(t => t.Priority is not null).Select(t => t.Priority!), k => k);
            Histogram(w, "conditions", tasks.Where(t => t.Condition is not null).Select(t => t.Condition!), k => k);
            Histogram(w, "drunk_modes", tasks.Where(t => t.Drunk is not null).Select(t => t.Drunk!), k => k);
            Histogram(w, "start_times", schedules.SelectMany(x => x.Schedule.TimeBlocks).Select(b => b.Start), k => k);
            Histogram(w, "scenarios", tasks.Where(t => t.Scenario is not null).Select(t => t.Scenario!), k => k);
        });
        Console.WriteLine($"{packs.Count:N0} schedule packs ({packs.Count(p => p.Format == "pso"):N0} PSO, {packs.Count(p => p.Format == "rbf"):N0} RBF), {schedules.Count:N0} schedules, {tasks.Count:N0} tasks, {volumes:N0} volumes and {routes:N0} routes written -> {output}");
        return 0;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new VectorConverter() },
    };

    private sealed class VectorConverter : System.Text.Json.Serialization.JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (float f in new[] { value.X, value.Y, value.Z }) writer.WriteNumberValue(MathF.Round(f, 4));
            writer.WriteEndArray();
        }
    }

    public static int PopZoneTables(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var zones = PopZones.Load(index, root);
        string Label(uint h) => h == 0 ? "" : NameDictionary.Current.Lookup(h) ?? h.ToString("x8");
        void Write<T>(string file, T value) => File.WriteAllText(Path.Combine(output, file), JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonOptions) { WriteIndented = true }));
        Write("pop_schedules.json", zones.PopSchedules.Select(p => new { entry = p.Entry, schedules = p.Schedules.Select(s => new
        {
            index = s.Index, name = Label(s.Name),
            groups = s.Groups.Select(g => new
            {
                name = Label(g.Name), tag = g.Tag.ToString("x8"), weights_2h = g.Weights2h.Select(b => (int)b), meta = g.Meta.Select(b => (int)b), enabled = g.Enabled, overrides = g.Overrides.Select(b => (int)b),
                items = g.Items.Select(i => new { group = Label(i.Group), weight = i.Weight, models = i.Models.Select(m => new { model = Label(m.Model), weight = m.Weight, flag0 = m.Flag0, flag28 = m.Flag28 }) }),
            }),
        }) }));
        Write("zone_modelsets.json", zones.ZoneModelSets.Select(z => new
        {
            entry = z.Entry,
            zones = z.Zones.Select(s => new
            {
                index = s.Index, name = Label(s.Name),
                windows = s.Windows.Select(w => new
                {
                    start = w.Start, end = w.End, flags = w.Flags.ToString("x"), tag = w.Tag.ToString("x8"), desired_count = w.DesiredCount, density = w.Density, limits = w.Limits,
                    model_sets = w.ModelSets.Select(m => new { model_set = Label(m.ModelSet), weight = m.Weight, min = m.MinCount, max = m.MaxCount, group = m.Group.ToString("x8"), flag_a = m.FlagA, flag_b = m.FlagB }),
                }),
            }),
            budgets = z.Budgets.Select(b => new { name = Label(b.Name), limit_a = b.LimitA, limit_b = b.LimitB, scale_a = b.ScaleA, scale_b = b.ScaleB, rules = b.Rules.Select(r => new { category = r.Category, min = r.Min, max = r.Max }) }),
        }));
        Write("scenario_manifest.json", zones.ScenarioManifests.Select(m => new { entry = m.Entry, name = Label(m.Name), version = m.Version, groups = m.Groups.Select(g => new { name = Label(g.Name), flag_a = g.FlagA, flag_b = g.FlagB, flag_c = g.FlagC }) }));
        Write("gameshapes_manifests.json", zones.GameShapeManifests.Select(m => new
        {
            entry = m.Entry, name = Label(m.Name), enabled = m.Enabled,
            layers = m.Layers.Select(l => new { group = Label(l.Group), sub = l.Sub.ToString("x8"), colour = l.Colour.ToString("x8"), enabled = l.Enabled, name = Label(l.Name), path = l.Path, extra = l.Extra.ToString("x8") }),
        }));
        Write("enums.json", zones.Enums.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key.ToString("x8"), kv => kv.Value.Select(v => new { value = v.Value, name = Label(v.Name) })));
        int schedules = zones.PopSchedules.Sum(p => p.Schedules.Count), slots = zones.PopSchedules.Sum(p => p.Schedules.Sum(s => s.Groups.Count));
        int zoneCount = zones.ZoneModelSets.Sum(z => z.Zones.Count), windows = zones.ZoneModelSets.Sum(z => z.Zones.Sum(s => s.Windows.Count)), sets = zones.ZoneModelSets.Sum(z => z.Zones.Sum(s => s.Windows.Sum(w => w.ModelSets.Count)));
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("psos_scanned", zones.Scanned);
            w.WriteNumber("pop_schedule_files", zones.PopSchedules.Count);
            w.WriteNumber("pop_schedules", schedules);
            w.WriteNumber("pop_group_slots", slots);
            w.WriteNumber("pop_group_items", zones.PopSchedules.Sum(p => p.Schedules.Sum(s => s.Groups.Sum(g => g.Items.Count))));
            w.WriteNumber("pop_group_models", zones.PopSchedules.Sum(p => p.Schedules.Sum(s => s.Groups.Sum(g => g.Items.Sum(i => i.Models.Count)))));
            w.WriteNumber("pop_group_overrides", zones.PopSchedules.Sum(p => p.Schedules.Sum(s => s.Groups.Sum(g => g.Overrides.Length))));
            w.WriteNumber("zone_files", zones.ZoneModelSets.Count);
            w.WriteNumber("zones", zoneCount);
            w.WriteNumber("zone_windows", windows);
            w.WriteNumber("zone_model_sets", sets);
            w.WriteNumber("zone_budgets", zones.ZoneModelSets.Sum(z => z.Budgets.Count));
            w.WriteNumber("zone_budget_rules", zones.ZoneModelSets.Sum(z => z.Budgets.Sum(b => b.Rules.Count)));
            w.WriteNumber("scenario_manifests", zones.ScenarioManifests.Count);
            w.WriteNumber("scenario_groups", zones.ScenarioManifests.Sum(m => m.Groups.Count));
            w.WriteNumber("gameshape_manifests", zones.GameShapeManifests.Count);
            w.WriteNumber("gameshape_layers", zones.GameShapeManifests.Sum(m => m.Layers.Count));
        });
        Console.WriteLine($"{schedules:N0} population schedules ({slots:N0} group slots), {zoneCount:N0} zones with {windows:N0} time windows and {sets:N0} model sets, {zones.ScenarioManifests.Sum(m => m.Groups.Count):N0} scenario groups, "
            + $"{zones.GameShapeManifests.Count:N0} game shape manifests with {zones.GameShapeManifests.Sum(m => m.Layers.Count):N0} layers -> {output}");
        return 0;
    }

    private sealed class ScenarioSet
    {
        public List<ScenarioPoint> Points = [];
        public List<ScenarioChain> Chains = [];
        public List<ScenarioCluster> Clusters = [];
        public IReadOnlyList<SchemaEnum> Enums = [];
    }

    public static int Scenarios(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        uint[] wanted = [WorldRecords.ScenarioPointStruct, WorldRecords.ScenarioChainStruct, WorldRecords.ScenarioClusterStruct];
        var metas = index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.Resource && e.Sub == "7a" && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase));
        var sets = Scan(root, metas, r =>
        {
            var blocks = MapPlacement.Blocks(r);
            if (!blocks.Exists(b => wanted.Contains(b.Hash))) return null;
            return new ScenarioSet { Points = WorldRecords.ScenarioPoints(r), Chains = WorldRecords.ScenarioChains(r), Clusters = WorldRecords.ScenarioClusters(r), Enums = PlacementSchema.Enums(r) };
        });
        if (sets.Count == 0)
        {
            Console.Error.WriteLine("No scenario records found in levels.rpf.");
            return 1;
        }
        var flagNames = new Dictionary<int, uint>();
        foreach (var e in sets.SelectMany(s => s.Value.Enums).Where(e => e.Name == WorldRecords.ScenarioFlagsEnum))
            foreach (var (name, value) in e.Values) flagNames.TryAdd(value, name);
        string FlagLabel(int bit) => flagNames.TryGetValue(bit, out uint h) ? NameDictionary.Current.Lookup(h) ?? ScenarioFlagNames.GetValueOrDefault(h) ?? h.ToString("x8") : $"bit{bit}";
        var all = sets.SelectMany(s => s.Value.Points).ToList();
        var byGuid = new Dictionary<ulong, Vector3>();
        foreach (var p in all) byGuid.TryAdd(p.Guid, p.Position);
        var points = all.Where(p => Within(area, p.Position)).ToList();
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "scenario_points"))
            foreach (var p in points)
            {
                layer.Point(p.Position, w =>
                {
                    w.WriteString("kind", "scenario_point");
                    w.WriteString("guid", p.Guid.ToString("x16"));
                    Name(w, "scenario_type", p.Type);
                    if (p.ModelSet != 0) Name(w, "model_set", p.ModelSet);
                    WorldLayer.Number(w, "heading", p.Heading);
                    w.WriteStartArray("flags");
                    foreach (int b in p.FlagBits()) w.WriteStringValue(FlagLabel(b));
                    w.WriteEndArray();
                    if (p.PedRole != 0) w.WriteString("ped_role", PedSchedules.PedRole(p.PedRole));
                    if (p.TimeTillPedLeaves != 0) w.WriteNumber("time_till_ped_leaves", p.TimeTillPedLeaves);
                    if (p.Cluster != 0) w.WriteString("cluster", p.Cluster.ToString("x16"));
                    if (p.TimeOverrides.Length > 0)
                    {
                        w.WriteStartArray("time_overrides");
                        foreach (var t in p.TimeOverrides)
                        {
                            w.WriteStartObject();
                            w.WriteNumber("start", t.Start);
                            w.WriteNumber("end", t.End);
                            Name(w, "scenario_type", t.Type);
                            if (t.ModelSet != 0) Name(w, "model_set", t.ModelSet);
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                    }
                });
                if (area is not null) meshes.Marker("scenario_point", (240, 220, 40), p.Position + new Vector3(0, 0, 0.5f), 0.3f);
            }
        int edges = 0, resolved = 0;
        using (var layer = new WorldLayer(output, "scenario_chain_edges"))
            foreach (var c in sets.SelectMany(s => s.Value.Chains))
                foreach (var e in c.Edges)
                {
                    edges++;
                    if (!byGuid.TryGetValue(e.From, out var a) || !byGuid.TryGetValue(e.To, out var b)) continue;
                    resolved++;
                    if (!Within(area, a) && !Within(area, b)) continue;
                    layer.Line([a, b], w =>
                    {
                        w.WriteString("kind", "scenario_chain_edge");
                        w.WriteString("chain", c.Id.ToString("x16"));
                        w.WriteString("from", e.From.ToString("x16"));
                        w.WriteString("to", e.To.ToString("x16"));
                        w.WriteNumber("nav_mode", e.NavMode);
                        w.WriteNumber("action", e.Action);
                        w.WriteNumber("speed", e.Speed);
                        w.WriteNumber("extra", e.Extra);
                    });
                }
        using (var lines = new StreamWriter(Path.Combine(output, "scenario_chains.jsonl")))
            foreach (var c in sets.SelectMany(s => s.Value.Chains))
                lines.WriteLine(JsonSerializer.Serialize(new { chain = c.Id.ToString("x16"), max_users = c.MaxUsers, flags = c.Flags, nodes = c.Nodes.Select(g => g.ToString("x16")), edges = c.Edges.Length }));
        using (var layer = new WorldLayer(output, "scenario_clusters"))
            foreach (var c in sets.SelectMany(s => s.Value.Clusters))
            {
                if (!Within(area, c.Centre)) continue;
                layer.Point(c.Centre, w =>
                {
                    w.WriteString("kind", "scenario_cluster");
                    w.WriteString("guid", c.Guid.ToString("x16"));
                    WorldLayer.Number(w, "radius", c.Radius);
                    w.WriteNumber("points", c.Points.Length);
                    w.WriteStartArray("point_guids");
                    foreach (var g in c.Points) w.WriteStringValue(g.ToString("x16"));
                    w.WriteEndArray();
                });
            }
        bool glb = area is not null && meshes.Write(Path.Combine(output, "scenarios.glb"));
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("files_with_points", sets.Count(s => s.Value.Points.Count > 0));
            w.WriteNumber("files_with_chains", sets.Count(s => s.Value.Chains.Count > 0));
            w.WriteNumber("files_with_clusters", sets.Count(s => s.Value.Clusters.Count > 0));
            w.WriteNumber("scenario_points", points.Count);
            w.WriteNumber("scenario_chains", sets.Sum(s => s.Value.Chains.Count));
            w.WriteNumber("chain_edges", edges);
            w.WriteNumber("chain_edges_resolved", resolved);
            w.WriteNumber("scenario_clusters", sets.Sum(s => s.Value.Clusters.Count));
            w.WriteNumber("points_with_cluster", points.Count(p => p.Cluster != 0));
            w.WriteNumber("points_with_time_overrides", points.Count(p => p.TimeOverrides.Length > 0));
            Histogram(w, "ped_roles", points.Where(p => p.PedRole != 0).Select(p => PedSchedules.PedRole(p.PedRole)), k => k);
            Histogram(w, "flags", points.SelectMany(p => p.FlagBits()), FlagLabel);
            Histogram(w, "scenario_types", points.Select(p => p.Type), h => NameDictionary.Current.Lookup(h) ?? h.ToString("x8"));
        });
        Console.WriteLine($"{points.Count:N0} scenario points ({points.Count(p => p.PedRole != 0):N0} with a ped role, {points.Count(p => p.Cluster != 0):N0} in a cluster, {points.Count(p => p.TimeOverrides.Length > 0):N0} with time overrides), "
            + $"{sets.Sum(s => s.Value.Chains.Count):N0} chains with {edges:N0} edges ({resolved:N0} resolved), {sets.Sum(s => s.Value.Clusters.Count):N0} clusters" + (glb ? ", scenarios.glb" : "") + $" -> {output}");
        return 0;
    }

    private static string CoverUsage(byte u) => u switch { 0 => "wall_to_left", 1 => "wall_to_right", 2 => "wall_to_neither", 3 => "wall_to_both", _ => $"usage{u}" };

    private static string CoverHeight(byte h) => h switch { 0 => "very_low", 1 => "low", 2 => "crouch", 3 => "standing", _ => $"class{h}" };

    private sealed class CoverSet
    {
        public CoverRegion? Region;
        public List<CoverSwap> Swaps = [];
        public IReadOnlyList<SchemaEnum> Enums = [];
    }

    public static int Cover(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        var metas = index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.Resource && e.Sub == "7a" && e.Archive.Equals("navmeshes.rpf", StringComparison.OrdinalIgnoreCase));
        var sets = Scan(root, metas, r =>
        {
            var region = WorldRecords.CoverRegions(r);
            var swaps = WorldRecords.CoverSwaps(r);
            return region is null && swaps.Count == 0 ? null : new CoverSet { Region = region, Swaps = swaps, Enums = region is null ? [] : PlacementSchema.Enums(r) };
        });
        var flagNames = new Dictionary<int, uint>();
        foreach (var e in sets.SelectMany(s => s.Value.Enums).Where(e => e.Name == WorldRecords.CoverFlagsEnum))
            foreach (var (name, value) in e.Values) flagNames.TryAdd(value, name);
        string FlagLabel(int bit) => flagNames.TryGetValue(bit, out uint h) ? NameDictionary.Current.Lookup(h) ?? h.ToString("x8") : $"bit{bit}";
        var regions = sets.Where(s => s.Value.Region is not null).Select(s => (s.Entry, Region: s.Value.Region!)).ToList();
        if (area is { } a)
            regions = regions.Where(r => r.Region.Max.X >= a.Centre.X - a.Radius && r.Region.Min.X <= a.Centre.X + a.Radius && r.Region.Max.Y >= a.Centre.Y - a.Radius && r.Region.Min.Y <= a.Centre.Y + a.Radius).ToList();
        var points = regions.SelectMany(r => r.Region.Points).Where(p => Within(area, p.Position)).ToList();
        var swaps = sets.SelectMany(s => s.Value.Swaps).ToList();
        using (var layer = new WorldLayer(output, "cover_regions"))
            foreach (var (entry, r) in regions)
                layer.Polygon([new(r.Min.X, r.Min.Y, r.Min.Z), new(r.Max.X, r.Min.Y, r.Min.Z), new(r.Max.X, r.Max.Y, r.Min.Z), new(r.Min.X, r.Max.Y, r.Min.Z)], w =>
                {
                    w.WriteString("kind", r.Standalone ? "cover_point_set" : "cover_region");
                    w.WriteString("entry", entry.Display);
                    w.WriteNumber("version", r.Version);
                    WorldLayer.Hash(w, "name", r.Name);
                    w.WriteNumber("points", r.Points.Count);
                    w.WriteNumber("edges", r.Edges);
                });
        var meshes = new WorldMeshes();
        if (area is not null)
            using (var layer = new WorldLayer(output, "cover_points"))
                foreach (var p in points)
                {
                    layer.Point(p.Position, w =>
                    {
                        w.WriteString("kind", "cover_point");
                        WorldLayer.Number(w, "direction", p.Direction);
                        WorldLayer.Number(w, "height", p.Height);
                        w.WriteString("usage", CoverUsage(p.Usage));
                        w.WriteString("height_class", CoverHeight(p.HeightClass));
                        w.WriteStartArray("flags");
                        foreach (int b in Bits(p.AllFlags)) w.WriteStringValue(FlagLabel(b));
                        w.WriteEndArray();
                        w.WriteString("self", $"{p.Self.Region}:{p.Self.Local}:{p.Self.Guid:x16}");
                        if (p.Previous.Guid != 0) w.WriteString("previous", $"{p.Previous.Region}:{p.Previous.Local}:{p.Previous.Guid:x16}");
                        if (p.Next.Guid != 0) w.WriteString("next", $"{p.Next.Region}:{p.Next.Local}:{p.Next.Guid:x16}");
                        if (p.Material != 0) w.WriteString("material", p.Material.ToString("x16"));
                    });
                    float yaw = p.Direction * MathF.PI / 180f;
                    var forward = new Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0) * 0.6f;
                    meshes.Polygon("cover_" + CoverHeight(p.HeightClass), CoverColour(p.HeightClass), [p.Position + forward, p.Position - forward + new Vector3(forward.Y, -forward.X, 0) * 0.5f, p.Position - forward - new Vector3(forward.Y, -forward.X, 0) * 0.5f]);
                }
        bool glb = area is not null && meshes.Write(Path.Combine(output, "cover_points.glb"));
        using (var lines = new StreamWriter(Path.Combine(output, "cover_swaps.jsonl")))
            foreach (var s in swaps)
                lines.WriteLine(JsonSerializer.Serialize(new { region = s.Region, swap_name = s.Name.ToString("x16"), hash_a = s.A.ToString("x8"), hash_b = s.B.ToString("x8") }));
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("regions", regions.Count(r => !r.Region.Standalone));
            w.WriteNumber("point_sets_without_region", regions.Count(r => r.Region.Standalone));
            w.WriteNumber("points_in_regions", regions.Where(r => !r.Region.Standalone).Sum(r => (long)r.Region.Points.Count));
            w.WriteNumber("points", points.Count);
            w.WriteNumber("edges", regions.Sum(r => (long)r.Region.Edges));
            w.WriteNumber("swaps", swaps.Count);
            Histogram(w, "usage", points.Select(p => CoverUsage(p.Usage)), k => k);
            Histogram(w, "height_class", points.Select(p => CoverHeight(p.HeightClass)), k => k);
            Histogram(w, "version", regions.Select(r => r.Region.Version), k => k.ToString());
            w.WriteStartArray("flags");
            var counts = new SortedDictionary<int, long>();
            foreach (var p in points)
                foreach (int b in Bits(p.AllFlags)) counts[b] = counts.GetValueOrDefault(b) + 1;
            foreach (var (bit, count) in counts)
            {
                w.WriteStartObject();
                w.WriteNumber("bit", bit);
                w.WriteString("name", FlagLabel(bit));
                w.WriteNumber("count", count);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        });
        Console.WriteLine($"{regions.Count(r => !r.Region.Standalone):N0} cover regions (+{regions.Count(r => r.Region.Standalone):N0} point sets without a region record), {points.Count:N0} cover points, {regions.Sum(r => (long)r.Region.Edges):N0} edges, {swaps.Count:N0} swap entries, {flagNames.Count} named flag bits" + (glb ? ", cover_points.glb" : "") + $" -> {output}");
        return 0;
    }

    private static (byte, byte, byte) CoverColour(byte height) => height switch { 0 => (80, 200, 80), 1 => (200, 200, 60), 2 => (230, 140, 40), _ => (220, 60, 60) };

    private static List<T> FromPso<T>(string root, IReadOnlyList<IndexEntry> index, uint structHash, Func<PsoFile, T> read)
    {
        var result = new List<T>();
        var needle = BitConverter.GetBytes(structHash);
        foreach (var e in index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.Pso && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (data.AsSpan().IndexOf(needle) >= 0 && PsoFile.Parse(data) is { } pso && pso.Structs.ContainsKey(structHash)) result.Add(read(pso));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        return result;
    }

    public static int CarParkLayer(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        var systems = FromPso(root, index, WorldRecords.CarParkManagerStruct, WorldRecords.CarParks);
        if (systems.Count == 0)
        {
            Console.Error.WriteLine("No car park manager found in levels.rpf.");
            return 1;
        }
        var parks = systems.SelectMany(s => s.CarParks).Where(c => Within(area, c.Position)).ToList();
        var profiles = systems.SelectMany(s => s.Profiles).ToList();
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "car_parks"))
            foreach (var c in parks)
            {
                var ring = WorldRecords.Rectangle(c.Position, MathF.Max(c.Size.X, 1), MathF.Max(c.Size.Y, 1), c.Yaw);
                layer.Polygon(ring, w =>
                {
                    w.WriteString("kind", "car_park");
                    w.WriteNumber("index", c.Index);
                    Name(w, "name", c.Name);
                    Name(w, "density_profile", c.Density);
                    w.WriteNumber("spaces", c.Spaces);
                    w.WriteNumber("zones", c.Zones.Count);
                    w.WriteNumber("entrances", c.Entrances.Count);
                    WorldLayer.Vector(w, "orientation", c.Orientation);
                    WorldLayer.Vector(w, "scale", c.Size);
                    w.WriteString("flags_a", c.FlagsA.ToString("x"));
                    w.WriteString("flags_b", c.FlagsB.ToString("x"));
                    WorldLayer.Number(w, "min_y", c.MinY);
                    WorldLayer.Number(w, "max_y", c.MaxY);
                    w.WriteStartArray("vehicles");
                    foreach (var v in c.Weights)
                    {
                        w.WriteStartObject();
                        Name(w, "model", v.Model);
                        w.WriteNumber("weight", v.Weight);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("tags");
                    foreach (uint t in c.Tags) w.WriteStringValue(t.ToString("x8"));
                    w.WriteEndArray();
                });
                if (area is not null) meshes.Polygon("car_park", (60, 120, 220), ring);
            }
        using (var layer = new WorldLayer(output, "parking_zones"))
            foreach (var c in parks)
                foreach (var z in c.Zones)
                {
                    var ring = z.Footprint();
                    layer.Polygon(ring, w =>
                    {
                        w.WriteString("kind", z is ParkingCurve ? "parking_curve" : "parking_grid");
                        w.WriteNumber("car_park", c.Index);
                        w.WriteNumber("spaces", z.Spaces);
                        w.WriteString("flags", z.Flags.ToString("x"));
                        WorldLayer.Number(w, "spacing_a", z.SpacingA);
                        WorldLayer.Number(w, "spacing_b", z.SpacingB);
                        WorldLayer.Number(w, "fill", z.Fill);
                        WorldLayer.Vector(w, "scale", z.Scale);
                        if (z is ParkingCurve curve)
                        {
                            WorldLayer.Number(w, "radius", curve.Radius);
                            WorldLayer.Number(w, "arc_length", curve.ArcLength);
                            WorldLayer.Number(w, "heading", curve.Heading);
                            w.WriteBoolean("clockwise", curve.Clockwise);
                        }
                    });
                    if (area is null) continue;
                    float bottom = ring[0].Z, top = bottom + Math.Clamp(z.Scale.Z, 0.5f, 20f);
                    meshes.Polygon(z is ParkingCurve ? "parking_curve" : "parking_grid", z is ParkingCurve ? ((byte)230, (byte)150, (byte)40) : ((byte)70, (byte)200, (byte)120), [.. ring.Select(p => p with { Z = top })]);
                    for (int i = 0; i < ring.Length; i++)
                    {
                        var p0 = ring[i];
                        var p1 = ring[(i + 1) % ring.Length];
                        meshes.Polygon("parking_wall", (150, 150, 150), [p0 with { Z = bottom }, p1 with { Z = bottom }, p1 with { Z = top }, p0 with { Z = top }]);
                    }
                }
        using (var layer = new WorldLayer(output, "car_park_entrances"))
            foreach (var c in parks)
                foreach (var e in c.Entrances)
                    layer.Point(e.Position, w =>
                    {
                        w.WriteString("kind", "car_park_entrance");
                        w.WriteNumber("car_park", c.Index);
                        w.WriteNumber("entrance_type", e.Type);
                    });
        File.WriteAllText(Path.Combine(output, "density_profiles.json"), JsonSerializer.Serialize(profiles.Select(p => new { name = NameDictionary.Current.Lookup(p.Name) ?? p.Name.ToString("x8"), densities_2h = p.Densities }), new JsonSerializerOptions { WriteIndented = true }));
        bool glb = area is not null && meshes.Write(Path.Combine(output, "car_parks.glb"));
        int curves = parks.Sum(c => c.Zones.Count(z => z is ParkingCurve)), grids = parks.Sum(c => c.Zones.Count(z => z is ParkingGrid));
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("car_parks", parks.Count);
            w.WriteNumber("grid_strips", grids);
            w.WriteNumber("curve_strips", curves);
            w.WriteNumber("spaces", parks.Sum(c => c.Spaces));
            w.WriteNumber("entrances", parks.Sum(c => c.Entrances.Count));
            w.WriteNumber("vehicle_weights", parks.Sum(c => c.Weights.Count));
            w.WriteNumber("density_profiles", profiles.Count);
        });
        Console.WriteLine($"{parks.Count:N0} car parks, {grids:N0} grid strips + {curves:N0} curved strips, {parks.Sum(c => c.Spaces):N0} spaces, {parks.Sum(c => c.Entrances.Count):N0} entrances, {profiles.Count:N0} density profiles" + (glb ? ", car_parks.glb" : "") + $" -> {output}");
        return 0;
    }

    public static int ElevatorLayer(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        var systems = FromPso(root, index, WorldRecords.ElevatorManagerStruct, WorldRecords.Elevators);
        if (systems.Count == 0)
        {
            Console.Error.WriteLine("No elevator manager found in levels.rpf.");
            return 1;
        }
        var cars = systems.SelectMany(s => s.Cars).ToList();
        var shafts = systems.SelectMany(s => s.Shafts).Where(s => s.Stops.Count > 0 && s.Stops.Any(p => Within(area, p.Position))).ToList();
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "elevator_shafts"))
            foreach (var s in shafts)
            {
                var ordered = s.Stops.OrderBy(p => p.Position.Z).Select(p => p.Position).ToList();
                layer.Line(ordered, w =>
                {
                    w.WriteString("kind", "elevator_shaft");
                    w.WriteNumber("index", s.Index);
                    Name(w, "name", s.Name);
                    Name(w, "car", s.Car);
                    WorldLayer.Hash(w, "tag", s.Tag);
                    w.WriteString("guid", s.Guid.ToString("x16"));
                    w.WriteNumber("mode", s.Mode);
                    w.WriteString("flags", s.Flags.ToString("x"));
                    w.WriteNumber("stops", s.Stops.Count);
                    WorldLayer.Number(w, "travel_height", ordered[^1].Z - ordered[0].Z);
                    w.WriteStartArray("timing");
                    foreach (float t in s.Timing) w.WriteNumberValue(MathF.Round(t, 4));
                    w.WriteEndArray();
                    w.WriteNumber("linked_hashes", s.LinkedHashes.Length);
                    w.WriteNumber("linked_guids", s.LinkedGuids.Length);
                });
                if (area is null) continue;
                float cx = ordered.Average(p => p.X), cy = ordered.Average(p => p.Y);
                meshes.Box("elevator_shaft", (120, 120, 140), new Vector3(cx - 1.2f, cy - 1.2f, ordered[0].Z), new Vector3(cx + 1.2f, cy + 1.2f, ordered[^1].Z + 3f));
            }
        using (var layer = new WorldLayer(output, "elevator_stops"))
            foreach (var s in shafts)
                foreach (var stop in s.Stops)
                {
                    layer.Point(stop.Position, w =>
                    {
                        w.WriteString("kind", "elevator_stop");
                        w.WriteNumber("shaft", s.Index);
                        Name(w, "name", stop.Name);
                        Name(w, "label", stop.Label);
                        w.WriteNumber("floor", stop.Floor);
                        WorldLayer.Vector(w, "rotation", stop.Rotation);
                        WorldLayer.Number(w, "wait_time", stop.WaitTime);
                        w.WriteString("flags", stop.Flags.ToString("x"));
                        w.WriteBoolean("disabled", stop.Disabled);
                        if (stop.Interior != 0) Name(w, "interior", stop.Interior);
                        w.WriteStartArray("entities");
                        foreach (ulong g in stop.Entities.Where(g => g != 0)) w.WriteStringValue(g.ToString("x16"));
                        w.WriteEndArray();
                    });
                    if (area is not null) meshes.Box(stop.Disabled ? "elevator_stop_disabled" : "elevator_stop", stop.Disabled ? ((byte)120, (byte)120, (byte)120) : ((byte)250, (byte)110, (byte)40), stop.Position - new Vector3(1.6f, 1.6f, 0), stop.Position + new Vector3(1.6f, 1.6f, 0.35f));
                }
        File.WriteAllText(Path.Combine(output, "elevator_cars.json"), JsonSerializer.Serialize(cars.Select(c => new
        {
            name = NameDictionary.Current.Lookup(c.Name) ?? c.Name.ToString("x8"), speed = c.Speed, acceleration = c.Acceleration, deceleration = c.Deceleration,
            audio_up = c.AudioUp.ToString("x8"), audio_down = c.AudioDown.ToString("x8"), max_range = c.MaxRange,
            extents_a = new[] { c.ExtentsA.X, c.ExtentsA.Y, c.ExtentsA.Z }, extents_b = new[] { c.ExtentsB.X, c.ExtentsB.Y, c.ExtentsB.Z }, extents_c = new[] { c.ExtentsC.X, c.ExtentsC.Y, c.ExtentsC.Z },
        }), new JsonSerializerOptions { WriteIndented = true }));
        bool glb = area is not null && meshes.Write(Path.Combine(output, "elevators.glb"));
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteNumber("cars", cars.Count);
            w.WriteNumber("shafts", shafts.Count);
            w.WriteNumber("stops", shafts.Sum(s => s.Stops.Count));
            w.WriteNumber("disabled_stops", shafts.Sum(s => s.Stops.Count(p => p.Disabled)));
            Histogram(w, "stops_per_shaft", shafts.Select(s => s.Stops.Count), k => k.ToString());
            Histogram(w, "shaft_modes", shafts.Select(s => s.Mode), k => k.ToString());
        });
        Console.WriteLine($"{cars.Count:N0} elevator cars, {shafts.Count:N0} shafts, {shafts.Sum(s => s.Stops.Count):N0} stops ({shafts.Sum(s => s.Stops.Count(p => p.Disabled)):N0} disabled)" + (glb ? ", elevators.glb" : "") + $" -> {output}");
        return 0;
    }

    public static int SectorGrids(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var grids = SectorGrid.Load(index, root);
        if (grids.Count == 0)
        {
            Console.Error.WriteLine("No sector grid found in levels.rpf.");
            return 1;
        }
        for (int i = 0; i < grids.Count; i++)
        {
            var g = grids[i];
            using var layer = new WorldLayer(output, $"sector_grid_{i + 1}_{(int)g.CellSize}m_{(g.IsMapGroups ? "map_groups" : "cells")}");
            foreach (var s in g.Sectors)
            {
                var (min, max) = s.Bounds(g.CellSize);
                layer.Polygon([new(min.X, min.Y, 0), new(max.X, min.Y, 0), new(max.X, max.Y, 0), new(min.X, max.Y, 0)], w =>
                {
                    w.WriteString("kind", "sector");
                    w.WriteNumber("x", s.X);
                    w.WriteNumber("y", s.Y);
                    w.WriteString("bundle", s.Bundle.ToString("x8"));
                    w.WriteNumber("bundle_index", s.Index);
                    if (s.MapGroup != 0) w.WriteString("map_group", s.MapGroup.ToString("x16"));
                });
            }
        }
        Json(Path.Combine(output, "summary.json"), w =>
        {
            w.WriteStartArray("grids");
            for (int i = 0; i < grids.Count; i++)
            {
                var g = grids[i];
                w.WriteStartObject();
                w.WriteNumber("order", i + 1);
                w.WriteString("entry", g.Entry);
                w.WriteString("kind", g.IsMapGroups ? "map_groups" : "cells");
                w.WriteNumber("cell_size", g.CellSize);
                w.WriteNumber("records", g.Sectors.Count);
                w.WriteNumber("cells", g.Cells);
                w.WriteNumber("bundles", g.Bundles);
                w.WriteNumber("map_groups", g.MapGroups);
                if (g.CellRange is { } r)
                {
                    w.WriteStartArray("cell_range");
                    foreach (int v in new[] { r.X0, r.Y0, r.X1, r.Y1 }) w.WriteNumberValue(v);
                    w.WriteEndArray();
                    w.WriteStartArray("world_box");
                    foreach (float v in new[] { r.X0 * g.CellSize, r.Y0 * g.CellSize, (r.X1 + 1) * g.CellSize, (r.Y1 + 1) * g.CellSize }) w.WriteNumberValue(v);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
        });
        foreach (var (g, i) in grids.Select((g, i) => (g, i)))
            Console.WriteLine($"  grid {i + 1}: {g.Sectors.Count:N0} records, {(g.IsMapGroups ? $"{g.MapGroups:N0} map groups" : "cells")}, {g.Cells:N0} distinct cells of {g.CellSize} m, {g.Bundles:N0} bundles");
        Console.WriteLine($"{grids.Count} sector grids -> {output}");
        return 0;
    }
}
