/* RAGEFORGE - Textures View */

using Avalonia.Controls;
using Avalonia.Platform.Storage;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed partial class TexturesView : UserControl
{
    public TexturesView()
    {
        InitializeComponent();
        ExportButton.Click += async (_, _) =>
        {
            if (DataContext is not TexturesViewModel { SuggestedName: { } name } vm || TopLevel.GetTopLevel(this) is not { } top) return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save texture",
                SuggestedFileName = name,
                DefaultExtension = ".png",
                FileTypeChoices = [new FilePickerFileType("PNG image") { Patterns = ["*.png"] }],
            });
            if (file?.TryGetLocalPath() is { } path) vm.ExportPng(path);
        };
    }
}
