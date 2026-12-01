using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DynamicIsland;

// Christmas (Temas da época): snow falls inside the island, behind its content, and a small snowman stands in the corner
// when the island is open. Moved by a 20 fps timer only while it is on screen, so it follows the island's size.
public partial class IslandWindow
{
    sealed class Flake
    {
        public required Ellipse Dot;
        public double X, Y, Speed, Sway, Phase;
    }

    readonly List<Flake> _flakes = [];
    readonly Random _snowRandom = new(1225);
    readonly Stopwatch _snowClock = new();
    DispatcherTimer? _snowTimer;
    Canvas? _snowman;
    double _snowLast;
    /// <summary>The snapshots show the Christmas look on any date.</summary>
    bool _snowForced;

    void ApplySnow()
    {
        var on = (Season?.Snow == true && !SnapshotMode || _snowForced) && !_hiddenFullscreen;
        SnowLayer.Visibility = Vis(on);
        if (!on)
        {
            _snowTimer?.Stop();
            _snowClock.Reset();
            return;
        }
        if (_flakes.Count == 0) BuildSnow();
        var light = _settings.Theme == IslandThemes.Light;
        var color = light ? Color.FromRgb(0x8F, 0xAE, 0xD6) : Color.FromRgb(0xF2, 0xF7, 0xFF);
        foreach (var flake in _flakes) flake.Dot.Fill = new SolidColorBrush(color);
        _snowTimer ??= MakeTimer(0.05, SnowTick);
        _snowClock.Start();
        _snowTimer.Start();
    }

    void BuildSnow()
    {
        for (var i = 0; i < 18; i++)
        {
            var size = 1.6 + _snowRandom.NextDouble() * 2.6;
            var flake = new Flake
            {
                Dot = new Ellipse { Width = size, Height = size, Opacity = 0.35 + _snowRandom.NextDouble() * 0.5 },
                X = _snowRandom.NextDouble(), Y = _snowRandom.NextDouble(),
                // bigger flakes are closer: they fall faster
                Speed = 0.05 + size * 0.025, Sway = 2 + _snowRandom.NextDouble() * 4, Phase = _snowRandom.NextDouble() * Math.PI * 2,
            };
            _flakes.Add(flake);
            SnowLayer.Children.Add(flake.Dot);
        }
        _snowman = Snowman();
        SnowLayer.Children.Add(_snowman);
    }

    /// <summary>Two snowballs, coal eyes and buttons, a carrot nose and a little hat (about 30 × 40).</summary>
    static Canvas Snowman()
    {
        var snow = new SolidColorBrush(Color.FromRgb(0xF4, 0xF8, 0xFF));
        var coal = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x26));
        var canvas = new Canvas { Width = 30, Height = 42, Opacity = 0.8 };
        void Add(UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            canvas.Children.Add(e);
        }
        Add(new Ellipse { Width = 24, Height = 22, Fill = snow }, 3, 20);
        Add(new Ellipse { Width = 16, Height = 15, Fill = snow }, 7, 8);
        Add(new Rectangle { Width = 18, Height = 2, Fill = coal }, 6, 8);
        Add(new Rectangle { Width = 10, Height = 7, Fill = coal }, 10, 1.5);
        Add(new Rectangle { Width = 10, Height = 1.6, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)) }, 10, 6);
        Add(new Ellipse { Width = 2, Height = 2, Fill = coal }, 11.5, 13);
        Add(new Ellipse { Width = 2, Height = 2, Fill = coal }, 16.5, 13);
        Add(new Polygon { Points = [new(0, 0), new(6, 1.2), new(0, 2.4)], Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x00)) }, 15, 15.5);
        Add(new Ellipse { Width = 2, Height = 2, Fill = coal }, 14, 26);
        Add(new Ellipse { Width = 2, Height = 2, Fill = coal }, 14, 31);
        // a red scarf
        Add(new Rectangle { Width = 14, Height = 2.6, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)), RadiusX = 1, RadiusY = 1 }, 8, 21);
        return canvas;
    }

    void SnowTick()
    {
        double width = SnowLayer.ActualWidth, height = SnowLayer.ActualHeight;
        if (width < 1 || height < 1 || _userHidden) return;
        var now = _snowClock.Elapsed.TotalSeconds;
        var dt = Math.Min(now - _snowLast, 0.2);
        _snowLast = now;
        // the same fall speed whatever the island's size: 10 to 20 px a second, slow and calm
        foreach (var f in _flakes)
        {
            f.Y += f.Speed * dt * 120 / Math.Max(height, 34);
            if (f.Y > 1.05)
            {
                f.Y = -0.05;
                f.X = _snowRandom.NextDouble();
            }
            Canvas.SetLeft(f.Dot, f.X * width + Math.Sin(now * 1.3 + f.Phase) * f.Sway);
            Canvas.SetTop(f.Dot, f.Y * height);
        }
        if (_snowman != null)
        {
            // only when the island is open: on the small pill it would cover the content
            _snowman.Visibility = Vis(height >= 90);
            Canvas.SetLeft(_snowman, width - 56);
            Canvas.SetTop(_snowman, height - 48);
        }
        var radius = IslandBg.CornerRadius.TopLeft;
        if (SnowLayer.Clip is not RectangleGeometry clip || clip.Rect.Width != width || clip.Rect.Height != height || clip.RadiusX != radius)
            SnowLayer.Clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
    }
}
