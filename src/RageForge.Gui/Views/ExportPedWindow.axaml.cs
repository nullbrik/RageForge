/* RAGEFORGE - Export Ped Window */

using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using RageForge.Gta5.Peds;

namespace RageForge.Gui.Views;

public partial class ExportPedWindow : Window
{
    public ExportPedWindow() : this(string.Empty)
    {
    }

    public ExportPedWindow(string pedName)
    {
        InitializeComponent();
        PedName.Text = pedName;
        CancelButton.Click += (_, _) => Close(null);
        ExportButton.Click += (_, _) =>
        {
            var what = Gta5PedExport.None;
            if (FullModel.IsChecked == true) what |= Gta5PedExport.Model;
            if (Parts.IsChecked == true) what |= Gta5PedExport.Parts;
            if (Textures.IsChecked == true) what |= Gta5PedExport.Textures;
            if (Raw.IsChecked == true) what |= Gta5PedExport.Raw;
            Close(what == Gta5PedExport.None ? null : what);
        };
    }

    public static async Task<(Gta5PedExport What, string Folder)?> AskAsync(Window owner, string pedName)
    {
        var what = await new ExportPedWindow(pedName).ShowDialog<Gta5PedExport?>(owner);
        if (what is not { } choice)
            return null;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = $"Export {pedName} to...", AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder)
            return null;
        return (choice, folder);
    }
}
