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
            "collision" => (root, index, output) => Collision(root, index, output, Area(args, 3)),
            _ => null,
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
        using (var json = new System.Text.Json.Utf8JsonWriter(File.Create(Path.Combine(output, "surfaces.json")), new System.Text.Json.JsonWriterOptions { Indented = true }))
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
