/* RAGEFORGE - Launcher Window */

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RageForge.Gta5;
using RageForge.Rdr2;

namespace RageForge.Gui.Views;

public sealed partial class LauncherWindow : Window
{
    private bool _busy;

    public LauncherWindow()
    {
        InitializeComponent();
        Refresh();
    }

    public event Action<GameKind, string>? GameChosen;

    public void ShowStatus(string text) => StatusText.Text = text;

    private void Refresh()
    {
        ToolTip.SetTip(Gta5Card, Describe(GameKind.Gta5));
        ToolTip.SetTip(Rdr2Card, Describe(GameKind.Rdr2));
        ToolTip.SetTip(Gta6Card, Describe(GameKind.Gta6));
    }

    private static string Describe(GameKind game) => GameFolders.Get(game) ?? "No folder selected";

    private void OnGta5(object? sender, RoutedEventArgs e) => _ = ChooseAsync(GameKind.Gta5, false);
    private void OnGta6(object? sender, RoutedEventArgs e) => _ = ChooseAsync(GameKind.Gta6, false);
    private void OnRdr2(object? sender, RoutedEventArgs e) => _ = ChooseAsync(GameKind.Rdr2, false);
    private void OnRdr2Folder(object? sender, RoutedEventArgs e) { e.Handled = true; _ = ChooseAsync(GameKind.Rdr2, true); }
    private void OnGta5Folder(object? sender, RoutedEventArgs e) { e.Handled = true; _ = ChooseAsync(GameKind.Gta5, true); }
    private void OnGta6Folder(object? sender, RoutedEventArgs e) { e.Handled = true; _ = ChooseAsync(GameKind.Gta6, true); }

    private async Task ChooseAsync(GameKind game, bool changeOnly)
    {
        if (_busy)
            return;
        _busy = true;
        try
        {
            var folder = GameFolders.Get(game);
            if (changeOnly || folder is null || GameFolders.Validate(game, folder) is not null)
            {
                folder = await PickFolderAsync(game);
                if (folder is null)
                    return;
                if (GameFolders.Validate(game, folder) is { } problem)
                {
                    ShowStatus(problem);
                    return;
                }
                GameFolders.Set(game, folder);
                Refresh();
                ShowStatus("");
                if (changeOnly)
                    return;
            }

            if (game == GameKind.Gta5 && !await EnsureGta5KeysAsync(folder))
                return;
            if (game == GameKind.Rdr2 && !await EnsureRdr2KeysAsync(folder))
                return;

            GameChosen?.Invoke(game, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus(ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<string?> PickFolderAsync(GameKind game)
    {
        var title = game switch
        {
            GameKind.Gta5 => "Select the GTA V folder",
            GameKind.Rdr2 => "Select the Red Dead Redemption 2 folder",
            _ => "Select the GTA VI folder",
        };
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<bool> EnsureGta5KeysAsync(string folder)
    {
        var magic = Gta5Game.MagicPath;
        if (magic is null || !File.Exists(magic))
        {
            ShowStatus("GTA V archives are encrypted: select the key dll (or magic.dat) to load the keys.");
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select the key dll or magic.dat",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Key source") { Patterns = ["*.dll", "*.dat"] }],
            });
            magic = files.FirstOrDefault()?.TryGetLocalPath();
            if (magic is null)
                return false;
        }

        ShowStatus("Loading GTA V keys...");
        try
        {
            await Task.Run(() => Gta5Game.LoadKeys(folder, magic));
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException or FileNotFoundException)
        {
            ShowStatus($"Cannot load the GTA V keys: {ex.Message}");
            return false;
        }
        Gta5Game.SaveMagicPath(magic);
        ShowStatus("");
        return true;
    }

    private async Task<bool> EnsureRdr2KeysAsync(string folder)
    {
        var magic = Rdr2Game.MagicPath;
        if (magic is null || !File.Exists(magic))
        {
            ShowStatus("RDR2 archives are encrypted: select your magic.dat to load the keys.");
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select the RDR2 magic.dat",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Key tables") { Patterns = ["*.dat"] }],
            });
            magic = files.FirstOrDefault()?.TryGetLocalPath();
            if (magic is null)
                return false;
        }

        ShowStatus("Loading RDR2 keys...");
        try
        {
            await Task.Run(() => Rdr2Game.LoadKeys(folder, magic));
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException or FileNotFoundException)
        {
            ShowStatus($"Cannot load the RDR2 keys: {ex.Message}");
            return false;
        }
        Rdr2Game.SaveMagicPath(magic);
        ShowStatus("");
        return true;
    }
}
