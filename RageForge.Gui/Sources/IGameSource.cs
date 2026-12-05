/* RAGEFORGE - Game Source */

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Gta5.Models;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Sources;

public interface IBrowserHost
{
    string Status { get; set; }
    bool IsBusy { get; set; }
    TreeNode? CurrentNode { get; }
    void Navigate(TreeNode node, bool record = true);
    void RefreshRows();
    void ResetHistory();
    void SourceDataChanged();
}

public interface IGameSource : IDisposable
{
    GameKind Kind { get; }
    string Title { get; }
    string FolderPath { get; }
    IReadOnlyList<TreeNode> Roots { get; }
    bool HasWorld { get; }
    bool HasIndex { get; }
    bool CanExport { get; }

    void Attach(IBrowserHost host);
    Task OpenFolderAsync(string folder);
    (List<RowItem> Rows, int Total) BuildRows(TreeNode node, List<TreeNode> folders, string filter, string column, bool descending, int maxRows, CancellationToken ct);
    string? CannotSearchReason { get; }
    string? OnTreeNodeSelected(TreeNode node);
    string? EmptyNodeHint(TreeNode node);
    PreviewViewModel? Open(RowItem row);
    PreviewViewModel? Properties(RowItem row);
    string PathOf(RowItem row);
    IReadOnlyList<RowItem> WorldItems { get; }
    Task<int> ExportAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct);
    Task<Gta5ExportResult> ExportConvertedAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct);
    Task<Gta5ExportResult> ExportAreaAsync(System.Numerics.Vector3 center, float radius, string path, IProgress<string> progress, CancellationToken ct);
    bool CanExportModel(RowItem row);
    bool CanOpenFiles { get; }
    Task<RowItem?> OpenFilesAsync(IReadOnlyList<string> paths);
    bool ExportHasParts(RowItem row);
    Task<Gta5ExportResult> ExportModelAsync(RowItem row, string outDir, Gta5ModelExport what, IProgress<string> progress, CancellationToken ct);
    Task<WorldScene> LoadWorldAsync(RowItem row, IProgress<string> progress, CancellationToken ct);
}
