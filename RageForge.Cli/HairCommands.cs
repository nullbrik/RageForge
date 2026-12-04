/* RAGEFORGE - Hair Commands */

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using RageForge.Gta6.Export;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;
using RageForge.Gta6.Physics;

static class HairCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["hair-sim", var root, var model, ..] => Simulate(root, model, args[3..]),
        ["hair-export", var root, var model, var output, ..] => Export(root, model, output, args[4..]),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Hair:");
        Console.WriteLine("  rageforge hair-sim <gameRoot> <wardrobeId|name> [placeholder] [--context wet] [--wind m/s] [--frames n]");
        Console.WriteLine("        Settle and simulate a character's simulated hair pieces against its body colliders and print the statistics");
        Console.WriteLine("  rageforge hair-export <gameRoot> <wardrobeId|name> <outDir> [--density f] [--max n] [--no-guides] [--no-settle] [--abc] [--maya] [--context wet] [--slot hair]");
        Console.WriteLine("        Write a character's hair as line strands (.glb), optionally Alembic curves (.abc), plus a Blender import script");
    }

    private static string? Option(string[] rest, string name) => Array.IndexOf(rest, name) is var i and >= 0 && i + 1 < rest.Length ? rest[i + 1] : null;

    private static HairContextKind Context(string[] rest) =>
        Option(rest, "--context") is { } c && Enum.TryParse<HairContextKind>(c, true, out var kind) ? kind : HairContextKind.Dry;

    private static (IReadOnlyList<IndexEntry> Index, PedCharacter Ped)? Open(string root, string model)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0)
        {
            Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first.");
            return null;
        }
        var wardrobes = ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir);
        string hex = model.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? model[2..] : model;
        if (ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong id) && wardrobes.Dressed(id) is { Count: > 0 } parts)
        {
            string name = wardrobes.Models.FirstOrDefault(m => m.Id == id)?.Name ?? model;
            return (index, PedLibrary.FromParts(name, name, parts, id));
        }
        if (PedLibrary.Find(PedLibrary.Build(index, wardrobes), model) is { } ped) return (index, ped);
        Console.Error.WriteLine($"No character '{model}'.");
        return null;
    }

    private static int Simulate(string root, string model, string[] rest)
    {
        try
        {
            if (Open(root, model) is not var (index, ped)) return 1;
            string? only = rest.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && Option(rest, "--context") != a && Option(rest, "--wind") != a && Option(rest, "--frames") != a);
            int frames = Option(rest, "--frames") is { } f ? int.Parse(f, CultureInfo.InvariantCulture) : 240;
            float wind = Option(rest, "--wind") is { } wv ? float.Parse(wv, CultureInfo.InvariantCulture) : 0;
            var kind = Context(rest);
            var hair = HairLinks.Load(root, index, GameIndexer.DefaultIndexDir);
            var tables = HairStrandTables.Load(root, index);
            var bodies = HairBodies.Load(root, index);
            var (pieces, note) = bodies.For(ped);
            var skeletons = new List<Skeleton>();
            foreach (var p in ped.Pieces)
                try { skeletons.AddRange(Skeleton.FindAll(p.Entry.Load(Path.Combine(root, p.Entry.Archive), withGfx: false))); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { }
            string bodyName = ped.Pieces.Any(p => p.Entry.Name.Contains("_fr1_", StringComparison.OrdinalIgnoreCase)) ? "ambient_femalebody" : "ambient_malebody";
            Skeleton? body = index.Where(e => e.Name.Equals(bodyName, StringComparison.OrdinalIgnoreCase)).MaxBy(e => e.Size) is { } be ? Skeleton.Find(be.Load(Path.Combine(root, be.Archive), withGfx: false)) : null;
            var rig = Skeleton.Compose(skeletons, body);
            var bind = HairBodies.BindWorld([rig, .. skeletons]);
            var colliders = HairBodies.Evaluate(pieces, bind);
            Console.WriteLine($"{ped.Name}: body colliders {note}: {colliders.Tapers} round pieces, {colliders.Boxes} boxes, {pieces.Count(p => bind.ContainsKey(p.BoneHash))}/{pieces.Count} on a known bone");
            var worn = PedAssembler.WornHairStates(ped);
            if (worn.Count > 0) Console.WriteLine($"hair states asked by headwear: {string.Join(", ", worn.Select(w => w.ToString("x8")))}");
            foreach (var piece in ped.Pieces)
            {
                if (PedSets.KindOf(PedSets.SlotOf(piece.Entry.Name)) != "hair" || only is not null && !piece.Entry.Name.Equals(only, StringComparison.OrdinalIgnoreCase)) continue;
                ulong asset = PedAssembler.HairAssetOf(piece, worn);
                var grooms = asset != 0 ? hair.GroomsOf(asset) : hair.GroomsOf(piece.Entry.Name);
                Console.WriteLine($"{piece.Entry.Name}: {grooms.Count} grooms{(asset != 0 ? $" (state asset {asset:x16})" : "")}");
                foreach (var ge in grooms)
                {
                    var groom = Grooms.Parse(ge.Load(Path.Combine(root, ge.Archive), withGfx: true));
                    if (groom is null) continue;
                    int k = groom.PointsPerStrand;
                    var context = StrandContext.Resolve(tables, groom.ContextPreset, kind, ped.Kind == PedKind.Animal);
                    Console.WriteLine($"  {ge.Name}: {groom.Strands} guides x {k} points, {HairGrowth.FullCount(groom)} strands stored, context {context.Name}{(groom.Simulation is null ? ", no simulation data" : "")}");
                    if (groom.Simulation is null) continue;
                    float[] allowed = [.. groom.Points.Select(p => MathF.Min(colliders.Distance(p), 0f))];
                    var watch = Stopwatch.StartNew();
                    var plain = HairGrowth.Settle(groom)!;
                    double plainMs = watch.Elapsed.TotalMilliseconds;
                    watch.Restart();
                    var settled = HairGrowth.Settle(groom, colliders)!;
                    double settledMs = watch.Elapsed.TotalMilliseconds;
                    Console.WriteLine($"    max penetration past the stored depth: settled without colliders {HairSimulation.MaxPenetration(plain, k, colliders, allowed) * 1000:F2} mm ({plainMs:F0} ms), with colliders {HairSimulation.MaxPenetration(settled, k, colliders, allowed) * 1000:F2} mm ({settledMs:F0} ms)");
                    var sim = HairSimulation.Create(groom, settled, rig, colliders)!;
                    Console.WriteLine($"    simulation: {sim.Strands} guides, {sim.Strands * k} points, {sim.DistanceConstraints} distance, {sim.BendConstraints} bend, {sim.PullConstraints} pull constraints");
                    var settings = new HairSimSettings { Context = kind, Setup = context, WindSpeed = wind };
                    var skin = Enumerable.Repeat(Matrix4x4.Identity, rig.Bones.Count).ToArray();
                    sim.Step(1f / 60, skin, colliders, settings);
                    float worst = 0;
                    int touching = 0;
                    watch.Reset();
                    for (int frame = 0; frame < frames; frame++)
                    {
                        float angle = MathF.Sin(frame / 120f * MathF.Tau) * 0.6f;
                        var turn = Matrix4x4.CreateTranslation(0, 0, -1.6f) * Matrix4x4.CreateRotationZ(angle) * Matrix4x4.CreateTranslation(0, 0, 1.6f);
                        System.Array.Fill(skin, turn);
                        var live = HairColliders.From(ClothCollider.FromPieces(pieces, bind.ToDictionary(x => x.Key, x => x.Value * turn)));
                        watch.Start();
                        var stats = sim.Step(1f / 60, skin, live, settings);
                        watch.Stop();
                        touching = Math.Max(touching, stats.Collided);
                        worst = MathF.Max(worst, sim.MaxPenetration(live));
                    }
                    double perFrame = frames > 0 ? watch.Elapsed.TotalMilliseconds / frames : 0;
                    Console.WriteLine($"    {frames} frames turning the body: {perFrame:F3} ms per simulation step (60 Hz frame, 2 substeps), max penetration past the stored depth {worst * 1000:F2} mm, most points touching {touching}, finite {sim.X.All(p => float.IsFinite(p.X + p.Y + p.Z))}");
                }
            }
            return 0;
        }
        finally
        {
            RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        }
    }

    private static int Export(string root, string model, string output, string[] rest)
    {
        try
        {
            if (Open(root, model) is not var (index, ped)) return 1;
            var options = new HairExportOptions
            {
                Density = Option(rest, "--density") is { } d ? float.Parse(d, CultureInfo.InvariantCulture) : 1,
                MaxStrands = Option(rest, "--max") is { } m ? int.Parse(m, CultureInfo.InvariantCulture) : 0,
                Guides = !rest.Contains("--no-guides"),
                Settle = !rest.Contains("--no-settle"),
                Context = Context(rest),
            };
            string? slot = Option(rest, "--slot");
            var hair = HairLinks.Load(root, index, GameIndexer.DefaultIndexDir);
            var tables = HairStrandTables.Load(root, index);
            var sets = HairAssetSets.Load(root, index, GameIndexer.DefaultIndexDir);
            var bodies = HairBodies.Load(root, index);
            var catalog = TextureCatalog.Build(root);
            var clothing = ClothingLibrary.Load(root, index);
            var result = HairExport.Character(root, index, ped, hair, tables, sets, bodies, catalog, clothing, options, slot is null ? null : s => s.Equals(slot, StringComparison.OrdinalIgnoreCase));
            Directory.CreateDirectory(output);
            string stem = RageForge.Gta5.Writers.GltfWriter.SafeName(ped.Name) + "_hair";
            string glb = Path.Combine(output, stem + ".glb");
            File.WriteAllBytes(glb, HairGlb.Build(ped.Name, result.Sets));
            File.WriteAllText(Path.Combine(output, HairBlenderScript.FileName), HairBlenderScript.Text);
            Console.WriteLine($"colliders: {result.Colliders}");
            foreach (var s in result.Sets)
                Console.WriteLine($"  {s.Name,-16} {s.Slot,-10} {s.Strands,7} strands x {s.K} points{(s.Guides ? " (guides)" : $", {s.Stored} stored, share {s.Share:F3}")}  {s.Placeholder}");
            Console.WriteLine($"{glb}: {result.Sets.Count} pieces, {result.Sets.Sum(s => s.Strands):N0} strands");
            if (rest.Contains("--abc"))
            {
                string abc = Path.Combine(output, stem + ".abc");
                File.WriteAllBytes(abc, HairAlembic.Build(ped.Name, result.Sets, rest.Contains("--maya") ? HairAlembicSpace.Maya : HairAlembicSpace.Unreal));
                Console.WriteLine($"{abc}: Alembic curves");
            }
            Console.WriteLine($"Blender: blender --python {Path.Combine(output, HairBlenderScript.FileName)} -- {glb}");
            return 0;
        }
        finally
        {
            RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        }
    }
}
