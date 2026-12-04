/* RAGEFORGE - RDR2 Source Resources */

using System.Threading;
using System.Threading.Tasks;
using RageForge.Gta5.Models;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;
using RageForge.Rdr2;

namespace RageForge.Gui.Sources;

public sealed partial class Rdr2Source
{
    private void ResetCaches()
    {
    }

    private bool TryOpenResource(Rdr2File file, PreviewViewModel vm) => false;

    public bool ExportHasParts(RowItem row) => false;

    public bool CanExportModel(RowItem row) => false;

    public Task<Gta5ExportResult> ExportModelAsync(RowItem row, string outDir, Gta5ModelExport what, IProgress<string> progress, CancellationToken ct) =>
        throw new NotSupportedException("RDR2 model export is not available yet.");
}
