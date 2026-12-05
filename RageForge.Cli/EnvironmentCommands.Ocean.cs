/* RAGEFORGE - Ocean Commands */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    private static readonly (byte, byte, byte)[] ShoreColours = [(60, 160, 230), (90, 200, 160), (230, 200, 80), (230, 120, 60), (200, 80, 200)];

    private static void Curve(Utf8JsonWriter w, string? name, IReadOnlyList<Vector2> points)
    {
        if (name is null) w.WriteStartArray(); else w.WriteStartArray(name);
        foreach (var p in points)
        {
            w.WriteStartArray();
            w.WriteNumberValue(p.X);
            w.WriteNumberValue(p.Y);
            w.WriteEndArray();
        }
        w.WriteEndArray();
    }

    private static void Numbers(Utf8JsonWriter w, string name, IEnumerable<float> values)
    {
        w.WriteStartArray(name);
        foreach (var v in values) w.WriteNumberValue(v);
        w.WriteEndArray();
    }

    public static int OceanData(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var ocean = Ocean.Load(index, root);
        var quads = WaterQuads.Load(index, root);
        using (var wFile = File.Create(Path.Combine(output, "ocean.json"))) using (var w = Json(wFile))
        {
            w.WriteStartObject();
            w.WriteStartArray("presets");
            foreach (var p in ocean.Presets)
            {
                w.WriteStartObject();
                w.WriteString("name", p.Name);
                w.WriteNumber("id", p.Id);
                Vec(w, "location", p.Location);
                Vec(w, "direction", p.Direction);
                w.WriteStartArray("octaves");
                foreach (var o in p.Octaves) Curve(w, null, o);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartObject("wavefront_shapes");
            foreach (var (k, v) in ocean.WavefrontShapes) Curve(w, k, v);
            w.WriteEndObject();
            w.WriteStartArray("calming_curves");
            foreach (var curve in ocean.CalmingCurves) Curve(w, null, curve);
            w.WriteEndArray();
            w.WriteStartArray("wave_spectra");
            foreach (var s in ocean.Spectra)
            {
                w.WriteStartObject();
                w.WriteString("source", s.Source);
                w.WriteStartArray("params");
                foreach (var p in s.Params)
                {
                    w.WriteStartObject();
                    foreach (var (k, v) in p) w.WriteNumber(k, v);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartObject("main_tune");
            foreach (var (k, v) in ocean.MainTune) w.WriteString(k, v);
            w.WriteEndObject();
            if (ocean.ShoreConstants is { } constants) ShoreConstants(w, constants);
            w.WriteNumber("disturbers", ocean.Disturbers.Count);
            if (quads is not null)
            {
                w.WriteStartObject("water_data");
                w.WriteNumber("quads", quads.Quads.Count);
                w.WriteNumber("secondary_quads", quads.SecondaryCount);
                w.WriteNumber("sea_level", quads.SeaLevel);
                if (quads.Globals is { } g)
                {
                    Numbers(w, "global_header", g.Header);
                    w.WriteStartArray("global_slots");
                    foreach (var s in g.Slots)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("index", s.Index);
                        w.WriteString("kind", s.Kind.ToString("x8"));
                        w.WriteNumber("a", s.A);
                        w.WriteNumber("b", s.B);
                        w.WriteNumber("height", s.Height);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        if (ocean.Tessellation is { } tess) File.WriteAllText(Path.Combine(output, "water_tessellation.json"), EnvironmentDocuments.ToJson(tess));
        var meshes = new WorldMeshes();
        using (var lines = new WorldLayer(output, "shore_waves"))
        using (var areas = new WorldLayer(output, "shore_wave_runup"))
            foreach (var p in ocean.ShoreWaves)
            {
                var line = p.Points.Select(c => new Vector3(c.Position, 0)).ToList();
                if (p.Loop && line.Count >= 3) line.Add(line[0]);
                void Props(Utf8JsonWriter w)
                {
                    w.WriteString("kind", "shore_wave");
                    w.WriteNumber("index", p.Index);
                    w.WriteNumber("wave_type", p.WaveType);
                    w.WriteBoolean("loop", p.Loop);
                    WorldLayer.Number(w, "length", p.Length);
                    WorldLayer.Number(w, "mean_max_distance", p.MeanMaxDistance);
                    WorldLayer.Number(w, "mean_amplitude", p.MeanAmplitude);
                    w.WriteNumber("points", p.Points.Count);
                }
                if (line.Count >= 2) lines.Line(line, Props);
                var ring = p.RunUp().Select(v => new Vector3(v, 0)).ToArray();
                if (ring.Length >= 4) areas.Polygon(ring, Props);
                for (int k = 0; k + 1 < p.Points.Count; k++)
                {
                    var (a, b) = (p.Points[k], p.Points[k + 1]);
                    meshes.Polygon("wave_type_" + p.WaveType, ShoreColours[(int)Math.Min(p.WaveType, 4u)], [new(a.Position, 0), new(b.Position, 0), new(b.Reach, 0), new(a.Reach, 0)]);
                }
            }
        meshes.Write(Path.Combine(output, "shore_waves.glb"));
        var sc = ocean.ShoreConstants;
        Console.WriteLine($"{ocean.Presets.Count} ocean presets, {ocean.CalmingCurves.Count} calming curves, {ocean.Spectra.Count} wave spectra ({ocean.Spectra.Sum(s => s.Params.Count)} params), "
            + $"{sc?.Profiles.Count ?? 0} break profiles, {sc?.ShoreTypes.Count ?? 0} shore types, {sc?.Effects.Count ?? 0} shore effects, "
            + $"{ocean.ShoreWaves.Count:N0} shore wave patches ({ocean.ShoreWaves.Sum(p => p.Points.Count):N0} points, {ocean.ShoreWaves.Sum(p => p.Length) / 1000:F1} km), {ocean.Disturbers.Count} disturbers, "
            + $"water data {quads?.Quads.Count ?? 0:N0} quads + {quads?.SecondaryCount ?? 0} secondary -> {output}");
        return 0;
    }

    private static void ShoreConstants(Utf8JsonWriter w, ShoreWaveConstants c)
    {
        w.WriteStartObject("shore_constants");
        Numbers(w, "scale_offset", [c.ScaleOffset.X, c.ScaleOffset.Y, c.ScaleOffset.Z, c.ScaleOffset.W]);
        w.WriteNumber("period_s", c.PeriodSeconds);
        w.WriteNumber("no_wash_distance_offset", c.NoWashDistanceOffset);
        w.WriteNumber("particle_density", c.ParticleDensity);
        w.WriteNumber("particle_threshold", c.ParticleThreshold);
        w.WriteNumber("particle_max_distance", c.ParticleMaxDistance);
        w.WriteStartArray("profiles");
        foreach (var p in c.Profiles)
        {
            w.WriteStartObject();
            w.WriteString("name", p.Name);
            w.WriteNumber("patch_size", p.PatchSize);
            w.WriteNumber("break_frame", p.BreakFrame);
            w.WriteNumber("curl_frame", p.CurlFrame);
            w.WriteNumber("crash_frame", p.CrashFrame);
            w.WriteNumber("wash_frame", p.WashFrame);
            w.WriteNumber("backwash_frame", p.BackwashFrame);
            w.WriteStartArray("break_points");
            foreach (var b in p.BreakPoints)
            {
                w.WriteStartObject();
                w.WriteNumber("relative_position", b.RelativePosition);
                w.WriteNumber("height", b.Height);
                w.WriteNumber("intensity", b.Intensity);
                w.WriteNumber("velocity", b.Velocity);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("shore_types");
        foreach (var t in c.ShoreTypes)
        {
            w.WriteStartObject();
            w.WriteNumber("index", t.Index);
            w.WriteNumber("min_distance_between_waves", t.MinDistanceBetweenWaves);
            w.WriteNumber("max_distance_between_waves", t.MaxDistanceBetweenWaves);
            w.WriteNumber("supported_profiles", t.SupportedProfiles);
            w.WriteStartArray("profile_names");
            foreach (var n in t.ProfileNames) w.WriteStringValue(n);
            w.WriteEndArray();
            w.WriteNumber("persistent_foam_min_beaufort", t.FoamMinBeaufort);
            w.WriteNumber("persistent_foam_max_beaufort", t.FoamMaxBeaufort);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("effects");
        foreach (var e in c.Effects)
        {
            w.WriteStartObject();
            w.WriteString("name", e.Name);
            w.WriteString("state", e.StateName);
            w.WriteNumber("emission_rate", e.EmissionRate);
            w.WriteNumber("state_fuzziness", e.StateFuzziness);
            w.WriteNumber("direction", e.Direction);
            w.WriteNumber("direction_variance", e.DirectionVariance);
            w.WriteNumber("height", e.Height);
            w.WriteNumber("velocity", e.Velocity);
            w.WriteNumber("velocity_variance", e.VelocityVariance);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }
}
