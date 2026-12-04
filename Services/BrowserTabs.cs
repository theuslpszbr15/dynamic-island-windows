using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace DynamicIsland.Services;

/// <summary>Finds the tab that is playing sound in a browser, through UI Automation (call off the UI thread).</summary>
public static partial class BrowserTabs
{
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "opera", "vivaldi", "firefox",
    };

    // Chromium appends this to the accessible name of a tab that is making sound.
    static readonly string[] AudioMarkers =
    [
        " - Reprodução de áudio", " - Audio playing", " - Reproduciendo audio", " - Áudio em reprodução",
    ];

    [GeneratedRegex(@"^(Uso( elevado)? da memória em|(High )?[Mm]emory usage (in|-))\s+")]
    private static partial Regex MemoryPrefix();

    [GeneratedRegex(@":\s*[\d.,]+\s*[KMG]B$")]
    private static partial Regex MemorySuffix();

    public static bool IsBrowser(string processName) => Browsers.Contains(processName);

    /// <summary>The address in a browser window's address bar (http/https only), or null.</summary>
    public static string? AddressOf(IntPtr window)
    {
        try
        {
            var edits = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            foreach (AutomationElement edit in edits)
            {
                if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern)) continue;
                var value = ((ValuePattern)pattern).Current.Value?.Trim() ?? "";
                if (value.Length == 0 || value.Contains(' ')) continue;
                if (!value.StartsWith("http", StringComparison.OrdinalIgnoreCase)) value = "https://" + value;
                if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Contains('.'))
                    return uri.AbsoluteUri;
            }
        }
        catch { }
        return null;
    }

    /// <summary>The browser windows, front-most first (the window the person was on comes first when it is one).</summary>
    public static IEnumerable<IntPtr> Windows(IntPtr preferred)
    {
        if (preferred != IntPtr.Zero && IsBrowser(ProcessName(preferred))) yield return preferred;
        foreach (var name in Browsers)
            foreach (var process in Process.GetProcessesByName(name))
                foreach (var hwnd in Native.TopLevelWindows(process.Id))
                    if (hwnd != preferred && Native.IsWindowVisibleNow(hwnd)) yield return hwnd;
    }

    static string ProcessName(IntPtr window)
    {
        try { using var p = Process.GetProcessById(Native.ProcessOf(window)); return p.ProcessName; }
        catch { return ""; }
    }

    [GeneratedRegex(@"<(head|title|script|style|noscript|svg|nav|footer|header)[\s\S]*?</\1>", RegexOptions.IgnoreCase)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    /// <summary>The readable text of a page's HTML, squeezed.</summary>
    public static string PageText(string html)
    {
        var title = Regex.Match(html, @"<title[^>]*>([\s\S]*?)</title>", RegexOptions.IgnoreCase).Groups[1].Value;
        var text = Tag().Replace(Hidden().Replace(html, " "), " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"\s+", " ").Trim();
        title = System.Net.WebUtility.HtmlDecode(Regex.Replace(title, @"\s+", " ")).Trim();
        return title.Length > 0 && !text.StartsWith(title, StringComparison.Ordinal) ? title + ". " + text : text;
    }

    public static string? PlayingTabTitle(string processName)
    {
        try
        {
            var condition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem);
            foreach (var process in Process.GetProcessesByName(processName))
            {
                foreach (var hwnd in Native.TopLevelWindows(process.Id))
                {
                    foreach (AutomationElement tab in AutomationElement.FromHandle(hwnd).FindAll(TreeScope.Descendants, condition))
                    {
                        var name = tab.Current.Name ?? "";
                        foreach (var marker in AudioMarkers)
                        {
                            var at = name.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                            if (at <= 0) continue;
                            var title = MemorySuffix().Replace(MemoryPrefix().Replace(name[..at], ""), "").Trim();
                            if (title.Length > 0) return title;
                        }
                    }
                }
            }
        }
        catch { }
        return null;
    }
}
