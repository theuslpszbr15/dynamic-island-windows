using System.Globalization;
using DynamicIsland.Services;

namespace DynamicIsland;

// "Bom dia": the first time the person is at the PC each morning (5h to noon), a card with the weather, the day's
// meetings and the open tasks; "Ouvir" reads it out. Once a day.
public partial class IslandWindow
{
    IslandSettings IJarvisHost.Settings => _settings;

    bool IJarvisHost.Confirm(string title, string message) => DarkDialog.Ask(null, title, message, "Permitir", "Não");

    /// <summary>Every minute: what Jarvis was asked to do at this time ("lembrar" shows and says it, "pedir" asks Jarvis).</summary>
    void RunSchedules()
    {
        if (SnapshotMode || _settings.Schedules.Count == 0) return;
        var now = DateTime.Now;
        var changed = false;
        foreach (var s in _settings.Schedules.ToList())
        {
            if (!Schedules.Due(s, now)) continue;
            // Jarvis busy with something else: the next minute tries again
            if (s.Kind == "pedir" && (JarvisState == "Pensando…" || ComputerBusy)) continue;
            s.LastRun = now.ToString("yyyy-MM-dd");
            changed = true;
            if (s.Kind == "pedir")
            {
                ShowInfo("\uE823", "Agendado", Preview(s.Text), glyphColor: JarvisColor, seconds: 4);
                _ = AskJarvisAsync(s.Text);
            }
            else
            {
                ShowCard(null, "Lembrete", "Jarvis", s.Text, seconds: 12, glyph: "\uEA8F");
                _phone?.PublishNotification("Jarvis", "Lembrete", s.Text);
                if (_settings.JarvisSpeak && Jarvis.CanSpeak) _ = Jarvis.SpeakAsync(s.Text);
            }
        }
        changed |= _settings.Schedules.RemoveAll(s => Schedules.Finished(s, now)) > 0;
        if (changed) _settings.Save();
    }

    void CheckMorning()
    {
        if (!_settings.MorningBrief || SnapshotMode || _fullscreen) return;
        var now = DateTime.Now;
        var today = now.ToString("yyyy-MM-dd");
        if (_settings.MorningShown == today || now.Hour is < 5 or >= 12) return;
        // only when someone is really there (unlocked, just used the mouse or keyboard)
        if (Native.IsInputDesktopLocked() || Native.IdleTime() > TimeSpan.FromMinutes(1)) return;
        _settings.MorningShown = today;
        _settings.Save();
        _ = ShowMorningAsync();
    }

    async Task ShowMorningAsync()
    {
        if ((_weather == null || DateTime.Now - _weatherAt > TimeSpan.FromMinutes(30)) && !SnapshotMode)
            try
            {
                _weather = await WeatherService.GetAsync();
                _weatherAt = DateTime.Now;
            }
            catch { }
        var (line, spoken) = Morning(_settings.JarvisUserName, DateTime.Now, _weather, _events, _settings.Tasks.Where(t => !t.Done).Select(t => t.Text).ToList());
        var actions = new List<CardAction>();
        if (Jarvis.CanSpeak) actions.Add(new("\uE767", "Ouvir", () => _ = Jarvis.SpeakAsync(spoken), Primary: true));
        actions.Add(new("\uE787", "Agenda", () => { SetExpanded(true, PageCalendar); ScheduleClose(10); }));
        ShowActions(spoken[..spoken.IndexOf('.')], line, actions, glyph: "\uE706", seconds: 20, pet: PetView.Mood.Happy);
    }

    /// <summary>The morning summary: one short line for the card and the whole thing to be read aloud.</summary>
    internal static (string Line, string Spoken) Morning(string name, DateTime now, WeatherNow? weather, IReadOnlyList<CalendarEvent> events,
        IReadOnlyList<string> tasks)
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        name = name.Trim();
        var parts = new List<string>();
        var spoken = new List<string> { $"Bom dia{(name.Length > 0 ? ", " + name : "")}. Hoje é {now.ToString("dddd, d 'de' MMMM", pt)}." };
        if (weather != null)
        {
            parts.Add($"{weather.TempC}° {weather.Description.ToLower(pt)}");
            spoken.Add($"Agora faz {weather.TempC} graus, {weather.Description.ToLower(pt)}, com máxima de {weather.MaxC}.");
        }
        var todays = events.Where(e => e.Start.Date == now.Date && e.End > now).OrderBy(e => e.Start).ToList();
        if (todays.Count > 0)
        {
            parts.Add(todays.Count == 1 ? $"{todays[0].Title} às {todays[0].Start:HH:mm}" : $"{todays.Count} compromissos, o 1º às {todays[0].Start:HH:mm}");
            spoken.Add(todays.Count == 1 ? $"Você tem {todays[0].Title} às {todays[0].Start:H'h'mm}."
                : $"Você tem {todays.Count} compromissos: " + string.Join(", ", todays.Take(3).Select(e => $"{e.Title} às {e.Start:H'h'mm}")) + ".");
        }
        else spoken.Add("Nenhum compromisso na agenda hoje.");
        if (tasks.Count > 0)
        {
            parts.Add(tasks.Count == 1 ? "1 tarefa" : $"{tasks.Count} tarefas");
            spoken.Add(tasks.Count == 1 ? $"E uma tarefa aberta: {tasks[0]}."
                : $"E {tasks.Count} tarefas abertas, começando por {tasks[0]}.");
        }
        return (parts.Count > 0 ? string.Join(" · ", parts) : "Nada na agenda hoje. Bom dia!", string.Join(" ", spoken).Replace("h00", "h"));
    }
}
