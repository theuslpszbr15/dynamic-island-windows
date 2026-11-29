using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DynamicIsland;

/// <summary>
/// A mini island on one side of the screen with a single vertical bar: Spotify's volume on the left edge, the
/// monitor's brightness on the right. Nothing shows on the edge: it slides in with the shortcut (Hotkeys "bars", the same
/// key puts it away) and for a moment when the value changes elsewhere; the pointer never opens it. Drag, click or scroll to set it; right-click on the volume mutes Spotify.
/// Same ground colour and ink as the main island.
/// </summary>
internal sealed class EdgeBarWindow : Window
{
    public enum Side { Left, Right }

    const double PillWidth = 46, PillHeight = 188, Nub = 10, TrackHeight = 104, Slack = 10;
    static readonly Duration Slide = TimeSpan.FromMilliseconds(220);

    readonly Side _side;
    readonly bool _isVolume;
    readonly Border _pill = new();
    readonly Border _fill = new();
    readonly ScaleTransform _scale = new(1, 0);
    readonly TranslateTransform _shift = new();
    readonly TextBlock _icon = new(), _text = new();
    readonly Grid _track = new();
    readonly DispatcherTimer _hideTimer;
    IntPtr _hwnd;
    double _level;
    bool _muted, _available, _dragging, _revealed, _pinned, _hidden, _loaded;

    /// <summary>The person set a value (0..1) by dragging, clicking or scrolling.</summary>
    public event Action<double>? UserSet;
    /// <summary>Right-click (volume only).</summary>
    public event Action? UserToggle;
    /// <summary>The bar is about to be shown by the pointer: refresh the value.</summary>
    public event Action? Revealed;

    public EdgeBarWindow(Side side)
    {
        _side = side;
        _isVolume = side == Side.Left;
        Title = _isVolume ? "Volume do Spotify" : "Brilho da tela";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = PillWidth + Slack;
        Height = PillHeight;

        var left = side == Side.Left;
        _pill.Width = PillWidth;
        _pill.Height = PillHeight;
        _pill.CornerRadius = left ? new CornerRadius(0, 23, 23, 0) : new CornerRadius(23, 0, 0, 23);
        _pill.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _pill.RenderTransform = _shift;
        _pill.Cursor = Cursors.Hand;
        _pill.Opacity = 0.9;
        _shift.X = Offscreen;

        _icon.FontFamily = (FontFamily)Application.Current.FindResource("Icons");
        _icon.FontSize = 16;
        _icon.HorizontalAlignment = HorizontalAlignment.Center;
        _icon.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        _text.FontSize = 10;
        _text.FontWeight = FontWeights.SemiBold;
        _text.TextAlignment = TextAlignment.Center;
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        // transparent hit area wider than the 6px bar, so it is easy to grab
        _track.Width = 30;
        _track.Height = TrackHeight;
        _track.Background = Brushes.Transparent;
        var rail = new Border { Width = 6, CornerRadius = new CornerRadius(3), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center };
        rail.SetResourceReference(Border.BackgroundProperty, "Track");
        _fill.CornerRadius = new CornerRadius(3);
        _fill.RenderTransformOrigin = new Point(0.5, 1);
        _fill.RenderTransform = _scale;
        _fill.SetResourceReference(Border.BackgroundProperty, "Ink");
        rail.Child = _fill;
        _track.Children.Add(rail);

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _icon.Margin = new Thickness(0, 0, 0, 8);
        _text.Margin = new Thickness(0, 7, 0, 0);
        stack.Children.Add(_icon);
        stack.Children.Add(_track);
        stack.Children.Add(_text);
        _pill.Child = stack;
        Content = new Grid { Background = Brushes.Transparent, Children = { _pill } };

        _hideTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(1.4) };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); if (!_dragging && !_pinned && !_pill.IsMouseOver) Conceal(); };

        _track.MouseLeftButtonDown += (_, e) => { e.Handled = true; _dragging = true; _track.CaptureMouse(); SetFrom(e); };
        _track.MouseMove += (_, e) => { if (_dragging) SetFrom(e); };
        _track.MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            e.Handled = true;
            _dragging = false;
            _track.ReleaseMouseCapture();
            SetFrom(e);
            Rest(1.2);
        };
        _pill.MouseRightButtonUp += (_, e) => { e.Handled = true; if (_isVolume) UserToggle?.Invoke(); };
        _pill.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            Apply(Math.Clamp(_level + (e.Delta > 0 ? 0.05 : -0.05), 0, 1), false);
            UserSet?.Invoke(_level);
            Rest(1.2);
        };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        };
        Loaded += (_, _) => { _loaded = true; Refresh(); };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => Place(_area), DispatcherPriority.Background);
        Apply(0, false);
        Opacity = 0;
    }

    double Offscreen => (_side == Side.Left ? -1 : 1) * (PillWidth - Nub);

    System.Drawing.Rectangle _area;

    /// <summary>Puts the bar on the vertical middle of the screen's left or right edge (<paramref name="bounds"/> in physical pixels).</summary>
    public void Place(System.Drawing.Rectangle bounds)
    {
        _area = bounds;
        if (_hwnd == IntPtr.Zero) return;
        var scale = Native.MonitorScale(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        int w = (int)Math.Round((PillWidth + Slack) * scale), h = (int)Math.Round(PillHeight * scale);
        var x = _side == Side.Left ? bounds.X : bounds.Right - w;
        var y = bounds.Y + (bounds.Height - h) / 2;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE);
    }

    /// <summary>Island ground colour (the theme's) for the pill.</summary>
    public void SetGround(Color ground)
    {
        var brush = new SolidColorBrush(ground);
        brush.Freeze();
        _pill.Background = brush;
    }

    /// <summary>The bar has nothing to control (Spotify closed, screen that can't be dimmed) or the island is hidden.</summary>
    public bool Hidden
    {
        get => _hidden;
        set { _hidden = value; Refresh(); }
    }

    /// <summary>Whether there is something to control right now.</summary>
    public bool Available
    {
        get => _available;
        set { _available = value; Refresh(); }
    }

    /// <summary>A reading from outside (the poll, a key press elsewhere). Slides the bar out briefly when it moved.</summary>
    public void SetLevel(double fraction, bool muted = false)
    {
        if (_dragging) return;
        var moved = Math.Abs(fraction - _level) > 0.004 || muted != _muted;
        Apply(fraction, muted);
        if (moved && _available && _loaded && !_hidden && !_pill.IsMouseOver) Reveal(1.6);
    }

    void Apply(double fraction, bool muted)
    {
        _level = Math.Clamp(fraction, 0, 1);
        _muted = muted;
        var shown = muted ? 0 : _level;
        _scale.ScaleY = shown;
        var pct = (int)Math.Round(shown * 100);
        _text.Text = pct.ToString(CultureInfo.CurrentCulture);
        _icon.Text = _isVolume
            ? (muted || pct == 0 ? "" : pct < 34 ? "" : pct < 67 ? "" : "")
            : ""; // brightness
    }

    void SetFrom(MouseEventArgs e)
    {
        var fraction = 1 - e.GetPosition(_track).Y / Math.Max(1, _track.ActualHeight);
        Apply(Math.Clamp(fraction, 0, 1), false);
        UserSet?.Invoke(_level);
    }

    void Refresh()
    {
        if (!(_available && !_hidden) && _revealed) { _pinned = false; _revealed = false; Glide(false); }
        // out of sight (and click-through) unless it is out of the edge: no tab stays on the border
        var show = _available && !_hidden && _revealed;
        IsHitTestVisible = show;
        BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(200)));
    }

    /// <summary>The shortcut: slides the bar out and keeps it there, or puts it away.</summary>
    public void Toggle()
    {
        if (_revealed) { _pinned = false; Conceal(); return; }
        _pinned = true;
        Reveal(0);
    }

    void Glide(bool open)
    {
        _shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(open ? 0 : Offscreen, Slide) { EasingFunction = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn } });
        _pill.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 1 : 0.9, Slide));
    }

    /// <summary>Slides the pill out of the edge; <paramref name="seconds"/> &gt; 0 hides it again after that long.</summary>
    void Reveal(double seconds)
    {
        if (!_available || _hidden) return;
        _hideTimer.Stop();
        if (!_revealed)
        {
            _revealed = true;
            Refresh();
            Glide(true);
            if (seconds == 0) Revealed?.Invoke();
        }
        if (seconds > 0 && !_pinned) Rest(seconds);
    }

    void Rest(double seconds)
    {
        _hideTimer.Stop();
        _hideTimer.Interval = TimeSpan.FromSeconds(seconds);
        _hideTimer.Start();
    }

    void Conceal()
    {
        _revealed = false;
        Glide(false);
        Refresh();
    }

    /// <summary>Raises it above full-screen-less windows again (the island does the same every couple of seconds).</summary>
    public void KeepOnTop()
    {
        if (_hwnd != IntPtr.Zero && IsVisible && !_hidden)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }
}
