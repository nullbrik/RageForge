/* RAGEFORGE - Timecycle Region Commands */

using System.Numerics;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    public static int TimecycleRegionData(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var docs = EnvironmentDocuments.Load(index, root, keep: r => r is "timecycle_modifier_data" or "timecycle_keyframe_data" or "CDataFileMgr__ContentChangeSetDef");
        var files = TimecycleRegions.ModifierFiles(docs);
        var names = TimecycleRegions.ModifierNames(docs.Where(d => d.Root == "timecycle_modifier_data").SelectMany(d => Timecycles.ReadModifiers(d.Document)).Select(m => m.Name));
        var regions = TimecycleRegions.Load(index, root, names);
        var meshes = new WorldMeshes();
        using (var layer = new WorldLayer(output, "timecycle_regions"))
            foreach (var t in regions)
            {
                var (min, max) = t.Bounds();
                layer.Polygon([new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z)], w =>
                {
                    w.WriteString("kind", "timecycle_region");
                    w.WriteString("file", t.Source);
                    w.WriteString("modifier", t.Name ?? t.Modifier.ToString("x8"));
                    w.WriteString("shape", t.Shape.ToString());
                    WorldLayer.Vector(w, "centre", t.Centre);
                    WorldLayer.Vector(w, "half_extents", t.HalfExtents);
                    WorldLayer.Number(w, "rotation_x", t.Rotation.X);
                    WorldLayer.Number(w, "rotation_y", t.Rotation.Y);
                    WorldLayer.Number(w, "rotation_z", t.Rotation.Z);
                    WorldLayer.Number(w, "rotation_w", t.Rotation.W);
                    WorldLayer.Number(w, "percentage", t.Percentage);
                    WorldLayer.Number(w, "range", t.Range);
                    w.WriteNumber("start_hour", t.StartHour);
                    w.WriteNumber("end_hour", t.EndHour);
                    if (t.LightGroup != 0) w.WriteString("light_group", t.LightGroup.ToString("x8"));
                    WorldLayer.Number(w, "min_z", min.Z);
                    WorldLayer.Number(w, "max_z", max.Z);
                });
                var q = t.Rotation.LengthSquared() > 1e-8f ? Quaternion.Normalize(t.Rotation) : Quaternion.Identity;
                meshes.Solid("timecycle_" + t.Shape.ToString().ToLowerInvariant(), (230, 160, 60), Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(t.Centre), -Vector3.Abs(t.HalfExtents), Vector3.Abs(t.HalfExtents));
            }
        meshes.Write(Path.Combine(output, "timecycle_regions.glb"));
        using (var wFile = File.Create(Path.Combine(output, "modifier_files.json"))) using (var w = Json(wFile))
        {
            w.WriteStartArray();
            foreach (var f in files)
            {
                w.WriteStartObject();
                w.WriteString("source", f.Source);
                if (f.Filename is { } fn) w.WriteString("file", fn);
                w.WriteNumber("fit", Math.Round(f.Fit, 2));
                w.WriteNumber("modifiers", f.Count);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        var shapes = regions.GroupBy(t => t.Shape).Select(g => $"{g.Key} {g.Count()}");
        Console.WriteLine($"{regions.Count:N0} timecycle regions in {regions.Select(t => t.Source).Distinct().Count():N0} map files ({string.Join(", ", shapes)}), {regions.Count(t => t.Name is not null):N0} named, "
            + $"{regions.Count(t => t.LightGroup != 0):N0} with a light group; {files.Count} modifier files, {files.Count(f => f.Filename is not null)} named from {TimecycleRegions.ListedModifierFiles(docs).Count} listed -> {output}");
        return 0;
    }
}
