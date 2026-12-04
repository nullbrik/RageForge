/* RAGEFORGE - Physics Commands */

using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;
using RageForge.Gta6.Physics;

static class PhysicsCommands
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    public static int? Run(string[] args)
    {
        return args switch
        {
            ["cloth", var root, .. var rest] => WithIndex(root, i => Cloth(root, i, rest)),
            ["cloth-links", var root, .. var rest] => WithIndex(root, i => Links(root, i, rest)),
            ["cloth-sim", var root, var offset, .. var rest] => WithIndex(root, i => Simulate(root, i, offset, rest)),
            ["fragphys", var root, var name] => WithIndex(root, i => Fragment(root, i, name)),
            ["frag-survey", var root, .. var rest] => WithIndex(root, i => Survey(root, i, rest)),
            ["frag-sim", var root, var name, .. var rest] => WithIndex(root, i => FragmentSim(root, i, name, rest)),
            _ => null,
        };
    }

    public static void PrintUsage()
    {
        Console.WriteLine("  cloth <gameRoot> [outDir] [--archive a.rpf]   verlet cloth and soft bodies (index.jsonl + .obj per piece)");
        Console.WriteLine("  cloth-links <gameRoot> [garment]              garments paired with their cloth, volumes and biped bounds");
        Console.WriteLine("  cloth-sim <gameRoot> <offset> [seconds]       run the CPU cloth step on one cloth resource of packs.rpf");
        Console.WriteLine("  fragphys <gameRoot> <fragment>                fragment physics: archetype, groups, children, joint limits");
        Console.WriteLine("  frag-survey <gameRoot> [limit]                decode every fragment and count the physics data");
        Console.WriteLine("  frag-sim <gameRoot> <fragment> [force]        hit every breakable group and swing the jointed ones");
    }

    private static int WithIndex(string root, Func<List<IndexEntry>, int> run)
    {
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0)
        {
            Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
            return 1;
        }
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        try { return run(index); }
        finally { RageForge.Gta6.Rpf9.TocCipher.Shutdown(); }
    }

    private static string? Name(uint hash) => NameDictionary.Current.Lookup(hash);

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static int Cloth(string root, List<IndexEntry> index, string[] rest)
    {
        string archive = "packs.rpf";
        string? outDir = null;
        for (int k = 0; k < rest.Length; k++)
            if (rest[k] == "--archive" && k + 1 < rest.Length) archive = rest[++k];
            else outDir ??= rest[k];
        var candidates = index.Where(e => e.Archive == archive && e.Kind == ResourceKind.RageObj && e.Name.StartsWith("rsc_", StringComparison.Ordinal)).ToList();
        if (outDir is not null) Directory.CreateDirectory(outDir);
        var rows = new ConcurrentBag<(ulong Offset, string Line)>();
        int soft = 0, env = 0, volumes = 0, failed = 0, lod1 = 0, quads = 0, withChannel = 0, withSkin = 0, done = 0;
        long particles = 0, edges = 0, matches = 0;
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
        {
            if (Interlocked.Increment(ref done) % 4096 == 0) Console.Error.Write($"\r{done}/{candidates.Count}");
            RageResource r;
            try { r = e.Load(Path.Combine(root, e.Archive), withGfx: false); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { return; }
            if (VerletCloth.IsVolumes(r))
            {
                if (ClothVolumes.Parse(r) is not { } v) { Interlocked.Increment(ref failed); return; }
                Interlocked.Increment(ref volumes);
                rows.Add((e.Offset, JsonSerializer.Serialize(new Dictionary<string, object?> { ["offset"] = $"{e.Offset:x}", ["kind"] = "box volumes", ["boxes"] = v.Boxes.Length, ["groups"] = v.Groups.Length }, Json)));
                if (outDir is not null) WriteVolumes(Path.Combine(outDir, $"{e.Offset:x}.obj"), v);
                return;
            }
            if (!VerletCloth.IsCloth(r)) return;
            if (VerletCloth.Parse(r, Name) is not { } c) { Interlocked.Increment(ref failed); return; }
            if (c.Soft) Interlocked.Increment(ref soft); else Interlocked.Increment(ref env);
            if (c.Lods.Length > 1) Interlocked.Increment(ref lod1);
            var l0 = c.Lods[0];
            Interlocked.Add(ref particles, l0.Count);
            Interlocked.Add(ref edges, l0.RealEdgeCount);
            Interlocked.Add(ref matches, l0.RestMatches());
            if (l0.Quads.Length > 0) Interlocked.Increment(ref quads);
            if (l0.Channel(VerletCloth.ChannelDefault) is not null) Interlocked.Increment(ref withChannel);
            if (l0.GarmentSkin.Length > 0 || l0.BodySkin.Length > 0) Interlocked.Increment(ref withSkin);
            rows.Add((e.Offset, JsonSerializer.Serialize(Describe(e, c), Json)));
            if (outDir is not null) WriteCloth(Path.Combine(outDir, $"{e.Offset:x}.obj"), c);
        });
        Console.Error.WriteLine();
        if (outDir is not null) File.WriteAllLines(Path.Combine(outDir, "index.jsonl"), rows.OrderBy(x => x.Offset).Select(x => x.Line));
        Console.WriteLine($"{archive}: {candidates.Count} unnamed resources scanned");
        Console.WriteLine($"cloth {soft + env} (character {soft}, environment {env}), box volume sets {volumes}, rejected {failed}");
        Console.WriteLine($"LOD 1 present {lod1}, quad surface {quads}, default pin channel {withChannel}, skinned {withSkin}");
        Console.WriteLine($"LOD 0 particles {particles}, real edges {edges}, rest length matches {matches} ({(edges > 0 ? 100.0 * matches / edges : 0):0.##} %)");
        return 0;
    }

    private static Dictionary<string, object?> Describe(IndexEntry e, VerletCloth c)
    {
        var (min, max) = c.Bounds();
        return new()
        {
            ["offset"] = $"{e.Offset:x}",
            ["kind"] = c.Soft ? "character cloth" : "cloth",
            ["lods"] = c.Lods.Select(l => new Dictionary<string, object?>
            {
                ["guid"] = l.Guid != 0 ? $"{l.Guid:x16}" : null,
                ["particles"] = l.Count,
                ["edges"] = l.RealEdgeCount,
                ["padding_edges"] = l.PaddingEdgeCount,
                ["stretch"] = l.StretchEdges,
                ["shear"] = l.ShearEdges,
                ["bend"] = l.BendEdges,
                ["rest_matches"] = l.RestMatches(),
                ["quads"] = l.Quads.Length,
                ["area_m2"] = l.SurfaceArea(),
                ["mass_kg"] = l.TotalMass,
                ["gsm"] = l.ArealDensityGsm(),
                ["frames"] = l.Frames.Length > 0,
                ["garment_bones"] = ClothLod.UniqueBones(l.GarmentSkin).Select(h => Name(h) ?? $"{h:x8}").ToArray(),
                ["body_bones"] = ClothLod.UniqueBones(l.BodySkin).Select(h => Name(h) ?? $"{h:x8}").ToArray(),
                ["channels"] = l.Channels.Select(ch => $"{ch.Name ?? ch.Hash.ToString("x8")} [{ch.Values.Min()}..{ch.Values.Max()}]").ToArray(),
                ["selections"] = l.Selections.Select(s => $"{s.Hash:x8}:{s.Indices.Length}").ToArray(),
            }).ToArray(),
            ["transfer"] = c.TransferCounts,
            ["bounds"] = new[] { min.X, min.Y, min.Z, max.X, max.Y, max.Z },
            ["names"] = c.Names.Select(n => n.Name).Distinct().Order().ToArray(),
        };
    }

    private static void WriteCloth(string path, VerletCloth c)
    {
        var sb = new StringBuilder();
        int baseVertex = 1;
        for (int li = 0; li < c.Lods.Length; li++)
        {
            var lod = c.Lods[li];
            sb.Append("o lod").Append(li).Append('\n');
            for (int i = 0; i < lod.Count; i++)
            {
                var p = lod.Position(i);
                sb.Append("v ").Append(F(p.X)).Append(' ').Append(F(p.Z)).Append(' ').Append(F(-p.Y)).Append('\n');
            }
            if (li == 0)
            {
                var tris = lod.Triangles();
                for (int t = 0; t + 2 < tris.Length; t += 3)
                    sb.Append("f ").Append(tris[t] + baseVertex).Append(' ').Append(tris[t + 1] + baseVertex).Append(' ').Append(tris[t + 2] + baseVertex).Append('\n');
            }
            foreach (var e in lod.RealEdges)
                sb.Append("l ").Append(e.A + baseVertex).Append(' ').Append(e.B + baseVertex).Append('\n');
            baseVertex += lod.Count;
        }
        File.WriteAllText(path, sb.ToString());
    }

    private static void WriteVolumes(string path, ClothVolumes v)
    {
        var sb = new StringBuilder();
        int baseVertex = 1;
        foreach (var box in v.Boxes)
        {
            foreach (var p in box.Corners())
                sb.Append("v ").Append(F(p.X)).Append(' ').Append(F(p.Z)).Append(' ').Append(F(-p.Y)).Append('\n');
            for (int i = 0; i < 8; i++)
                for (int bit = 0; bit < 3; bit++)
                    if ((i >> bit & 1) == 0)
                        sb.Append("l ").Append(baseVertex + i).Append(' ').Append(baseVertex + (i | 1 << bit)).Append('\n');
            baseVertex += 8;
        }
        File.WriteAllText(path, sb.ToString());
    }

    private static int Links(string root, List<IndexEntry> index, string[] rest)
    {
        var links = ClothLinks.Build(root, index, GameIndexer.DefaultIndexDir, s => Console.Error.Write($"\r{s,-60}"));
        Console.Error.WriteLine();
        if (rest is [var garment])
        {
            if (links.Of(garment) is not { } g) { Console.Error.WriteLine($"No cloth or biped bounds for {garment}."); return 1; }
            Console.WriteLine($"{g.Garment}: drawable {g.Drawable?.Display ?? "-"}  biped bounds {g.BipedBounds?.Display ?? "-"}");
            foreach (var c in g.Cloth) Console.WriteLine($"  cloth {c.Archive}@{c.Offset:x}");
            foreach (var v in g.Volumes) Console.WriteLine($"  volumes {v.Archive}@{v.Offset:x}");
            return 0;
        }
        Console.WriteLine($"dependency records {links.DependencyRecords}");
        Console.WriteLine($"garments with cloth {links.ByGarment.Values.Count(g => g.Cloth.Count > 0)}, unique character cloth {links.SoftCloth}, volume sets {links.VolumeSets}");
        Console.WriteLine($"environment assets with cloth {links.EnvironmentAssets}, unique environment cloth {links.EnvironmentCloth}");
        Console.WriteLine($"biped bounds {links.BipedBounds}, paired with a drawable {links.BipedBoundsMatched}");
        return 0;
    }

    private static IndexEntry? Find(List<IndexEntry> index, string name) =>
        index.Where(e => e.Tag == "ft" && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(e => e.Size).FirstOrDefault();

    private static int Simulate(string root, List<IndexEntry> index, string offsetText, string[] rest)
    {
        ulong offset = Convert.ToUInt64(offsetText.Replace("0x", ""), 16);
        float seconds = rest is [var s, ..] ? float.Parse(s, CultureInfo.InvariantCulture) : 2;
        var e = index.FirstOrDefault(x => x.Archive == "packs.rpf" && x.Offset == offset);
        if (e is null) { Console.Error.WriteLine($"No packs.rpf entry at {offset:x}."); return 1; }
        var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
        if (VerletCloth.Parse(r, Name) is not { } c) { Console.Error.WriteLine("Not a cloth resource."); return 1; }
        var lod = c.Lods[0];
        foreach (var g in lod.RealEdges.Select((x, i) => (x, i)).GroupBy(t => t.x.Flags).OrderBy(g => g.Key))
        {
            int match = g.Count(t => MathF.Abs(Vector3.Distance(lod.Position(t.x.A), lod.Position(t.x.B)) - t.x.Rest) <= 1e-3f + 1e-3f * t.x.Rest);
            var ks = g.Select(t => t.x.Stiffness).ToList();
            Console.WriteLine($"edge flags {g.Key:x8}: {g.Count()} edges (positions {g.Min(t => t.i)}..{g.Max(t => t.i)}), rest matches {match}, stiffness {F(ks.Min())}..{F(ks.Max())}");
        }
        var sim = new ClothSimulation(lod);
        var (min, _) = c.Bounds();
        sim.Colliders.Add(ClothCollider.Ground(min.Z - 0.5f));
        int pinned = Enumerable.Range(0, lod.Count).Count(sim.IsPinned);
        var start = (Vector3[])sim.Positions.Clone();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int frames = (int)(seconds * 60);
        for (int f = 0; f < frames; f++) sim.Step(1f / 60);
        double ms = sw.Elapsed.TotalMilliseconds;
        float moved = Enumerable.Range(0, lod.Count).Max(i => Vector3.Distance(start[i], sim.Positions[i]));
        bool finite = sim.Positions.All(p => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z));
        Console.WriteLine($"{(c.Soft ? "character cloth" : "cloth")} {offset:x}: particles {lod.Count}, edges {lod.RealEdgeCount}, pinned {pinned}");
        Console.WriteLine($"{frames} frames of 1/60 s in {ms:0.#} ms ({ms / Math.Max(1, frames):0.###} ms/frame), finite {finite}");
        Console.WriteLine($"largest particle travel {F(moved)} m, worst edge stretch {sim.MaxStretch() * 100:0.##} %");
        return finite ? 0 : 1;
    }

    private static int Fragment(string root, List<IndexEntry> index, string name)
    {
        if (Find(index, name) is not { } e) { Console.Error.WriteLine($"No fragment named {name}."); return 1; }
        var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
        if (FragPhysics.TryDecode(r, out var p) is { } why) { Console.Error.WriteLine($"Fragment physics not decoded: {why}."); return 1; }
        var a = p!.Archetype;
        Console.WriteLine($"{e.Display}: archetype {a.Name ?? "-"} kind {a.Kind}, mass {F(a.Mass)} kg, inertia {F(a.Inertia.X)} {F(a.Inertia.Y)} {F(a.Inertia.Z)}");
        Console.WriteLine($"gravity factor {F(a.GravityFactor)}, max speed {F(a.MaxSpeed)}, max angular speed {F(a.MaxAngularSpeed)}, buoyancy {F(a.BuoyancyFactor)}");
        Console.WriteLine($"damping linear {F(a.LinearC.X)}/{F(a.LinearV.X)}/{F(a.LinearV2.X)} angular {F(a.AngularC.X)}/{F(a.AngularV.X)}/{F(a.AngularV2.X)}");
        Console.WriteLine($"centre of gravity {F(p.CentreOfGravity.X)} {F(p.CentreOfGravity.Y)} {F(p.CentreOfGravity.Z)}, sphere r {F(p.BoundingSphere.W)}, min move force {F(p.MinMoveForce)}");
        var (rootNames, rootRest) = FragNames.RootFlagNames(p.RootFlags);
        Console.WriteLine($"root flags {p.RootFlags:x8} [{string.Join(", ", rootNames)}] unnamed bits [{string.Join(",", rootRest)}]");
        Console.WriteLine($"type layers [{string.Join(", ", FragNames.LayerNames(a.TypeFlags))}] include [{string.Join(", ", FragNames.LayerNames(a.IncludeFlags))}]");
        foreach (var g in p.Groups)
        {
            var (names, unnamed) = FragNames.GroupFlagNames(g.Flags);
            Console.WriteLine($"group {g.Index,3} {Name(g.NameHash) ?? g.NameHash.ToString("x8"),-28} bone {g.Bone,3} parent {(g.Parent?.ToString() ?? "-"),3} children {g.FirstChild}..{g.ChildEnd} mass {F(g.Mass)} strength {F(g.Strength)} up {F(g.ForceTransmissionUp)} down {F(g.ForceTransmissionDown)} health {F(g.DamageHealth)} min force {F(g.MinDamageForce)} stiffness {F(g.JointStiffness)} [{string.Join(", ", names)}]{(unnamed.Count > 0 ? $" bits {string.Join(",", unnamed.Select(u => $"{u.Word}:{u.Bit}"))}" : "")}");
        }
        foreach (var c in p.Children)
            Console.WriteLine($"child {c.Index,3} {(c.InUse ? "" : "spare ")}group {c.Group} mass {F(c.Mass)} bound {c.Bound?.KindName ?? c.Bound?.Kind.ToString() ?? "-"} position {(c.Position is { } x ? $"{F(x.X)} {F(x.Y)} {F(x.Z)}" : "-")}");
        foreach (var l in p.RotationLimits)
            Console.WriteLine($"rotation limit {Name(l.BoneHash) ?? l.BoneHash.ToString("x8")}: {F(l.Min.X)} {F(l.Min.Y)} {F(l.Min.Z)} .. {F(l.Max.X)} {F(l.Max.Y)} {F(l.Max.Z)} rad");
        foreach (var l in p.TranslationLimits)
            Console.WriteLine($"translation limit {Name(l.BoneHash) ?? l.BoneHash.ToString("x8")}: {F(l.Min.X)} {F(l.Min.Y)} {F(l.Min.Z)} .. {F(l.Max.X)} {F(l.Max.Y)} {F(l.Max.Z)} m");
        var pieces = BodyBounds.Pieces(r);
        if (pieces.Count > 0)
            Console.WriteLine($"body pieces {pieces.Count}: {string.Join(", ", pieces.GroupBy(x => x.Kind).Select(g => $"{g.Count()} kind {g.Key}"))}");
        return 0;
    }

    private static int Survey(string root, List<IndexEntry> index, string[] rest)
    {
        int limit = rest is [var l, ..] ? int.Parse(l, CultureInfo.InvariantCulture) : int.MaxValue;
        var frags = index.Where(e => e.Tag == "ft").GroupBy(e => (e.Archive, e.Offset)).Select(g => g.First()).Take(limit).ToList();
        var reasons = new ConcurrentDictionary<string, int>();
        int ok = 0, done = 0, massMatch = 0, breakable = 0, rotLimited = 0, trLimited = 0, bodies = 0;
        long groups = 0, children = 0, spare = 0, rotation = 0, translation = 0, limitMatched = 0;
        Parallel.ForEach(frags, new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
        {
            if (Interlocked.Increment(ref done) % 1024 == 0) Console.Error.Write($"\r{done}/{frags.Count}");
            RageResource r;
            try { r = e.Load(Path.Combine(root, e.Archive), withGfx: false); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { reasons.AddOrUpdate("load", 1, (_, v) => v + 1); return; }
            if (FragPhysics.TryDecode(r, out var p) is { } why) { reasons.AddOrUpdate(why, 1, (_, v) => v + 1); return; }
            Interlocked.Increment(ref ok);
            Interlocked.Add(ref groups, p!.Groups.Length);
            Interlocked.Add(ref children, p.Children.Length);
            Interlocked.Add(ref spare, p.Children.Count(c => !c.InUse));
            float sum = p.Children.Where(c => c.InUse).Sum(c => c.Mass);
            if (MathF.Abs(sum - p.Archetype.Mass) <= 1e-3f * MathF.Max(1, p.Archetype.Mass)) Interlocked.Increment(ref massMatch);
            if (p.Groups.Any(g => g.Breakable)) Interlocked.Increment(ref breakable);
            if (p.RotationLimits.Length > 0) Interlocked.Increment(ref rotLimited);
            if (p.TranslationLimits.Length > 0) Interlocked.Increment(ref trLimited);
            Interlocked.Add(ref rotation, p.RotationLimits.Length);
            Interlocked.Add(ref translation, p.TranslationLimits.Length);
            Interlocked.Add(ref limitMatched, p.RotationLimits.Concat(p.TranslationLimits).Count(x => p.Groups.Any(g => g.NameHash == x.BoneHash)));
            if (ClothLinks.ParseBipedName(e.Name) is not null || e.Name.EndsWith("_000_bounds", StringComparison.OrdinalIgnoreCase))
                if (BodyBounds.Pieces(r).Count > 0) Interlocked.Increment(ref bodies);
        });
        Console.Error.WriteLine();
        Console.WriteLine($"fragments {frags.Count}, decoded {ok} ({(frags.Count > 0 ? 100.0 * ok / frags.Count : 0):0.##} %)");
        foreach (var (k, v) in reasons.OrderByDescending(x => x.Value)) Console.WriteLine($"  rejected {k}: {v}");
        Console.WriteLine($"groups {groups}, children {children} (spare {spare}), mass = sum of children on {massMatch}");
        Console.WriteLine($"with breakable groups {breakable}, rotation-limited {rotLimited} ({rotation} limits), translation-limited {trLimited} ({translation} limits), limits on a group bone {limitMatched}");
        Console.WriteLine($"body bound fragments with pieces {bodies}");
        return 0;
    }

    private static int FragmentSim(string root, List<IndexEntry> index, string name, string[] rest)
    {
        float force = rest is [var f, ..] ? float.Parse(f, CultureInfo.InvariantCulture) : 1000;
        if (Find(index, name) is not { } e) { Console.Error.WriteLine($"No fragment named {name}."); return 1; }
        var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
        if (FragPhysics.Decode(r) is not { } p) { Console.Error.WriteLine("Fragment physics not decoded."); return 1; }
        var sim = new FragmentSimulation(p, RageForge.Gta6.Model.Skeleton.Find(r));
        foreach (int g in sim.ArticulatedGroups) sim.Push(g, new Vector3(0, 0, 50), new Vector3(5, 0, 0));
        var broken = new List<int>();
        foreach (var g in p.Groups.Where(g => g.Breakable)) broken.AddRange(sim.Hit(g.Index, force, Vector3.UnitX));
        for (int k = 0; k < 120; k++) sim.Step(1f / 60);
        foreach (int g in sim.ArticulatedGroups)
        {
            var a = sim.Angle(g);
            var o = sim.Offset(g);
            Console.WriteLine($"joint group {g}: angle {F(a.X)} {F(a.Y)} {F(a.Z)} rad, offset {F(o.X)} {F(o.Y)} {F(o.Z)} m");
        }
        Console.WriteLine($"hit {p.Groups.Count(g => g.Breakable)} breakable groups with {F(force)}: {broken.Distinct().Count()} broke off");
        var deltas = sim.GroupDeltas();
        Console.WriteLine($"group transforms finite: {deltas.All(m => float.IsFinite(m.M41 + m.M42 + m.M43 + m.M11))}");
        return 0;
    }
}
