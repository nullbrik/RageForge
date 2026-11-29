/* RAGEFORGE - World Data Commands */

using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static class WorldDataCommands
{
    public static int HeightMap(string root, string output)
    {
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0)
        {
            Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
            return 1;
        }
        if (RageForge.Gta6.World.HeightMap.Load(index, root) is not { } map)
        {
            Console.Error.WriteLine("No world height map found in common.rpf.");
            return 1;
        }
        var rgba = new byte[map.Width * map.Height * 4];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                byte v = map.Sample(x, y);
                int o = ((map.Height - 1 - y) * map.Width + x) * 4;
                rgba[o] = rgba[o + 1] = rgba[o + 2] = v;
                rgba[o + 3] = 255;
            }
        File.WriteAllBytes(output, RageForge.Gta5.Writers.PngWriter.Write(rgba, (uint)map.Width, (uint)map.Height));
        Console.WriteLine($"{map.Width} x {map.Height} samples, {map.CellSize:F2} m each, X {map.Min.X}..{map.Max.X}, Y {map.Min.Y}..{map.Max.Y}, height {map.Min.Z}..{map.Max.Z} m (step {(map.Max.Z - map.Min.Z) / 255f:F2} m), sea value {map.Fill}, north up -> {output}");
        return 0;
    }
}
