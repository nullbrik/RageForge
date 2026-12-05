/* RAGEFORGE - Cutscene Window */

using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed partial class CutsceneWindow : Window
{
    public CutsceneWindow()
    {
        InitializeComponent();
        CancelButton.Click += (_, _) => Close(null);
        ClipList.DoubleTapped += (_, _) =>
        {
            if (DataContext is ScenesViewModel vm) vm.PlayCommand.Execute(vm.SelectedClip);
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ScenesViewModel vm) vm.Chosen += choice => Close(choice);
        };
        Opened += (_, _) => Filter.Focus();
    }

    public static async Task<(SceneChoice Choice, string? Folder)?> AskAsync(Window owner, ScenesViewModel scenes)
    {
        var choice = await new CutsceneWindow { DataContext = scenes }.ShowDialog<SceneChoice?>(owner);
        if (choice is null)
            return null;
        if (choice.Clip is not null)
            return (choice, null);
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = $"Export {choice.Scene} to...", AllowMultiple = false });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder)
            return null;
        return (choice, folder);
    }
}
