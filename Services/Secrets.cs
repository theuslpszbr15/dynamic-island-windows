using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>Copied text that is a key, token or password-like secret: it stays out of the clipboard history and the phone.</summary>
public static partial class Secrets
{
    [GeneratedRegex(@"^\s*(gsk_[A-Za-z0-9]{20,}|AIza[0-9A-Za-z_\-]{30,}|AQ\.[0-9A-Za-z_\-.]{20,}|github_pat_[A-Za-z0-9_]{20,}|gh[pousr]_[A-Za-z0-9]{30,}" +
        @"|sk-(or-v1-|proj-|ant-)?[A-Za-z0-9_\-]{20,}|csk-[0-9A-Za-z]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|AKIA[0-9A-Z]{16}" +
        @"|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*)\s*$")]
    private static partial Regex Pattern();

    public static bool Looks(string text) => text.Length < 8000 && Pattern().IsMatch(text);
}
