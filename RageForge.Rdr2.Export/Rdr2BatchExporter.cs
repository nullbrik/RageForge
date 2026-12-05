/* RAGEFORGE - RDR2 Batch Exporter */

using RageForge.Gta5.Models;
using RageForge.Rdr2.Names;
using RageForge.Rdr2.Resources;

namespace RageForge.Rdr2.Export;

public static class Rdr2BatchExporter
{
    public static ConvertedKind KindOf(string extension, bool resource) =>
        Gta5BatchExporter.KindOf(extension, resource) is var kind and not ConvertedKind.Audio ? kind : ConvertedKind.Raw;

    public static Gta5ExportResult Export(Rdr2TextureResolver resolver, Rdr2Names? names, IReadOnlyList<(Rdr2File File, string Relative)> jobs, string outDir,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        int files = 0, failed = 0, done = 0;
        foreach (var (file, relative) in jobs)
        {
            ct.ThrowIfCancellationRequested();
            var folder = Path.Combine(outDir, Gta5BatchExporter.Folder(relative));
            progress?.Report($"Exporting {++done:N0}/{jobs.Count:N0}  {file.Entry.Name}");
            try
            {
                switch (KindOf(file.Entry.Extension, file.Entry.IsResource))
                {
                    case ConvertedKind.Model:
                        files += Rdr2ModelExporter.Export(resolver, file, folder, true, names, null, ct).Files;
                        break;
                    case ConvertedKind.Textures:
                        var stem = Rdr2TextureExporter.SafeName(Path.GetFileNameWithoutExtension(file.Entry.Name));
                        var (written, bad) = Rdr2TextureExporter.Export(Rdr2TextureDictionary.Read(file.ReadResource()), Path.Combine(folder, stem), true, false);
                        files += written;
                        failed += bad;
                        break;
                    default:
                        Directory.CreateDirectory(folder);
                        File.WriteAllBytes(Path.Combine(folder, file.Entry.Name), file.Read());
                        files++;
                        break;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
            {
                failed++;
                progress?.Report($"{file.Path}: {ex.Message}");
            }
        }
        return new Gta5ExportResult(files, failed);
    }
}
