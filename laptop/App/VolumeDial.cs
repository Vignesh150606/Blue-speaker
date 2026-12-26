using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BlueSpeaker.App;

/// <summary>
/// The ring of holes around the speaker. Turning it sets the volume, as in the phone app. It follows
/// how far the mouse turns, never where it lands, so that a stray click cannot make the sound jump.
/// </summary>
public sealed class VolumeDial : Slider
{
    const double Start = 135 * Math.PI / 180, Sweep = 270 * Math.PI / 180, Edge = 16;
    static readonly Brush Paper = Frozen(Color.FromRgb(0xF7, 0xF9, 0xFF)), Blue = Frozen(Color.FromRgb(0x23, 0x48, 0xC7)),
        Shadow = Frozen(Color.FromArgb(0x55, 0x0E, 0x1D, 0x63));
    static readonly Pen FocusPen = new(Paper, 2);

    double _angle, _turned;

    public VolumeDial()
    {
        // Without a template a slider still understands keys and screen readers. The looks are drawn below.
        Template = null;
        Maximum = 200;
        SmallChange = 5;
        LargeChange = 10;
        FocusVisualStyle = null;
    }

    static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    Point Centre => new(ActualWidth / 2, ActualHeight / 2);
    double Radius => Math.Max(1, Math.Min(ActualWidth, ActualHeight) / 2 - Edge);

    bool OnRing(Point point)
    {
        Vector from = point - Centre;
        double angle = Math.Atan2(from.Y, from.X) * 180 / Math.PI;
        return from.Length > Radius * 0.84 && from.Length < Radius + Edge && !(angle > 52 && angle < 128); // the gap at the bottom
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hit) =>
        OnRing(hit.HitPoint) ? new PointHitTestResult(this, hit.HitPoint) : null;

    static double AngleOf(Vector way) => Math.Atan2(way.Y, way.X);

    // The preview, because a slider keeps the first click for itself, to take the focus.
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        Take(e.GetPosition(this));
        CaptureMouse();
        e.Handled = true;
    }

    internal void Take(Point point)
    {
        _angle = AngleOf(point - Centre);
        _turned = Value;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = Cursors.Hand;
        if (IsMouseCaptured) TurnTo(e.GetPosition(this));
    }

    internal void TurnTo(Point point)
    {
        double angle = AngleOf(point - Centre), by = angle - _angle;
        if (by > Math.PI) by -= 2 * Math.PI;
        if (by < -Math.PI) by += 2 * Math.PI;
        _angle = angle;
        _turned = Math.Clamp(_turned + by / Sweep * Maximum, 0, Maximum); // stops at both ends
        Value = Math.Abs(_turned - 100) < 5 ? 100 : Math.Round(_turned);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Step(Math.Sign(e.Delta) * SmallChange);
        e.Handled = true;
    }

    /// <summary>Stops at 100 on the way, so that going past it takes another step.</summary>
    public void Step(double by)
    {
        double to = Math.Clamp(Value + by, 0, Maximum);
        Value = (Value - 100) * (to - 100) < 0 ? 100 : to;
    }

    protected override void OnIncreaseSmall() => Step(SmallChange);
    protected override void OnDecreaseSmall() => Step(-SmallChange);
    protected override void OnIncreaseLarge() => Step(LargeChange);
    protected override void OnDecreaseLarge() => Step(-LargeChange);

    protected override void OnValueChanged(double before, double now)
    {
        base.OnValueChanged(before, now);
        InvalidateVisual();
    }

    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }

    Point At(double way, double radius)
    {
        double angle = Start + Sweep * way;
        return Centre + new Vector(Math.Cos(angle), Math.Sin(angle)) * radius;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double radius = Radius;
        int steps = Math.Max(12, (int)Math.Round(radius * Sweep / 13 / 2) * 2); // even, so that one hole sits at 100
        for (int i = 0; i <= steps; i++)
        {
            double at = (double)i / steps, size = 2.6 + 2.8 * Math.Max(0, at * 2 - 1); // larger where the phone makes the sound itself louder
            drawing.DrawEllipse(at * Maximum <= Value ? Paper : Shade.Hole, null, At(at, radius), size, size);
        }
        drawing.DrawLine(new Pen(Value >= 100 ? Paper : Shade.Hole, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            At(0.5, radius - 7), At(0.5, radius + 7));

        Point knob = At(Value / Maximum, radius);
        drawing.DrawEllipse(Shadow, null, knob + new Vector(0, 3), 14, 14);
        drawing.DrawEllipse(Paper, null, knob, 13, 13);
        drawing.DrawEllipse(Blue, null, knob, 4, 4);
        if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice) drawing.DrawEllipse(null, FocusPen, knob, 17, 17);
    }
}
