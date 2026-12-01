using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// "Acha o arquivo que fala de férias": files by what is written inside. Windows' search index first (it reads PDF,
/// Word, Excel, e-mails… and is instant); then a direct look into the text files and .docx the index doesn't have.
/// Only the person's own folders; nothing leaves the PC.
/// </summary>
public static class ContentSearch
{
    static readonly HashSet<string> Readable = [".txt", ".md", ".csv", ".log", ".json", ".xml", ".html", ".htm", ".docx", ".odt", ".rtf", ".ini"];
    const int MaxRead = 2 * 1024 * 1024, MaxFiles = 600;

    /// <summary>The words to look for inside, with their accents (the index wants them as written); no punctuation, so
    /// they can go into the index's query.</summary>
    public static List<string> Terms(string text) =>
        Regex.Split(text.ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 1).Distinct().Take(6).ToList();

    public static List<FileFinder.Hit> Find(IReadOnlyList<string> roots, string content, string? nameWords, string? kind, DateTime? from, DateTime? to,
        bool useIndex = true, int max = 8)
    {
        var terms = Terms(content);
        if (terms.Count == 0) return [];
        var extensions = FileFinder.KindExtensions(kind);
        var names = FileFinder.Words(nameWords);
        bool Wanted(string path, DateTime modified) =>
            (extensions == null || extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
            && (from is not { } f || modified >= f) && (to is not { } t || modified < t)
            && names.All(w => Watchers.Plain(Path.GetFileNameWithoutExtension(path)).Contains(w));
        var hits = new List<FileFinder.Hit>();
        if (useIndex)
            try { hits.AddRange(Indexed(terms, roots).Where(h => Wanted(h.Path, h.Modified))); }
            catch (Exception ex) { Log.Warn("ContentSearch", "índice do Windows: " + ex.Message); }
        if (hits.Count < max)
        {
            var seen = hits.Select(h => h.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var candidates = FileFinder.Find(roots, nameWords, kind, from, to, max: MaxFiles, budget: TimeSpan.FromSeconds(4))
                .Where(h => Readable.Contains(Path.GetExtension(h.Path).ToLowerInvariant()) && h.Bytes <= MaxRead && !seen.Contains(h.Path));
            foreach (var hit in candidates)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(6) || hits.Count >= max) break;
                if (Text(hit.Path) is { } text && Contains(text, terms)) hits.Add(hit);
            }
        }
        return hits.Take(max).ToList();
    }

    /// <summary>Every term is in the text (accents and case don't matter).</summary>
    public static bool Contains(string text, IReadOnlyList<string> terms)
    {
        var plain = Watchers.Plain(text);
        return terms.All(t => plain.Contains(Watchers.Plain(t)));
    }

    /// <summary>The words of a text file or a Word/LibreOffice document; null when it can't be read.</summary>
    public static string? Text(string path)
    {
        try
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is ".docx" or ".odt")
            {
                using var zip = ZipFile.OpenRead(path);
                var entry = zip.GetEntry(extension == ".docx" ? "word/document.xml" : "content.xml");
                if (entry == null || entry.Length > MaxRead * 4) return null;
                using var reader = new StreamReader(entry.Open());
                return Regex.Replace(reader.ReadToEnd(), "<[^>]+>", " ");
            }
            return File.ReadAllText(path);
        }
        catch { return null; }
    }

    /// <summary>Windows Search (the index the Start menu uses), through its OLE DB provider.</summary>
    static List<FileFinder.Hit> Indexed(IReadOnlyList<string> terms, IReadOnlyList<string> roots)
    {
        var hits = new List<FileFinder.Hit>();
        if (roots.Count == 0 || Type.GetTypeFromProgID("ADODB.Connection") is not { } adodb) return hits;
        // terms are only letters and digits (Terms), folders have their quotes doubled: nothing can break out of the query
        var contains = string.Join(" AND ", terms.Select(t => $"\"{t}*\""));
        var scope = string.Join(" OR ", roots.Select(r => $"SCOPE='file:{r.Replace("'", "''")}'"));
        // ItemUrl is the real path ("file:C:/Users/…"); ItemPathDisplay is translated ("C:\Usuários\…") and doesn't open
        var sql = "SELECT TOP 40 System.ItemUrl, System.DateModified, System.Size FROM SystemIndex " +
                  $"WHERE CONTAINS(*, '{contains}', 1046) AND ({scope}) AND System.ItemType <> 'Directory' ORDER BY System.Search.Rank DESC";
        dynamic connection = Activator.CreateInstance(adodb)!;
        try
        {
            connection.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            dynamic records = connection.Execute(sql);
            while (!(bool)records.EOF)
            {
                string url = records.Fields.Item(0).Value?.ToString() ?? "";
                var path = url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? url[5..].Replace('/', '\\') : "";
                var modified = records.Fields.Item(1).Value is DateTime d ? d : DateTime.MinValue;
                long size = records.Fields.Item(2).Value is { } s ? Convert.ToInt64(s) : 0;
                if (path.Length > 0 && File.Exists(path)) hits.Add(new FileFinder.Hit(path, modified.Kind == DateTimeKind.Utc ? modified.ToLocalTime() : modified, size));
                records.MoveNext();
            }
            records.Close();
        }
        finally { connection.Close(); }
        return hits;
    }
}
