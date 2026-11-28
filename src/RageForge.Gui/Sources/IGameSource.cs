/* RAGEFORGE - Game Source */

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Gta5.Peds;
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
    IReadOnlyList<RowItem> PedItems { get; }
    Task<int> ExportAsync(IReadOnlyList<RowItem> rows, string outDir, IProgress<string> progress, CancellationToken ct);
    bool CanExportPed(RowItem row);
    Task<Gta5PedExportResult> ExportPedAsync(RowItem row, string outDir, Gta5PedExport what, IProgress<string> progress, CancellationToken ct);
}
