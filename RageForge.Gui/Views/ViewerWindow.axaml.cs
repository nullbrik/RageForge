/* RAGEFORGE - Viewer Window */

using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed partial class ViewerWindow : Window
{
    private const double ZoomStep = 1.2;
    private const double MinZoom = 0.1;
    private const double MaxZoom = 32;

    private Point? _lastDrag;
    private double _textureZoom = 1;
    private readonly RageForge.Gui.Controls.ViewportPair _pair;

    public ViewerWindow()
    {
        InitializeComponent();
        _pair = new RageForge.Gui.Controls.ViewportPair(Gpu, GpuD3D12, ViewerLookMenu, () => Vm?.Scene is not null && !GpuD3D12.SupportsScenes);
        ResetViewButton.Click += (_, _) =>
        {
            Gpu.ResetView();
            GpuD3D12.ResetView();
            Vm?.ResetView();
        };
        Gpu.SceneLost += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Vm?.ReloadScene());
        GpuD3D12.SceneLost += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Vm?.ReloadScene());
        Gpu.InitFailed += () => { if (Vm is { } vm) vm.UseSoftware = true; };
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PreviewViewModel.Scene)) _pair.Apply();
            };
            vm.PropertyChanged += async (_, e) =>
            {
                if (e.PropertyName != nameof(PreviewViewModel.IsModel) || !vm.IsModel) return;
                await Task.Delay(2000);
                if (_pair.UsesLegacy && !Gpu.IsReady)
                    vm.UseSoftware = true;
            };
        };
        SavePngButton.Click += async (_, _) => await SaveAsync("png", Vm?.SelectedName, vm => vm.SelectedPng(RageForge.Gta5.Writers.PngWriter.Write));
        SaveDdsButton.Click += async (_, _) => await SaveAsync("dds", Vm?.SelectedName, vm => vm.SelectedDds());
        ExportModelButton.Click += async (_, _) =>
        {
            if (Vm is not { ModelExport: { } export } vm) return;
            if (await ExportModelWindow.AskAsync(this, Path.GetFileNameWithoutExtension(vm.Title), vm.ExportHasParts) is not { } choice) return;
            vm.Status = "Exporting...";
            try
            {
                var result = await export(choice.What, choice.Folder, new Progress<string>(s => vm.Status = s));
                vm.Status = $"{result.Files:N0} files exported to {choice.Folder}" + (result.Failed > 0 ? $", {result.Failed} failed" : string.Empty);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                vm.Status = $"Export failed: {ex.Message}";
            }
        };
        ReplaceTextureButton.Click += async (_, _) =>
        {
            if (Vm is not { SelectedDictTexture: { } texture } vm) return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"Replace {texture.Name} ({texture.Width}x{texture.Height} {texture.Format})",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }],
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            try
            {
                var rgba = await Task.Run(() => RageForge.Gui.Imaging.ImageLoader.LoadRgba(path, (int)texture.Width, (int)texture.Height));
                await vm.ReplaceSelectedAsync(rgba);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or UnauthorizedAccessException)
            {
                vm.Status = $"Replace failed: {ex.Message}";
            }
        };
        SaveWavButton.Click += async (_, _) => await SaveAsync("wav", Vm?.SelectedTrackName, vm => vm.SelectedWav());
        TrackList.DoubleTapped += (_, _) => Vm?.PlayAudioCommand.Execute(null);

        Viewport.PointerPressed += (_, e) =>
        {
            _lastDrag = e.GetPosition(Viewport);
            e.Pointer.Capture(Viewport);
        };
        Viewport.PointerReleased += (_, e) =>
        {
            _lastDrag = null;
            e.Pointer.Capture(null);
        };
        Viewport.PointerMoved += (_, e) =>
        {
            if (_lastDrag is not { } last || Vm is not { } vm) return;
            var p = e.GetPosition(Viewport);
            vm.Rotate((float)(p.X - last.X) * 0.01f, (float)(p.Y - last.Y) * 0.01f);
            _lastDrag = p;
        };
        Viewport.PointerWheelChanged += (_, e) => Vm?.Zoom(e.Delta.Y > 0 ? 1.15f : 1f / 1.15f);
        Viewport.DoubleTapped += (_, _) => Vm?.ResetView();
        Viewport.SizeChanged += (_, e) =>
            Vm?.SetViewport((int)(e.NewSize.Width * RenderScaling), (int)(e.NewSize.Height * RenderScaling));

        TextureScroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            ZoomTexture(e.Delta.Y > 0 ? ZoomStep : 1 / ZoomStep, e.GetPosition(TextureScroll));
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        TextureScroll.DoubleTapped += (_, e) => ZoomTexture(1 / _textureZoom, e.GetPosition(TextureScroll));
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PreviewViewModel.SelectedDictTexture))
                    SetTextureZoom(1);
            };
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
        Closed += (_, _) =>
        {
            _pair.Dispose();
            Vm?.Dispose();
        };
    }

    private PreviewViewModel? Vm => DataContext as PreviewViewModel;

    private void ZoomTexture(double factor, Point anchor)
    {
        var before = TextureScroll.Offset;
        double old = _textureZoom;
        SetTextureZoom(_textureZoom * factor);
        double ratio = _textureZoom / old;
        if (ratio == 1) return;
        TextureScroll.UpdateLayout();
        TextureScroll.Offset = new Vector((before.X + anchor.X) * ratio - anchor.X, (before.Y + anchor.Y) * ratio - anchor.Y);
        if (Vm is { } vm)
            vm.Status = $"Zoom {_textureZoom * 100:0}%";
    }

    private void SetTextureZoom(double zoom)
    {
        _textureZoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        TextureZoom.LayoutTransform = new ScaleTransform(_textureZoom, _textureZoom);
        RenderOptions.SetBitmapInterpolationMode(TextureImage,
            _textureZoom > 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
    }

    private async Task SaveAsync(string extension, string? name, Func<PreviewViewModel, byte[]?> encode)
    {
        if (Vm is not { } vm || name is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Save {name}.{extension}",
            SuggestedFileName = $"{name}.{extension}",
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = [$"*.{extension}"] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            var bytes = await Task.Run(() => encode(vm));
            if (bytes is null)
            {
                vm.Status = "Nothing to save for this texture.";
                return;
            }
            await File.WriteAllBytesAsync(path, bytes);
            vm.Status = $"Saved {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException)
        {
            vm.Status = $"Save failed: {ex.Message}";
        }
    }
}
