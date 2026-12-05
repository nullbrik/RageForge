/* RAGEFORGE - Export Model Window */

using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using RageForge.Gta5.Models;

namespace RageForge.Gui.Views;

public sealed partial class ExportModelWindow : Window
{
    public ExportModelWindow() : this(string.Empty, false)
    {
    }

    public ExportModelWindow(string name, bool hasParts)
    {
        InitializeComponent();
        PedName.Text = name;
        Parts.IsVisible = hasParts;
        CancelButton.Click += (_, _) => Close(null);
        ExportButton.Click += (_, _) =>
        {
            var what = Gta5ModelExport.None;
            if (FullModel.IsChecked == true) what |= Gta5ModelExport.Model;
            if (Parts.IsChecked == true) what |= Gta5ModelExport.Parts;
            if (Textures.IsChecked == true) what |= Gta5ModelExport.Textures;
            if (Raw.IsChecked == true) what |= Gta5ModelExport.Raw;
            Close(what == Gta5ModelExport.None ? null : what);
        };
    }

    public static async Task<(Gta5ModelExport What, string Folder)?> AskAsync(Window owner, string name, bool hasParts)
    {
        var what = await new ExportModelWindow(name, hasParts).ShowDialog<Gta5ModelExport?>(owner);
        if (what is not { } choice)
            return null;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = $"Export {name} to...", AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder)
            return null;
        return (choice, folder);
    }
}
