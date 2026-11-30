using System.Globalization;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>Something Jarvis does at a set time: "lembrar" shows (and says) the text, "pedir" runs it as a request
/// to Jarvis ("abre o relatório"). <see cref="Days"/>: "todos", "uteis", "fds", days like "seg,qua,sex", or one date
/// (yyyy-MM-dd) for a single time.</summary>
public sealed class JarvisSchedule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Time { get; set; } = "09:00";
    public string Days { get; set; } = "todos";
    public string Kind { get; set; } = "lembrar";
    public string Text { get; set; } = "";
    /// <summary>The day it last ran (yyyy-MM-dd), so it runs once a day.</summary>
    public string LastRun { get; set; } = "";
}

/// <summary>A routine the person named ("modo jogo"): saying its name makes Jarvis do the steps.</summary>
public sealed class JarvisRoutine
{
    public string Name { get; set; } = "";
    public string Steps { get; set; } = "";
}

public static class Schedules
{
    public const int MaxSchedules = 30, MaxRoutines = 20;
    /// <summary>A PC that was asleep at the time still runs it if it wakes within this.</summary>
    static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
    static readonly string[] DayNames = ["dom", "seg", "ter", "qua", "qui", "sex", "sab"];

    public static bool TryTime(string text, out TimeSpan time)
    {
        time = default;
        var t = text.Trim().ToLowerInvariant().Replace("h", ":").Replace(" ", "");
        if (t.EndsWith(':')) t += "00";
        if (!t.Contains(':')) t += ":00";
        var parts = t.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m) || h is < 0 or > 23 || m is < 0 or > 59)
            return false;
        time = new TimeSpan(h, m, 0);
        return true;
    }

    /// <summary>What the model said about the days, in the stored form; null when it makes no sense.</summary>
    public static string? NormalizeDays(string text, DateTime today)
    {
        var t = Fold(text.Trim());
        if (t is "" or "todos" or "todo dia" or "todos os dias" or "diario" or "sempre") return "todos";
        if (t is "uteis" or "dias uteis" or "semana" or "seg a sex" or "segunda a sexta") return "uteis";
        if (t is "fds" or "fim de semana" or "sabado e domingo") return "fds";
        if (t is "hoje") return today.ToString("yyyy-MM-dd");
        if (t is "amanha") return today.AddDays(1).ToString("yyyy-MM-dd");
        if (DateTime.TryParseExact(t, ["yyyy-MM-dd", "dd/MM/yyyy", "dd/MM"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            if (date.Year == 1900 || t.Length == 5) date = new DateTime(today.Year, date.Month, date.Day);
            return date.Date < today ? null : date.ToString("yyyy-MM-dd");
        }
        var days = t.Replace(" e ", ",").Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Select(DayOf).OfType<string>().Distinct().ToList();
        return days.Count > 0 ? string.Join(",", DayNames.Where(days.Contains)) : null;
    }

    static readonly string[] FullDays = ["domingo", "segunda", "terca", "quarta", "quinta", "sexta", "sabado"];

    // "seg" or "segunda", "segunda-feira", "sextas": the day; anything else ("quando", "toda"): nothing
    static string? DayOf(string word)
    {
        for (var i = 0; i < 7; i++)
            if (word == DayNames[i] || word.StartsWith(FullDays[i], StringComparison.Ordinal)) return DayNames[i];
        return null;
    }

    static bool DayMatches(string days, DateTime day) => days switch
    {
        "todos" => true,
        "uteis" => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        "fds" => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
        _ when days.Length == 10 && days[4] == '-' => days == day.ToString("yyyy-MM-dd"),
        _ => days.Split(',').Contains(DayNames[(int)day.DayOfWeek]),
    };

    /// <summary>True when it should run now: its day, at or a little after its time, not run yet today.</summary>
    public static bool Due(JarvisSchedule s, DateTime now)
    {
        if (!TryTime(s.Time, out var time) || s.LastRun == now.ToString("yyyy-MM-dd") || !DayMatches(s.Days, now)) return false;
        var at = now.Date + time;
        return now >= at && now - at < Grace;
    }

    /// <summary>A single-date schedule that already ran (or whose date passed) can go.</summary>
    public static bool Finished(JarvisSchedule s, DateTime now) =>
        s.Days.Length == 10 && s.Days[4] == '-' && (string.CompareOrdinal(s.Days, now.ToString("yyyy-MM-dd")) < 0 || s.LastRun == s.Days);

    public static string Describe(JarvisSchedule s)
    {
        var when = s.Days switch
        {
            "todos" => "todo dia",
            "uteis" => "dias úteis",
            "fds" => "fim de semana",
            _ when s.Days.Length == 10 && s.Days[4] == '-' => DateTime.ParseExact(s.Days, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dd/MM"),
            _ => s.Days.Replace(",", ", "),
        };
        return $"{when} às {s.Time}: {(s.Kind == "pedir" ? "fazer" : "lembrar")} \"{s.Text}\"";
    }

    static string Fold(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c);
        return plain.ToString();
    }
}
