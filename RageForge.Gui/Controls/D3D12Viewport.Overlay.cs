/* RAGEFORGE - D3D12 Viewport Overlay */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using RageForge.Render.D3D12;

namespace RageForge.Gui.Controls;

public sealed partial class D3D12Viewport
{
    private readonly List<Control> _overlayFound = [];
    private readonly OverlaySlot[] _overlaySlots = CreateOverlaySlots();

    private sealed class OverlaySlot
    {
        public int Signature;
        public bool Shown;
        public RenderTargetBitmap? Bitmap;
        public byte[] Pixels = [];
    }

    private static OverlaySlot[] CreateOverlaySlots()
    {
        var slots = new OverlaySlot[D3D12Renderer.OverlayCount];
        for (int i = 0; i < slots.Length; i++) slots[i] = new OverlaySlot();
        return slots;
    }

    private void UpdateOverlays(double scale)
    {
        var renderer = _failed ? null : _renderer;
        bool active = renderer is not null && IsEffectivelyVisible;
        bool changed = false;
        for (int i = 0; i < _overlaySlots.Length; i++)
        {
            var slot = _overlaySlots[i];
            var control = i < _overlayFound.Count ? _overlayFound[i] : null;
            if (!active || control is null || control.TranslatePoint(default, this) is not { } origin)
            {
                if (slot.Shown)
                {
                    renderer?.HideOverlay(i);
                    slot.Shown = false;
                    changed = true;
                }
                continue;
            }
            int x = (int)Math.Round(origin.X * scale), y = (int)Math.Round(origin.Y * scale);
            int width = (int)Math.Ceiling(control.Bounds.Width * scale), height = (int)Math.Ceiling(control.Bounds.Height * scale);
            var hash = new HashCode();
            hash.Add(x);
            hash.Add(y);
            hash.Add(width);
            hash.Add(height);
            hash.Add(scale);
            Fingerprint(control, ref hash);
            int signature = hash.ToHashCode();
            if (slot.Shown && slot.Signature == signature) continue;
            slot.Signature = signature;
            slot.Shown = true;
            RenderOverlay(renderer!, i, slot, control, width, height, x, y, scale);
            changed = true;
        }
        if (changed) RequestFrame();
    }

    private static unsafe void RenderOverlay(D3D12Renderer renderer, int index, OverlaySlot slot, Control control, int width, int height, int x, int y, double scale)
    {
        var size = new PixelSize(Math.Max(1, width), Math.Max(1, height));
        var dpi = new Vector(96 * scale, 96 * scale);
        if (slot.Bitmap is null || slot.Bitmap.PixelSize != size || slot.Bitmap.Dpi != dpi)
        {
            slot.Bitmap?.Dispose();
            slot.Bitmap = new RenderTargetBitmap(size, dpi);
        }
        var bitmap = slot.Bitmap;
        using (bitmap.CreateDrawingContext(true)) { }
        bitmap.Render(control);
        int stride = size.Width * 4;
        int bytes = stride * size.Height;
        if (slot.Pixels.Length < bytes) slot.Pixels = new byte[bytes];
        var pixels = slot.Pixels.AsSpan(0, bytes);
        fixed (byte* data = pixels)
            bitmap.CopyPixels(new PixelRect(size), (nint)data, bytes, stride);
        ToPremultipliedBgra(pixels, bitmap.Format == PixelFormat.Rgba8888, bitmap.AlphaFormat == AlphaFormat.Unpremul);
        renderer.SetOverlay(index, pixels, size.Width, size.Height, x, y);
    }

    private static void ToPremultipliedBgra(Span<byte> pixels, bool swap, bool premultiply)
    {
        if (!swap && !premultiply) return;
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (swap) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            if (!premultiply) continue;
            int a = pixels[i + 3];
            pixels[i] = (byte)((pixels[i] * a + 127) / 255);
            pixels[i + 1] = (byte)((pixels[i + 1] * a + 127) / 255);
            pixels[i + 2] = (byte)((pixels[i + 2] * a + 127) / 255);
        }
    }

    private static void Fingerprint(Visual visual, ref HashCode hash)
    {
        hash.Add(visual.IsVisible);
        hash.Add(visual.Bounds);
        hash.Add(visual.Opacity);
        switch (visual)
        {
            case TextBlock text:
                hash.Add(text.Text);
                hash.Add(text.Foreground);
                break;
            case Border border:
                hash.Add(border.Background);
                break;
            case Panel panel:
                hash.Add(panel.Background);
                break;
        }
        if (visual.GetVisualChildren() is not IReadOnlyList<Visual> children) return;
        for (int i = 0; i < children.Count; i++) Fingerprint(children[i], ref hash);
    }

    private void ResetOverlays()
    {
        foreach (var slot in _overlaySlots)
        {
            slot.Shown = false;
            slot.Bitmap?.Dispose();
            slot.Bitmap = null;
        }
    }
}
