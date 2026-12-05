/* RAGEFORGE - Main Window */

using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        _pedPair = new RageForge.Gui.Controls.ViewportPair(PedViewport, PedD3D12Viewport, PedLookMenu);
        _worldPair = new RageForge.Gui.Controls.ViewportPair(WorldViewport, WorldD3D12Viewport, null);
        _gameWorldPair = new RageForge.Gui.Controls.ViewportPair(GameWorldViewport, GameWorldD3D12Viewport, null);
        _worldPair.Switched += () => Vm?.World.Reload();
        _gameWorldPair.Switched += () => Vm?.GameWorld.Reload();
        MenuLegacyViewport.IsChecked = RageForge.Gui.Controls.ViewportPreference.LegacyOpenGl;
        MenuLegacyViewport.Click += (_, _) => RageForge.Gui.Controls.ViewportPreference.LegacyOpenGl = MenuLegacyViewport.IsChecked;
        RageForge.Gui.Controls.ViewportPreference.Changed += OnViewportPreferenceChanged;
        MenuOpenFolder.Click += async (_, _) => await PickGameFolderAsync();
        MenuOpenFile.Click += async (_, _) => await PickFilesAsync();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = Vm?.CanOpenFiles == true && e.DataTransfer.TryGetFiles() is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (Vm is not { } vm || e.DataTransfer.TryGetFiles() is not { } items) return;
            var paths = items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList();
            await vm.OpenFilesAsync(paths);
        });
        MenuExit.Click += (_, _) => Close();
        MenuPalette.Click += (_, _) => Vm?.Palette.Toggle();
        MenuChangeGame.Click += (_, _) => App.BackToLauncher(this);
        MenuExport.Click += async (_, _) => await ExportAsync();
        CtxExport.Click += async (_, _) => await ExportAsync();
        MenuExportConverted.Click += async (_, _) => await ExportAsync(true);
        CtxExportConverted.Click += async (_, _) => await ExportAsync(true);
        MenuExportArea.Click += async (_, _) => await ExportAreaAsync();
        ExportAreaButton.Click += async (_, _) => await ExportAreaAsync();
        MenuExportHeightMap.Click += async (_, _) =>
        {
            if (Vm is { } vm && await SaveAsync("Export height map", "gta6_heightmap.png", "PNG image", "*.png") is { } path)
                await vm.ExportHeightMapAsync(path);
        };
        MenuExportRoads.Click += async (_, _) =>
        {
            if (Vm is { } vm && await SaveAsync("Export road network", "gta6_roads.glb", "glTF binary", "*.glb") is { } path)
                await vm.ExportRoadsAsync(path);
        };
        MenuExportCutscene.Click += async (_, _) => await CutscenesAsync();
        PedExportButton.Click += async (_, _) =>
        {
            if (Vm?.Peds is not { ExportName: { } name } peds) return;
            if (await ExportModelWindow.AskAsync(this, name, true) is { } choice)
                await peds.ExportAsync(choice.Folder, choice.What);
        };
        ClipExportButton.Click += async (_, _) =>
        {
            if (Vm?.Peds is not { CanExportClips: true } peds) return;
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = $"Export {peds.ClipExportName} to...", AllowMultiple = false });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } folder)
                await peds.ExportClipsAsync(folder);
        };
        CopySetNames.Click += async (_, _) =>
        {
            if (Vm is { } vm && Clipboard is { } clip) await clip.SetTextAsync(vm.Characters.NamesText);
        };
        CopySetJson.Click += async (_, _) =>
        {
            if (Vm is { } vm && Clipboard is { } clip) await clip.SetTextAsync(vm.Characters.JsonText);
        };
        CtxExportModel.Click += (_, _) => Vm?.RequestModelExport(List.SelectedItem as RowItem);
        List.ContextRequested += (_, _) =>
            CtxExportModel.IsVisible = Vm is { } v && List.SelectedItem is RowItem r && v.Source.CanExportModel(r);
        MenuOpen.Click += (_, _) => Vm?.Open(List.SelectedItem as RowItem);
        CtxOpen.Click += (_, _) => Vm?.Open(List.SelectedItem as RowItem);
        MenuCopyName.Click += async (_, _) => await CopyAsync(r => r.Name);
        CtxCopyName.Click += async (_, _) => await CopyAsync(r => r.Name);
        MenuCopyPath.Click += async (_, _) => await CopyAsync(r => Vm!.PathOf(r));
        CtxCopyPath.Click += async (_, _) => await CopyAsync(r => Vm!.PathOf(r));
        MenuProperties.Click += (_, _) => Properties();
        CtxProperties.Click += (_, _) => Properties();
        CtxOpenWorld.Click += (_, _) => Vm?.OpenInWorld(List.SelectedItem as RowItem);
        PlaceList.DoubleTapped += (_, _) => Vm?.World.LoadSelectedCommand.Execute(null);
        foreach (RageForge.Gui.Controls.IWorldView view in new RageForge.Gui.Controls.IWorldView[] { WorldViewport, WorldD3D12Viewport })
        {
            view.CameraMoved += (eye, height) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Vm?.World.UpdateCamera(eye, height));
            view.SceneLost += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Vm?.World.Reload());
            view.StatsUpdated += text => Avalonia.Threading.Dispatcher.UIThread.Post(() => WorldStats.Text = text);
        }
        foreach (RageForge.Gui.Controls.IWorldView view in new RageForge.Gui.Controls.IWorldView[] { GameWorldViewport, GameWorldD3D12Viewport })
        {
            view.SceneLost += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Vm?.GameWorld.Reload());
            view.StatsUpdated += text => Avalonia.Threading.Dispatcher.UIThread.Post(() => GameWorldStats.Text = text);
            view.CameraMoved += (eye, height) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Vm?.GameWorld.UpdateCamera(eye, height));
            view.UploadsDrained += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Vm?.GameWorld.ResumeStreaming());
        }
        DataContextChanged += (_, _) =>
        {
            if (Vm is { } model) model.Peds.PoseChanged += PedViewport.RefreshPose;
            if (Vm is { } posed) posed.Peds.PoseChanged += PedD3D12Viewport.RefreshPose;
        };
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } lookVm) return;
            PedViewport.WeatherAtmosphere = lookVm.World.AtmosphereFor;
            PedD3D12Viewport.WeatherAtmosphere = lookVm.World.AtmosphereFor;
            PedViewport.PropertyChanged += (_, e) =>
            {
                if (e.Property == RageForge.Gui.Controls.ModelViewport.LightingPresetProperty) _ = lookVm.World.LoadWeatherAsync();
            };
            PedD3D12Viewport.PropertyChanged += (_, e) =>
            {
                if (e.Property == RageForge.Gui.Controls.D3D12Viewport.LightingPresetProperty) _ = lookVm.World.LoadWeatherAsync();
            };
        };
        GameWorldList.DoubleTapped += (_, _) => Vm?.GameWorld.LoadSelectedCommand.Execute(null);

        List.DoubleTapped += (_, _) => Vm?.Open(List.SelectedItem as RowItem);
        List.KeyDown += OnListKeyDown;
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || List.ItemCount == 0) return;
            if (List.SelectedIndex < 0) List.SelectedIndex = 0;
            (List.ContainerFromIndex(List.SelectedIndex) as Control ?? List).Focus();
            e.Handled = true;
        };
        AddHandler(KeyDownEvent, OnWindowKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.ViewerRequested += ShowViewer;
            vm.CutscenesRequested += () => _ = CutscenesAsync();
            vm.ModelExportRequested += async row =>
            {
                if (await ExportModelWindow.AskAsync(this, row.Name, vm.Source.ExportHasParts(row)) is { } choice)
                    await vm.ExportModelAsync(row, choice.Folder, choice.What);
            };
            vm.World.ChunkReady += (chunk, scene) => WorldView.AddChunk(chunk, scene, chunk.Level);
            vm.World.ChunkDropped += cell => WorldView.RemoveChunk(cell);
            vm.World.IsResident = (archetype, tint) => WorldView.IsResident(archetype, tint);
            vm.World.WaterReady += (triangles, holes) => WorldView.SetWater(triangles, holes);
            vm.World.LightsChanged += lights => Avalonia.Threading.Dispatcher.UIThread.Post(() => WorldView.SetLodLights(lights));
            vm.World.WeatherChanged += (cycle, reference) =>
            {
                Func<double, RageForge.Gui.Controls.Atmosphere>? source = cycle is null || reference is null ? null : hours => RageForge.Gui.Sources.Gta6Atmosphere.From(cycle, reference, hours);
                WorldViewport.AtmosphereSource = source;
                WorldD3D12Viewport.AtmosphereSource = source;
            };
            foreach (RageForge.Gui.Controls.IWorldView view in new RageForge.Gui.Controls.IWorldView[] { WorldViewport, WorldD3D12Viewport }) view.ChunkIncomplete += key => Avalonia.Threading.Dispatcher.UIThread.Post(() => vm.World.Rebuild(key));
            vm.World.UploadBacklog = () => WorldView.UploadBacklog;
            vm.World.NativeFormats = format => WorldView.IsNative(format);
            WorldViewport.TextureSource = vm.World.TextureMips;
            WorldD3D12Viewport.TextureSource = vm.World.TextureMips;
            foreach (RageForge.Gui.Controls.IWorldView view in new RageForge.Gui.Controls.IWorldView[] { WorldViewport, WorldD3D12Viewport }) view.UploadsDrained += () => Avalonia.Threading.Dispatcher.UIThread.Post(vm.World.ResumeStreaming);
            vm.World.StreamStarted += (target, radius, camera) => WorldView.BeginStreaming(target, radius, camera);
            vm.GameWorld.ChunkReady += (chunk, scene) => GameWorldView.AddChunk(chunk, scene, chunk.Level);
            vm.GameWorld.ChunkDropped += chunk => GameWorldView.RemoveChunk(chunk);
            vm.GameWorld.UploadBacklog = () => GameWorldView.UploadBacklog;
            vm.GameWorld.NativeFormats = format => GameWorldView.IsNative(format);
            vm.GameWorld.StreamStarted += (target, radius, camera) =>
            {
                GameWorldView.LodTree = vm.GameWorld.LodTree;
                GameWorldView.SetLodLights(null);
                GameWorldView.BeginStreaming(target, radius, camera);
            };
            vm.GameWorld.StreamSwapped += () =>
            {
                GameWorldView.LodTree = vm.GameWorld.LodTree;
                GameWorldView.SetLodLights(null);
            };
            vm.GameWorld.LodLightsChanged += lights => Avalonia.Threading.Dispatcher.UIThread.Post(() => GameWorldView.SetLodLights(lights));
            vm.GameWorld.WaterReady += (triangles, holes) => GameWorldView.SetWater(triangles, holes);
            vm.GameWorld.LightsReady += lights => GameWorldView.SetLights(lights);
            vm.GameWorld.WeatherChanged += source =>
            {
                GameWorldViewport.AtmosphereSource = source;
                GameWorldD3D12Viewport.AtmosphereSource = source;
            };
        };
        Closed += (_, _) =>
        {
            RageForge.Gui.Controls.ViewportPreference.Changed -= OnViewportPreferenceChanged;
            _pedPair.Dispose();
            _worldPair.Dispose();
            _gameWorldPair.Dispose();
            Vm?.Dispose();
        };
    }

    private void OnViewportPreferenceChanged() => MenuLegacyViewport.IsChecked = RageForge.Gui.Controls.ViewportPreference.LegacyOpenGl;

    public (System.Numerics.Vector3 Target, float Yaw, float Pitch, float Distance)? StartView
    {
        set
        {
            GameWorldViewport.StartView = value;
            GameWorldD3D12Viewport.StartView = value;
            WorldViewport.StartView = value;
            WorldD3D12Viewport.StartView = value;
            PedViewport.StartView = value;
            PedD3D12Viewport.StartView = value;
        }
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private readonly RageForge.Gui.Controls.ViewportPair _pedPair;

    public RageForge.Gui.Controls.ViewportPair PedViewports => _pedPair;

    private readonly RageForge.Gui.Controls.ViewportPair _worldPair;
    private readonly RageForge.Gui.Controls.ViewportPair _gameWorldPair;

    private RageForge.Gui.Controls.IWorldView WorldView => _worldPair.UsesLegacy ? _worldPair.Legacy : _worldPair.Modern;

    private RageForge.Gui.Controls.IWorldView GameWorldView => _gameWorldPair.UsesLegacy ? _gameWorldPair.Legacy : _gameWorldPair.Modern;

    public string WorldExposureMode
    {
        set
        {
            foreach (RageForge.Gui.Controls.IWorldView view in new RageForge.Gui.Controls.IWorldView[] { WorldViewport, WorldD3D12Viewport })
            {
                view.AutoExposure = value is not "off";
                view.LinearAlbedo = value is not "auto-gamma";
            }
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        switch (e.Key)
        {
            case Key.Enter:
                vm.Open(List.SelectedItem as RowItem);
                e.Handled = true;
                break;
            case Key.Back:
                vm.BackCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is { } mode && e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is Key.D1 or Key.D2 or Key.D3)
        {
            if (e.Key == Key.D1) mode.IsExplorerMode = true;
            else if (e.Key == Key.D2) mode.IsWorldMode = true;
            else mode.IsPedsMode = true;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Vm?.Palette.Toggle();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private async Task CutscenesAsync()
    {
        if (Vm is not { } vm) return;
        var scenes = await vm.CutsceneNamesAsync();
        if (scenes.Count == 0) return;
        if (await CutsceneWindow.AskAsync(this, new ScenesViewModel(vm, scenes)) is not { } result) return;
        if (result.Folder is { } folder)
            await vm.ExportCutsceneAsync(result.Choice.Scene, folder);
        else
            await vm.PlayCutsceneClipAsync(result.Choice);
    }

    private void ShowViewer(PreviewViewModel vm)
    {
        var w = new ViewerWindow { DataContext = vm };
        w.Show(this);
    }

    private void Properties()
    {
        if (Vm is not { } vm) return;
        var row = List.SelectedItem as RowItem ?? (vm.CurrentNode is { } n ? RowItem.ForFolder(n) : null);
        vm.ShowProperties(row);
    }

    private async Task PickFilesAsync()
    {
        if (Vm is not { } vm) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open GTA V files",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("GTA V files") { Patterns = ["*.ytd", "*.ydr", "*.yft", "*.ydd", "*.awc", "*.rpf", "*.meta", "*.xml", "*.ymt", "*.ymap", "*.ytyp"] },
                new FilePickerFileType("All files") { Patterns = ["*"] },
            ],
        });
        await vm.OpenFilesAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    private async Task PickGameFolderAsync()
    {
        if (Vm is not { } vm) return;
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Game folder (contains the .rpf archives)",
                AllowMultiple = false,
            });
            if (folders.Count == 0) return;
            if (folders[0].TryGetLocalPath() is not { } path)
            {
                vm.Status = "Pick a folder on a local or mapped drive.";
                return;
            }
            await vm.OpenGameFolderAsync(path);
        }
        catch (Exception ex)
        {
            CrashLog.Write("open game folder", ex);
            vm.Status = $"Cannot open the folder: {ex.Message} (details in {CrashLog.PathName})";
        }
    }

    private async Task ExportAreaAsync()
    {
        if (Vm is not { } vm) return;
        string suggested = $"{vm.Source.Kind.ToString().ToLowerInvariant()}_area.glb";
        if (vm.GameWorld.ExportCenter is { } c)
            suggested = $"{vm.Source.Kind.ToString().ToLowerInvariant()}_area_{c.X:F0}_{c.Y:F0}.glb";
        if (await SaveAsync("Export world area", suggested, "glTF binary", "*.glb") is { } path)
            await vm.ExportAreaAsync(path);
    }

    private async Task ExportAsync(bool converted = false)
    {
        if (Vm is not { CanExport: true } vm) return;
        var rows = List.SelectedItems?.OfType<RowItem>().ToList() ?? [];
        if (rows.Count == 0 && vm.CurrentNode is { } node && node.Kind != NodeKind.Search)
            rows = [RowItem.ForFolder(node)];
        if (rows.Count == 0) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = converted ? "Export converted to" : "Export to", AllowMultiple = false });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } outDir) return;
        if (converted) await vm.ExportConvertedAsync(rows, outDir);
        else await vm.ExportAsync(rows, outDir);
    }

    private async Task<string?> SaveAsync(string title, string suggested, string kind, string pattern)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggested,
            DefaultExtension = System.IO.Path.GetExtension(suggested),
            FileTypeChoices = [new FilePickerFileType(kind) { Patterns = [pattern] }],
        });
        return file?.TryGetLocalPath();
    }

    private async Task CopyAsync(Func<RowItem, string> pick)
    {
        var rows = List.SelectedItems?.OfType<RowItem>().ToList() ?? [];
        if (rows.Count == 0 || Clipboard is null) return;
        await Clipboard.SetTextAsync(string.Join(Environment.NewLine, rows.Select(pick)));
    }
}
