/* RAGEFORGE - Game Shape Commands */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    private static void WriteShape(Utf8JsonWriter w, string name, GameShape s)
    {
        w.WriteStartObject(name);
        WriteShapeBody(w, s);
        w.WriteEndObject();
    }

    private static void WriteShapeBody(Utf8JsonWriter w, GameShape s)
    {
        w.WriteString("type", s.Kind.ToString());
        switch (s.Kind)
        {
            case GameShapeKind.Box or GameShapeKind.Ellipsoid:
                Vec(w, "centre", s.Centre);
                Vec(w, s.Kind == GameShapeKind.Box ? "half_extents" : "radii", s.Extents);
                Vec(w, "rotation_xyz_radians", s.Rotation);
                break;
            case GameShapeKind.AxisBox:
                Vec(w, "centre", s.Centre);
                Vec(w, "half_extents", s.Extents);
                break;
            case GameShapeKind.Sphere:
                Vec(w, "centre", s.Centre);
                w.WriteNumber("radius", s.Radius);
                break;
            case GameShapeKind.Capsule or GameShapeKind.Cylinder:
                Vec(w, "start", s.Start);
                Vec(w, "end", s.End);
                w.WriteNumber("radius", s.Radius);
                break;
            case GameShapeKind.Prism:
                w.WriteStartArray("outline");
                foreach (var v in s.Outline)
                {
                    w.WriteStartArray();
                    w.WriteNumberValue(v.X);
                    w.WriteNumberValue(v.Y);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WriteNumber("base_z", s.BaseZ);
                w.WriteNumber("height", s.Height);
                break;
            case GameShapeKind.Compound:
                w.WriteStartArray("children");
                foreach (var c in s.Children)
                {
                    w.WriteStartObject();
                    WriteShapeBody(w, c);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                break;
        }
        var (min, max) = s.Bounds();
        Vec(w, "bounds_min", min);
        Vec(w, "bounds_max", max);
    }

    private static Vector3[] Footprint(GameShape s)
    {
        if (s.Kind == GameShapeKind.Prism && s.Outline.Count >= 3)
            return [.. s.Outline.Select(v => new Vector3(v, s.BaseZ))];
        var (min, max) = s.Bounds();
        return [new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z)];
    }

    public static int GameShapeData(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var shapes = GameShapes.Load(index, root);
        var meshes = new WorldMeshes();
        var counts = new Dictionary<string, int>();
        using (var nodes = new StreamWriter(Path.Combine(output, "game_shape_nodes.jsonl")))
        using (var fog = new WorldLayer(output, "fog_volumes"))
        using (var modifiers = new WorldLayer(output, "timecycle_volumes"))
        using (var places = new WorldLayer(output, "locations"))
            foreach (var f in shapes.Files)
                foreach (var n in f.Nodes)
                {
                    using (var ms = new MemoryStream())
                    {
                        using (var w = new Utf8JsonWriter(ms))
                        {
                            w.WriteStartObject();
                            w.WriteString("file", f.Source);
                            if (f.Filename is { } fn) w.WriteString("filename", fn);
                            w.WriteString("layer", f.Layer.ToString("x8"));
                            w.WriteNumber("id", n.Id);
                            w.WriteString("name", n.Name.ToString("x8"));
                            if (n.Shape is { } s) WriteShape(w, "shape", s);
                            w.WriteStartArray("components");
                            foreach (var c in n.Components)
                            {
                                w.WriteStartObject();
                                w.WriteString("struct", c.Struct.ToString("x8"));
                                if (c.Name is { } cn) w.WriteString("kind", cn);
                                if (c.LocationName is { } loc)
                                {
                                    w.WriteString("location_key", loc.Key);
                                    w.WriteString("location_label", loc.Label);
                                }
                                if (c.Fields is { } fields)
                                {
                                    w.WritePropertyName("fields");
                                    fields.WriteTo(w);
                                }
                                w.WriteEndObject();
                            }
                            w.WriteEndArray();
                            w.WriteEndObject();
                        }
                        nodes.WriteLine(System.Text.Encoding.UTF8.GetString(ms.ToArray()));
                    }
                    if (n.Shape is not { } shape) continue;
                    var ring = Footprint(shape);
                    var (min, max) = shape.Bounds();
                    foreach (var c in n.Components)
                    {
                        string key = c.Name ?? c.Struct.ToString("x8");
                        counts[key] = counts.GetValueOrDefault(key) + 1;
                        if (c.Fog is { } fv)
                        {
                            fog.Polygon(ring, w =>
                            {
                                w.WriteString("kind", "fog_volume");
                                w.WriteNumber("node", n.Id);
                                w.WriteString("shape", shape.Kind.ToString());
                                w.WriteNumber("profile", fv.Profile);
                                if (fv.ProfileName is { } pn) w.WriteString("profile_name", pn);
                                WorldLayer.Number(w, "density", fv.Density);
                                WorldLayer.Number(w, "falloff", fv.Falloff);
                                WorldLayer.Number(w, "anisotropy", fv.Anisotropy);
                                WorldLayer.Number(w, "noise_scale", fv.NoiseScale);
                                w.WriteString("scattering", fv.Scattering.ToString("x8"));
                                w.WriteString("colour", fv.Colour.ToString("x8"));
                                w.WriteBoolean("active_by_default", fv.ActiveByDefault);
                                WorldLayer.Number(w, "min_z", min.Z);
                                WorldLayer.Number(w, "max_z", max.Z);
                            });
                            meshes.Box("fog_volume", (200, 200, 230), min, max);
                        }
                        else if (c.Struct == GameShapes.TimecycleComponent)
                        {
                            modifiers.Polygon(ring, w =>
                            {
                                w.WriteString("kind", "timecycle_volume");
                                w.WriteNumber("node", n.Id);
                                w.WriteString("shape", shape.Kind.ToString());
                                w.WriteString("modifiers", string.Join(", ", c.Modifiers.Select(m => $"{m.Name ?? m.Modifier.ToString("x8")} x{m.Alpha:0.##}")));
                                WorldLayer.Number(w, "min_z", min.Z);
                                WorldLayer.Number(w, "max_z", max.Z);
                            });
                            meshes.Box("timecycle_volume", (230, 160, 60), min, max);
                        }
                        else if (c.LocationName is { } loc)
                            places.Polygon(ring, w =>
                            {
                                w.WriteString("kind", "location");
                                w.WriteNumber("node", n.Id);
                                w.WriteString("key", loc.Key);
                                w.WriteString("label", loc.Label);
                            });
                    }
                }
        meshes.Write(Path.Combine(output, "game_shapes.glb"));
        using (var wFile = File.Create(Path.Combine(output, "fog_profiles.json"))) using (var w = Json(wFile))
        {
            w.WriteStartArray();
            foreach (var p in shapes.FogProfiles)
            {
                w.WriteStartObject();
                w.WriteNumber("id", p.Id);
                w.WriteString("name", p.Name);
                w.WriteNumber("anisotropy", p.Anisotropy);
                w.WriteNumber("droplet_density", p.DropletDensity);
                w.WriteNumber("droplet_variance", p.DropletVariance);
                w.WriteNumber("diffusion_intensity", p.DiffusionIntensity);
                w.WriteNumber("scattering_blend", p.ScatteringBlend);
                w.WriteNumber("absorption_blend", p.AbsorptionBlend);
                Vec(w, "scattering", p.Scattering);
                Vec(w, "absorption", p.Absorption);
                w.WriteNumber("interior_exterior_mode", p.InteriorExteriorMode);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        using (var wFile = File.Create(Path.Combine(output, "layers.json"))) using (var w = Json(wFile))
        {
            w.WriteStartArray();
            foreach (var l in shapes.Layers)
            {
                w.WriteStartObject();
                w.WriteString("source", l.Source);
                w.WriteString("filename", l.Filename);
                w.WriteString("name", l.NameHash.ToString("x8"));
                w.WriteString("layer", l.Layer.ToString("x8"));
                w.WriteNumber("flags", l.Flags);
                Vec(w, "min", l.Min);
                Vec(w, "max", l.Max);
                w.WriteNumber("stream_distance", l.StreamDistance);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        var modifierVolumes = shapes.Components(GameShapes.TimecycleComponent).ToList();
        int modifierRefs = modifierVolumes.Sum(x => x.Component.Modifiers.Count), modifierNamed = modifierVolumes.Sum(x => x.Component.Modifiers.Count(m => m.Name is not null));
        var kinds = shapes.Files.SelectMany(f => f.Nodes).GroupBy(n => n.Shape?.Kind.ToString() ?? "none").Select(g => $"{g.Key} {g.Count():N0}");
        Console.WriteLine($"{shapes.Files.Count:N0} game shape files ({shapes.Files.Count(f => f.Filename is not null):N0} named by {shapes.Layers.Count:N0} layer records), {shapes.Files.Sum(f => f.Nodes.Count):N0} nodes ({string.Join(", ", kinds)}); "
            + $"{shapes.FogProfiles.Count} fog profiles, {counts.GetValueOrDefault("GameShape__Data__Fog"):N0} fog volumes, {modifierVolumes.Count:N0} timecycle volumes ({modifierNamed:N0}/{modifierRefs:N0} modifiers named), "
            + $"{shapes.Files.SelectMany(f => f.Nodes).SelectMany(n => n.Components).Count(c => c.LocationName is not null):N0} named locations -> {output}");
        foreach (var (k, v) in counts.OrderByDescending(x => x.Value).Take(25)) Console.WriteLine($"  {k,-36} {v,8:N0}");
        return 0;
    }
}
