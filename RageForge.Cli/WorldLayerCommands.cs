/* RAGEFORGE - World Layer Commands */

using System.Numerics;
using RageForge.Gta6.Index;
using RageForge.Gta6.Rpf9;
using RageForge.Gta6.World;

static partial class WorldLayerCommands
{
    public static int? Run(string[] args)
    {
        if (args.Length < 3) return null;
        Func<string, IReadOnlyList<IndexEntry>, string, int>? command = args[0] switch
        {
            "water" => Water,
            "paths" => Paths,
            "timecycle" => Timecycle,
            "world" => (root, index, output) => World(root, index, output, Area(args, 3)),
            "records" => (root, index, output) => Records(root, index, output, Area(args, 3)),
            "lights" => (root, index, output) => Lights(root, index, output, Area(args, 3)),
            "placements" => (root, index, output) => Placements(root, index, output, Area(args, 3)),
            "collision" => (root, index, output) => Collision(root, index, output, Area(args, 3)),
            _ => PopulationCommand(args),
        };
        if (command is null) return null;
        string root = args[1], output = args[2];
        TocCipher.Use(root);
        try
        {
            var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
            if (index.Count == 0)
            {
                Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
                return 1;
            }
            Directory.CreateDirectory(output);
            return command(root, index, output);
        }
        finally
        {
            TocCipher.Shutdown();
        }
    }

    private static (Vector2 Centre, float Radius)? Area(string[] args, int at) =>
        args.Length >= at + 3 && float.TryParse(args[at], System.Globalization.CultureInfo.InvariantCulture, out float x)
        && float.TryParse(args[at + 1], System.Globalization.CultureInfo.InvariantCulture, out float y)
        && float.TryParse(args[at + 2], System.Globalization.CultureInfo.InvariantCulture, out float radius)
            ? (new Vector2(x, y), radius) : null;

    private static (byte, byte, byte) Colour(string key)
    {
        uint h = RageForge.Core.Hashing.Joaat.Hash(key);
        return ((byte)(64 + (h & 0xbf)), (byte)(64 + (h >> 8 & 0xbf)), (byte)(64 + (h >> 16 & 0xbf)));
    }

    public static int Collision(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        var names = SurfaceNames.Load(index, root);
        var triangles = new System.Collections.Concurrent.ConcurrentDictionary<ushort, long>();
        var primitives = new System.Collections.Concurrent.ConcurrentDictionary<(ushort, CollisionPrimitiveKind), long>();
        var meshes = new WorldMeshes();
        var gate = new Lock();
        int bounds = 0;
        var candidates = index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.RageObj && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            CollisionBounds? b;
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                b = CollisionBounds.Probe(r) ? CollisionBounds.Parse(r) : null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
                return;
            }
            if (b is null) return;
            Interlocked.Increment(ref bounds);
            for (int t = 0; t < b.Surfaces.Count; t++) triangles.AddOrUpdate(b.Surfaces[t], 1, (_, n) => n + 1);
            foreach (var p in b.Primitives) primitives.AddOrUpdate((p.Surface, p.Kind), 1, (_, n) => n + 1);
            if (area is not { } a) return;
            lock (gate)
                for (int t = 0; t + 2 < b.Indices.Count && t / 3 < b.Surfaces.Count; t += 3)
                {
                    Vector3 p0 = b.Positions[(int)b.Indices[t]], p1 = b.Positions[(int)b.Indices[t + 1]], p2 = b.Positions[(int)b.Indices[t + 2]];
                    var c = (p0 + p1 + p2) / 3;
                    if (Vector2.Distance(new Vector2(c.X, c.Y), a.Centre) > a.Radius) continue;
                    string category = SurfaceNames.CategoryOf(names.NameOf(b.Surfaces[t / 3]));
                    meshes.Polygon(category, Colour(category), [p0, p1, p2]);
                }
        });
        using (var jsonFile = File.Create(Path.Combine(output, "surfaces.json"))) using (var json = new System.Text.Json.Utf8JsonWriter(jsonFile, new System.Text.Json.JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("bounds", bounds);
            json.WriteNumber("known_names", names.Count);
            json.WriteStartArray("surfaces");
            foreach (var id in triangles.Keys.Concat(primitives.Keys.Select(k => k.Item1)).Distinct().OrderByDescending(id => triangles.GetValueOrDefault(id)))
            {
                json.WriteStartObject();
                json.WriteString("id", id.ToString("x4"));
                if (names.NameOf(id) is { } name) json.WriteString("name", name);
                json.WriteString("category", SurfaceNames.CategoryOf(names.NameOf(id)));
                json.WriteNumber("triangles", triangles.GetValueOrDefault(id));
                foreach (var kind in Enum.GetValues<CollisionPrimitiveKind>())
                    if (primitives.GetValueOrDefault((id, kind)) is > 0 and var n) json.WriteNumber(kind == CollisionPrimitiveKind.Box ? "boxes" : kind.ToString().ToLowerInvariant() + "s", n);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        bool glb = area is not null && meshes.Write(Path.Combine(output, "collision.glb"));
        long total = triangles.Values.Sum(), named = triangles.Where(kv => names.NameOf(kv.Key) is not null).Sum(kv => kv.Value);
        Console.WriteLine($"{bounds:N0} collision bounds, {triangles.Count:N0} surface ids ({triangles.Keys.Count(k => names.NameOf(k) is not null):N0} named), {total:N0} triangles ({(total == 0 ? 0 : 100.0 * named / total):F1} % on named surfaces){(glb ? $", {meshes.Triangles:N0} triangles in collision.glb" : "")} -> {output}");
        return 0;
    }

    public static int Paths(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        if (RoadNetwork.Load(index, root) is not { } roads)
        {
            Console.Error.WriteLine("No road network found.");
            return 1;
        }
        var streets = RoadNetwork.LoadStreetLabels(index, root);
        var byAddress = new Dictionary<uint, int>();
        var byKey = new Dictionary<uint, int>();
        for (int i = 0; i < roads.Nodes.Count; i++)
        {
            byAddress.TryAdd(roads.Nodes[i].Address, i);
            byKey.TryAdd(roads.Nodes[i].Key, i);
        }
        void Address(System.Text.Json.Utf8JsonWriter w, string name, uint a) => w.WriteString(name, $"{a & 0xffff}:{a >> 16}");
        int named = roads.Nodes.Count(n => n.Street != 0 && streets.ContainsKey(n.Street));
        using (var layer = new WorldLayer(output, "road_nodes"))
            foreach (var n in roads.Nodes)
                layer.Point(n.Position, w =>
                {
                    w.WriteString("kind", "road_node");
                    Address(w, "address", n.Address);
                    Address(w, "key", n.Key);
                    WorldLayer.Number(w, "speed_ms", n.SpeedLimit);
                    w.WriteString("road_class", Enum.IsDefined((RoadClass)n.RoadClass) ? ((RoadClass)n.RoadClass).ToString() : $"class{n.RoadClass}");
                    w.WriteString("grip", Enum.IsDefined((RoadGrip)n.Grip) ? ((RoadGrip)n.Grip).ToString() : $"grip{n.Grip}");
                    w.WriteNumber("links", n.LinkCount);
                    w.WriteNumber("density", n.Density);
                    w.WriteString("flags", n.Flags.ToString("x13"));
                    w.WriteStartArray("flag_names");
                    foreach (var f in RoadNetwork.FlagNames(n.Flags, typeof(RoadNodeFlag))) w.WriteStringValue(f);
                    w.WriteEndArray();
                    if (n.Street != 0)
                    {
                        WorldLayer.Hash(w, "street", n.Street);
                        if (streets.TryGetValue(n.Street, out var s))
                        {
                            w.WriteString("street_key", s.Key);
                            w.WriteString("street_label", s.Label);
                        }
                    }
                });
        var meshes = new WorldMeshes();
        int segments = 0;
        using (var layer = new WorldLayer(output, "road_links"))
            foreach (var (from, to, link) in roads.Segments())
            {
                layer.Line([from.Position, to.Position], w =>
                {
                    w.WriteString("kind", "road_link");
                    Address(w, "from", from.Address);
                    Address(w, "to", to.Address);
                    w.WriteNumber("length", link.Length);
                    w.WriteNumber("lanes_to", link.LanesTo);
                    w.WriteNumber("lanes_from", link.LanesFrom);
                    WorldLayer.Number(w, "speed_ms", MathF.Max(from.SpeedLimit, to.SpeedLimit));
                    w.WriteString("flags", link.Flags.ToString("x3"));
                    w.WriteStartArray("flag_names");
                    foreach (var f in RoadNetwork.FlagNames(link.Flags, typeof(RoadLinkFlag))) w.WriteStringValue(f);
                    w.WriteEndArray();
                });
                var along = to.Position - from.Position;
                if (along.LengthSquared() < 1e-4f) continue;
                var side = Vector3.Normalize(Vector3.Cross(along, Vector3.UnitZ)) * MathF.Max(1.5f, 1.75f * (link.LanesTo + link.LanesFrom));
                string cls = Enum.IsDefined((RoadClass)from.RoadClass) ? ((RoadClass)from.RoadClass).ToString() : "other";
                meshes.Polygon(cls, Colour(cls), [from.Position - side, from.Position + side, to.Position + side, to.Position - side]);
                segments++;
            }
        int signalised = 0;
        using (var layer = new WorldLayer(output, "junctions"))
            foreach (var j in roads.Junctions)
            {
                if (!byKey.TryGetValue(j.Node, out int at)) continue;
                var p = roads.Nodes[at].Position;
                if (j.Signalised) signalised++;
                layer.Point(p, w =>
                {
                    w.WriteString("kind", "junction");
                    Address(w, "node_key", j.Node);
                    w.WriteBoolean("signalised", j.Signalised);
                    w.WriteNumber("entrances", j.Entrances.Length);
                    w.WriteStartArray("entrance_nodes");
                    foreach (var e in j.Entrances)
                    {
                        w.WriteStartObject();
                        Address(w, "key", e.Node);
                        w.WriteNumber("lane", e.Lane);
                        w.WriteBoolean("stop", e.Stop);
                        w.WriteBoolean("yield", e.Yield);
                        w.WriteNumber("turns", e.Turns.Length);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("phases");
                    foreach (var ph in j.Phases)
                    {
                        w.WriteStartObject();
                        WorldLayer.Number(w, "duration_s", ph.Duration);
                        w.WriteStartArray("lights");
                        foreach (var l in ph.Lights) w.WriteStringValue($"{l.Entity:x16}/{l.Box}");
                        w.WriteEndArray();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                });
                meshes.Marker(j.Signalised ? "signalised_junction" : "junction", j.Signalised ? ((byte)230, (byte)40, (byte)40) : ((byte)240, (byte)240, (byte)240), p + new Vector3(0, 0, 1), 2f);
            }
        meshes.Write(Path.Combine(output, "roads.glb"));
        Console.WriteLine($"{roads.Nodes.Count:N0} nodes ({roads.Nodes.Count(n => n.Street != 0):N0} on a street, {named:N0} with a label), {roads.Links.Count:N0} links, {segments:N0} segments, {roads.Junctions.Count:N0} junctions ({signalised:N0} signalised) -> {output}");
        return 0;
    }

    private static List<(IndexEntry Entry, T Value)> Scan<T>(string root, IEnumerable<IndexEntry> entries, Func<RageForge.Gta6.Carve.RageResource, T?> read, bool withGfx = false) where T : class
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<(IndexEntry, T)>();
        Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                if (read(e.Load(Path.Combine(root, e.Archive), withGfx)) is { } v) found.Add((e, v));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return [.. found.OrderBy(f => f.Item1.Archive, StringComparer.Ordinal).ThenBy(f => f.Item1.Offset)];
    }

    private static Dictionary<uint, string> ModelNames(IReadOnlyList<IndexEntry> index)
    {
        var names = new Dictionary<uint, string>();
        foreach (var e in index)
            if (e.Tag is "dr" or "ft" or "dd") names.TryAdd(RageForge.Core.Hashing.Joaat.Hash(e.Name), e.Name);
        return names;
    }

    public static int Placements(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        var files = Scan(root, index.Where(e => e.Tag is "mp" or "it"), r => MapPlacement.Parse(r));
        var details = Scan(root, index.Where(e => e.Archetypes is { Length: > 0 } || e.Tag is "it"), r => ArchetypeDetails.Parse(r) is { Count: > 0 } d ? d : null);
        var archetypes = new Dictionary<uint, ArchetypeDetail>();
        foreach (var (_, list) in details)
            foreach (var d in list)
                if (!archetypes.TryGetValue(d.Name, out var known) || known.Kind == ArchetypeKind.Base && d.Kind != ArchetypeKind.Base) archetypes[d.Name] = d;
        var names = ModelNames(index);
        var fileIds = index.Where(e => e.Toc?.Entry.FileId is not null).Select(e => e.Toc!.Entry.FileId!.Value).ToHashSet();
        int assetHits = archetypes.Values.Count(a => a.Asset64 != 0 && fileIds.Contains(a.Asset64));
        int dictionaryHits = archetypes.Values.Count(a => a.Dictionary64 != 0 && fileIds.Contains(a.Dictionary64));
        var placements = files.Select(f => f.Value).ToList();
        var parents = LodLinks.Resolve(placements);
        var interiors = new Dictionary<uint, (int File, InteriorDef Def)>();
        for (int f = 0; f < placements.Count; f++)
            foreach (var d in placements[f].Interiors) interiors.TryAdd(d.Name, (f, d));
        bool Inside(Vector3 p) => area is not { } a || Vector2.Distance(new Vector2(p.X, p.Y), a.Centre) <= a.Radius;
        string Id(int f) => $"{files[f].Entry.Archive}@{files[f].Entry.Offset:x}";
        int written = 0, linked = 0, withParent = 0, timed = 0, interiorEntities = 0;
        using (var layer = new WorldLayer(output, "entities"))
        using (var rooms = new WorldLayer(output, "interiors"))
        {
            void Entity(MapEntity e, int f, int i, string space, LodParent? parent, uint interior)
            {
                if (!Inside(e.Position)) return;
                written++;
                archetypes.TryGetValue(e.Archetype, out var def);
                if (def.TimeFlags != 0) timed++;
                layer.Point(e.Position, w =>
                {
                    w.WriteString("kind", "entity");
                    w.WriteString("file", Id(f));
                    w.WriteNumber("index", i);
                    w.WriteString("space", space);
                    WorldLayer.Hash(w, "archetype", e.Archetype);
                    if (names.TryGetValue(e.Archetype, out var name)) w.WriteString("name", name);
                    w.WriteStartArray("rotation");
                    foreach (float c in new[] { -e.Rotation.X, -e.Rotation.Y, -e.Rotation.Z, e.Rotation.W }) w.WriteNumberValue(float.IsFinite(c) ? c : 0f);
                    w.WriteEndArray();
                    WorldLayer.Number(w, "scale_xy", e.ScaleXY);
                    WorldLayer.Number(w, "scale_z", e.ScaleZ);
                    w.WriteString("lod_level", e.HasLodLevel ? e.Level.ToString() : "Unknown");
                    WorldLayer.Number(w, "lod_distance", e.LodDistance > 0 ? e.LodDistance : def.LodDistance);
                    w.WriteString("flags", e.Flags.ToString("x8"));
                    if (parent is { } p)
                    {
                        w.WriteStartObject("lod_parent");
                        w.WriteString("file", Id(p.File));
                        w.WriteNumber("index", p.Entity);
                        WorldLayer.Hash(w, "archetype", placements[p.File].Entities[p.Entity].Archetype);
                        w.WriteEndObject();
                    }
                    if (def.Name != 0)
                    {
                        w.WriteString("asset_type", def.AssetType.ToString());
                        if (def.Asset64 != 0) w.WriteString("asset64", def.Asset64.ToString("x16"));
                        if (def.TimeFlags != 0)
                        {
                            w.WriteString("time_flags", def.TimeFlags.ToString("x6"));
                            w.WriteStartArray("hours");
                            foreach (int h in def.Hours()) w.WriteNumberValue(h);
                            w.WriteEndArray();
                        }
                    }
                    if (interior != 0) WorldLayer.Hash(w, "interior", interior);
                });
            }
            for (int f = 0; f < placements.Count; f++)
            {
                var mp = placements[f];
                var members = new HashSet<int>(mp.Interiors.SelectMany(d => d.Entities));
                for (int i = 0; i < mp.Entities.Count; i++)
                {
                    if (members.Contains(i)) continue;
                    var parent = parents[f][i];
                    if (mp.Entities[i].LodParentIndex >= 0) withParent++;
                    if (parent is not null) linked++;
                    Entity(mp.Entities[i], f, i, mp.IsInterior ? "interior" : "world", parent, 0);
                }
                foreach (var instance in mp.InteriorInstances)
                {
                    bool known = interiors.TryGetValue(instance.Archetype, out var mlo);
                    if (Inside(instance.Position))
                        rooms.Point(instance.Position, w =>
                        {
                            w.WriteString("kind", "interior_instance");
                            w.WriteString("file", Id(f));
                            WorldLayer.Hash(w, "archetype", instance.Archetype);
                            if (names.TryGetValue(instance.Archetype, out var name)) w.WriteString("name", name);
                            w.WriteBoolean("resolved", known);
                            if (known)
                            {
                                w.WriteString("interior_file", Id(mlo.File));
                                w.WriteNumber("entities", mlo.Def.Entities.Length);
                                w.WriteNumber("rooms", placements[mlo.File].Rooms.Count);
                            }
                        });
                    if (!known) continue;
                    foreach (int i in mlo.Def.Entities)
                    {
                        interiorEntities++;
                        Entity(MapPlacement.Place(placements[mlo.File].Entities[i], instance), mlo.File, i, "interior_placed", null, instance.Archetype);
                    }
                }
            }
        }
        Console.WriteLine($"{placements.Count:N0} map files, {placements.Sum(p => p.Entities.Count):N0} entities, {linked:N0} of {withParent:N0} LOD parents resolved through the parent map list, "
            + $"{archetypes.Count:N0} archetypes ({archetypes.Values.Count(a => a.Kind == ArchetypeKind.Time):N0} timed, {archetypes.Values.Count(a => a.Asset64 != 0):N0} with a 64-bit asset key, {assetHits:N0} of them and {dictionaryHits:N0} dictionary keys equal to a table-of-contents file id), "
            + $"{interiorEntities:N0} interior entities placed, {written:N0} written ({timed:N0} timed) -> {output}");
        return 0;
    }

    public static int Lights(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        bool Inside(Vector3 p) => area is not { } a || Vector2.Distance(new Vector2(p.X, p.Y), a.Centre) <= a.Radius;
        var metas = index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.Resource && e.Sub == "7a" && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase));
        var files = Scan(root, metas, r =>
        {
            var blocks = MapPlacement.Blocks(r);
            return blocks.Exists(b => b.Hash == LodLights.MapDataStruct) && blocks.Exists(b => b.Hash == LodLights.VectorStruct) ? LodLights.Parse(r) : null;
        }, withGfx: true).Select(f => f.Value).ToList();
        var pairs = LodLights.Pair(files).ToList();
        int paired = pairs.Count(p => p.Shape is not null);
        var cells = new Dictionary<(int, int), List<Vector3>>();
        int written = 0;
        using (var layer = new WorldLayer(output, "distant_lights"))
            foreach (var (light, shape) in pairs)
            {
                if (!Inside(light.Position)) continue;
                written++;
                var key = ((int)MathF.Floor(light.Position.X), (int)MathF.Floor(light.Position.Y));
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = [];
                list.Add(light.Position);
                layer.Point(light.Position, w =>
                {
                    w.WriteString("kind", "distant_light");
                    w.WriteString("colour", light.Colour.ToString("x6"));
                    w.WriteNumber("extra", light.Extra);
                    WorldLayer.Number(w, "intensity", light.Intensity);
                    w.WriteNumber("type", light.Type);
                    w.WriteNumber("flags", light.Flags);
                    WorldLayer.Hash(w, "hash", light.Hash);
                    WorldLayer.Number(w, "time_multiplier", light.TimeMultiplier);
                    WorldLayer.Number(w, "random", light.Random);
                    if (shape is { } s)
                    {
                        WorldLayer.Vector(w, "direction", s.Direction);
                        WorldLayer.Number(w, "range", s.Falloff);
                        WorldLayer.Number(w, "falloff_exponent", s.FalloffExponent);
                        WorldLayer.Number(w, "cone_inner", s.ConeInner);
                        WorldLayer.Number(w, "cone_outer", s.ConeOuter);
                        if (s.Tangent is { } t) WorldLayer.Vector(w, "tangent", t);
                        w.WriteString("object", s.ObjectId.ToString("x8"));
                    }
                });
            }
        string check = "";
        if (area is not null)
        {
            var archetypeLights = new Dictionary<uint, ArchetypeLight[]>();
            foreach (var (_, found) in Scan(root, index.Where(e => e.Archetypes is { Length: > 0 }), r => ArchetypeLights.Parse(r) is { Count: > 0 } d ? d : null))
                foreach (var (k, v) in found) archetypeLights.TryAdd(k, v);
            var maps = Scan(root, index.Where(e => e.Tag is "mp" && e.HasBounds && Inside(new Vector3(e.Bounds.X, e.Bounds.Y, 0))), r => MapPlacement.Parse(r));
            int placed = 0, withOffset = 0, withoutOffset = 0;
            bool Near(Vector3 p)
            {
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        if (cells.TryGetValue(((int)MathF.Floor(p.X) + dx, (int)MathF.Floor(p.Y) + dy), out var list) && list.Exists(q => Vector3.Distance(p, q) < 0.05f)) return true;
                return false;
            }
            using var layer = new WorldLayer(output, "placed_lights");
            foreach (var (_, mp) in maps)
                foreach (var e in mp.Entities)
                {
                    if (!archetypeLights.TryGetValue(e.Archetype, out var list)) continue;
                    var rotation = Quaternion.Normalize(Quaternion.Conjugate(e.Rotation));
                    foreach (var l in list)
                    {
                        Vector3 World(Vector3 local) => e.Position + Vector3.Transform(local * new Vector3(e.ScaleXY, e.ScaleXY, e.ScaleZ), rotation);
                        var plain = World(l.Position - l.ExtensionOffset);
                        if (!Inside(plain)) continue;
                        placed++;
                        if (Near(World(l.Position))) withOffset++;
                        if (Near(plain)) withoutOffset++;
                        layer.Point(plain, w =>
                        {
                            w.WriteString("kind", "placed_light");
                            WorldLayer.Hash(w, "archetype", e.Archetype);
                            w.WriteString("type", l.Kind.ToString());
                            w.WriteString("colour", l.Colour.ToString("x6"));
                            WorldLayer.Number(w, "intensity", l.Intensity);
                            WorldLayer.Number(w, "range", l.Range);
                            WorldLayer.Vector(w, "direction", Vector3.Transform(l.Direction, rotation));
                            w.WriteString("hours", l.Hours.ToString("x6"));
                        });
                    }
                }
            check = $"; {placed:N0} placed archetype lights in the area, {withoutOffset:N0} within 5 cm of a distant light without the extension offset, {withOffset:N0} with it";
        }
        Console.WriteLine($"{files.Count:N0} light files ({files.Count(f => f.IsDistant):N0} distant), {pairs.Count:N0} distant lights, {paired:N0} paired with a LOD light shape, {written:N0} written{check} -> {output}");
        return 0;
    }

    public static int Timecycle(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var t = Timecycles.Load(index, root);
        var weathers = t.Weathers();
        using (var jsonFile = File.Create(Path.Combine(output, "timecycle.json"))) using (var json = new System.Text.Json.Utf8JsonWriter(jsonFile, new System.Text.Json.JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteStartArray("samples");
            foreach (var (hour, easing) in t.Samples)
            {
                json.WriteStartObject();
                json.WriteNumber("hour", hour);
                json.WriteString("easing", easing);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("cycles");
            foreach (var name in t.Cycles.Keys.Order(StringComparer.OrdinalIgnoreCase)) json.WriteStringValue(name);
            json.WriteEndArray();
            json.WriteStartObject("indirection");
            foreach (var (from, to) in t.Indirection) json.WriteString(from, to);
            json.WriteEndObject();
            json.WriteStartArray("weathers");
            foreach (var w in t.WeatherTypes)
            {
                json.WriteStartObject();
                json.WriteString("name", w.Name);
                if (w.DataName is { } d) json.WriteString("cycle", d);
                json.WriteStartArray("modifiers");
                foreach (var m in w.Modifiers) json.WriteStringValue(m);
                json.WriteEndArray();
                if (weathers.TryGetValue(w.Name, out var cycle))
                {
                    if (cycle.HighLevel("cloud_cover") is { } cloud) WorldLayer.Number(json, "cloud_cover", cloud);
                    json.WriteStartObject("variables");
                    foreach (var v in cycle.Variables.Order(StringComparer.Ordinal))
                    {
                        json.WriteStartArray(v);
                        foreach (float h in cycle.Hours) json.WriteNumberValue(float.IsFinite(cycle.Value(v, h)) ? cycle.Value(v, h) : 0f);
                        json.WriteEndArray();
                    }
                    json.WriteEndObject();
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("modifiers");
            foreach (var m in t.Modifiers.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
            {
                json.WriteStartObject();
                json.WriteString("name", m.Name);
                json.WriteStartObject("values");
                foreach (var (k, v) in m.Values) WorldLayer.Number(json, k, v);
                json.WriteEndObject();
                json.WriteStartArray("submodifiers");
                foreach (var sub in m.Submodifiers) json.WriteStringValue(sub);
                json.WriteEndArray();
                json.WriteNumber("axes", m.Axes.Count);
                if (m.CloudCover is { } c) WorldLayer.Number(json, "cloud_cover", c);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        int variables = t.Cycles.Values.SelectMany(c => c.Variables).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Console.WriteLine($"{t.Samples.Count} time samples, {t.Cycles.Count} cycles with {variables} variables, {t.Modifiers.Count:N0} modifiers, {t.WeatherTypes.Count} weather types ({weathers.Count} resolved: {string.Join(", ", weathers.Keys)}) -> {output}");
        return 0;
    }

    private sealed class RecordSet
    {
        public List<BoxOccluder> Boxes = [];
        public List<OccludeModel> Models = [];
        public List<ReflectionProbe> Probes = [];
        public List<ScenarioPoint> Points = [];
        public List<ScenarioCluster> Clusters = [];
        public List<CoverPoint> Cover = [];
        public List<ScenarioChain> Chains = [];
        public List<InteriorProbe> InteriorProbes = [];
        public List<InteriorInstance> Instances = [];
    }

    private static IEnumerable<(ReflectionProbe Probe, uint Interior, uint Room)> PlacedProbes(List<RecordSet> sets)
    {
        foreach (var p in sets.SelectMany(s => s.Probes))
            if (!p.InteriorLocal) yield return (p, 0, 0);
        var instances = sets.SelectMany(s => s.Instances).ToLookup(i => i.Archetype);
        foreach (var p in sets.SelectMany(s => s.InteriorProbes))
            foreach (var at in instances[p.Interior])
                yield return (WorldRecords.Place(p.Local, at), p.Interior, p.Room);
    }

    private static void WriteBits(System.Text.Json.Utf8JsonWriter w, string name, IEnumerable<int> bits)
    {
        w.WriteStartArray(name);
        foreach (int b in bits) w.WriteNumberValue(b);
        w.WriteEndArray();
    }

    public static int Records(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        bool Inside(Vector3 p) => area is not { } a || Vector2.Distance(new Vector2(p.X, p.Y), a.Centre) <= a.Radius;
        uint[] wanted = [WorldRecords.BoxOccluderStruct, WorldRecords.OccludeModelStruct, WorldRecords.ProbeStruct, WorldRecords.ScenarioPointStruct, WorldRecords.ScenarioClusterStruct, WorldRecords.CoverPointStruct, WorldRecords.ScenarioChainStruct, MapPlacement.InteriorInstanceField];
        var metas = index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.Resource && e.Sub == "7a"
            && (e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase) || e.Archive.Equals("navmeshes.rpf", StringComparison.OrdinalIgnoreCase)));
        var sets = Scan(root, metas, r =>
        {
            var blocks = MapPlacement.Blocks(r);
            if (!blocks.Exists(b => wanted.Contains(b.Hash))) return null;
            return new RecordSet
            {
                Boxes = WorldRecords.BoxOccluders(r), Models = WorldRecords.OccludeModels(r), Probes = WorldRecords.Probes(r),
                Points = WorldRecords.ScenarioPoints(r), Clusters = WorldRecords.ScenarioClusters(r), Cover = WorldRecords.CoverPoints(r),
                Chains = WorldRecords.ScenarioChains(r), InteriorProbes = WorldRecords.InteriorProbes(r), Instances = WorldRecords.InteriorInstances(r),
            };
        }).Select(s => s.Value).ToList();
        var elevators = new List<ElevatorStop>();
        var carParks = new List<CarPark>();
        foreach (var e in index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.Pso && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                bool lift = data.AsSpan().IndexOf(BitConverter.GetBytes(WorldRecords.ElevatorManagerStruct)) >= 0, park = data.AsSpan().IndexOf(BitConverter.GetBytes(WorldRecords.CarParkManagerStruct)) >= 0;
                if (!lift && !park || PsoFile.Parse(data) is not { } pso) continue;
                if (lift) elevators.AddRange(WorldRecords.Elevators(pso).Shafts.SelectMany(t => t.Stops));
                if (park) carParks.AddRange(WorldRecords.CarParks(pso).CarParks);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        var meshes = new WorldMeshes();
        var counts = new Dictionary<string, int>();
        void Count(string layer) => counts[layer] = counts.GetValueOrDefault(layer) + 1;
        using (var layer = new WorldLayer(output, "occluders"))
            foreach (var set in sets)
            {
                foreach (var box in set.Boxes)
                {
                    var corners = box.Corners();
                    var centre = box.Transform((box.LocalMin + box.LocalMax) / 2);
                    if (!Inside(centre)) continue;
                    Count("box_occluders");
                    layer.Polygon(corners[..4], w =>
                    {
                        w.WriteString("kind", "box_occluder");
                        WorldLayer.Number(w, "z_min", corners.Min(c => c.Z));
                        WorldLayer.Number(w, "z_max", corners.Max(c => c.Z));
                    });
                    foreach (var (a, b, c, d) in new[] { (0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0) })
                        meshes.Polygon("box_occluder", (40, 140, 240), [corners[a], corners[b], corners[c], corners[d]]);
                }
                foreach (var model in set.Models)
                {
                    if (!Inside((model.Min + model.Max) / 2)) continue;
                    Count("occlude_models");
                    layer.Box(model.Min, model.Max, w =>
                    {
                        w.WriteString("kind", "occlude_model");
                        WorldLayer.Number(w, "z_min", model.Min.Z);
                        WorldLayer.Number(w, "z_max", model.Max.Z);
                        w.WriteNumber("vertices", model.Vertices.Length);
                        w.WriteNumber("triangles", model.Indices.Length / 3);
                        w.WriteString("flags", model.Flags.ToString("x8"));
                    });
                    for (int k = 0; k + 2 < model.Indices.Length; k += 3)
                        meshes.Polygon("occlude_model", (240, 115, 40), [model.Vertices[model.Indices[k]], model.Vertices[model.Indices[k + 1]], model.Vertices[model.Indices[k + 2]]]);
                }
            }
        using (var layer = new WorldLayer(output, "reflection_probes"))
            foreach (var (p, interior, room) in PlacedProbes(sets))
            {
                if (!Inside(p.Centre)) continue;
                Count(interior == 0 ? "reflection_probes" : "interior_reflection_probes");
                var h = p.HalfExtents;
                layer.Polygon([.. new[] { new Vector3(-h.X, -h.Y, -h.Z), new Vector3(h.X, -h.Y, -h.Z), new Vector3(h.X, h.Y, -h.Z), new Vector3(-h.X, h.Y, -h.Z) }.Select(c => p.Centre + Vector3.Transform(c, p.Rotation))], w =>
                {
                    w.WriteString("kind", "reflection_probe");
                    WorldLayer.Vector(w, "centre", p.Centre);
                    WorldLayer.Vector(w, "half_extents", p.HalfExtents);
                    WorldLayer.Vector(w, "influence", p.Influence);
                    w.WriteNumber("priority", p.Priority);
                    w.WriteString("guid", p.Guid.ToString("x16"));
                    if (interior != 0)
                    {
                        WorldLayer.Hash(w, "interior", interior);
                        WorldLayer.Hash(w, "room", room);
                    }
                });
                meshes.Solid(interior == 0 ? "reflection_probe" : "interior_reflection_probe", interior == 0 ? ((byte)40, (byte)200, (byte)240) : ((byte)200, (byte)90, (byte)240), Matrix4x4.CreateFromQuaternion(p.Rotation) * Matrix4x4.CreateTranslation(p.Centre), -h, h);
            }
        using (var layer = new WorldLayer(output, "scenario_points"))
            foreach (var s in sets.SelectMany(s => s.Points))
            {
                if (!Inside(s.Position)) continue;
                Count("scenario_points");
                layer.Point(s.Position, w =>
                {
                    w.WriteString("kind", "scenario_point");
                    w.WriteString("guid", s.Guid.ToString("x16"));
                    WorldLayer.Hash(w, "scenario_type", s.Type);
                    if (s.ModelSet != 0) WorldLayer.Hash(w, "model_set", s.ModelSet);
                    WorldLayer.Number(w, "heading", s.Heading);
                    WriteBits(w, "flag_bits", s.FlagBits());
                    if (s.PedRole != 0) w.WriteString("ped_role", PedSchedules.PedRole(s.PedRole));
                    if (s.Cluster != 0) w.WriteString("cluster", s.Cluster.ToString("x16"));
                    if (s.TimeOverrides.Length > 0) w.WriteNumber("time_overrides", s.TimeOverrides.Length);
                });
                meshes.Marker("scenario_point", (240, 220, 40), s.Position + new Vector3(0, 0, 0.5f), 0.4f);
            }
        using (var layer = new WorldLayer(output, "scenario_clusters"))
            foreach (var c in sets.SelectMany(s => s.Clusters))
            {
                if (!Inside(c.Centre)) continue;
                Count("scenario_clusters");
                layer.Point(c.Centre, w =>
                {
                    w.WriteString("kind", "scenario_cluster");
                    w.WriteString("guid", c.Guid.ToString("x16"));
                    WorldLayer.Number(w, "radius", c.Radius);
                });
            }
        using (var layer = new WorldLayer(output, "cover_points"))
            foreach (var c in sets.SelectMany(s => s.Cover))
            {
                if (!Inside(c.Position)) continue;
                Count("cover_points");
                layer.Point(c.Position, w =>
                {
                    w.WriteString("kind", "cover_point");
                    WorldLayer.Number(w, "direction", c.Direction);
                    WorldLayer.Number(w, "height", c.Height);
                    w.WriteString("usage", c.Usage switch { 0 => "wall_to_left", 1 => "wall_to_right", 2 => "wall_to_neither", 3 => "wall_to_both", _ => $"usage{c.Usage}" });
                    w.WriteString("height_class", c.HeightClass switch { 0 => "very_low", 1 => "low", 2 => "crouch", 3 => "standing", _ => $"class{c.HeightClass}" });
                });
            }
        using (var layer = new WorldLayer(output, "elevators"))
            foreach (var stop in elevators)
            {
                if (!Inside(stop.Position)) continue;
                Count("elevator_stops");
                layer.Point(stop.Position, w =>
                {
                    w.WriteString("kind", "elevator_stop");
                    w.WriteNumber("shaft", stop.Shaft);
                    WorldLayer.Hash(w, "shaft_name", stop.ShaftName);
                    WorldLayer.Hash(w, "name", stop.Name);
                    w.WriteNumber("floor", stop.Floor);
                    w.WriteBoolean("disabled", stop.Disabled);
                });
                meshes.Box("elevator_stop", (250, 110, 40), stop.Position - new Vector3(1.6f, 1.6f, 0), stop.Position + new Vector3(1.6f, 1.6f, 0.35f));
            }
        using (var layer = new WorldLayer(output, "car_parks"))
            foreach (var c in carParks)
            {
                if (!Inside(c.Position)) continue;
                Count("car_parks");
                var half = Vector2.Max(new Vector2(c.Size.X, c.Size.Y), Vector2.One) / 2;
                float cos = MathF.Cos(c.Yaw), sin = MathF.Sin(c.Yaw);
                var ring = new[] { new Vector2(-half.X, -half.Y), new Vector2(half.X, -half.Y), new Vector2(half.X, half.Y), new Vector2(-half.X, half.Y) }
                    .Select(v => new Vector3(c.Position.X + v.X * cos - v.Y * sin, c.Position.Y + v.X * sin + v.Y * cos, c.Position.Z)).ToArray();
                layer.Polygon(ring, w =>
                {
                    w.WriteString("kind", "car_park");
                    WorldLayer.Hash(w, "name", c.Name);
                    w.WriteNumber("spaces", c.Spaces);
                    WorldLayer.Number(w, "yaw", c.Yaw);
                });
                meshes.Polygon("car_park", (60, 120, 220), ring);
            }
        meshes.Write(Path.Combine(output, "records.glb"));
        Console.WriteLine($"{sets.Count:N0} meta files with records; written: {string.Join(", ", counts.Select(kv => $"{kv.Value:N0} {kv.Key}"))}; in all: {sets.Sum(s => s.Boxes.Count):N0} box occluders, {sets.Sum(s => s.Models.Count):N0} occlude models, "
            + $"{sets.Sum(s => s.Probes.Count):N0} probes, {sets.Sum(s => s.Points.Count):N0} scenario points, {sets.Sum(s => s.Cover.Count):N0} cover points, {elevators.Count:N0} elevator stops, {carParks.Count:N0} car parks -> {output}");
        return 0;
    }

    public static void PrintUsage()
    {
        Console.WriteLine("World data (GTA VI, GeoJSON + JSONL + GLB, optional area = centre x, centre y, radius in metres):");
        Console.WriteLine("  rageforge water <game> <out>                  water quads (sea, inland), sea level");
        Console.WriteLine("  rageforge paths <game> <out>                  road nodes with flags, links, junctions with light phases, street labels");
        Console.WriteLine("  rageforge collision <game> <out> [x y r]      surface names and counts, collision GLB coloured by surface category");
        Console.WriteLine("  rageforge placements <game> <out> [x y r]     entities with LOD parents, time flags, interiors placed in the world");
        Console.WriteLine("  rageforge lights <game> <out> [x y r]         distant and LOD lights, placed archetype lights (with an area)");
        Console.WriteLine("  rageforge records <game> <out> [x y r]        occluders, reflection probes, scenarios, cover points, elevators, car parks");
        Console.WriteLine("  rageforge timecycle <game> <out>              weather types resolved with their modifiers, time samples");
        PrintPopulationUsage();
        Console.WriteLine("  rageforge world <game> <out> [x y r]          all of the above, one folder per layer");
    }

    public static int World(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area)
    {
        int failed = 0;
        void Step(string name, Func<string, int> run)
        {
            string folder = Path.Combine(output, name);
            Directory.CreateDirectory(folder);
            Console.Write(name + ": ");
            if (run(folder) != 0) failed++;
        }
        Step("water", f => Water(root, index, f));
        Step("paths", f => Paths(root, index, f));
        Step("timecycle", f => Timecycle(root, index, f));
        Step("lights", f => Lights(root, index, f, area));
        Step("records", f => Records(root, index, f, area));
        Step("placements", f => Placements(root, index, f, area));
        Step("collision", f => Collision(root, index, f, area));
        Step("navmesh", f => NavMeshes(root, index, f, area, false));
        Step("pavement", f => PavementLayer(root, index, f, area));
        Step("schedules", f => Schedules(root, index, f, area));
        Step("popzones", f => PopZoneTables(root, index, f));
        Step("scenarios", f => Scenarios(root, index, f, area));
        Step("cover-points", f => Cover(root, index, f, area));
        Step("car-parks", f => CarParkLayer(root, index, f, area));
        Step("elevators", f => ElevatorLayer(root, index, f, area));
        Step("sector-grid", f => SectorGrids(root, index, f));
        return failed == 0 ? 0 : 1;
    }

    private static readonly (string Name, (byte, byte, byte) Colour)[] WaterClasses =
        [("sea", (40, 110, 200)), ("below_sea", (30, 60, 140)), ("inland", (60, 190, 210))];

    public static int Water(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        if (WaterQuads.Load(index, root) is not { } water)
        {
            Console.Error.WriteLine("No water quads found in levels.rpf.");
            return 1;
        }
        float sea = water.SeaLevel;
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "water_quads"))
            foreach (var q in water.Quads)
            {
                var kind = WaterClasses[(int)water.ClassOf(q, sea)];
                var ring = q.Outline().Select(p => new Vector3(p, q.Z)).ToArray();
                layer.Polygon(ring, w =>
                {
                    w.WriteString("kind", "water_quad");
                    w.WriteString("class", kind.Name);
                    w.WriteString("shape", q.Shape.ToString());
                    WorldLayer.Number(w, "z", q.Z);
                    WorldLayer.Number(w, "area", q.Area);
                    w.WriteBoolean("invisible", q.Invisible);
                    w.WriteBoolean("limited_depth", q.LimitedDepth);
                    w.WriteBoolean("no_stencil", q.NoStencil);
                    w.WriteString("alpha", q.Alpha.ToString("x8"));
                });
                if (!q.Invisible) meshes.Polygon(kind.Name, kind.Colour, ring);
            }
        meshes.Write(Path.Combine(output, "water_quads.glb"));
        var byClass = water.Quads.GroupBy(q => water.ClassOf(q, sea)).Select(g => $"{g.Key} {g.Count():N0} ({g.Sum(q => q.Area) / 1e6:F1} km2)");
        Console.WriteLine($"{water.Quads.Count:N0} water quads, sea level {sea:F2} m, {string.Join(", ", byClass)} -> {output}");
        return 0;
    }
}
