using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DynamicIsland.Services;
using WinForms = System.Windows.Forms;

namespace DynamicIsland;

public partial class IslandWindow : Window
{
    internal enum Transient { None, Volume, Battery, NowPlaying, AgentAlert, Notification, Privacy, Approval, Info, Translation, Action }
    enum CompactKind { Clock, Media, Timer, Agent, Download }

    const int PageMedia = 0, PageSystem = 1, PageFiles = 2, PageAgents = 3, PageTimer = 4, PageCalendar = 5, PagePending = 6, PageTasks = 7, PageJarvis = 8, PageClipboard = 9;
    static readonly string[] PageTitles = ["Tocando agora", "Sistema", "Bandeja de arquivos", "Agentes", "Timer", "Agenda", "Celular · enviar e receber", "Tarefas e foco", "Jarvis", "Copiados"];
    static readonly Size ExpandedSize = new(450, 190);
    static readonly Duration Quick = TimeSpan.FromMilliseconds(140);
    // The two clips ApplySize mutates every frame; created once, so the animation allocates nothing.
    readonly RectangleGeometry _clipFlat = new(new Rect(), 0, 0);
    readonly RectangleGeometry _clipRound = new(new Rect(), 0, 0);

    readonly IslandSettings _settings;
    readonly MediaService _media;
    readonly VolumeService _volume;
    readonly AppVolumeService _spotifyVolume;
    readonly BatteryService _battery;
    readonly AgentHub _hub;
    SendPipe? _sendPipe;
    readonly NotificationService _notifications;
    readonly SystemMonitor _monitor = new();
    PrivacyState _privacy = PrivacyState.None;
    WinForms.Screen? _screen;

    readonly Spring _w = new(132), _h = new(34);
    bool _animating;
    TimeSpan _lastFrame;

    readonly Spring _top = new(8);
    bool _expanded, _hover, _dragOver, _draggingOut, _menuOpen, _ready, _hiddenFullscreen, _compactPulsing, _pillPulsing;
    // _fullscreen: an app is in full screen. _peek: the island shows over it anyway, for one shortcut or alert, until
    // it is back to idle. _peekPinned: shown with the hide shortcut, stays until pressed again or full screen ends.
    bool _fullscreen, _peek, _peekPinned, _underTopBar;
    bool _clickThrough, _dwellBlocked, _dragCandidate;
    DateTime _lastDragOver, _lastWheel, _hoverSince, _jarvisWheel;
    DateTime? _buttonSince;
    Transient _transient;
    int _page, _liveTicks;
    MediaSnapshot? _mediaSnap;
    string? _trackKey;
    IntPtr _hwnd;

    readonly CancellationTokenSource _privacyWatch = new();
    readonly DispatcherTimer _transientTimer, _hoverTimer, _clockTimer, _liveTimer, _guardTimer, _dragTimer, _pollTimer, _watchTimer;
    readonly List<Rectangle> _eqBars = [];
    bool _eqPlaying;
    readonly Border[] _dots = new Border[10];
    readonly Meter _cpu, _ram, _disk, _power;
    FileItem? _pressed;
    Point _pressPoint;

    public ObservableCollection<FileItem> Files { get; } = [];
    public ObservableCollection<AgentSession> Agents { get; } = [];
    public MediaService Media => _media;

    public IslandWindow(IslandSettings settings)
    {
        _settings = settings;
        InitializeComponent();

        _media = new MediaService(Dispatcher, settings);
        _volume = new VolumeService(Dispatcher);
        _spotifyVolume = new AppVolumeService(Dispatcher);
        JarvisBrain.SpotifyVolume = (action, percent) => Dispatcher.Invoke(() => _spotifyVolume.Apply(action, percent));
        _battery = new BatteryService(Dispatcher);
        _hub = new AgentHub(Dispatcher);
        _notifications = new NotificationService(Dispatcher);
        _page = Math.Clamp(settings.LastPage, 0, PageTitles.Length - 1);

        _transientTimer = MakeTimer(1, TransientEnded);
        _hoverTimer = MakeTimer(0.2, CloseTick);
        _pollTimer = MakeTimer(0.033, PollTick);
        _clockTimer = MakeTimer(1, ClockTick);
        _liveTimer = MakeTimer(0.5, LiveTick);
        _guardTimer = MakeTimer(2, GuardTick);
        _dragTimer = MakeTimer(0.25, DragTick);
        _watchTimer = MakeTimer(0.75, WatchTick);
        _countdownTimer = MakeTimer(0.25, CountdownTick);

        FilesList.ItemsSource = Files;
        AgentsList.ItemsSource = Agents;
        foreach (var path in settings.TrayFiles)
            if (File.Exists(path) || Directory.Exists(path)) Files.Add(new FileItem(path));

        BuildEq(CompactEq, 4, 14);
        BuildEq(NowEq, 4, 16);
        BuildDots();
        Island.Children.Insert(Island.Children.IndexOf(IslandBg) + 1, _glow);
        _glow.Source = () => _mic?.Read() ?? Jarvis.SpeechLevel();
        ApplyGlowLook();
        BuildTimerPresets();
        _cpu = AddMeter("CPU");
        _ram = AddMeter("Memória");
        _disk = AddMeter("Disco");
        _power = AddMeter(_battery.HasBattery ? "Bateria" : "Ligado há");

        _media.Changed += OnMedia;
        _volume.Changed += OnVolume;
        _spotifyVolume.Changed += OnSpotifyVolume;
        _battery.Changed += OnBattery;
        _hub.MessageReceived += OnAgent;
        _notifications.Received += OnNotification;
        CompactPet.Dizzied += OnPetDizzy;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        // WPF applies Windows' suggested rect on a cross-DPI move; put the island back where it belongs.
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(PositionWindow, DispatcherPriority.Background);
    }

    DispatcherTimer MakeTimer(double seconds, Action tick)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => tick();
        return timer;
    }

    // ───────────────────────── lifecycle ─────────────────────────

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            new IntPtr(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT));
        _clickThrough = true;
    }

    void SetClickThrough(bool on)
    {
        if (on == _clickThrough || _hwnd == IntPtr.Zero) return;
        _clickThrough = on;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        ex = on ? ex | Native.WS_EX_TRANSPARENT : ex & ~Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        PositionWindow();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        ApplyShape();
        ClockTick();
        _clockTimer.Start();
        if (SnapshotMode) return;
        _guardTimer.Start();
        _pollTimer.Start();
        _watchTimer.Start();
        PrivacyMonitor.Watch(() =>
        {
            var state = PrivacyMonitor.Read();
            Dispatcher.InvokeAsync(() => OnPrivacy(state));
        }, _privacyWatch.Token);

        _volume.Start();
        if (_volume.Current() is { } volume) (_volumeLevel, _volumeMuted) = volume;
        _spotifyVolume.Start();
        _spotifyVolume.SetWatching(false);
        _battery.Start();
        _hub.Start();
        if (!SnapshotMode)
        {
            _sendPipe = new SendPipe(Dispatcher);
            _sendPipe.Files += paths => SendToPhone(paths);
            _sendPipe.Start();
            LoadJarvisConversation();
        }
        StartExtras();
        StartEdgeBars();
        ApplyPlanUsage();
        ApplyGitHub();
        StartNetAndDownloads();
        Jarvis.Personality = Personalities.For(_settings.JarvisPersonality);
        ApplyWakeWord();
        ApplyDiscord();
        await _media.StartAsync();
        if (_settings.ShowNotifications) await _notifications.StartAsync();

        await Task.Delay(1500);
        _ready = true;
        OfferDemo();
        OfferFreeKey();
        JarvisBrain.KeyRefused += OnKeyRefused;
    }

    void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(PositionWindow);

    WinForms.Screen TargetScreen()
    {
        if (_settings.Monitor == "active")
        {
            var foreground = Native.GetForegroundWindow();
            return foreground != IntPtr.Zero && foreground != _hwnd
                ? WinForms.Screen.FromHandle(foreground)
                : _screen ?? WinForms.Screen.PrimaryScreen!;
        }
        return WinForms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _settings.Monitor) ?? WinForms.Screen.PrimaryScreen!;
    }

    // The process is Per-Monitor V2 aware, so screen bounds are physical pixels and the window size
    // has to be scaled by the target monitor's DPI.
    public void PositionWindow()
    {
        if (_hwnd == IntPtr.Zero) return;
        var size = IslandScale;
        if ((Root.LayoutTransform as ScaleTransform)?.ScaleX is not { } current ? size != 1 : current != size)
            Root.LayoutTransform = size == 1 ? Transform.Identity : new ScaleTransform(size, size);
        var screen = TargetScreen();
        _screen = screen;
        var b = screen.Bounds;
        var r = IslandRect(Native.MonitorScale(b.X + b.Width / 2, b.Y + b.Height / 2));
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, Native.SWP_NOACTIVATE);
        PlaceEdgeBars(b);
    }

    Native.RECT IslandRect(double scale)
    {
        // Not Width/Height: WPF overwrites them with Windows' suggested rect after a DPI change.
        const double designWidth = 640, designHeight = 290;
        var b = (_screen ?? WinForms.Screen.PrimaryScreen!).Bounds;
        scale *= IslandScale;
        int w = (int)Math.Round(designWidth * scale), h = (int)Math.Round(designHeight * scale);
        var left = b.X + (b.Width - w) / 2;
        return new Native.RECT { Left = left, Top = b.Y, Right = left + w, Bottom = b.Y + h };
    }

    void WatchTick()
    {
        if (_settings.Monitor == "active" && !_expanded && !_hover && TargetScreen().DeviceName != _screen?.DeviceName)
            PositionWindow();
        if (!PrivacyMonitor.Watching) OnPrivacy(PrivacyMonitor.Read()); // fallback when the registry can't be watched
    }

    public async void ApplyNotifications()
    {
        if (_settings.ShowNotifications) await _notifications.StartAsync();
        else _notifications.Stop();
    }

    public void Teardown()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        StopExtras();
        StopEdgeBars();
        _privacyWatch.Cancel();
        _notifications.Stop();
        _discord?.Dispose();
        _discordWindow?.Dispose();
        _glassTimer?.Stop();
        _net?.Dispose();
        _downloads?.Dispose();
        _wake?.Dispose();
        StopComputer();
        StopPlugins();
        _hub.Dispose();
        _sendPipe?.Dispose();
        _media.Dispose();
        _volume.Dispose();
        _spotifyVolume.Dispose();
        Close();
    }

    public void ApplyShape()
    {
        CompactView.Height = CompactHeight;
        ApplyLook();
        Retarget();
        ApplySize();
    }

    bool IsNotch => _settings.Shape == IslandShape.Notch;
    double CompactHeight => IsNotch ? 32 : 34;

    // Discreet idle: nothing urgent on screen, so shrink to a slim handle hugging the top edge.
    bool IsHandle => !_expanded && _transient == Transient.None && _settings.DiscreetIdle
                     && !Agents.Any(a => a.IsActive) && !TimerActive;

    // ───────────────────────── sizing & animation ─────────────────────────

    CompactKind Kind()
    {
        if (Agents.Any(a => a.IsActive)) return CompactKind.Agent;
        if (TimerActive) return CompactKind.Timer;
        if (_downloads?.Active.Count > 0 && _settings.DownloadProgress) return CompactKind.Download;
        if (MediaShown) return CompactKind.Media;
        return CompactKind.Clock;
    }

    bool MediaShown => _mediaSnap is { IsPlaying: true } m && !(m.IsVideo && _settings.QuietVideos);

    Size TargetSize()
    {
        if (_expanded) return ExpandedFor(_page);
        switch (_transient)
        {
            case Transient.Volume:
            case Transient.Battery:
            case Transient.Privacy: return new(300, 40);
            case Transient.NowPlaying: return new(360, 62);
            case Transient.AgentAlert:
            case Transient.Notification: return new(400, 78);
            case Transient.Approval: return ApprovalQuiet ? new(310, 40) : new(440, 128);
            case Transient.Info: return new(340, 40);
            case Transient.Translation: return TranslationSize();
            case Transient.Action: return ActionSize();
        }
        if (IsHandle) return new(110, 8);
        var h = CompactHeight;
        var extra = IsNotch ? 16 : 0;
        var kind = Kind();
        return kind switch
        {
            CompactKind.Agent => new(290 + extra, h),
            CompactKind.Media => new((LyricsOn ? 360 : 220) + extra, h),
            CompactKind.Timer => new(150 + extra + PetExtraWidth(kind), h),
            CompactKind.Download => new(300 + extra, h),
            _ => new(132 + extra + PetExtraWidth(kind) + PlansWidth, h),
        };
    }

    Size ExpandedFor(int page) => page switch
    {
        PageMedia when MediaLyricsOn => new(ExpandedSize.Width, ExpandedSize.Height + 48),
        PageAgents => new(560, 236),
        PageCalendar => new(520, 236),
        PagePending => new(520, 236),
        PageTasks => new(520, 236),
        // the island's window is 290 tall: the steps page uses nearly all of it
        PageJarvis => ComputerBusy ? new(560, 272) : new(520, 236),
        PageClipboard => new(520, 236),
        PageSystem => new(450, 236),
        _ => ExpandedSize,
    };

    void Retarget()
    {
        var size = TargetSize();
        // a page can change size while open (computer use ends): the content follows the shape
        var page = ExpandedFor(_page);
        ExpandedView.Width = page.Width;
        ExpandedView.Height = page.Height;
        _w.Target = size.Width;
        _h.Target = size.Height;
        _top.Target = IsHandle || IsNotch ? 0 : 8;
        UpdateLayers();
        EndPeekIfIdle();
        if (_animating) return;
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_lastFrame == TimeSpan.Zero) { _lastFrame = now; return; }
        var dt = (now - _lastFrame).TotalSeconds;
        if (dt <= 0) return;
        _lastFrame = now;

        dt = Math.Min(dt, 1 / 30.0);
        _w.Step(dt);
        _h.Step(dt);
        _top.Step(dt);
        if (_w.Settled && _h.Settled && _top.Settled)
        {
            _w.Snap();
            _h.Snap();
            _top.Snap();
            CompositionTarget.Rendering -= OnRendering;
            _animating = false;
        }
        ApplySize();
    }

    void ApplySize()
    {
        double w = Math.Max(24, _w.Value), h = Math.Max(4, _h.Value);
        Island.Width = w;
        Island.Height = h;
        IslandHost.Margin = new Thickness(0, Math.Max(0, _top.Value), 0, 0);
        PrivacyDots.Margin = new Thickness(0, Math.Max(0, (Math.Min(h, CompactHeight) - 7) / 2), 0, 0);
        var flatTop = IsNotch || _top.Value < 2;
        var r = flatTop ? Math.Min(h / 2, 24) : Math.Min(h / 2, 34);
        IslandBg.CornerRadius = flatTop ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
        var clip = flatTop ? _clipFlat : _clipRound;
        clip.Rect = flatTop ? new Rect(0, -r, w, h + r) : new Rect(0, 0, w, h);
        clip.RadiusX = clip.RadiusY = r;
        IslandContent.Clip = clip;
        GlassFill.CornerRadius = GlassRim.CornerRadius = AuroraRim.CornerRadius = GlowRim.CornerRadius = IslandBg.CornerRadius;
        _glow.CornerRadius = r;
        foreach (Border layer in ShadowLayers.Children)
        {
            var spread = -layer.Margin.Left;
            layer.CornerRadius = flatTop ? new CornerRadius(0, 0, r + spread, r + spread) : new CornerRadius(r + spread);
        }
        foreach (Border layer in GlowLayers.Children)
        {
            var spread = -layer.Margin.Left;
            layer.CornerRadius = flatTop ? new CornerRadius(0, 0, r + spread, r + spread) : new CornerRadius(r + spread);
        }
        if (Glass) CaptureGlass();
    }

    void UpdateLayers()
    {
        var expanded = _expanded;
        var transient = !expanded && _transient != Transient.None;
        Fade(ExpandedView, expanded);
        Fade(TransientView, transient);
        var handle = IsHandle;
        Fade(CompactView, !expanded && !transient && !handle);
        Fade(HandleBar, handle && HandleColor() != null);
        if (HandleColor() is { } color) HandleBar.Background = new SolidColorBrush(color);
        EarLeft.Visibility = EarRight.Visibility = Vis(IsNotch && !handle);

        VolumePanel.Visibility = Vis(_transient == Transient.Volume);
        BatteryPanel.Visibility = Vis(_transient == Transient.Battery);
        NowPlayingPanel.Visibility = Vis(_transient == Transient.NowPlaying);
        AlertPanel.Visibility = Vis(_transient == Transient.AgentAlert);
        NotifyPanel.Visibility = Vis(_transient == Transient.Notification);
        PrivacyPanel.Visibility = Vis(_transient == Transient.Privacy);
        var approval = _transient == Transient.Approval;
        ApprovalPanel.Visibility = Vis(approval && !ApprovalQuiet);
        ApprovalPill.Visibility = Vis(approval && ApprovalQuiet);
        GlowLayers.Visibility = GlowRim.Visibility = Vis(approval && _settings.GlowLook);
        if ((approval && ApprovalQuiet) != _pillPulsing)
        {
            _pillPulsing = approval && ApprovalQuiet;
            Pulse((ScaleTransform)ApprovalPillOrb.RenderTransform, _pillPulsing);
        }
        InfoPanel.Visibility = Vis(_transient == Transient.Info);
        TranslatePanel.Visibility = Vis(_transient == Transient.Translation);
        ActionPanel.Visibility = Vis(_transient == Transient.Action);

        var kind = Kind();
        CompactClock.Visibility = Vis(kind == CompactKind.Clock);
        UpdatePlanChips(kind == CompactKind.Clock);
        CompactMedia.Visibility = Vis(kind == CompactKind.Media);
        if (kind == CompactKind.Media) UpdateLyric();
        CompactAgent.Visibility = Vis(kind == CompactKind.Agent);
        CompactTimer.Visibility = Vis(kind == CompactKind.Timer);
        CompactDownload.Visibility = Vis(kind == CompactKind.Download);
        if (kind == CompactKind.Download) UpdateCompactDownload();
        if (kind == CompactKind.Agent) UpdateCompactAgent();
        // Looping animations only run where they can be seen: one behind a hidden panel (or a hidden island)
        // still has the whole software-rendered window redrawn every frame.
        var compactPulse = kind == CompactKind.Agent && !expanded && !transient && !handle && !_hiddenFullscreen;
        if (compactPulse != _compactPulsing)
        {
            _compactPulsing = compactPulse;
            Pulse((ScaleTransform)CompactOrb.RenderTransform, _compactPulsing);
        }
        UpdatePet();
        ApplyEq();
    }

    Color? HandleColor() => Kind() switch
    {
        CompactKind.Agent => AgentSession.Working,
        CompactKind.Timer => AgentSession.Waiting,
        CompactKind.Media => _mediaSnap?.Accent,
        _ => null,
    };

    static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    static void Fade(FrameworkElement element, bool show)
    {
        if (element.Tag is bool current && current == show) return;
        element.Tag = show;
        element.IsHitTestVisible = show;
        var fade = new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 240 : 110))
        {
            BeginTime = show ? TimeSpan.FromMilliseconds(60) : TimeSpan.Zero,
        };
        element.BeginAnimation(OpacityProperty, fade);
        if (element.RenderTransform is ScaleTransform scale)
        {
            var grow = new DoubleAnimation(show ? 0.94 : 1, show ? 1 : 0.96, TimeSpan.FromMilliseconds(show ? 360 : 110))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        }
    }

    // ───────────────────────── expand / transient ─────────────────────────

    void SetExpanded(bool expanded, int? page = null)
    {
        _spotifyVolume.SetWatching(expanded);
        if (expanded)
        {
            _transientTimer.Stop();
            _transient = Transient.None;
            var target = page ?? (Agents.Any(a => a.State == "waiting") ? PageAgents : _page);
            if (!_expanded || target != _page) ShowPage(target, 0);
            if (!_expanded) { _liveTicks = 0; LiveTick(); _liveTimer.Start(); }
        }
        else if (_expanded)
        {
            _liveTimer.Stop();
            _settings.Save();
        }
        if (_expanded == expanded) return;
        _expanded = expanded;
        Retarget();
    }

    static int Priority(Transient t) => t switch
    {
        Transient.Approval => 4,
        Transient.AgentAlert => 3,
        Transient.Battery or Transient.Notification or Transient.Privacy => 2,
        _ => 1,
    };

    void TransientEnded()
    {
        _transientTimer.Stop();
        var was = _transient;
        _transient = Transient.None;
        _transientAsked = false;
        if (was == Transient.Approval) ShowApproval(); // the next one still waiting, if any
        if (_transient == Transient.None) Retarget();
    }

    /// <summary>Something the person just asked for (a translation, text read from the screen) is on show: only a
    /// permission request may cover it.</summary>
    bool _transientAsked;

    /// <summary>Whether <paramref name="kind"/> would be dropped for what is on show now.</summary>
    bool TransientBlocked(Transient kind, bool asked) => TransientBlocks(_transient, _transientAsked, kind, asked);

    internal static bool TransientBlocks(Transient showing, bool showingAsked, Transient kind, bool asked)
    {
        if (asked || showing == Transient.None) return false;
        if (showingAsked) return kind != Transient.Approval;
        return showing != kind && Priority(kind) < Priority(showing);
    }

    /// <param name="important">Shows even over a full-screen app (see <see cref="FullscreenMode.Alerts"/>): permission
    /// requests always are; agents waiting, the timer, the Claude app and someone joining the call pass true.</param>
    /// <param name="asked">The answer to something the person just did: shows over any alert, and stays.</param>
    void ShowTransient(Transient kind, double seconds, bool important = false, bool asked = false)
    {
        if (_ready && _hiddenFullscreen && (important || kind == Transient.Approval)) TryPeek(alert: true);
        if (!_ready || _expanded || _hiddenFullscreen) return;
        if (TransientBlocked(kind, asked)) return;
        Touch();
        _transient = kind;
        _transientAsked = asked;
        _transientTimer.Stop();
        _transientTimer.Interval = TimeSpan.FromSeconds(seconds);
        _transientTimer.Start();
        Retarget();
    }

    // ───────────────────────── mouse ─────────────────────────

    // The window is click-through (WS_EX_TRANSPARENT) unless the island really needs input,
    // so clicks on browser tabs etc. underneath always reach the app below. Hover is polled.
    void PollTick()
    {
        if (_hwnd == IntPtr.Zero || !Native.GetCursorPos(out var cursor)) return;
        if (PresentationSource.FromVisual(Root) == null) return;
        var local = Root.PointFromScreen(new Point(cursor.X, cursor.Y));
        var bounds = Island.TransformToAncestor(Root).TransformBounds(new Rect(Island.RenderSize));
        bounds.Inflate(IsHandle ? 10 : 2, IsHandle ? 4 : 2);
        // The island hangs from the screen edge: a cursor pushed against the top must still count as over it.
        bounds.Union(new Point(bounds.X, 0));
        var over = !_hiddenFullscreen && bounds.Contains(local);
        var button = Native.IsMouseButtonDown();
        var now = DateTime.Now;

        if (over != _hover)
        {
            _hover = over;
            _hoverSince = now;
            if (over)
            {
                _hoverTimer.Stop();
                PetsHello();
            }
            else
            {
                _dwellBlocked = false;
                ScheduleClose(0.4);
            }
        }
        PetsLookAt(local);
        CheckLockKeys();

        if (button)
        {
            if (over && _settings.DragMonitor && WinForms.Screen.AllScreens.Length > 1
                && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                var target = WinForms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y));
                if (target.DeviceName != _screen?.DeviceName)
                {
                    _settings.Monitor = target.DeviceName;
                    _settings.Save();
                    PositionWindow();
                    ShowInfo("\uE7F4", $"Ilha movida para {target.DeviceName.TrimStart('\\', '.')}", "Monitor");
                }
            }
            if (over && _clickThrough) _dwellBlocked = true; // user is clicking whatever is underneath
            _buttonSince ??= now;
            // Holding a button over the island for a moment = probably dragging a file onto it.
            if (over && now - _buttonSince > TimeSpan.FromMilliseconds(250)) _dragCandidate = true;
        }
        else
        {
            _buttonSince = null;
            _dragCandidate = false;
        }

        var dwell = IsHandle ? 0.6 : 0.4;
        var answering = _transient == Transient.Approval;
        // cards with buttons stay as they are under the pointer (the open island would hide them) and wait while it's there
        var hasButtons = _transient is Transient.Translation or Transient.Action;
        HoldWhileHovered(over && hasButtons);
        if (over && !_expanded && !button && !_dwellBlocked && !answering && !hasButtons && (now - _hoverSince).TotalSeconds >= dwell)
            SetExpanded(true);
        // the quiet pill opens into Allow / Deny on a deliberate hover (not just because the cursor was already there)
        var hoverStart = _hoverSince > _approvalShownAt ? _hoverSince : _approvalShownAt;
        if (over && answering && ApprovalQuiet && !button && !_dwellBlocked && (now - hoverStart).TotalSeconds >= dwell)
            OpenApproval();

        var interactive = over && !_computerClicking && (_expanded || _dragCandidate || _dragOver || _draggingOut || _menuOpen || answering
                                   || (_transient == Transient.Info && _infoAction != null)
                                   || (_transient == Transient.Notification && _notifyAction != null)
                                   || _transient == Transient.Translation || _transient == Transient.Action
                                   || (!_settings.DiscreetIdle && !IsHandle));
        SetClickThrough(!interactive);
        AdjustPollRate(bounds, local, over || button);
    }

    // 30 Hz only when the pointer is near the island or something is going on; 10 Hz otherwise (the mascot's
    // eyes only track direction from far away) and 4 Hz while hidden. Was 30 Hz all the time.
    static readonly TimeSpan PollFast = TimeSpan.FromMilliseconds(33), PollIdle = TimeSpan.FromMilliseconds(100),
        PollHidden = TimeSpan.FromMilliseconds(250);
    const double PollNearDistance = 300;

    void AdjustPollRate(Rect bounds, Point cursor, bool busy)
    {
        var near = bounds;
        near.Inflate(PollNearDistance, PollNearDistance);
        var interval = _hiddenFullscreen ? PollHidden
            : busy || near.Contains(cursor) || _expanded || _dragOver || _draggingOut || _menuOpen || _animating
              || _transient != Transient.None ? PollFast
            : PollIdle;
        if (_pollTimer.Interval != interval) _pollTimer.Interval = interval;
    }

    void ScheduleClose(double seconds)
    {
        _hoverTimer.Stop();
        _hoverTimer.Interval = TimeSpan.FromSeconds(seconds);
        _hoverTimer.Start();
    }

    void CloseTick()
    {
        _hoverTimer.Stop();
        if (_demo || _hover || _dragOver || _draggingOut || _menuOpen) return;
        // Jarvis's page stays while it listens, thinks or speaks
        if (_expanded && _page == PageJarvis && JarvisState != "Pronto")
        {
            ScheduleClose(2);
            return;
        }
        SetExpanded(false);
        CloseApproval();
    }

    void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_expanded || _transient is Transient.Action or Transient.Translation) return;
        if (_transient == Transient.Approval)
        {
            if (ApprovalQuiet) OpenApproval();
            return;
        }
        if (_transient == Transient.Info)
        {
            var action = _infoAction;
            _infoAction = null;
            _transientTimer.Stop();
            _transient = Transient.None;
            Retarget();
            action?.Invoke();
            return;
        }
        if (_transient == Transient.Notification)
        {
            var action = _notifyAction;
            _notifyAction = null;
            _transientTimer.Stop();
            _transient = Transient.None;
            Retarget();
            action?.Invoke();
            return;
        }
        int? page = _transient switch
        {
            Transient.AgentAlert => PageAgents,
            Transient.NowPlaying => PageMedia,
            Transient.Battery or Transient.Privacy => PageSystem,
            _ => Kind() switch
            {
                CompactKind.Agent => PageAgents,
                CompactKind.Timer => PageTimer,
                CompactKind.Media => PageMedia,
                _ => null,
            },
        };
        SetExpanded(true, page);
    }

    void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var menu = ((App)Application.Current).BuildContextMenu();
        menu.PlacementTarget = Island;
        menu.Placement = PlacementMode.MousePoint;
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            if (!_hover) ScheduleClose(0.3);
        };
        menu.IsOpen = true;
        e.Handled = true;
    }

    void Island_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_expanded && _transient == Transient.Volume)
        {
            // Wheel on the volume pill adjusts Spotify only; with no Spotify session it falls back to the master volume.
            if (!_spotifyVolume.Nudge(e.Delta > 0 ? 0.02f : -0.02f))
                _volume.Nudge(e.Delta > 0 ? 0.02f : -0.02f);
            e.Handled = true;
            return;
        }
        if (!_expanded) return;
        e.Handled = true;

        if (_page == PageFiles && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            FilesScroll.ScrollToHorizontalOffset(FilesScroll.HorizontalOffset - e.Delta / 2.0);
            return;
        }
        if ((DateTime.Now - _lastWheel).TotalMilliseconds < 280) return;
        // the conversation scrolls first; at its top or bottom the wheel moves to the next page
        if (_page == PageJarvis && JarvisScroll.IsVisible && JarvisScroll.ScrollableHeight > 0
            && (e.Delta > 0 ? JarvisScroll.VerticalOffset > 0.5 : JarvisScroll.VerticalOffset < JarvisScroll.ScrollableHeight - 0.5))
        {
            FollowVoice(false);
            JarvisScroll.ScrollToVerticalOffset(JarvisScroll.VerticalOffset - e.Delta * 0.6);
            _jarvisWheel = DateTime.Now;
            return;
        }
        if ((DateTime.Now - _jarvisWheel).TotalMilliseconds < 600) return;
        _lastWheel = DateTime.Now;
        var direction = e.Delta < 0 ? 1 : -1;
        ShowPage(_page + direction, direction);
    }

    // ───────────────────────── pages ─────────────────────────

    FrameworkElement[] Pages => [MediaPage, SystemPage, FilesPage, AgentsPage, TimerPage, CalendarPage, PendingPage, TasksPage, JarvisPage, ClipboardPage];

    void ShowPage(int index, int direction)
    {
        var pages = Pages;
        _page = ((index % pages.Length) + pages.Length) % pages.Length;
        _settings.LastPage = _page;
        for (var i = 0; i < pages.Length; i++)
        {
            var page = pages[i];
            if (i != _page) { page.Visibility = Visibility.Collapsed; continue; }

            page.Visibility = Visibility.Visible;
            var slide = (TranslateTransform)page.RenderTransform;
            if (direction == 0)
            {
                slide.BeginAnimation(TranslateTransform.XProperty, null);
                page.BeginAnimation(OpacityProperty, null);
                continue;
            }
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(40 * direction, 0, TimeSpan.FromMilliseconds(320))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
        }
        PageTitle.Text = PageTitles[_page];
        var size = ExpandedFor(_page);
        ExpandedView.Width = size.Width;
        ExpandedView.Height = size.Height;
        if (_expanded) Retarget();
        for (var i = 0; i < _dots.Length; i++)
        {
            var active = i == _page;
            _dots[i].BeginAnimation(WidthProperty, new DoubleAnimation(active ? 16 : 5, Quick));
            _dots[i].SetResourceReference(Border.BackgroundProperty, active ? "Ink" : "Faint");
        }
        RefreshPage();
    }

    void RefreshPage()
    {
        UpdateHeader();
        AccentWash.BeginAnimation(OpacityProperty,
            new DoubleAnimation(_page == PageMedia && _mediaSnap?.Art != null ? 1 : 0, TimeSpan.FromMilliseconds(250)));
        switch (_page)
        {
            case PageMedia: UpdateMediaUi(); break;
            case PageSystem: SampleSystem(); SampleBrightness(); break;
            case PageFiles: FilesEmpty.Visibility = Vis(Files.Count == 0); break;
            case PageAgents: UpdateAgentDetail(); break;
            case PageTimer: UpdateTimerUi(); break;
            case PageCalendar: UpdateCalendar(); break;
            case PagePending: UpdatePendingUi(); break;
            case PageTasks: UpdateTasksUi(); break;
            case PageJarvis: UpdateJarvisUi(); break;
            case PageClipboard: UpdateClipboardUi(); break;
        }
    }

    void BuildDots()
    {
        for (var i = 0; i < _dots.Length; i++)
        {
            _dots[i] = new Border { Height = 5, Width = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(2.5, 0, 2.5, 0) };
            Dots.Children.Add(_dots[i]);
        }
    }

    // ───────────────────────── timers ─────────────────────────

    void ClockTick()
    {
        var text = DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (CompactClock.Text != text) CompactClock.Text = text;
        if (_transient == Transient.Approval) UpdateApprovalElapsed();
        if (DateTime.Now.Second == 0 && Agents.Count > 0) DropStaleAgents(null);
        CheckDay();
        UpdatePet();
    }

    /// <param name="talking">The session that just sent an event (null: only the long-silent ones go).</param>
    void DropStaleAgents(AgentSession? talking)
    {
        var stale = AgentSession.Stale(Agents, talking, DateTime.Now);
        if (stale.Count == 0) return;
        foreach (var gone in stale)
        {
            Agents.Remove(gone);
            ClearApprovals(gone.Key);
        }
        if (_expanded && _page == PageAgents) RefreshPage();
        Retarget();
        PublishPhoneSessions();
    }

    void LiveTick()
    {
        _liveTicks++;
        UpdateHeader();
        switch (_page)
        {
            case PageMedia: UpdateMediaProgress(); break;
            case PageSystem when _liveTicks % 2 == 1: SampleSystem(); UpdateNetLine(); break;
            case PageAgents: foreach (var a in Agents) a.Tick(); break;
        }
    }

    void UpdateHeader()
    {
        var text = DateTime.Now.ToString("ddd, d MMM · HH:mm", CultureInfo.CurrentCulture);
        if (_battery.HasBattery) text += $" · {_battery.Percent}%";
        if (_page == PageAgents && PlanChipsOn)
            text = string.Join(" · ", _plans.Select(p => $"{p.Name} {Math.Round(p.UsedPercent)}%")) + " · " + text;
        HeaderInfo.Text = text;
    }

    // ───────────────────────── full screen ─────────────────────────

    /// <summary>Re-reads whether the island should be hidden now (after a settings change).</summary>
    public void RefreshHidden() => GuardTick();

    /// <summary>Hidden by the user, or by an app in full screen unless the island is peeking over it.</summary>
    void ApplyHidden()
    {
        var hide = _userHidden || ((_fullscreen && _settings.Fullscreen != FullscreenMode.Always || _underTopBar) && !_peek);
        if (hide == _hiddenFullscreen) return;
        _hiddenFullscreen = hide;
        Root.IsHitTestVisible = !hide;
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(hide ? 0 : 1, TimeSpan.FromMilliseconds(200)));
        HideEdgeBars(hide);
        if (hide) SetExpanded(false); // so a later peek starts from the compact island
        UpdateLayers(); // pauses or resumes the looping animations
        if (!hide && _hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>Shows the island over a full-screen app for one thing (a shortcut, or an alert when the setting allows
    /// it); it hides again once back to idle. The window never takes focus (WS_EX_NOACTIVATE), so the game keeps it.</summary>
    bool TryPeek(bool alert)
    {
        if (!_hiddenFullscreen) return true;
        if (_userHidden || (alert && _settings.Fullscreen != FullscreenMode.Alerts)) return false;
        _peek = true;
        ApplyHidden();
        return true;
    }

    void EndPeekIfIdle()
    {
        if (!_peek || _peekPinned || _expanded || _transient != Transient.None || _hover || _menuOpen || _dragOver) return;
        _peek = false;
        ApplyHidden();
    }

    void GuardTick()
    {
        if (_unhideAt is { } unhide && DateTime.Now >= unhide)
        {
            _userHidden = false;
            _unhideAt = null;
        }
        // 2 = busy (a full-screen app, borderless included: Roblox, browser videos), 3 = Direct3D exclusive full screen,
        // 4 = presentation mode.
        _fullscreen = Native.SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
        if (!_fullscreen) _peek = _peekPinned = false;
        _volumeBar?.KeepOnTop();
        _brightBar?.KeepOnTop();
        _underTopBar = IsTopBarUnderIsland(); // e.g. a maximized browser's tabs right under the island
        ApplyHidden();
        EndPeekIfIdle();
        CheckGame(state);
        if ((!_hiddenFullscreen || GameHud.Visibility == Visibility.Visible) && _hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

        var now = DateTime.Now;
        var removed = false;
        foreach (var session in Agents.ToList())
        {
            var age = now - session.UpdatedAt;
            if ((!session.IsActive && age > TimeSpan.FromMinutes(2)) || age > TimeSpan.FromMinutes(30))
            {
                Agents.Remove(session);
                removed = true;
            }
        }
        if (removed) { Retarget(); if (_expanded) RefreshPage(); PublishPhoneSessions(); }
    }

    bool IsTopBarUnderIsland()
    {
        if (!_settings.SmartHideUnderTopBar || _expanded || _hover || _transient != Transient.None) return false;
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _hwnd) return false;
        var cls = Native.WindowClass(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (!Native.GetWindowRect(fg, out var r)) return false;
        var b = (_screen ?? WinForms.Screen.PrimaryScreen!).Bounds;
        return r.Top <= b.Top + 10 && r.Bottom > b.Top + 60 && r.Left <= b.Left + b.Width / 2 && r.Right >= b.Left + b.Width / 2;
    }

    // ───────────────────────── media ─────────────────────────

    void OnMedia(MediaSnapshot? snapshot)
    {
        if (_demo && !ReferenceEquals(snapshot, _demoSong))
        {
            _demoRealMedia = snapshot; // shown once the demo ends
            return;
        }
        Touch();
        _mediaSnap = snapshot;
        var key = snapshot == null ? null : $"{snapshot.Title}|{snapshot.Artist}";
        var newTrack = key != null && key != _trackKey;
        _trackKey = key;

        var accent = new SolidColorBrush(snapshot?.Accent ?? MediaService.DefaultAccent);
        accent.Freeze();
        foreach (var bar in _eqBars) bar.Fill = accent;
        SetEqPlaying(snapshot?.IsPlaying == true);

        Brush art = snapshot?.Art is { } image
            ? new ImageBrush(image) { Stretch = Stretch.UniformToFill }
            : new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E));
        CompactArt.Background = art;
        NowArt.Background = art;
        NowTitle.Text = snapshot?.Title ?? "";
        NowArtist.Text = snapshot?.Artist ?? "";
        LoadLyrics(snapshot);
        HighlightSourceChips();

        if (_expanded && _page == PageMedia) RefreshPage();
        PublishPhonePc();
        if (newTrack && MediaShown) ShowTransient(Transient.NowPlaying, 3.2);
        else Retarget();
    }

    void UpdateMediaUi()
    {
        var m = _mediaSnap;
        MediaContent.Visibility = Vis(m != null);
        MediaEmpty.Visibility = Vis(m == null);
        if (m == null) return;

        MediaTitle.Text = m.Title;
        MediaArtist.Text = m.Artist;
        MediaSource.Text = string.IsNullOrEmpty(m.Source) ? "" : "Tocando no " + m.Source;
        MediaArt.Background = m.Art != null
            ? new ImageBrush(SharpArt(m.Art, MediaArt.Width)) { Stretch = Stretch.UniformToFill }
            : new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        MediaArtGlyph.Visibility = Vis(m.Art == null);
        PlayButton.Content = m.IsPlaying ? "\uE769" : "\uE768";
        MediaProgress.Background = new SolidColorBrush(m.Accent);
        AccentWash.Background = new RadialGradientBrush(
            Color.FromArgb(0x5A, m.Accent.R, m.Accent.G, m.Accent.B),
            Color.FromArgb(0x00, m.Accent.R, m.Accent.G, m.Accent.B))
        {
            Center = new Point(0.12, 0.45),
            GradientOrigin = new Point(0.12, 0.45),
            RadiusX = 0.8,
            RadiusY = 1.2,
        };

        // Playlist selector - show when Spotify is the source and has playlist info
        UpdateMediaPlaylist(m);

        UpdateMediaProgress();
    }

    void OnSpotifyVolume(float level, bool muted, bool exists)
    {
        if (_volumeBar == null) return;
        _volumeBar.Available = exists;
        if (exists) _volumeBar.SetLevel(level, muted);
    }

    void UpdateMediaPlaylist(MediaSnapshot m)
    {
        var isSpotify = m.Source?.Equals("Spotify", StringComparison.OrdinalIgnoreCase) == true;
        var hasPlaylist = !string.IsNullOrWhiteSpace(m.PlaylistName);

        MediaPlaylistBox.Visibility = (isSpotify && hasPlaylist) ? Visibility.Visible : Visibility.Collapsed;

        if (isSpotify && hasPlaylist && MediaPlaylistBox.Items.Count == 0)
        {
            LoadSpotifyPlaylists(m.PlaylistName!);
        }
    }

    void LoadSpotifyPlaylists(string currentPlaylist)
    {
        // Load saved playlists from settings + current one
        var playlists = new List<PlaylistItem>
        {
            new PlaylistItem(currentPlaylist, null, true) // current playing playlist
        };

        // Add saved playlists from settings
        if (_settings.SpotifyPlaylists != null)
        {
            foreach (var p in _settings.SpotifyPlaylists)
            {
                if (!p.Name.Equals(currentPlaylist, StringComparison.OrdinalIgnoreCase))
                    playlists.Add(new PlaylistItem(p.Name, p.Id, false));
            }
        }

        MediaPlaylistBox.ItemsSource = playlists;
        MediaPlaylistBox.SelectedIndex = 0;
    }

    void MediaPlaylist_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MediaPlaylistBox.SelectedItem is not PlaylistItem item) return;
        if (item.IsCurrent) return; // already playing this one

        // Launch Spotify with the playlist URI
        var uri = $"spotify:playlist:{item.Id ?? item.Name}";
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch
        {
            // Fallback: copy to clipboard
            Clipboard.SetText(uri);
            ShowInfo("\uE8C8", "Link da playlist copiado", "Abrir no Spotify", action: () => Process.Start(new ProcessStartInfo("https://open.spotify.com") { UseShellExecute = true }));
        }

        // Save to recent playlists
        SaveSpotifyPlaylist(item.Name, item.Id);
    }

    void SaveSpotifyPlaylist(string name, string? id)
    {
        var list = _settings.SpotifyPlaylists ?? new List<PlaylistSetting>();
        // Remove duplicates
        list.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        // Add to front
        list.Insert(0, new PlaylistSetting(name, id));
        // Keep only last 10
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        _settings.SpotifyPlaylists = list;
        _settings.Save();
    }

    // Track current system volume for the media volume slider
    float _currentSystemVolume = 0.5f;

    void OnVolume(float level, bool muted)
    {
        _currentSystemVolume = level;
        (_volumeLevel, _volumeMuted) = (level, muted);
        PublishPhonePc();
        var pct = (int)Math.Round(level * 100);
        VolumeText.Text = muted ? "—" : pct.ToString(CultureInfo.CurrentCulture);
        VolumeIcon.Text = muted || pct == 0 ? "\uE74F" : pct < 34 ? "\uE993" : pct < 67 ? "\uE994" : "\uE995";
        VolumeFill.Background = muted ? new SolidColorBrush(Color.FromRgb(0x63, 0x63, 0x66)) : (Brush)FindResource("Ink");
        VolumeScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(muted ? 0 : level, Quick));
        ShowTransient(Transient.Volume, 1.6);
    }

    void UpdateMediaProgress()
    {
        var m = _mediaSnap;
        if (m == null) return;
        var position = _seekDrag is { } drag ? m.Duration * drag : m.PositionNow();
        var hasTimeline = m.Duration > TimeSpan.FromSeconds(1);
        MediaPos.Text = hasTimeline ? Format(position) : "";
        MediaDur.Text = hasTimeline ? "-" + Format(m.Duration - position) : "";
        MediaProgressScale.ScaleX = hasTimeline ? position / m.Duration : 0;
        MediaKnob.Visibility = Vis(hasTimeline);
        MediaKnobShift.X = MediaProgressScale.ScaleX * MediaTrack.ActualWidth - 5.5;
    }

    static string Format(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    double? _seekDrag;

    void MediaTrack_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_mediaSnap is not { } m || m.Duration <= TimeSpan.FromSeconds(1)) return;
        MediaTrack.CaptureMouse();
        SeekPreview(e);
    }

    void MediaTrack_MouseMove(object sender, MouseEventArgs e)
    {
        if (_seekDrag != null) SeekPreview(e);
    }

    void MediaTrack_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_seekDrag is not { } fraction) return;
        e.Handled = true;
        MediaTrack.ReleaseMouseCapture();
        _seekDrag = null;
        if (_mediaSnap is { } m)
        {
            var target = m.Duration * fraction;
            _mediaSnap = m with { Position = target, LastUpdated = DateTimeOffset.Now };
            _media.Seek(target);
        }
        UpdateMediaProgress();
    }

    void SeekPreview(MouseEventArgs e)
    {
        _seekDrag = Math.Clamp(e.GetPosition(MediaTrack).X / Math.Max(1, MediaTrack.ActualWidth), 0, 1);
        UpdateMediaProgress();
    }

    void Play_Click(object sender, RoutedEventArgs e) => _media.PlayPause();
    void Next_Click(object sender, RoutedEventArgs e) => _media.Next();
    void Prev_Click(object sender, RoutedEventArgs e) => _media.Previous();

    void BuildEq(Panel host, int count, double height)
    {
        for (var i = 0; i < count; i++)
        {
            var bar = new Rectangle
            {
                Width = 3,
                Height = height,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Margin = new Thickness(1.5, 0, 1.5, 0),
                Fill = new SolidColorBrush(MediaService.DefaultAccent),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 0.3),
            };
            host.Children.Add(bar);
            _eqBars.Add(bar);
        }
    }

    void SetEqPlaying(bool playing)
    {
        _eqPlaying = playing;
        ApplyEq();
    }

    // The compact bars and the "now playing" bars each bounce only while their panel is on screen.
    void ApplyEq()
    {
        var live = _eqPlaying && !_hiddenFullscreen && !_expanded;
        AnimateEq(CompactEq, live && _transient == Transient.None && !IsHandle && Kind() == CompactKind.Media);
        AnimateEq(NowEq, live && _transient == Transient.NowPlaying);
    }

    static void AnimateEq(Panel host, bool playing)
    {
        if (host.Tag is bool current && current == playing) return;
        host.Tag = playing;
        double[] periods = [0.42, 0.58, 0.36, 0.5];
        var bars = host.Children.OfType<Rectangle>().ToList();
        for (var i = 0; i < bars.Count; i++)
        {
            var scale = (ScaleTransform)bars[i].RenderTransform;
            if (!playing)
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.3, Quick));
                continue;
            }
            var bounce = new DoubleAnimation(0.25, 1, TimeSpan.FromSeconds(periods[i % periods.Length]))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                BeginTime = TimeSpan.FromMilliseconds(i * 70),
            };
            // every frame of the layered window is drawn by the CPU: small bars look the same at 20 fps
            Timeline.SetDesiredFrameRate(bounce, 20);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
        }
    }

    // ───────────────────────── volume & battery ─────────────────────────

    void OnBattery(BatteryEvent ev)
    {
        var pct = _battery.Percent;
        var (icon, text, color) = ev switch
        {
            BatteryEvent.PluggedIn => ("\uE945", "Carregando", AgentSession.Done),
            BatteryEvent.Unplugged => ("\uE83F", "Na bateria", Colors.White),
            _ => ("\uE851", "Bateria fraca", Color.FromRgb(0xFF, 0x45, 0x3A)),
        };
        var brush = new SolidColorBrush(color);
        BatteryIcon.Text = icon;
        BatteryIcon.Foreground = brush;
        BatteryText.Text = text;
        BatteryPct.Text = $"{pct}%";
        BatteryPct.Foreground = brush;
        ShowTransient(Transient.Battery, ev == BatteryEvent.Low ? 4 : 2.4);
    }

    // ───────────────────────── system ─────────────────────────

    Meter AddMeter(string label)
    {
        var meter = new Meter(label);
        SystemMeters.Children.Add(meter.Root);
        return meter;
    }

    void SampleSystem()
    {
        var cpu = _monitor.CpuPercent();
        _cpu.Set(cpu / 100, $"{cpu:0}%", $"{Environment.ProcessorCount} núcleos lógicos");

        var (ram, used, total) = _monitor.Memory();
        _ram.Set(ram / 100, $"{ram:0}%", $"{used:0.0} de {total:0} GB");

        if (_monitor.Disk() is { } disk)
            _disk.Set(disk.Percent / 100, $"{disk.Percent:0}%", $"{disk.FreeGb:0} GB livres");

        if (_battery.HasBattery)
        {
            var pct = _battery.Percent;
            var state = _battery.Charging ? "Carregando" : _battery.PluggedIn ? "Conectado" : "Na bateria";
            _power.Set(pct / 100.0, $"{pct}%", state, pct <= 20 ? Meter.Red : AgentSession.Done);
        }
        else
        {
            var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            _power.Set(0, up.TotalDays >= 1 ? $"{(int)up.TotalDays}d {up.Hours}h" : $"{up.Hours}h {up.Minutes:00}m", "desde a última inicialização");
        }
    }

    // ───────────────────────── agents ─────────────────────────

    void OnAgent(AgentMessage m)
    {
        var key = $"{m.Agent}|{m.Session ?? "default"}";
        var session = Agents.FirstOrDefault(a => a.Key == key);
        var project = string.IsNullOrEmpty(m.Cwd) ? "" : System.IO.Path.GetFileName(m.Cwd.TrimEnd('\\', '/'));
        // Time since the previous event of a working session counts as work (capped, in case a hook was missed).
        var worked = session?.State == "working" ? DateTime.Now - session.UpdatedAt : TimeSpan.Zero;
        if (worked > TimeSpan.FromMinutes(10)) worked = TimeSpan.FromMinutes(10);
        AgentStats.Record(m.Step, session == null && m.State != "end", false, worked,
            string.IsNullOrEmpty(project) ? session?.Project : project);
        // Anything but "waiting" means the question was answered in the terminal.
        if (m.State != "waiting") ClearApprovals(key);

        if (m.State == "end")
        {
            if (session != null) Agents.Remove(session);
        }
        else
        {
            if (session == null)
            {
                session = new AgentSession(key, m.Agent, project);
                Agents.Insert(0, session);
            }
            else if (Agents.IndexOf(session) > 0)
            {
                Agents.Move(Agents.IndexOf(session), 0);
            }
            var wasWaiting = session.State == "waiting";
            session.Update(m.State, m.Detail);
            session.Record(m.Step, m.File, m.Diff);
            DropStaleAgents(session);

            if (m.RequestId != null) AddApproval(session, m);
            else if (m.State == "waiting" && !wasWaiting) ShowAlert(session, "\uEA8F", $"{session.Agent} precisa de você");
            else if (m.State == "done")
            {
                ShowAlert(session, "\uE73E", $"{session.Agent} terminou");
                PetsCelebrate();
            }
        }
        Touch();

        if (_expanded && _page == PageAgents) RefreshPage();
        Retarget();
        PublishPhoneSessions();
    }

    void ShowAlert(AgentSession session, string glyph, string title) =>
        ShowAlert(session.OrbBrush, glyph, title,
            string.IsNullOrEmpty(session.Project) ? session.Detail : $"{session.Project} — {session.Detail}",
            session.State == "waiting", session.State == "waiting" ? 8 : 3.5, important: session.State == "waiting");

    void ShowAlert(Brush orb, string glyph, string title, string detail, bool pulse, double seconds, bool important = false)
    {
        AlertOrb.Fill = orb;
        AlertGlyph.Text = glyph;
        AlertTitle.Text = title;
        AlertDetail.Text = detail;
        Pulse((ScaleTransform)AlertOrb.RenderTransform, pulse);
        AlertPetFor(orb, pulse);
        ShowTransient(Transient.AgentAlert, seconds, important);
    }

    void UpdateCompactAgent()
    {
        var active = Agents.Where(a => a.IsActive).ToList();
        var session = active.FirstOrDefault(a => a.State == "waiting") ?? active.FirstOrDefault();
        if (session == null) return;

        var waiting = session.State == "waiting";
        CompactOrb.Fill = session.OrbBrush;
        CompactAgentText.Inlines.Clear();
        CompactAgentText.Inlines.Add(new Run(session.Agent) { FontWeight = FontWeights.SemiBold });
        var detail = waiting ? "precisa de você" : session.Detail;
        if (!string.IsNullOrEmpty(detail))
            CompactAgentText.Inlines.Add(new Run("  " + detail)
            {
                Foreground = waiting ? session.OrbBrush : (Brush)FindResource("Muted"),
            });

        var many = active.Count > 1;
        CompactAgentCount.Visibility = Vis(many);
        CompactAgentCountText.Text = active.Count.ToString(CultureInfo.CurrentCulture);
        CompactAgentText.Margin = new Thickness(PetOn ? 38 : 32, 0, many ? 36 : 16, 0);
    }

    static void Pulse(ScaleTransform scale, bool on)
    {
        if (!on)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            return;
        }
        var pulse = new DoubleAnimation(0.78, 1.08, TimeSpan.FromSeconds(0.8))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        // a slow breath can run for hours while an agent waits: 15 fps is enough for it
        Timeline.SetDesiredFrameRate(pulse, 15);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
    }

    // ───────────────────────── file tray ─────────────────────────

    void Island_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        // Text can only go to the phone; files can be kept or sent.
        var text = CanSendToPhone && !e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetDataPresent(DataFormats.UnicodeText);
        if (_draggingOut || (!e.Data.GetDataPresent(DataFormats.FileDrop) && !text))
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        _lastDragOver = DateTime.Now;
        ShowDropSide(OverPhoneSide(e) || DraggingText(e));
        if (_dragOver) return;

        _dragOver = true;
        DropHint.Visibility = Visibility.Visible;
        SetExpanded(true, PageFiles);
    }

    // With a phone connected the drop hint has two sides: keep it in the tray, or send it to the phone.
    bool OverPhoneSide(DragEventArgs e) =>
        CanSendToPhone && DropHint.ActualWidth > 0 && e.GetPosition(DropHint).X >= DropKeep.ActualWidth;

    bool DraggingText(DragEventArgs e) => !e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetDataPresent(DataFormats.UnicodeText);

    void ShowDropSide(bool phone)
    {
        DropPhoneColumn.Width = CanSendToPhone ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DropKeep.Opacity = phone ? 0.45 : 1;
        DropPhone.Opacity = phone ? 1 : 0.45;
    }

    void Island_DragLeave(object sender, DragEventArgs e)
    {
        if (_dragOver) _dragTimer.Start();
    }

    void DragTick()
    {
        if ((DateTime.Now - _lastDragOver).TotalMilliseconds < 200) return;
        EndDrag();
    }

    void EndDrag()
    {
        _dragTimer.Stop();
        _dragOver = false;
        DropHint.Visibility = Visibility.Collapsed;
        if (!_hover) ScheduleClose(0.8);
    }

    void Island_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!_draggingOut && CanSendToPhone && DraggingText(e) && e.Data.GetData(DataFormats.UnicodeText) is string dropped)
        {
            SendTextToPhone(dropped);
        }
        else if (!_draggingOut && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } toPhone && OverPhoneSide(e))
        {
            SendToPhone(toPhone);
        }
        else if (!_draggingOut && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            foreach (var path in paths)
                if (!Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                    Files.Add(new FileItem(path));
            SaveFiles();
        }
        EndDrag();
        if (!_hover) ScheduleClose(1.6);
    }

    void SaveFiles()
    {
        _settings.TrayFiles = Files.Select(f => f.Path).ToList();
        _settings.Save();
        FilesEmpty.Visibility = Vis(Files.Count == 0);
        PublishPhoneTray();
    }

    public void AddTrayFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (!Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                Files.Add(new FileItem(path));
        SaveFiles();
    }

    public void RemoveTrayFile(FileItem item)
    {
        Files.Remove(item);
        SaveFiles();
    }

    void FileTile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = (sender as FrameworkElement)?.DataContext as FileItem;
        _pressPoint = e.GetPosition(this);
    }

    void FileTile_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _pressed;
        _pressed = null;
        _draggingOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
            var result = DragDrop.DoDragDrop((DependencyObject)sender, data,
                DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            if (result == DragDropEffects.Move && !File.Exists(item.Path) && !Directory.Exists(item.Path))
            {
                Files.Remove(item);
                SaveFiles();
            }
        }
        catch { }
        finally
        {
            _draggingOut = false;
            if (!_hover) ScheduleClose(0.6);
        }
    }

    void FileTile_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var item = (sender as FrameworkElement)?.DataContext as FileItem;
        if (item == null || item != _pressed) return;
        _pressed = null;
        e.Handled = true;
        if (!File.Exists(item.Path) && !Directory.Exists(item.Path))
        {
            Files.Remove(item);
            SaveFiles();
            return;
        }
        try { Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true }); } catch { }
    }

    void FileSend_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FileItem item) SendToPhone([item.Path]);
        e.Handled = true;
    }

    void FileRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FileItem item)
        {
            Files.Remove(item);
            SaveFiles();
        }
        e.Handled = true;
    }
}

/// <summary>Label + value + bar + caption, used on the system page.</summary>
sealed class Meter
{
    public static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x3A);
    static readonly Color Amber = Color.FromRgb(0xFF, 0x9F, 0x0A);
    static readonly Color Normal = Color.FromRgb(0x0A, 0x84, 0xFF);

    public Grid Root { get; }
    readonly TextBlock _value, _caption;
    readonly Border _fill;
    readonly ScaleTransform _scale = new(0, 1);

    public Meter(string label)
    {
        var muted = (Brush)Application.Current.Resources["Muted"];
        Root = new Grid { Margin = new Thickness(0, 0, 18, 8), VerticalAlignment = VerticalAlignment.Center };
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Root.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = muted });
        _value = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
        Root.Children.Add(_value);

        _fill = new Border { CornerRadius = new CornerRadius(2.5), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = _scale };
        var track = new Border
        {
            Height = 5,
            CornerRadius = new CornerRadius(2.5),
            Margin = new Thickness(0, 4, 0, 4),
            Background = (Brush)Application.Current.Resources["Track"],
            ClipToBounds = true,
            Child = _fill,
        };
        Grid.SetRow(track, 1);
        Root.Children.Add(track);

        _caption = new TextBlock { FontSize = 10.5, Foreground = muted, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetRow(_caption, 2);
        Root.Children.Add(_caption);
    }

    public void Set(double fraction, string value, string caption, Color? color = null)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        _value.Text = value;
        _caption.Text = caption;
        _fill.Background = new SolidColorBrush(color ?? (fraction > 0.9 ? Red : fraction > 0.75 ? Amber : Normal));
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(fraction, TimeSpan.FromMilliseconds(300)));
    }
}
