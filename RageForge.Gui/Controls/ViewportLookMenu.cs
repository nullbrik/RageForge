/* RAGEFORGE - Viewport Look Menu */

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace RageForge.Gui.Controls;

public sealed class ViewportLookMenu : Button
{
    public static readonly StyledProperty<IViewportLook?> TargetProperty =
        AvaloniaProperty.Register<ViewportLookMenu, IViewportLook?>(nameof(Target));

    public IViewportLook? Target
    {
        get => GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    private static readonly (ViewportView View, string Label)[] Views =
    [
        (ViewportView.Shaded, "Shaded"),
        (ViewportView.Albedo, "Albedo only"),
        (ViewportView.Normals, "Normals"),
        (ViewportView.UvChecker, "UV checker"),
        (ViewportView.TextureGaps, "Texture gaps (BCPack)"),
        (ViewportView.Wireframe, "Wireframe"),
        (ViewportView.SingleSlot, "Single slot"),
    ];

    private static readonly (ModelLighting Preset, string Label)[] Presets =
    [
        (ModelLighting.Studio, "Studio"),
        (ModelLighting.Noon, "Noon"),
        (ModelLighting.GoldenHour, "Golden hour"),
        (ModelLighting.Night, "Night"),
        (ModelLighting.Storm, "Storm"),
        (ModelLighting.FoggyDawn, "Foggy dawn"),
    ];

    public ViewportLookMenu()
    {
        Content = "View";
        FontSize = 11;
        Padding = new Thickness(8, 2);
        Margin = new Thickness(10, 8);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Opacity = 0.85;
        ToolTip.SetTip(this, "View mode and lighting");
        Click += (_, _) => Open();
    }

    private void Open()
    {
        if (Target is not { } target) return;
        var flyout = new MenuFlyout();
        var view = new MenuItem { Header = "View" };
        foreach (var (mode, label) in Views)
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, IsChecked = target.ViewMode == mode, GroupName = "ViewMode" };
            item.Click += (_, _) => { target.ViewMode = mode; target.RequestNextFrameRendering(); };
            view.Items.Add(item);
        }
        flyout.Items.Add(view);
        var light = new MenuItem { Header = "Lighting" };
        foreach (var (preset, label) in Presets)
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, IsChecked = target.LightingPreset == preset, GroupName = "Lighting" };
            item.Click += (_, _) => { target.LightingPreset = preset; target.RequestNextFrameRendering(); };
            light.Items.Add(item);
        }
        flyout.Items.Add(light);
        if (target.ViewMode == ViewportView.SingleSlot)
        {
            var previous = new MenuItem { Header = $"Previous slot ({SlotText(target)})" };
            previous.Click += (_, _) => { target.Slot--; target.RequestNextFrameRendering(); };
            var next = new MenuItem { Header = "Next slot" };
            next.Click += (_, _) => { target.Slot++; target.RequestNextFrameRendering(); };
            flyout.Items.Add(previous);
            flyout.Items.Add(next);
        }
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Toggle("Game materials", target.GameMaterials, on => target.GameMaterials = on, target));
        flyout.Items.Add(Toggle("Physical sky", target.PhysicalSky, on => target.PhysicalSky = on, target));
        flyout.Items.Add(Toggle("Screen occlusion", target.ScreenOcclusion, on => target.ScreenOcclusion = on, target));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Toggle("Legacy OpenGL viewport", ViewportPreference.LegacyOpenGl, on => ViewportPreference.LegacyOpenGl = on, target));
        flyout.ShowAt(this);
    }

    private static string SlotText(IViewportLook target) =>
        target.SlotCount == 0 ? "none" : $"{((target.Slot % target.SlotCount) + target.SlotCount) % target.SlotCount + 1} / {target.SlotCount}";

    private static MenuItem Toggle(string label, bool value, Action<bool> set, IViewportLook target)
    {
        var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.CheckBox, IsChecked = value };
        item.Click += (_, _) => { set(!value); target.RequestNextFrameRendering(); };
        return item;
    }
}
