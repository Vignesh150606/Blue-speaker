using System.Windows;
using System.Windows.Media;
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

/// <summary>A round speaker grille whose holes open with the sound. The same drawing as in the phone app.</summary>
public sealed class Grille : FrameworkElement
{
    const int RingsOut = 13, WaveLength = 14;
    readonly double[] _wave = new double[WaveLength];
    TimeSpan _last;
    bool _running;

    /// <summary>Loudness now, from 0 to 1.</summary>
    public Func<float>? Level { get; set; }

    public Grille()
    {
        IsVisibleChanged += (_, _) => StartOrStop();
        Unloaded += (_, _) => StartOrStop();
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
        Push(Level?.Invoke() ?? 0);
    }

    public void Push(float level)
    {
        Array.Copy(_wave, 0, _wave, 1, WaveLength - 1);
        // Ears hear loudness roughly this way: quiet sounds should still be visible.
        _wave[0] = Math.Sqrt(Math.Clamp(level, 0, 0.5) * 2);
        InvalidateVisual();
    }

    double WaveAt(double distance)
    {
        double position = distance * (WaveLength - 1);
        int index = Math.Clamp((int)position, 0, WaveLength - 2);
        return _wave[index] + (_wave[index + 1] - _wave[index]) * (position - index);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double radius = Math.Min(ActualWidth, ActualHeight) / 2;
        double spacing = radius / (RingsOut + 0.5), rowHeight = spacing * Math.Sqrt(3) / 2;
        int rows = (int)(radius / rowHeight);
        for (int row = -rows; row <= rows; row++)
        {
            double y = row * rowHeight, shift = row % 2 != 0 ? spacing / 2 : 0;
            for (int column = -RingsOut - 1; column <= RingsOut; column++)
            {
                double x = column * spacing + shift, distance = Math.Sqrt(x * x + y * y) / radius;
                if (distance > 1 - 0.4 / RingsOut) continue;
                double rest = 0.33 - 0.13 * distance;
                double hole = (rest + (0.47 - rest) * WaveAt(distance)) * spacing;
                drawing.DrawEllipse(Shade.Hole, null, new Point(ActualWidth / 2 + x, ActualHeight / 2 + y), hole, hole);
            }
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
