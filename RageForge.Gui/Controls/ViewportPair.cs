/* RAGEFORGE - Viewport Pair */

using System;
using Avalonia.Threading;

namespace RageForge.Gui.Controls;

public sealed class ViewportPair : IDisposable
{
    private readonly ModelViewport _legacy;
    private readonly D3D12Viewport _modern;
    private readonly ViewportLookMenu? _menu;
    private readonly Func<bool>? _needsLegacy;
    private bool _failed;
    private bool? _shown;

    public ViewportPair(ModelViewport legacy, D3D12Viewport modern, ViewportLookMenu? menu, Func<bool>? needsLegacy = null)
    {
        _legacy = legacy;
        _modern = modern;
        _menu = menu;
        _needsLegacy = needsLegacy;
        modern.InitFailed += _ => Dispatcher.UIThread.Post(() =>
        {
            _failed = true;
            Apply();
        });
        ViewportPreference.Changed += Apply;
        Apply();
    }

    public bool UsesLegacy => _shown ?? true;

    public ModelViewport Legacy => _legacy;

    public D3D12Viewport Modern => _modern;

    public IViewportLook Active => UsesLegacy ? _legacy : _modern;

    public event Action? Switched;

    public void Apply()
    {
        bool legacy = _failed || ViewportPreference.LegacyOpenGl || _needsLegacy?.Invoke() == true;
        if (_shown == legacy) return;
        if (_shown is not null) ViewportPreference.CopyLook(legacy ? _modern : _legacy, legacy ? _legacy : _modern);
        _shown = legacy;
        _legacy.IsVisible = legacy;
        _modern.IsVisible = !legacy;
        if (_menu is not null) _menu.Target = Active;
        Active.RequestNextFrameRendering();
        Switched?.Invoke();
    }

    public void Dispose() => ViewportPreference.Changed -= Apply;
}
