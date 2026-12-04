/* RAGEFORGE - Viewport Look */

using System;
using System.IO;

namespace RageForge.Gui.Controls;

public interface IViewportLook
{
    ViewportView ViewMode { get; set; }
    ModelLighting LightingPreset { get; set; }
    int Slot { get; set; }
    int SlotCount { get; }
    bool GameMaterials { get; set; }
    bool PhysicalSky { get; set; }
    bool ScreenOcclusion { get; set; }
    void RequestNextFrameRendering();
}

public sealed partial class ModelViewport : IViewportLook;

public static class ViewportPreference
{
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge", "viewport.txt");

    private static bool? _legacy;
    private static bool? _override;

    public static event Action? Changed;

    public static bool LegacyOpenGl
    {
        get
        {
            if (_override is { } forced) return forced;
            if (_legacy is { } known) return known;
            try
            {
                _legacy = File.Exists(FilePath) && File.ReadAllText(FilePath).Trim() == "opengl";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _legacy = false;
            }
            return _legacy.Value;
        }
        set
        {
            _override = null;
            if (_legacy == value) return;
            _legacy = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, value ? "opengl" : "d3d12");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            Changed?.Invoke();
        }
    }

    public static void Force(bool legacy)
    {
        _override = legacy;
        Changed?.Invoke();
    }

    public static void CopyLook(IViewportLook from, IViewportLook to)
    {
        to.ViewMode = from.ViewMode;
        to.LightingPreset = from.LightingPreset;
        to.Slot = from.Slot;
        to.GameMaterials = from.GameMaterials;
        to.PhysicalSky = from.PhysicalSky;
        to.ScreenOcclusion = from.ScreenOcclusion;
    }
}
