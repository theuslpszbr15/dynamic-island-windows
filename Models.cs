using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

public sealed class FileItem(string path)
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : path;
    public ImageSource? Icon { get; } = Native.ShellIcon(path);
}

public sealed class AgentSession : INotifyPropertyChanged
{
    public static readonly Color Working = Color.FromRgb(0x0A, 0x84, 0xFF);
    public static readonly Color Waiting = Color.FromRgb(0xFF, 0x9F, 0x0A);
    public static readonly Color Done = Color.FromRgb(0x30, 0xD1, 0x58);
    public static readonly Color Idle = Color.FromRgb(0x8E, 0x8E, 0x93);

    static readonly Dictionary<Color, SolidColorBrush> Brushes = new();

    public AgentSession(string key, string agent, string project)
    {
        Key = key;
        Agent = agent;
        Project = project;
    }

    public string Key { get; }
    public string Agent { get; }
    public string Project { get; }
    public string Title => string.IsNullOrEmpty(Project) ? Agent : $"{Agent} · {Project}";

    public string State { get; private set; } = "idle";
    public string Detail { get; private set; } = "";
    public DateTime StartedAt { get; private set; } = DateTime.Now;
    public DateTime UpdatedAt { get; internal set; } = DateTime.Now;

    public bool IsActive => State is "working" or "waiting";

    /// <summary>The sessions to drop now: the same agent in the same project gone quiet while another one talks (a chat
    /// whose end never arrived, a finished helper) and, by themselves, "working" silent for 30 minutes or anything else
    /// silent for 2 hours.</summary>
    public static List<AgentSession> Stale(IEnumerable<AgentSession> all, AgentSession? talking, DateTime now) =>
        all.Where(a => a != talking && (
            talking != null && a.Agent == talking.Agent && a.Project.Length > 0 && a.Project == talking.Project
                && now - a.UpdatedAt > TimeSpan.FromSeconds(90)
            || now - a.UpdatedAt > (a.State == "working" ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(2)))).ToList();

    public Color StateColor => State switch
    {
        "working" => Working,
        "waiting" => Waiting,
        "done" => Done,
        _ => Idle,
    };

    public SolidColorBrush OrbBrush
    {
        get
        {
            if (!Brushes.TryGetValue(StateColor, out var brush))
            {
                brush = new SolidColorBrush(StateColor);
                brush.Freeze();
                Brushes[StateColor] = brush;
            }
            return brush;
        }
    }

    public string StateLabel => State switch
    {
        "working" => "Trabalhando",
        "waiting" => "Aguardando você",
        "done" => "Concluído",
        _ => "Ocioso",
    };

    public string Elapsed
    {
        get
        {
            var span = (State == "working" ? DateTime.Now : UpdatedAt) - StartedAt;
            return span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes:00}m"
                 : span.TotalMinutes >= 1 ? $"{span.Minutes}m {span.Seconds:00}s"
                 : $"{span.Seconds}s";
        }
    }

    public void Update(string state, string? detail)
    {
        if (state == "working" && !IsActive) StartedAt = DateTime.Now;
        State = state;
        if (!string.IsNullOrEmpty(detail)) Detail = detail;
        UpdatedAt = DateTime.Now;
        Raise(null);
    }

    public void Tick() => Raise(nameof(Elapsed));

    public ObservableCollection<AgentStep> Steps { get; } = [];
    public string FileName { get; private set; } = "";
    public IReadOnlyList<DiffLine> DiffLines { get; private set; } = [];
    public bool HasDiff => DiffLines.Count > 0;

    /// <summary>Keeps the last few step kinds (Read, Edit, Terminal…) and the latest edit's diff.</summary>
    public void Record(string? step, string? file, string? diff)
    {
        if (State == "done") step = "done";
        if (step != null)
        {
            var last = Steps.LastOrDefault();
            if (last?.Kind == "done" && step != "done") Steps.Clear();
            last = Steps.LastOrDefault();
            if (last?.Kind != step)
            {
                if (last != null) last.IsCurrent = false;
                Steps.Add(new AgentStep(step) { IsCurrent = step != "done" });
                while (Steps.Count > 4) Steps.RemoveAt(0);
            }
        }
        if (step == "edit" && !string.IsNullOrEmpty(file))
        {
            FileName = System.IO.Path.GetFileName(file);
            DiffLines = diff?.Split('\n').Where(l => l.Length > 0).Select(l => new DiffLine(l[1..], l[0] == '+')).ToList() ?? [];
        }
        Raise(null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record DiffLine(string Text, bool Added)
{
    public string Sign => Added ? "+" : "−";
}

public sealed class AgentStep(string kind) : INotifyPropertyChanged
{
    bool _current;

    public string Kind { get; } = kind;

    public string Label => Kind switch
    {
        "read" => "Leitura",
        "edit" => "Edição",
        "run" => "Terminal",
        "search" => "Busca",
        "web" => "Web",
        "task" => "Subagente",
        "done" => "Concluído",
        _ => "Pensando",
    };

    public bool IsCurrent
    {
        get => _current;
        set
        {
            _current = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public static class ApprovalRules
{
    // What the island's approval card can show whole (3 wrapped lines). Anything longer, or on several lines,
    // could hide part of what Allow would run, so the island only offers Deny and the terminal asks as usual.
    public const int IslandCommandLimit = 120;

    public static bool IslandCanAllow(string command) =>
        command.Length <= IslandCommandLimit && command.IndexOfAny(['\r', '\n']) < 0;

    /// <summary>"Sempre" on the island: the same agent and exactly the same shell command ("$ …"), one the island could show
    /// whole. Never for an edit or another tool: what they show is a summary (the file), not what would change.</summary>
    public static bool CanAlwaysAllow(string command) => command.StartsWith("$ ", StringComparison.Ordinal) && IslandCanAllow(command);

    public static bool AlwaysAllows(IEnumerable<AlwaysAllowRule> rules, string agent, string command) =>
        CanAlwaysAllow(command) && rules.Any(r => r.Agent == agent && r.Command == command);
}

/// <summary>When the island suggests a break, and how it says how long.</summary>
public static class BreakRules
{
    /// <summary>Five minutes away from mouse and keyboard (or a locked screen) count as a break.</summary>
    public static readonly TimeSpan Counts = TimeSpan.FromMinutes(5);
    /// <summary>"Depois": asked again this much later.</summary>
    public static readonly TimeSpan Snooze = TimeSpan.FromMinutes(20);

    /// <summary>When the person's current stretch at the PC started: reset by a break (idle or locked), kept otherwise.</summary>
    public static DateTime? ActiveSince(DateTime? since, DateTime now, TimeSpan idle, bool locked) =>
        locked || idle >= Counts ? null : since ?? now;

    public static bool Due(TimeSpan active, int afterMinutes, DateTime now, DateTime askedAt) =>
        afterMinutes > 0 && active >= TimeSpan.FromMinutes(afterMinutes) && now - askedAt >= Snooze;

    public static string Label(TimeSpan active) =>
        active.TotalMinutes < 60 ? $"{(int)active.TotalMinutes} min" : $"{(int)active.TotalHours} h{active.Minutes:00}";
}

/// <summary>Searching the Jarvis conversation: case and accents don't matter ("RECEITA" finds "receita", "musica" finds "música").</summary>
public static class ChatSearch
{
    static readonly System.Globalization.CompareInfo Compare = System.Globalization.CultureInfo.InvariantCulture.CompareInfo;
    const System.Globalization.CompareOptions Loose = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;

    public static bool Matches(string text, string query) => Compare.IndexOf(text, query.Trim(), Loose) >= 0;

    /// <summary>The messages to show for <paramref name="query"/>: each match brings its pair along (the question with its answer).</summary>
    public static SortedSet<int> Find(IReadOnlyList<(bool User, string Text)> turns, string query)
    {
        var keep = new SortedSet<int>();
        if (query.Trim().Length == 0) return keep;
        for (var i = 0; i < turns.Count; i++)
            if (Matches(turns[i].Text, query))
            {
                keep.Add(i);
                var pair = turns[i].User ? i + 1 : i - 1;
                if (pair >= 0 && pair < turns.Count) keep.Add(pair);
            }
        return keep;
    }
}

/// <summary>The shared approval clocks, in one place: the hook waits for Allow/Deny, the island keeps the card a
/// little less, and Claude Code's hook timeout covers both. Change one number here, not four files.</summary>
public static class ApprovalTiming
{
    /// <summary>How long a hook process waits for Allow/Deny on the island or the phone before giving up.</summary>
    public static readonly TimeSpan DecisionWait = TimeSpan.FromSeconds(55);
    /// <summary>How long the island keeps an approval card: below <see cref="DecisionWait"/>, so the card can't
    /// still be up after the hook already fell back to the terminal.</summary>
    public static readonly TimeSpan IslandWait = TimeSpan.FromSeconds(54);
    /// <summary>The "timeout" written into Claude Code's settings.json: above <see cref="DecisionWait"/> so the
    /// island's answer always lands before the hook is killed.</summary>
    public const int HookTimeoutSeconds = 60;
}

/// <summary>Damped spring used to animate the island's size.</summary>
sealed class Spring(double value)
{
    public double Value = value;
    public double Target = value;
    public double Velocity;
    public double Stiffness = 300;
    public double Damping = 26;

    public bool Settled => Math.Abs(Target - Value) < 0.2 && Math.Abs(Velocity) < 1.5;

    public void Step(double dt)
    {
        const double h = 1 / 480.0;
        while (dt > 0)
        {
            var s = Math.Min(h, dt);
            Velocity += (Stiffness * (Target - Value) - Damping * Velocity) * s;
            Value += Velocity * s;
            dt -= s;
        }
    }

    public void Snap()
    {
        Value = Target;
        Velocity = 0;
    }
}

static class ColorUtil
{
    /// <summary>A vivid, light accent sampled from album art.</summary>
    public static Color Accent(BitmapSource source)
    {
        try
        {
            BitmapSource small = source.PixelWidth > 24
                ? new TransformedBitmap(source, new ScaleTransform(24.0 / source.PixelWidth, 24.0 / source.PixelHeight))
                : source;
            var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            bgra.CopyPixels(px, stride, 0);

            double r = 0, g = 0, b = 0, total = 0;
            for (var i = 0; i < px.Length; i += 4)
            {
                double B = px[i] / 255.0, G = px[i + 1] / 255.0, R = px[i + 2] / 255.0;
                double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
                var sat = max <= 0 ? 0 : (max - min) / max;
                var weight = 0.03 + sat * sat * max;
                r += R * weight; g += G * weight; b += B * weight; total += weight;
            }
            ToHsv(r / total, g / total, b / total, out var hue, out var s, out var v);
            if (s < 0.12) return Color.FromRgb(0xE5, 0xE5, 0xEA);
            return FromHsv(hue, Math.Clamp(s * 1.25, 0.35, 0.8), Math.Max(v, 0.9));
        }
        catch { return Services.MediaService.DefaultAccent; }
    }

    static void ToHsv(double r, double g, double b, out double h, out double s, out double v)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max;
        s = max <= 0 ? 0 : d / max;
        if (d <= 0) { h = 0; return; }
        h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        if (h < 0) h += 360;
    }

    static Color FromHsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}

/// <summary>Playlist item for the media page selector.</summary>
public sealed class PlaylistItem(string name, string? id, bool isCurrent)
{
    public string Name { get; } = name;
    public string? Id { get; } = id;
    public bool IsCurrent { get; } = isCurrent;
}

/// <summary>Saved playlist setting for persistence.</summary>
public sealed class PlaylistSetting
{
    public string Name { get; set; } = "";
    public string? Id { get; set; }

    public PlaylistSetting() { }
    public PlaylistSetting(string name, string? id)
    {
        Name = name;
        Id = id;
    }
}
