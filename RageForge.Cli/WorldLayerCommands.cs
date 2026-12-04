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
                    w.WriteNumber("z", q.Z);
                    w.WriteNumber("area", q.Area);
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
