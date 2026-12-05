/* RAGEFORGE - D3D12 Viewport Native Window */

using System.Runtime.InteropServices;
using Avalonia;

namespace RageForge.Gui.Controls;

public sealed partial class D3D12Viewport
{
    private const string WindowClass = "RageForgeD3D12Viewport";
    private const int WsChild = 0x40000000, WsVisible = 0x10000000, WsClipSiblings = 0x04000000, WsClipChildren = 0x02000000;
    private const uint CsDoubleClicks = 0x0008, CsOwnDc = 0x0020;
    private const uint WmSize = 0x0005, WmKillFocus = 0x0008, WmPaint = 0x000F, WmEraseBackground = 0x0014, WmMouseActivate = 0x0021;
    private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmMouseMove = 0x0200, WmLeftDown = 0x0201, WmLeftUp = 0x0202, WmLeftDouble = 0x0203;
    private const uint WmRightDown = 0x0204, WmRightUp = 0x0205, WmMiddleDown = 0x0207, WmMiddleUp = 0x0208, WmWheel = 0x020A;
    private const int RegionAnd = 1;
    private const int RegionOr = 2;
    private const int RegionDiff = 4;
    private static readonly Dictionary<nint, D3D12Viewport> Windows = [];
    private static bool _registered;

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct WindowClassEx
    {
        public uint Size;
        public uint Style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public char* MenuName;
        public char* ClassName;
        public nint SmallIcon;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW")]
    private static unsafe partial ushort RegisterClassEx(WindowClassEx* windowClass);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll", EntryPoint = "DestroyWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static partial nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SetCapture")]
    private static partial nint SetCapture(nint window);

    [LibraryImport("user32.dll", EntryPoint = "ReleaseCapture")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReleaseCapture();

    [LibraryImport("user32.dll", EntryPoint = "SetFocus")]
    private static partial nint SetFocus(nint window);

    [LibraryImport("user32.dll", EntryPoint = "ValidateRect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ValidateRect(nint window, nint rect);

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static partial nint LoadCursor(nint instance, nint name);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial nint GetModuleHandle(nint name);

    [LibraryImport("gdi32.dll", EntryPoint = "CreateRectRgn")]
    private static partial nint CreateRectRegion(int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll", EntryPoint = "CreateEllipticRgn")]
    private static partial nint CreateEllipticRegion(int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll", EntryPoint = "CombineRgn")]
    private static partial int CombineRegion(nint destination, nint first, nint second, int mode);

    [LibraryImport("gdi32.dll", EntryPoint = "DeleteObject")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);

    [LibraryImport("user32.dll", EntryPoint = "GetParent")]
    private static partial nint GetParent(nint window);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowRgn")]
    private static partial int SetWindowRegion(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    private static unsafe void Register()
    {
        if (_registered) return;
        fixed (char* name = WindowClass)
        {
            var wc = new WindowClassEx
            {
                Size = (uint)sizeof(WindowClassEx),
                Style = CsDoubleClicks | CsOwnDc,
                Procedure = &Procedure,
                Instance = GetModuleHandle(0),
                Cursor = LoadCursor(0, 32512),
                ClassName = name,
            };
            RegisterClassEx(&wc);
        }
        _registered = true;
    }

    private static nint CreateChild(nint parent)
    {
        Register();
        return CreateWindowEx(0, WindowClass, "RageForge D3D12", WsChild | WsVisible | WsClipSiblings | WsClipChildren, 0, 0, 1, 1, parent, 0, GetModuleHandle(0), 0);
    }

    private static short Low(nint value) => (short)((long)value & 0xFFFF);

    private static short High(nint value) => (short)(((long)value >> 16) & 0xFFFF);

    [UnmanagedCallersOnly]
    private static nint Procedure(nint window, uint message, nint wParam, nint lParam)
    {
        try
        {
            if (Windows.TryGetValue(window, out var viewport) && viewport.Handle(window, message, wParam, lParam) is { } handled)
                return handled;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or COMException or SharpGen.Runtime.SharpGenException)
        {
            if (Windows.TryGetValue(window, out var failed)) failed.Fail(e);
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    private nint? Handle(nint window, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WmEraseBackground:
                return 1;
            case WmPaint:
                ValidateRect(window, 0);
                RequestFrame();
                return 0;
            case WmSize:
                _pixelWidth = Math.Max(1, (int)Low(lParam) & 0xFFFF);
                _pixelHeight = Math.Max(1, (int)High(lParam) & 0xFFFF);
                _renderer?.Resize(_pixelWidth, _pixelHeight);
                _carved = [new Carve(-1, -1, -1, -1, 0, 0, 0, 0)];
                UpdateRegion();
                RequestFrame();
                return 0;
            case WmMouseActivate:
                SetFocus(window);
                return 1;
            case WmLeftDown or WmRightDown or WmMiddleDown or WmLeftDouble:
                SetCapture(window);
                SetFocus(window);
                PointerDown(Point(lParam), message is WmRightDown or WmMiddleDown, message == WmLeftDouble);
                return 0;
            case WmLeftUp or WmRightUp or WmMiddleUp:
                ReleaseCapture();
                _last = null;
                return 0;
            case WmMouseMove:
                PointerMove(Point(lParam));
                return 0;
            case WmWheel:
                Wheel(High(wParam));
                return 0;
            case WmKeyDown:
                KeyPressed((int)wParam);
                return 0;
            case WmKeyUp:
                _keys.Remove((int)wParam);
                return 0;
            case WmKillFocus:
                _keys.Clear();
                return null;
        }
        return null;
    }

    private Avalonia.Point Point(nint lParam)
    {
        double scale = Scaling;
        return new Avalonia.Point(Low(lParam) / scale, High(lParam) / scale);
    }

    private readonly record struct Carve(int Left, int Top, int Right, int Bottom, int TopLeft, int TopRight, int BottomRight, int BottomLeft);

    private Carve[] _carved = [];

    private void UpdateRegion()
    {
        if (_window == 0) return;
        double scale = Scaling;
        var rects = new List<Carve>();
        _overlayFound.Clear();
        Avalonia.Controls.Control level = this;
        for (int depth = 0; depth < 4 && level.Parent is Avalonia.Controls.Panel panel; depth++, level = panel)
        {
            bool after = false;
            foreach (var child in panel.Children)
            {
                if (ReferenceEquals(child, level))
                {
                    after = true;
                    continue;
                }
                if (!after || !child.IsVisible || child.Bounds.Width <= 0 || child.Bounds.Height <= 0) continue;
                if (child.TranslatePoint(new Avalonia.Point(0, 0), this) is not { } origin) continue;
                var r = new Avalonia.Rect(origin, child.Bounds.Size).Intersect(new Avalonia.Rect(Bounds.Size));
                if (r.Width <= 0 || r.Height <= 0) continue;
                if (!child.IsHitTestVisible)
                {
                    _overlayFound.Add(child);
                    continue;
                }
                AddCarve(rects, child, scale);
            }
        }
        UpdateOverlays(scale);
        var carved = rects.ToArray();
        if (carved.AsSpan().SequenceEqual(_carved)) return;
        _carved = carved;
        nint host = GetParent(_window);
        bool clipHost = host != 0 && host != (Avalonia.Controls.TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle ?? 0);
        SetWindowRegion(_window, Region(carved), true);
        if (clipHost) SetWindowRegion(host, Region(carved), true);
    }

    private void AddCarve(List<Carve> rects, Avalonia.Controls.Control control, double scale)
    {
        if (!control.IsVisible || control.Bounds.Width <= 0 || control.Bounds.Height <= 0) return;
        if (control is Avalonia.Controls.Panel { Background: null } container)
        {
            foreach (var child in container.Children) AddCarve(rects, child, scale);
            return;
        }
        if (control.TranslatePoint(new Avalonia.Point(0, 0), this) is not { } origin) return;
        var r = new Avalonia.Rect(origin, control.Bounds.Size).Intersect(new Avalonia.Rect(Bounds.Size));
        if (r.Width <= 0 || r.Height <= 0) return;
        var corners = control switch
        {
            Avalonia.Controls.Primitives.TemplatedControl t => t.CornerRadius,
            Avalonia.Controls.Border b => b.CornerRadius,
            _ => default,
        };
        int Px(double v) => (int)Math.Round(v * scale);
        rects.Add(new Carve((int)Math.Floor(r.X * scale), (int)Math.Floor(r.Y * scale), (int)Math.Ceiling(r.Right * scale), (int)Math.Ceiling(r.Bottom * scale),
            Px(corners.TopLeft), Px(corners.TopRight), Px(corners.BottomRight), Px(corners.BottomLeft)));
    }

    private nint Region(Carve[] carved)
    {
        if (carved.Length == 0) return 0;
        nint region = CreateRectRegion(0, 0, _pixelWidth + 1, _pixelHeight + 1);
        foreach (var c in carved)
        {
            nint hole = CreateRectRegion(c.Left, c.Top, c.Right, c.Bottom);
            RoundCorner(hole, c.Left, c.Top, c.TopLeft, 1, 1);
            RoundCorner(hole, c.Right, c.Top, c.TopRight, -1, 1);
            RoundCorner(hole, c.Right, c.Bottom, c.BottomRight, -1, -1);
            RoundCorner(hole, c.Left, c.Bottom, c.BottomLeft, 1, -1);
            CombineRegion(region, region, hole, RegionDiff);
            DeleteObject(hole);
        }
        return region;
    }

    private static void RoundCorner(nint hole, int x, int y, int radius, int dx, int dy)
    {
        if (radius <= 0) return;
        int x0 = Math.Min(x, x + dx * radius), y0 = Math.Min(y, y + dy * radius);
        nint square = CreateRectRegion(x0, y0, x0 + radius, y0 + radius);
        int ex = dx > 0 ? x : x - 2 * radius, ey = dy > 0 ? y : y - 2 * radius;
        nint ellipse = CreateEllipticRegion(ex, ey, ex + 2 * radius + 1, ey + 2 * radius + 1);
        CombineRegion(ellipse, ellipse, square, RegionAnd);
        CombineRegion(hole, hole, square, RegionDiff);
        CombineRegion(hole, hole, ellipse, RegionOr);
        DeleteObject(square);
        DeleteObject(ellipse);
    }
}
