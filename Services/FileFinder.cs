using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// "Acha aquele PDF de anatomia que baixei semana passada": files in the person's own folders (Desktop, Documents,
/// Downloads, Pictures, Videos, Music, OneDrive) by words of the name, a kind and a period. Names only, never contents;
/// program folders (node_modules, .git, AppData…) are skipped and the walk has a time limit.
/// </summary>
public static class FileFinder
{
    public sealed record Hit(string Path, DateTime Modified, long Bytes);

    static readonly Dictionary<string, string[]> Kinds = new()
    {
        ["pdf"] = [".pdf"],
        ["documento"] = [".doc", ".docx", ".odt", ".rtf", ".txt", ".md", ".pdf"],
        ["planilha"] = [".xls", ".xlsx", ".xlsm", ".csv", ".ods"],
        ["apresentacao"] = [".ppt", ".pptx", ".odp", ".key"],
        ["imagem"] = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".bmp"],
        ["video"] = [".mp4", ".mkv", ".mov", ".avi", ".webm", ".wmv"],
        ["audio"] = [".mp3", ".wav", ".m4a", ".ogg", ".flac", ".aac", ".opus"],
        ["compactado"] = [".zip", ".rar", ".7z", ".tar", ".gz"],
        ["instalador"] = [".exe", ".msi", ".msix", ".apk"],
    };

    // words people say that aren't part of a file name
    static readonly HashSet<string> Filler =
    [
        "a", "o", "as", "os", "de", "da", "do", "das", "dos", "e", "em", "no", "na", "nos", "nas", "um", "uma", "que", "pra", "para",
        "com", "meu", "minha", "meus", "minhas", "aquele", "aquela", "esse", "essa", "este", "esta", "arquivo", "arquivos", "acha",
        "achar", "procura", "procurar", "encontra", "baixei", "baixado", "salvei", "fiz", "sobre", "eu", "ele", "ela", "voce", "vc", "me",
        "baixou", "salvou", "exportei", "exportou", "tinha", "tem", "ai", "la", "aqui", "onde", "cade", "qual",
    ];

    static readonly HashSet<string> SkipFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".svn", "bin", "obj", "AppData", "$RECYCLE.BIN", ".vs", ".vscode", ".gradle", ".idea", "build", "dist",
        "packages", "__pycache__", ".cache", "venv", ".venv", "site-packages", "System Volume Information",
    };

    public const int MaxDepth = 7;
    public const int MaxEntries = 300_000;

    /// <summary>The person's folders that exist (OneDrive ones too), without repeats.</summary>
    public static IReadOnlyList<string> DefaultRoots()
    {
        var roots = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            DownloadWatch.Folder,
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        };
        foreach (var name in new[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } od) roots.Add(od);
        // a folder inside another (Documents inside OneDrive) is walked once
        var existing = roots.Where(r => r.Length > 0 && Directory.Exists(r)).Select(r => r.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return existing.Where(r => !existing.Any(o => o != r && r.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>The extensions for a kind ("pdf", "planilha", "vídeo"…) or an extension itself ("docx"); null when not a kind.</summary>
    public static string[]? KindExtensions(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return null;
        var k = Watchers.Plain(kind).TrimStart('.');
        if (Kinds.TryGetValue(k, out var list)) return list;
        // plurals and near words: "planilhas", "fotos", "videos", "apresentações", "documentos", "word", "excel"
        k = k switch
        {
            "foto" or "fotos" or "imagens" or "print" or "prints" or "figura" => "imagem",
            "videos" or "filme" or "filmes" or "gravacao" => "video",
            "musica" or "musicas" or "audios" or "som" => "audio",
            "planilhas" or "excel" => "planilha",
            "apresentacoes" or "slides" or "powerpoint" => "apresentacao",
            "documentos" or "word" or "texto" or "textos" => "documento",
            "pdfs" => "pdf",
            "zip" or "zips" => "compactado",
            _ => k,
        };
        if (Kinds.TryGetValue(k, out list)) return list;
        return Regex.IsMatch(k, @"^[a-z0-9]{1,5}$") ? ["." + k] : null;
    }

    /// <summary>"hoje", "ontem", "esta semana", "semana passada", "este mês", "mês passado", "últimos 10 dias", "ano passado";
    /// (null, null) for nothing said, null when it isn't understood.</summary>
    public static (DateTime? From, DateTime? To)? Period(string? text, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        var t = Watchers.Plain(text);
        var today = now.Date;
        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)); // Monday
        var monthStart = new DateTime(today.Year, today.Month, 1);
        if (Regex.Match(t, @"(?:ultim[oa]s?\s+)?(\d{1,3})\s+dias?") is { Success: true } days)
            return (today.AddDays(-int.Parse(days.Groups[1].Value)), null);
        if (t.Contains("anteontem")) return (today.AddDays(-2), today.AddDays(-1));
        if (t.Contains("ontem")) return (today.AddDays(-1), today);
        if (t.Contains("hoje")) return (today, null);
        if (t.Contains("semana passada") || t.Contains("ultima semana")) return (weekStart.AddDays(-7), weekStart);
        if (Regex.IsMatch(t, @"\bsemana\b")) return (weekStart, null);
        if (t.Contains("mes passado") || t.Contains("ultimo mes")) return (monthStart.AddMonths(-1), monthStart);
        if (Regex.IsMatch(t, @"\bmes\b")) return (monthStart, null);
        if (t.Contains("ano passado")) return (new DateTime(today.Year - 1, 1, 1), new DateTime(today.Year, 1, 1));
        if (Regex.IsMatch(t, @"\bano\b")) return (new DateTime(today.Year, 1, 1), null);
        return null;
    }

    /// <summary>The words of the name to look for ("o PDF de anatomia" → ["anatomia"] when the kind is already PDF).</summary>
    public static List<string> Words(string? query) =>
        Regex.Split(Watchers.Plain(query ?? ""), @"[^\p{L}\p{N}]+")
            .Where(w => w.Length > 1 && !Filler.Contains(w) && !IsKindWord(w))
            .Distinct()
            .ToList();

    static bool IsKindWord(string w) => Kinds.ContainsKey(w) || w is "foto" or "fotos" or "imagens" or "videos" or "planilhas" or "excel"
        or "apresentacoes" or "slides" or "powerpoint" or "documentos" or "word" or "pdfs" or "musica" or "musicas" or "zip";

    /// <summary>The best files: every word in the name (or the folder path), newest first; at most <paramref name="max"/>.</summary>
    public static List<Hit> Find(IEnumerable<string> roots, string? query, string? kind, DateTime? from, DateTime? to, int max = 8,
        TimeSpan? budget = null)
    {
        var words = Words(query);
        var extensions = KindExtensions(kind);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var limit = budget ?? TimeSpan.FromSeconds(5);
        var found = new List<(Hit Hit, int Score)>();
        var seen = 0;
        foreach (var root in roots)
        {
            var stack = new Stack<(string Dir, int Depth)>();
            stack.Push((root, 0));
            while (stack.Count > 0 && seen < MaxEntries && clock.Elapsed < limit)
            {
                var (dir, depth) = stack.Pop();
                IEnumerable<FileSystemInfo> entries;
                try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System }); }
                catch { continue; }
                var dirPlain = Watchers.Plain(Path.GetRelativePath(root, dir));
                try
                {
                    foreach (var entry in entries)
                    {
                        if (++seen >= MaxEntries) break;
                        if (entry is DirectoryInfo sub)
                        {
                            if (depth < MaxDepth && !SkipFolders.Contains(sub.Name) && !sub.Name.StartsWith('.')
                                && !sub.Attributes.HasFlag(FileAttributes.ReparsePoint))
                                stack.Push((sub.FullName, depth + 1));
                            continue;
                        }
                        if (entry is not FileInfo file) continue;
                        if (extensions != null && !extensions.Contains(file.Extension.ToLowerInvariant())) continue;
                        if (DownloadWatch.IsPartial(file.Name)) continue;
                        var modified = file.LastWriteTime;
                        if (from is { } f && modified < f || to is { } t && modified >= t) continue;
                        var name = Watchers.Plain(Path.GetFileNameWithoutExtension(file.Name));
                        var score = 0;
                        var all = true;
                        foreach (var word in words)
                        {
                            if (name.Contains(word)) score += 2;
                            else if (dirPlain.Contains(word)) score += 1;
                            else { all = false; break; }
                        }
                        if (!all) continue;
                        found.Add((new Hit(file.FullName, modified, file.Length), score));
                    }
                }
                catch { }
            }
        }
        return found.OrderByDescending(f => f.Score).ThenByDescending(f => f.Hit.Modified).Take(max).Select(f => f.Hit).ToList();
    }
}
