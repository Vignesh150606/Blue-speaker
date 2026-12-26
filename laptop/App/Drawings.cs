using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using QRCoder;

namespace BlueSpeaker.App;

static class Shade
{
    public static readonly Brush Hole = Frozen(0x0E, 0x1D, 0x63);

    static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// A round speaker grille whose holes open with the sound. The same drawing as in the phone app.
/// While two phones play it comes apart in the middle, and each half follows its own side.
/// </summary>
public sealed class Grille : FrameworkElement
{
    const int RingsOut = 13, WaveLength = 14;
    readonly double[] _left = new double[WaveLength], _right = new double[WaveLength];
    TimeSpan _last;
    bool _running, _split, _asleep;

    static readonly DependencyProperty GapProperty = DependencyProperty.Register("Gap", typeof(double), typeof(Grille),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly DependencyProperty OpenProperty = DependencyProperty.Register("Open", typeof(double), typeof(Grille),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Loudness of the left and right side now, from 0 to 1.</summary>
    public Func<(float Left, float Right)>? Level { get; set; }

    /// <summary>Whether two phones play one side each.</summary>
    public bool Split
    {
        get => _split;
        set { if (_split != value) Ease(GapProperty, (_split = value) ? 24 : 0); }
    }

    /// <summary>Nothing is playing, so the holes close almost completely.</summary>
    public bool Asleep
    {
        get => _asleep;
        set { if (_asleep != value) Ease(OpenProperty, (_asleep = value) ? 0.7 : 1); }
    }

    public Grille()
    {
        IsVisibleChanged += (_, _) => StartOrStop();
        Unloaded += (_, _) => StartOrStop();
    }

    void Ease(DependencyProperty property, double to)
    {
        TimeSpan time = SystemParameters.ClientAreaAnimation ? TimeSpan.FromMilliseconds(420) : TimeSpan.Zero;
        BeginAnimation(property, new DoubleAnimation(to, time) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
    }

    void StartOrStop()
    {
        bool run = IsVisible && SystemParameters.ClientAreaAnimation;
        if (run == _running) return;
        _running = run;
        if (run) CompositionTarget.Rendering += OnFrame;
        else CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
        if ((now - _last).TotalMilliseconds < 33) return;
        _last = now;
        (float left, float right) = Level?.Invoke() ?? (0, 0);
        Push(left, right);
    }

    public void Push(float left, float right)
    {
        // One phone plays both sides, so the whole grille moves as one.
        if (!_split) left = right = MathF.Sqrt((left * left + right * right) / 2);
        Push(_left, left);
        Push(_right, right);
        InvalidateVisual();
    }

    static void Push(double[] wave, float level)
    {
        Array.Copy(wave, 0, wave, 1, WaveLength - 1);
        // Ears hear loudness roughly this way: quiet sounds should still be visible.
        wave[0] = Math.Sqrt(Math.Clamp(level, 0, 0.5) * 2);
    }

    static readonly Brush Dish = MakeDish();

    /// <summary>A shallow hollow: darker in the middle, lighter where its rim catches the light.</summary>
    static RadialGradientBrush MakeDish()
    {
        Color deep = Color.FromRgb(0x1F, 0x42, 0xBE);
        var brush = new RadialGradientBrush([new(deep, 0), new(deep, 0.55), new(Color.FromRgb(0x32, 0x59, 0xDE), 1)]);
        brush.Freeze();
        return brush;
    }

    void DrawDish(DrawingContext drawing, double radius, double gap)
    {
        Point middle = new(ActualWidth / 2, ActualHeight / 2);
        foreach (int side in (int[])[-1, 1])
        {
            Point at = new(middle.X + side * gap / 2, middle.Y);
            drawing.PushClip(new RectangleGeometry(new Rect(side < 0 ? at.X - radius : at.X, at.Y - radius, radius, radius * 2)));
            drawing.DrawEllipse(Dish, null, at, radius, radius);
            drawing.Pop();
        }
    }

    static double WaveAt(double[] wave, double distance)
    {
        double position = distance * (WaveLength - 1);
        int index = Math.Clamp((int)position, 0, WaveLength - 2);
        return wave[index] + (wave[index + 1] - wave[index]) * (position - index);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double gap = (double)GetValue(GapProperty), open = (double)GetValue(OpenProperty);
        // Leaves room for the volume ring, and moves a little with the loudest beats, as a real speaker does.
        double push = 1 + 0.02 * Math.Max(_left[0], _right[0]);
        double radius = Math.Max(1, (Math.Min(ActualWidth, ActualHeight) / 2 - 16) * 0.82 * push);
        DrawDish(drawing, radius * 1.07, gap);
        double spacing = radius / (RingsOut + 0.5), rowHeight = spacing * Math.Sqrt(3) / 2;
        int rows = (int)(radius / rowHeight);
        for (int row = -rows; row <= rows; row++)
        {
            double y = row * rowHeight, shift = row % 2 != 0 ? spacing / 2 : 0;
            for (int column = -RingsOut - 1; column <= RingsOut; column++)
            {
                double x = column * spacing + shift, distance = Math.Sqrt(x * x + y * y) / radius;
                if (distance > 1 - 0.4 / RingsOut) continue;
                bool left = x < 0;
                double rest = (0.33 - 0.13 * distance) * open;
                double hole = (rest + (0.47 - rest) * WaveAt(left ? _left : _right, distance)) * spacing;
                double at = ActualWidth / 2 + x + (left ? -gap : gap) / 2;
                drawing.DrawEllipse(Shade.Hole, null, new Point(at, ActualHeight / 2 + y), hole, hole);
            }
        }
    }
}

/// <summary>The line of the volume slider. Past 100 % it turns into speaker holes: the phone then makes the sound itself louder.</summary>
public sealed class VolumeLine : FrameworkElement
{
    const int Holes = 9;
    const double Thumb = 20;
    static readonly Brush On = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFF));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(VolumeLine),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>From 0 to 200.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        double from = Thumb / 2, width = Math.Max(0, ActualWidth - Thumb), full = from + width / 2, y = ActualHeight / 2;
        double now = from + width * Value / 200;
        drawing.DrawRoundedRectangle(Shade.Hole, null, new Rect(from, y - 3, width / 2, 6), 3, 3);
        drawing.DrawRoundedRectangle(On, null, new Rect(from, y - 3, Math.Min(now, full) - from, 6), 3, 3);
        for (int i = 1; i <= Holes; i++)
        {
            double x = full + width / 2 * i / Holes, size = 2.5 + 2.5 * i / Holes;
            drawing.DrawEllipse(x <= now ? On : Shade.Hole, null, new Point(x, y), size, size);
        }
    }
}

/// <summary>A QR code made of round holes, so that it looks like part of a speaker grille.</summary>
public sealed class HoleCode : FrameworkElement
{
    const int QuietZone = 4, Finder = 7;
    List<System.Collections.BitArray>? _modules;

    public string Text
    {
        set
        {
            using var generator = new QRCodeGenerator();
            _modules = generator.CreateQrCode(value, QRCodeGenerator.ECCLevel.M).ModuleMatrix;
            InvalidateVisual();
        }
    }

    /// <summary>The largest square that fits.</summary>
    protected override Size MeasureOverride(Size available)
    {
        double side = Math.Min(available.Width, available.Height);
        return double.IsInfinity(side) ? new Size(300, 300) : new Size(side, side);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_modules is null) return;
        int count = _modules.Count - 2 * QuietZone;
        double size = Math.Min(ActualWidth, ActualHeight) / count;

        for (int row = 0; row < count; row++)
            for (int column = 0; column < count; column++)
            {
                bool inFinder = (row < Finder && (column < Finder || column >= count - Finder)) ||
                    (row >= count - Finder && column < Finder);
                if (inFinder || !_modules[row + QuietZone][column + QuietZone]) continue;
                drawing.DrawEllipse(Shade.Hole, null, new Point((column + 0.5) * size, (row + 0.5) * size), size * 0.5, size * 0.5);
            }

        // Scanners find a code by these three squares. Rounding their corners made it unreadable.
        var pen = new Pen(Shade.Hole, size);
        foreach ((int row, int column) in new[] { (0, 0), (0, count - Finder), (count - Finder, 0) })
        {
            drawing.DrawRectangle(null, pen, new Rect((column + 0.5) * size, (row + 0.5) * size, 6 * size, 6 * size));
            drawing.DrawRectangle(Shade.Hole, null, new Rect((column + 2) * size, (row + 2) * size, 3 * size, 3 * size));
        }
    }
}
