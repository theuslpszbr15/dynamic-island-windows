namespace DynamicIsland.Services;

/// <summary>The crash dumps .NET writes when the island dies of something it can't catch (see Program.Main): the newest
/// few are kept, and the next start says in the log that the last run crashed.</summary>
public static class CrashDumps
{
    public const int Keep = 3;

    public static string Folder => Path.Combine(IslandSettings.Folder, "crash");

    /// <summary>Removes all but the newest <see cref="Keep"/> dumps; returns the dumps written after <paramref name="sinceUtc"/>.</summary>
    public static IReadOnlyList<string> Tidy(string folder, DateTime sinceUtc)
    {
        if (!Directory.Exists(folder)) return [];
        var dumps = new DirectoryInfo(folder).GetFiles("*.dmp").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        foreach (var old in dumps.Skip(Keep))
            try { old.Delete(); } catch { }
        return dumps.Take(Keep).Where(f => f.LastWriteTimeUtc > sinceUtc).Select(f => f.FullName).ToList();
    }

    /// <summary>At start: a dump newer than the previous start means the island crashed; it goes to the log.</summary>
    public static void Report()
    {
        try
        {
            var mark = Path.Combine(Folder, "ultimo-inicio.txt");
            var since = File.Exists(mark) ? File.GetLastWriteTimeUtc(mark) : DateTime.UtcNow;
            foreach (var dump in Tidy(Folder, since))
                Log.Error("Crash", new Exception($"a ilha fechou sozinha na última vez; detalhes salvos em {dump}"));
            Directory.CreateDirectory(Folder);
            File.WriteAllText(mark, DateTime.Now.ToString("O"));
        }
        catch (Exception ex) { Log.Warn("CrashDumps", ex.Message); }
    }
}
