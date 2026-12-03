using System.Diagnostics;

namespace DynamicIsland.Services;

/// <summary>Files Jarvis hands over ("📎 path" lines at the end of an answer): pictures get a preview, a click opens them.
/// A program or script is never run from there (the answer's text comes from the model): its folder opens instead.</summary>
public static class SentFiles
{
    static readonly HashSet<string> Pictures = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];
    static readonly HashSet<string> Runnable =
    [
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".scr", ".hta",
        ".lnk", ".url", ".pif", ".cpl", ".jar", ".reg", ".appref-ms",
    ];

    /// <summary>The answer without its "📎" lines, and the files they name: only plain local paths (a \\server or device path
    /// would make Windows reach out to the network just by checking it).</summary>
    public static (string Text, List<string> Files) Split(string answer)
    {
        var lines = answer.Split('\n');
        var files = lines.Where(l => l.StartsWith(JarvisBrain.Attachment)).Select(l => l[JarvisBrain.Attachment.Length..].Trim())
            .Where(IsLocal).ToList();
        return (string.Join("\n", lines.Where(l => !l.StartsWith(JarvisBrain.Attachment))).TrimEnd(), files);
    }

    /// <summary>"C:\…" style: a drive letter and no \\ prefix.</summary>
    public static bool IsLocal(string path) =>
        path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' && !path.Contains("..");

    public static bool IsPicture(string path) => Pictures.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static bool IsRunnable(string path) => Runnable.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static void Open(string path)
    {
        try
        {
            if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
            else if (!File.Exists(path)) return;
            else if (IsRunnable(path)) ShowInFolder(path);
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("SentFiles", ex.Message); }
    }

    public static void ShowInFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select," + path }, UseShellExecute = false }); }
        catch (Exception ex) { Log.Warn("SentFiles", ex.Message); }
    }
}
