/* RAGEFORGE - World Environment Commands */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    private static readonly JsonSerializerOptions DataOptions = new() { WriteIndented = true, IncludeFields = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private static Vector3[] Circle(Vector2 centre, float radius, float z, int steps = 32) =>
        [.. Enumerable.Range(0, steps).Select(k => new Vector3(centre + radius * new Vector2(MathF.Cos(k * MathF.Tau / steps), MathF.Sin(k * MathF.Tau / steps)), z))];

    public static int WorldEnvData(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var env = WorldEnv.Load(index, root);
        File.WriteAllText(Path.Combine(output, "world_env.json"), JsonSerializer.Serialize(env, DataOptions));
        var meshes = new WorldMeshes();
        using (var fog = new WorldLayer(output, "fog_volumes"))
            foreach (var v in env.FogVolumes)
            {
                var c = v.Centre;
                var h = Vector3.Abs(v.Scale) / 2;
                fog.Polygon([new(c.X - h.X, c.Y - h.Y, c.Z), new(c.X + h.X, c.Y - h.Y, c.Z), new(c.X + h.X, c.Y + h.Y, c.Z), new(c.X - h.X, c.Y + h.Y, c.Z)], w =>
                {
                    w.WriteString("kind", "fog_volume");
                    w.WriteString("name", v.Name);
                    w.WriteBoolean("box", v.IsBox);
                    WorldLayer.Number(w, "density", v.Density);
                    WorldLayer.Number(w, "falloff", v.Falloff);
                    w.WriteNumber("profile", v.Profile);
                    if (v.ProfileName is { } p) w.WriteString("profile_name", p);
                });
                meshes.Box("fog_volume", (200, 200, 230), c - h, c + h);
            }
        using (var clouds = new WorldLayer(output, "custom_clouds"))
            foreach (var g in env.CloudGroups)
                foreach (var c in g.Clouds)
                {
                    var at = g.Position + c.Position;
                    clouds.Polygon(Circle(at, MathF.Max(c.Coverage.Y, 1f), 0), w =>
                    {
                        w.WriteString("kind", "custom_cloud");
                        w.WriteString("group", g.Name);
                        w.WriteString("name", c.Name);
                        WorldLayer.Number(w, "coverage_min", c.Coverage.X);
                        WorldLayer.Number(w, "coverage_max", c.Coverage.Y);
                        WorldLayer.Number(w, "density", c.Density);
                        WorldLayer.Number(w, "rain", c.Rain);
                        WorldLayer.Number(w, "fog", c.Fog);
                        w.WriteString("layers", c.Layers.ToString());
                        w.WriteBoolean("removes", c.Removes);
                    });
                }
        using (var scenic = new WorldLayer(output, "scenic_volumes"))
            foreach (var v in env.ScenicVolumes)
                foreach (var p in v.Primitives)
                    scenic.Point(p.Position, w =>
                    {
                        w.WriteString("kind", "scenic_volume");
                        w.WriteString("name", v.Name);
                        w.WriteString("type", p.Type);
                        WorldLayer.Vector(w, "scale", p.Scale);
                    });
        using (var tints = new WorldLayer(output, "region_tints"))
            foreach (var t in env.RegionTints)
                tints.Polygon([new(t.Min, 0), new(t.Max.X, t.Min.Y, 0), new(t.Max, 0), new(t.Min.X, t.Max.Y, 0)], w =>
                {
                    w.WriteString("kind", "region_tint");
                    w.WriteString("type", t.Type);
                    w.WriteString("filename", t.Filename);
                    w.WriteNumber("tiles_x", t.TilesX);
                    w.WriteNumber("tiles_y", t.TilesY);
                });
        meshes.Write(Path.Combine(output, "world_env.glb"));
        Console.WriteLine($"{env.FogProfiles.Count} fog profiles, {env.FogVolumes.Count} fog volumes ({env.FogVolumes.Count(v => v.ProfileName is not null)} with a profile), "
            + $"{env.CloudGroups.Count} cloud groups ({env.CloudGroups.Sum(g => g.Clouds.Count)} clouds), {env.Trains.Count} train configs, {env.TrainGroups.Count} train groups, "
            + $"{env.ProceduralTags.Count} procedural tags ({env.ProceduralObjects} objects, {env.ProceduralPlants} plants), {env.RegionTints.Count} region tint maps, "
            + $"{env.ScenicVolumes.Count} scenic volumes, {env.ScenicViews.Count} scenic views, {env.ParkingSplines.Count} parking splines, {env.Sprinklers.Count} sprinkler types, "
            + $"{env.Diffraction.Count} diffraction and {env.Glints.Count} glint profiles, {env.VisualSettings.Count} visual settings -> {output}");
        return 0;
    }
}
