/* RAGEFORGE - Map Canvas */

using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed class MapCanvas : Control
{
    private static readonly IBrush BackBrush = new SolidColorBrush(Color.FromRgb(16, 20, 26));
    private static readonly IPen[] RoadPens =
    [
        new Pen(new SolidColorBrush(Color.FromArgb(170, 200, 200, 200)), 1),
        new Pen(new SolidColorBrush(Color.FromArgb(200, 235, 220, 150)), 1.3),
        new Pen(new SolidColorBrush(Color.FromArgb(220, 240, 180, 90)), 1.8),
        new Pen(new SolidColorBrush(Color.FromArgb(235, 240, 130, 70)), 2.4),
    ];
    private static readonly IBrush PlaceBrush = new SolidColorBrush(Color.FromArgb(150, 110, 170, 240));
    private static readonly IBrush InteriorBrush = new SolidColorBrush(Color.FromArgb(190, 230, 120, 200));
    private static readonly IPen SelectedPen = new Pen(Brushes.White, 2);
    private static readonly IBrush JunctionBrush = new SolidColorBrush(Color.FromArgb(200, 210, 210, 210));
    private static readonly IBrush SignalBrush = new SolidColorBrush(Color.FromArgb(230, 90, 220, 120));
    private static readonly IPen MeasurePen = new Pen(new SolidColorBrush(Color.FromRgb(255, 210, 60)), 2, new DashStyle([4, 3], 0));
    private static readonly IPen ScalePen = new Pen(Brushes.White, 2);

    private MapViewModel? _model;
    private Vector2 _center;
    private float _scale = 0.05f;
    private Point? _dragFrom;
    private Point _pressedAt;
    private bool _dragged;

    public MapCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public MapViewModel? Model
    {
        get => _model;
        set
        {
            if (_model is not null)
            {
                _model.DataChanged -= InvalidateVisual;
                _model.FocusRequested -= FocusOn;
            }
            _model = value;
            if (_model is not null)
            {
                _model.DataChanged += InvalidateVisual;
                _model.FocusRequested += FocusOn;
            }
            InvalidateVisual();
        }
    }

    private void FocusOn(Vector2 center, float radius)
    {
        _center = center;
        double size = Math.Max(1, Math.Min(Bounds.Width, Bounds.Height));
        _scale = (float)(size / (2 * Math.Max(1f, radius)));
        InvalidateVisual();
    }

    private Point ToScreen(Vector2 w) => new((w.X - _center.X) * _scale + Bounds.Width / 2, -(w.Y - _center.Y) * _scale + Bounds.Height / 2);

    private Vector2 ToWorld(Point p) => new((float)((p.X - Bounds.Width / 2) / _scale + _center.X), (float)(-(p.Y - Bounds.Height / 2) / _scale + _center.Y));

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(BackBrush, bounds);
        if (_model is not { } m) return;
        var min = ToWorld(new Point(0, Bounds.Height));
        var max = ToWorld(new Point(Bounds.Width, 0));

        if (m.ShowTerrain && m.TerrainImage is { } image && m.Terrain is { } t)
        {
            var tl = ToScreen(new Vector2(t.Min.X, t.Max.Y));
            var br = ToScreen(new Vector2(t.Max.X, t.Min.Y));
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = _scale > 0.5f ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality }))
                context.DrawImage(image, new Rect(tl, br));
        }

        if (m.ShowRoads && m.Roads.Count > 0)
        {
            float cull = 2 / _scale;
            int minClass = _scale < 0.02f ? 2 : _scale < 0.06f ? 1 : 0;
            for (int c = minClass; c < RoadPens.Length; c++)
            {
                var geometry = new StreamGeometry();
                bool any = false;
                using (var g = geometry.Open())
                {
                    foreach (var s in m.Roads)
                    {
                        if (s.Class != c) continue;
                        if (MathF.Max(s.From.X, s.To.X) < min.X || MathF.Min(s.From.X, s.To.X) > max.X || MathF.Max(s.From.Y, s.To.Y) < min.Y || MathF.Min(s.From.Y, s.To.Y) > max.Y) continue;
                        if (Vector2.DistanceSquared(s.From, s.To) < cull * cull * 0.25f && c < 3) continue;
                        g.BeginFigure(ToScreen(s.From), false);
                        g.LineTo(ToScreen(s.To));
                        g.EndFigure(false);
                        any = true;
                    }
                }
                if (any) context.DrawGeometry(null, RoadPens[c], geometry);
            }
        }

        if (m.ShowJunctions && _scale > 0.15f)
        {
            foreach (var j in m.Junctions)
                if (Inside(j, min, max)) context.DrawEllipse(JunctionBrush, null, ToScreen(j), 2, 2);
            foreach (var j in m.Signals)
                if (Inside(j, min, max)) context.DrawEllipse(SignalBrush, null, ToScreen(j), 3, 3);
        }

        if ((m.ShowPlacements || m.ShowInteriors) && m.Places.Count > 0)
        {
            bool dense = _scale < 0.15f;
            foreach (var p in m.Places)
            {
                if (p.Interior ? !m.ShowInteriors : !m.ShowPlacements) continue;
                if (!Inside(p.Position, min - new Vector2(p.Radius), max + new Vector2(p.Radius))) continue;
                double r = p.Interior ? Math.Clamp(p.Radius * _scale, 3, 12) : dense ? 1.2 : Math.Clamp(p.Radius * _scale, 2, 4);
                if (p.Interior)
                    context.DrawEllipse(null, new Pen(InteriorBrush, 1.5), ToScreen(p.Position), r, r);
                else
                    context.DrawEllipse(PlaceBrush, null, ToScreen(p.Position), r, r);
            }
        }

        if (m.SelectedPlace is { } sel)
        {
            double r = Math.Max(6, sel.Radius * _scale);
            context.DrawEllipse(null, SelectedPen, ToScreen(sel.Position), r, r);
        }

        if (m.MeasurePoints.Count > 0)
        {
            for (int i = 1; i < m.MeasurePoints.Count; i++)
                context.DrawLine(MeasurePen, ToScreen(m.MeasurePoints[i - 1]), ToScreen(m.MeasurePoints[i]));
            foreach (var p in m.MeasurePoints)
                context.DrawEllipse(Brushes.Gold, null, ToScreen(p), 3, 3);
        }

        DrawScale(context);
    }

    private void DrawScale(DrawingContext context)
    {
        double target = 120 / _scale;
        double pow = Math.Pow(10, Math.Floor(Math.Log10(target)));
        double nice = new[] { 1, 2, 5, 10 }.Select(k => k * pow).Last(v => v <= target);
        double px = nice * _scale;
        var a = new Point(14, Bounds.Height - 18);
        var b = new Point(14 + px, Bounds.Height - 18);
        context.DrawLine(ScalePen, a, b);
        context.DrawLine(ScalePen, a, a + new Point(0, -5));
        context.DrawLine(ScalePen, b, b + new Point(0, -5));
        var text = new FormattedText(nice >= 1000 ? $"{nice / 1000:0.#} km" : $"{nice:0} m", System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.White);
        context.DrawText(text, new Point(14, Bounds.Height - 36));
    }

    private static bool Inside(Vector2 p, Vector2 min, Vector2 max) => p.X >= min.X && p.X <= max.X && p.Y >= min.Y && p.Y <= max.Y;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var at = e.GetPosition(this);
        var before = ToWorld(at);
        _scale = Math.Clamp(_scale * MathF.Pow(1.25f, (float)e.Delta.Y), 0.0005f, 40f);
        var after = ToWorld(at);
        _center += before - after;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed && _model is { Measuring: true } m)
        {
            m.ClearMeasure();
            e.Handled = true;
            return;
        }
        _dragFrom = point.Position;
        _pressedAt = point.Position;
        _dragged = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_dragFrom is { } from)
        {
            var d = p - from;
            if (Math.Abs(p.X - _pressedAt.X) + Math.Abs(p.Y - _pressedAt.Y) > 3) _dragged = true;
            _center -= new Vector2((float)(d.X / _scale), (float)(-d.Y / _scale));
            _dragFrom = p;
            InvalidateVisual();
        }
        _model?.Hover(ToWorld(p), 1 / _scale);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        _dragFrom = null;
        if (_dragged || _model is not { } m || e.InitialPressMouseButton != MouseButton.Left) return;
        var world = ToWorld(e.GetPosition(this));
        if (m.Measuring)
            m.AddMeasurePoint(world);
        else
            m.SelectedPlace = m.PlaceAt(world, 1 / _scale);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        InvalidateVisual();
    }
}
