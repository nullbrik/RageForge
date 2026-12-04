/* RAGEFORGE - RDR2 Source Resources */

using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using RageForge.Gta5.Models;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;
using RageForge.Rdr2;
using RageForge.Rdr2.Export;
using RageForge.Rdr2.Names;
using RageForge.Rdr2.Resources;

namespace RageForge.Gui.Sources;

public sealed partial class Rdr2Source
{
    private Rdr2TextureResolver? _resolver;

    private Rdr2Names Names => _fs?.Context.Names ?? Rdr2Names.Empty;

    private void ResetCaches() => _resolver = null;

    private Rdr2TextureResolver Resolver() => _resolver = new Rdr2TextureResolver(_fs);

    private bool TryOpenResource(Rdr2File file, PreviewViewModel vm)
    {
        if (!file.Entry.IsResource)
            return false;
        if (file.Entry.Extension == ".ytd")
        {
            OpenTextureDictionary(file, vm);
            return true;
        }
        if (!Rdr2Models.IsModel(file.Entry.Extension))
            return false;
        var resolver = Resolver();
        var names = Names;
        vm.ExportHasParts = false;
        vm.ModelExport = (what, dir, progress) => Task.Run(() => Export(resolver, names, file, dir, what, progress, CancellationToken.None));
        OpenModel(new Rdr2ModelLoader(resolver, names), file, vm);
        return true;
    }

    private static void OpenModel(Rdr2ModelLoader loader, Rdr2File file, PreviewViewModel vm) => _ = Task.Run(() =>
    {
        try
        {
            var (meshes, info) = loader.Load(file);
            Dispatcher.UIThread.Post(() =>
            {
                if (meshes.Count == 0)
                    vm.ShowText($"{file.Entry.Name}    no geometry", info);
                else
                    vm.ShowMeshes(meshes, info);
            });
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            Dispatcher.UIThread.Post(() => vm.ShowText("Cannot read this model", ex.Message));
        }
    });

    private static void OpenTextureDictionary(Rdr2File file, PreviewViewModel vm) => _ = Task.Run(() =>
    {
        try
        {
            var textures = Rdr2TextureDictionary.Read(file.ReadResource())
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => new DictTexture(t.Name, t.Width, t.Height, t.FormatName,
                    () => t.Decodable ? t.Decode() : null, () => Rdr2TextureExporter.Dds(t)))
                .ToList();
            Dispatcher.UIThread.Post(() => vm.ShowDictionary(textures, $"{file.Entry.Name}    empty texture dictionary"));
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or InvalidOperationException)
        {
            Dispatcher.UIThread.Post(() => vm.ShowText("Cannot read this texture dictionary", ex.Message));
        }
    });

    public bool ExportHasParts(RowItem row) => false;

    public bool CanExportModel(RowItem row) =>
        row.Payload is Rdr2File file && file.Entry.IsResource && Rdr2Models.IsModel(file.Entry.Extension);

    public Task<Gta5ExportResult> ExportModelAsync(RowItem row, string outDir, Gta5ModelExport what, IProgress<string> progress, CancellationToken ct)
    {
        if (row.Payload is not Rdr2File file || _fs is null)
            throw new InvalidOperationException("The RDR2 archives are not loaded yet.");
        var resolver = Resolver();
        var names = Names;
        return Task.Run(() => Export(resolver, names, file, outDir, what, progress, ct), ct);
    }

    private static Gta5ExportResult Export(Rdr2TextureResolver resolver, Rdr2Names names, Rdr2File file, string outDir, Gta5ModelExport what,
        IProgress<string> progress, CancellationToken ct)
    {
        int files = 0, failed = 0;
        Directory.CreateDirectory(outDir);
        if (what.HasFlag(Gta5ModelExport.Raw))
        {
            File.WriteAllBytes(Path.Combine(outDir, file.Entry.Name), file.Read());
            files++;
        }
        if (what.HasFlag(Gta5ModelExport.Model) || what.HasFlag(Gta5ModelExport.Textures) || what == Gta5ModelExport.None)
        {
            try
            {
                var result = Rdr2ModelExporter.Export(resolver, file, outDir, what.HasFlag(Gta5ModelExport.Textures), names, progress, ct);
                files += result.Files;
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException)
            {
                failed++;
                progress.Report($"Cannot export {file.Entry.Name}: {ex.Message}");
            }
        }
        return new Gta5ExportResult(files, failed);
    }
}
