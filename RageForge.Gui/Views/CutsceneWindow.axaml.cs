/* RAGEFORGE - Cutscene Window */

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace RageForge.Gui.Views;

public partial class CutsceneWindow : Window
{
    private readonly IReadOnlyList<string> _all;

    public CutsceneWindow() : this([])
    {
    }

    public CutsceneWindow(IReadOnlyList<string> scenes)
    {
        InitializeComponent();
        _all = scenes;
        Filter.TextChanged += (_, _) => Refresh();
        Scenes.DoubleTapped += (_, _) => Accept();
        CancelButton.Click += (_, _) => Close(null);
        ExportButton.Click += (_, _) => Accept();
        Refresh();
    }

    private void Accept()
    {
        if (Scenes.SelectedItem is string scene) Close(scene);
    }

    private void Refresh()
    {
        var text = Filter.Text?.Trim() ?? string.Empty;
        var rows = _all.Where(s => text.Length == 0 || s.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        Scenes.ItemsSource = rows;
        Count.Text = $"{rows.Count:N0} of {_all.Count:N0} cutscenes";
    }

    public static async Task<(string Scene, string Folder)?> AskAsync(Window owner, IReadOnlyList<string> scenes)
    {
        var scene = await new CutsceneWindow(scenes).ShowDialog<string?>(owner);
        if (scene is null)
            return null;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = $"Export {scene} to...", AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder)
            return null;
        return (scene, folder);
    }
}
