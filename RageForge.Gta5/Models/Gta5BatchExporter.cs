/* RAGEFORGE - GTA V Batch Exporter */

using RageForge.Gta5.Audio;
using RageForge.Gta5.Crypto;
using RageForge.Gta5.Resources;
using RageForge.Gta5.Writers;

namespace RageForge.Gta5.Models;

public enum ConvertedKind
{
    Raw,
    Model,
    Textures,
    Audio,
}

public static class Gta5BatchExporter
{
    public static ConvertedKind KindOf(string extension, bool resource) => extension.ToLowerInvariant() switch
    {
        ".ydr" or ".ydd" or ".yft" when resource => ConvertedKind.Model,
        ".ytd" when resource => ConvertedKind.Textures,
        ".awc" => ConvertedKind.Audio,
        _ => ConvertedKind.Raw,
    };

    public static string TrackName(string stem, int index, int count) => count == 1 ? $"{stem}.wav" : $"{stem}_{index:D2}.wav";

    public static string Folder(string relative) => Path.GetDirectoryName(relative) ?? string.Empty;

    public static Gta5ExportResult Export(Gta5ModelResolver resolver, Gta5Keys? keys, IReadOnlyList<(Gta5File File, string Relative)> jobs, string outDir,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        int files = 0, failed = 0, done = 0;
        foreach (var (file, relative) in jobs)
        {
            ct.ThrowIfCancellationRequested();
            var folder = Path.Combine(outDir, Folder(relative));
            string stem = GltfWriter.SafeName(Path.GetFileNameWithoutExtension(file.Entry.Name));
            progress?.Report($"Exporting {++done:N0}/{jobs.Count:N0}  {file.Entry.Name}");
            try
            {
                switch (KindOf(file.Entry.Extension, file.Entry.IsResource))
                {
                    case ConvertedKind.Model:
                        var result = Gta5ModelExporter.Export(resolver, file, folder, Gta5ModelExport.Model | Gta5ModelExport.Textures, null, ct);
                        files += result.Files;
                        failed += result.Failed;
                        break;
                    case ConvertedKind.Textures:
                        var target = Path.Combine(folder, stem);
                        Directory.CreateDirectory(target);
                        foreach (var t in Gta5TextureDictionary.Read(file.ReadResource()))
                        {
                            try
                            {
                                var image = t.Decode();
                                File.WriteAllBytes(Path.Combine(target, GltfWriter.SafeName(t.Name) + ".png"), PngWriter.Write(image.Rgba, image.Width, image.Height));
                                files++;
                            }
                            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
                            {
                                File.WriteAllBytes(Path.Combine(target, GltfWriter.SafeName(t.Name) + ".dds"), DdsWriter.Write(t));
                                files++;
                            }
                        }
                        break;
                    case ConvertedKind.Audio when keys is not null:
                        var tracks = Gta5Awc.Pair(Gta5Awc.Decode(file.Read(), keys.AwcKey));
                        Directory.CreateDirectory(folder);
                        for (int i = 0; i < tracks.Count; i++)
                        {
                            File.WriteAllBytes(Path.Combine(folder, TrackName(stem, i, tracks.Count)), WavWriter.Write(tracks[i]));
                            files++;
                        }
                        break;
                    default:
                        Directory.CreateDirectory(folder);
                        File.WriteAllBytes(Path.Combine(folder, file.Entry.Name), file.Read());
                        files++;
                        break;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException)
            {
                failed++;
                progress?.Report($"{file.Path}: {ex.Message}");
            }
        }
        return new Gta5ExportResult(files, failed);
    }
}
