/* RAGEFORGE - RDR2 Source World */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Gui.Models;
using RageForge.Rdr2;
using RageForge.Rdr2.Maps;

namespace RageForge.Gui.Sources;

public sealed partial class Rdr2Source
{
    private Task<Rdr2StreamedWorld>? _world;

    public int Hour { get; set; } = 13;

    private void ResetWorld() => _world = null;

    public async Task<RageForge.Gta5.Models.Gta5ExportResult> ExportAreaAsync(Vector3 center, float radius, string path, IProgress<string> progress, CancellationToken ct)
    {
        var world = await StreamedWorldAsync(progress, ct);
        int hour = Hour;
        var names = Names;
        return await Task.Run(() =>
        {
            var loader = new Rdr2WorldLoader(world.World, names, RageForge.Gta6.Export.SceneGlbExporter.TextureSize);
            var (scene, stats) = loader.Export(new Vector2(center.X, center.Y), radius, hour, ct, d => progress.Report($"Exporting the area: models {d}"));
            var glb = RageForge.Gta6.Export.SceneGlbExporter.Write(scene.Models, scene.Instances, ct);
            File.WriteAllBytes(path, glb.Glb);
            progress.Report($"Exported {glb.Instances:N0} objects ({glb.Models:N0} models, {stats.MissingTextures:N0} textures not found) to {path}");
            return new RageForge.Gta5.Models.Gta5ExportResult(1, stats.Absent);
        }, ct);
    }

    private static List<RowItem> WorldRows(Rdr2FileSystem fs) =>
        Rdr2World.BaseMaps(fs.Files)
            .Select(f => new RowItem
            {
                Name = Path.GetFileNameWithoutExtension(f.Entry.Name),
                Type = f.Path.Contains(@"\interiors\", StringComparison.OrdinalIgnoreCase) || f.Entry.Name.Contains("_int", StringComparison.OrdinalIgnoreCase) ? "Interior"
                    : f.Path.Contains(@"\terrain\", StringComparison.OrdinalIgnoreCase) ? "Terrain"
                    : "Map",
                Size = (ulong)f.Entry.Length,
                Location = f.Container,
                Glyph = "",
                Payload = f,
            })
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public async Task<Rdr2StreamedWorld> StreamedWorldAsync(IProgress<string> progress, CancellationToken ct)
    {
        if (_fs is not { } fs)
            throw new InvalidOperationException("The RDR2 archives are not loaded yet.");
        var names = Names;
        var build = _world ??= Task.Run(() => new Rdr2StreamedWorld(Rdr2World.Build(fs.Files.ToList(), progress), names));
        try
        {
            return await build.WaitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_world == build) _world = null;
            throw;
        }
    }

    public async Task<WorldScene> LoadWorldAsync(RowItem row, IProgress<string> progress, CancellationToken ct)
    {
        if (row.Payload is not Rdr2File { Entry.Extension: ".ymap" } file)
            throw new InvalidOperationException("Select a map placement (ymap) first.");
        var world = await StreamedWorldAsync(progress, ct);
        int hour = Hour;
        return await Task.Run(() => new Rdr2WorldLoader(world.World, Names).Load(file, hour, progress, ct), ct);
    }

    public static Vector3? CenterOf(RowItem row)
    {
        if (row.Payload is not Rdr2File { Entry.Extension: ".ymap" } file) return null;
        try
        {
            var map = Rdr2MapData.Read(file.ReadResource());
            return map.Placements.Count == 0 ? null : (map.EntitiesMin + map.EntitiesMax) * 0.5f;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            return null;
        }
    }
}
