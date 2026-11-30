using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>"Me avisa quando terminar": a program that closes, the downloads that finish, or a file that stops growing.</summary>
public sealed class JarvisWatch
{
    public required string Kind { get; init; } // processo | download | arquivo
    public required string Target { get; init; }
    public required string Label { get; init; }
    public required DateTime Started { get; init; }
    public HashSet<int> Pids { get; init; } = [];
    public HashSet<string> Pending { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public long LastSize { get; set; } = -1;
    public DateTime LastChange { get; set; }
}

/// <summary>What the watches look at; the tests give a fake one.</summary>
public interface IWatchProbe
{
    IReadOnlyList<(int Pid, string Name, string Title)> Processes();
    bool Alive(int pid);
    IReadOnlyList<string> PendingDownloads();
    string? NewestDownload(DateTime since);
    long? FileSize(string path);
}

public static class Watchers
{
    public const int Max = 5;
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(12);
    /// <summary>A file counts as ready when its size hasn't changed for this long.</summary>
    public static readonly TimeSpan Settled = TimeSpan.FromSeconds(20);

    /// <summary>A new watch, or null and what to tell the person.</summary>
    public static (JarvisWatch? Watch, string Message) Start(string kind, string target, string? label, IWatchProbe probe, DateTime now)
    {
        target = target.Trim().Trim('"');
        switch (kind)
        {
            case "processo":
            {
                var name = Plain(Path.GetFileNameWithoutExtension(target));
                if (name.Length < 2) return (null, "Diga o nome do programa que vai terminar (ex.: ffmpeg, Premiere, node).");
                var found = probe.Processes()
                    .Where(p => Plain(p.Name) == name || (name.Length >= 3 && (Plain(p.Name).Contains(name) || Plain(p.Title).Contains(name))))
                    .ToList();
                if (found.Count == 0)
                    return (null, $"Não achei nenhum programa \"{target}\" rodando agora. Peça o nome como aparece no Gerenciador de Tarefas.");
                var names = string.Join(", ", found.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
                return (new JarvisWatch
                {
                    Kind = kind, Target = target, Label = Label(label, names), Started = now, Pids = [.. found.Select(p => p.Pid)],
                }, $"Vou avisar na ilha e no celular quando {names} fechar ({found.Count} processo{(found.Count > 1 ? "s" : "")}).");
            }
            case "download":
            {
                var pending = probe.PendingDownloads();
                if (pending.Count == 0) return (null, "Não vejo nenhum download em andamento na pasta Downloads agora.");
                var names = string.Join(", ", pending.Select(DownloadName).Take(3));
                return (new JarvisWatch
                {
                    Kind = kind, Target = DownloadWatch.Folder, Label = Label(label, "o download"), Started = now, Pending = new(pending, StringComparer.OrdinalIgnoreCase),
                }, $"Vou avisar na ilha e no celular quando terminar: {names}.");
            }
            case "arquivo":
            {
                if (!Path.IsPathFullyQualified(target)) return (null, "Preciso do caminho completo do arquivo (ex.: C:\\Users\\voce\\Videos\\render.mp4).");
                var size = probe.FileSize(target) ?? -1;
                return (new JarvisWatch
                {
                    Kind = kind, Target = target, Label = Label(label, Path.GetFileName(target)), Started = now, LastSize = size, LastChange = now,
                }, size < 0
                    ? $"Vou avisar quando {Path.GetFileName(target)} aparecer e parar de crescer."
                    : $"Vou avisar quando {Path.GetFileName(target)} parar de crescer (pronto).");
            }
            default:
                return (null, "Tipo desconhecido: use processo, download ou arquivo.");
        }
    }

    /// <summary>Both watch the same program, downloads or file.</summary>
    public static bool Same(JarvisWatch a, JarvisWatch b) => a.Kind == b.Kind && a.Kind switch
    {
        "processo" => a.Pids.Overlaps(b.Pids),
        "download" => a.Pending.Overlaps(b.Pending),
        _ => string.Equals(a.Target, b.Target, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>What to tell the person when it is over, or null while it is still going.</summary>
    public static string? Tick(JarvisWatch watch, IWatchProbe probe, DateTime now)
    {
        if (now - watch.Started > GiveUpAfter) return $"Parei de vigiar {watch.Label}: já passou de 12 horas.";
        switch (watch.Kind)
        {
            case "processo":
                return watch.Pids.Any(probe.Alive) ? null : $"Terminou: {watch.Label} fechou.";
            case "download":
            {
                var pending = probe.PendingDownloads();
                if (watch.Pending.Any(p => pending.Contains(p, StringComparer.OrdinalIgnoreCase))) return null;
                return probe.NewestDownload(watch.Started) is { } file
                    ? $"Download concluído: {Path.GetFileName(file)}."
                    : "O download saiu da lista (terminou ou foi cancelado).";
            }
            case "arquivo":
            {
                var size = probe.FileSize(watch.Target);
                if (size is not { } bytes) return null;
                if (bytes != watch.LastSize)
                {
                    watch.LastSize = bytes;
                    watch.LastChange = now;
                    return null;
                }
                return bytes > 0 && now - watch.LastChange >= Settled ? $"Pronto: {watch.Label} ({Size(bytes)})." : null;
            }
            default:
                return "";
        }
    }

    static string Label(string? label, string fallback) => string.IsNullOrWhiteSpace(label) ? fallback : label.Trim();

    static string DownloadName(string partial) => DownloadWatch.FinalName(partial) is { Length: > 0 } name ? name : "um arquivo";

    internal static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", PtBr) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", PtBr) + " MB",
        _ => $"{Math.Max(1, bytes / 1024)} KB",
    };

    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    internal static string Plain(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString().Trim();
    }
}

/// <summary>The real PC: running processes, the Downloads folder, files on disk.</summary>
public sealed class SystemWatchProbe : IWatchProbe
{
    public IReadOnlyList<(int Pid, string Name, string Title)> Processes()
    {
        var list = new List<(int, string, string)>();
        var self = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id == self || p.Id == 0) continue;
                string title;
                try { title = p.MainWindowTitle; } catch { title = ""; }
                list.Add((p.Id, p.ProcessName, title));
            }
        }
        return list;
    }

    public bool Alive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch { return false; }
    }

    public IReadOnlyList<string> PendingDownloads()
    {
        try { return Directory.EnumerateFiles(DownloadWatch.Folder).Where(DownloadWatch.IsPartial).ToList(); }
        catch { return []; }
    }

    public string? NewestDownload(DateTime since)
    {
        try
        {
            return new DirectoryInfo(DownloadWatch.Folder).EnumerateFiles()
                .Where(f => !DownloadWatch.IsPartial(f.FullName) && f.LastWriteTime >= since.AddSeconds(-5))
                .OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName;
        }
        catch { return null; }
    }

    public long? FileSize(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : null;
        }
        catch { return null; }
    }
}
