using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Jarvis's undo, the Chat search, "Sempre" on approvals, the break reminder, schedules and the morning summary,
/// and the new phone messages (battery, Ctrl+C/V, the conversation sent to the phone).</summary>
[Collection("Jarvis statics")]
public class FeatureTests
{
    internal sealed class Host : IJarvisHost
    {
        public readonly List<string> Tasks = [];
        public void Remind(double minutes, string text) { }
        public void StartTimer(int minutes) { }
        public void AddTask(string text) => Tasks.Add(text);
        public void Media(string action) { }
        public Task<bool> ConfirmScriptAsync(string description, string code) => Task.FromResult(false);
        public Task<string?> ReadScreenAsync() => Task.FromResult<string?>(null);
        public Task<System.Text.Json.Nodes.JsonArray> PluginToolsAsync() => Task.FromResult(new System.Text.Json.Nodes.JsonArray());
        public Task<string?> CallPluginAsync(string name, System.Text.Json.Nodes.JsonObject arguments) => Task.FromResult<string?>(null);
        public Task<string> UseComputerAsync(string task) => Task.FromResult("");
        public void RemoveTask(string text) => Tasks.Remove(text);
        public Task<string> FocusWindowAsync(string name) => Task.FromResult("");
        public Task<string> ShortcutAsync(string action) => Task.FromResult("");
        public Task<string?> TakeScreenshotAsync() => Task.FromResult<string?>(null);
        public string CloseApp(string name) => "";
        public string Phone(string action) => "";
        public IslandSettings Settings { get; } = new() { ReadOnly = true };
        public bool Allow = true;
        public bool Confirm(string title, string message) => Allow;
        public readonly List<string> Watches = [];
        public string Watch(string kind, string target, string? label) { Watches.Add($"{kind}:{target}"); return "Vou avisar."; }
        public string? ReadAloud;
        public Task<string> ReadAloudAsync(string? text) { ReadAloud = text ?? "(seleção)"; return Task.FromResult("Lendo."); }
        public string StopReadingAloud() { ReadAloud = null; return "Parei a leitura."; }
    }

    static (JarvisBrain Brain, Host Host, string Folder) NewBrain()
    {
        var folder = Path.Combine(Path.GetTempPath(), "jarvis-feature-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        JarvisBrain.MemoryOverride = folder;
        var host = new Host();
        return (new JarvisBrain(host, () => "Teste"), host, folder);
    }

    [Fact]
    public async Task UndoTakesBackWhatJarvisDidNewestFirst()
    {
        var (brain, host, folder) = NewBrain();
        try
        {
            await brain.RunToolAsync("adicionar_tarefa", """{"texto":"comprar pão"}""");
            await brain.RunToolAsync("lembrar", """{"fato":"gosta de café"}""");
            await brain.RunToolAsync("anotar", """{"texto":"ligar pro João"}""");
            Assert.Equal(["comprar pão"], host.Tasks);
            Assert.Equal(1, brain.FactCount);
            Assert.Contains("ligar pro João", File.ReadAllText(Path.Combine(folder, "jarvis-notas.txt")));

            // one: the newest (the note)
            Assert.Contains("anotação", await brain.RunToolAsync("desfazer", "{}"));
            Assert.DoesNotContain("ligar pro João", File.ReadAllText(Path.Combine(folder, "jarvis-notas.txt")));
            Assert.Equal(1, brain.FactCount);
            // the rest at once
            await brain.RunToolAsync("desfazer", """{"quantas":99}""");
            Assert.Empty(host.Tasks);
            Assert.Equal(0, brain.FactCount);
            Assert.Contains("Não há nenhuma ação", await brain.RunToolAsync("desfazer", "{}"));
        }
        finally
        {
            JarvisBrain.MemoryOverride = null;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task ChangingATextKeepsTheFileAndUndoBringsTheOldTextBack()
    {
        var (brain, _, folder) = NewBrain();
        JarvisBrain.DryRun = true;
        try
        {
            await brain.RunToolAsync("escrever_no_bloco_de_notas", """{"titulo":"Receita","texto":"versão 1"}""");
            Assert.StartsWith("Atualizei", await brain.RunToolAsync("escrever_no_bloco_de_notas", """{"titulo":"Receita","texto":"versão 2"}"""));
            var file = Path.Combine(folder, "Jarvis", "Receita.txt");
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "Jarvis")));
            Assert.Equal("versão 2", File.ReadAllText(file));

            Assert.Contains("texto anterior", await brain.RunToolAsync("desfazer", "{}"));
            Assert.Equal("versão 1", File.ReadAllText(file));
            await brain.RunToolAsync("desfazer", "{}");
            Assert.False(File.Exists(file));
        }
        finally
        {
            JarvisBrain.DryRun = false;
            JarvisBrain.MemoryOverride = null;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task SchedulesAndRoutinesAreKeptAndUndone()
    {
        var (brain, host, folder) = NewBrain();
        try
        {
            Assert.StartsWith("Agendado", await brain.RunToolAsync("agendar", """{"hora":"18h","dias":"todos","acao":"lembrar","texto":"tomar o remédio"}"""));
            Assert.Equal("18:00", host.Settings.Schedules.Single().Time);
            Assert.Contains("já estava agendado", await brain.RunToolAsync("agendar", """{"hora":"18:00","dias":"todos","acao":"lembrar","texto":"Tomar o remédio"}"""));
            Assert.Single(host.Settings.Schedules);
            Assert.Contains("Não entendi o horário", await brain.RunToolAsync("agendar", """{"hora":"25:00","dias":"todos","acao":"lembrar","texto":"x"}"""));
            await brain.RunToolAsync("desfazer", "{}");
            Assert.Empty(host.Settings.Schedules);

            await brain.RunToolAsync("criar_rotina", """{"nome":"modo jogo","passos":"fechar o Chrome; abrir a Steam"}""");
            await brain.RunToolAsync("criar_rotina", """{"nome":"Modo Jogo","passos":"abrir a Steam"}""");
            Assert.Equal("abrir a Steam", host.Settings.Routines.Single().Steps);
            await brain.RunToolAsync("apagar_rotina", """{"nome":"modo jogo"}""");
            Assert.Empty(host.Settings.Routines);

            // what would act on its own later needs a yes: no, nothing is saved
            host.Allow = false;
            Assert.Contains("NÃO permitiu", await brain.RunToolAsync("agendar", """{"hora":"09:00","dias":"sex","acao":"pedir","texto":"abre o relatório"}"""));
            Assert.Contains("NÃO permitiu", await brain.RunToolAsync("criar_rotina", """{"nome":"x","passos":"y"}"""));
            Assert.Empty(host.Settings.Schedules);
            Assert.Empty(host.Settings.Routines);
            // a plain reminder needs no question
            Assert.StartsWith("Agendado", await brain.RunToolAsync("agendar", """{"hora":"09:00","dias":"sex","acao":"lembrar","texto":"reunião"}"""));
        }
        finally
        {
            JarvisBrain.MemoryOverride = null;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task FilesThroughAJunctionOutsideTheProfileAreRefused()
    {
        var (brain, _, folder) = NewBrain();
        var link = Path.Combine(folder, "atalho-windows");
        try
        {
            // a junction needs no admin rights; it sits inside the profile (temp) but leads to C:\Windows
            using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, @"C:\Windows"])
                   { CreateNoWindow = true, UseShellExecute = false })!)
                mklink.WaitForExit();
            Assert.True(Directory.Exists(link));
            var answer = await brain.RunToolAsync("ler_arquivo", JsonSerializer.Serialize(new { caminho = Path.Combine(link, "win.ini") }));
            Assert.Contains("fora da sua pasta", answer);
            // a real file inside the profile still reads (only the start of a big one)
            var text = Path.Combine(folder, "grande.txt");
            File.WriteAllText(text, new string('a', 100_000));
            Assert.Equal(6000, (await brain.RunToolAsync("ler_arquivo", JsonSerializer.Serialize(new { caminho = text }))).Length);
        }
        finally
        {
            JarvisBrain.MemoryOverride = null;
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("todo dia", "todos")]
    [InlineData("dias úteis", "uteis")]
    [InlineData("toda sexta", "sex")]
    [InlineData("segunda e quarta", "seg,qua")]
    [InlineData("Sábado, domingo", "dom,sab")]
    [InlineData("amanhã", "2026-12-01")]
    [InlineData("05/12", "2026-12-05")]
    [InlineData("01/01/2020", null)]
    [InlineData("quando der", null)]
    public void UnderstandsTheDays(string said, string? stored) =>
        Assert.Equal(stored, Schedules.NormalizeDays(said, new DateTime(2026, 11, 30)));

    [Fact]
    public void RunsOnItsDayOnceAndAWakingPcCatchesUp()
    {
        var friday = new DateTime(2026, 12, 4); // a Friday
        var s = new JarvisSchedule { Time = "09:00", Days = "sex" };
        Assert.False(Schedules.Due(s, friday.AddHours(8).AddMinutes(59)));
        Assert.True(Schedules.Due(s, friday.AddHours(9)));
        Assert.True(Schedules.Due(s, friday.AddHours(9).AddMinutes(8))); // the PC was asleep
        Assert.False(Schedules.Due(s, friday.AddHours(9).AddMinutes(30)));
        Assert.False(Schedules.Due(s, friday.AddDays(1).AddHours(9))); // Saturday
        s.LastRun = "2026-12-04";
        Assert.False(Schedules.Due(s, friday.AddHours(9).AddMinutes(1)));

        var once = new JarvisSchedule { Time = "10:00", Days = "2026-12-04" };
        Assert.False(Schedules.Finished(once, friday));
        once.LastRun = "2026-12-04";
        Assert.True(Schedules.Finished(once, friday.AddHours(11)));
    }

    [Fact]
    public void ChatSearchIgnoresCaseAndAccentsAndKeepsThePair()
    {
        List<(bool, string)> turns =
        [
            (true, "escreve uma receita de bolo"), (false, "Pronto, está no Bloco de Notas."),
            (true, "que horas são?"), (false, "São 9h."),
            (true, "toca uma MÚSICA"), (false, "Tocando."),
        ];
        Assert.Equal([0, 1], ChatSearch.Find(turns, "RECEITA"));
        Assert.Equal([4, 5], ChatSearch.Find(turns, "musica"));
        Assert.Equal([2, 3], ChatSearch.Find(turns, "9h"));
        Assert.Empty(ChatSearch.Find(turns, "pizza"));
        Assert.Empty(ChatSearch.Find(turns, "  "));
    }

    [Fact]
    public void AlwaysAllowOnlyTheSameAgentAndCommand()
    {
        List<AlwaysAllowRule> rules = [new("Claude Code", "$ npm test", DateTime.Now)];
        Assert.True(ApprovalRules.AlwaysAllows(rules, "Claude Code", "$ npm test"));
        Assert.False(ApprovalRules.AlwaysAllows(rules, "Claude Code", "$ npm test && rm -rf /"));
        Assert.False(ApprovalRules.AlwaysAllows(rules, "Codex", "$ npm test"));
        Assert.False(ApprovalRules.AlwaysAllows(rules, "Claude Code", ""));
        // an edit shows only the file, not what changes: never "Sempre"
        Assert.False(ApprovalRules.CanAlwaysAllow("Edit: C:\\dev\\app.cs"));
        Assert.False(ApprovalRules.AlwaysAllows([new("Claude Code", "Edit: C:\\dev\\app.cs", DateTime.Now)], "Claude Code", "Edit: C:\\dev\\app.cs"));
        // a command the island can't show whole is never allowed by a rule
        var longCommand = "$ " + new string('a', ApprovalRules.IslandCommandLimit);
        Assert.False(ApprovalRules.AlwaysAllows([new("Claude Code", longCommand, DateTime.Now)], "Claude Code", longCommand));
        Assert.False(ApprovalRules.AlwaysAllows([new("Claude Code", "$ a\nb", DateTime.Now)], "Claude Code", "$ a\nb"));
    }

    [Fact]
    public void OnlyARealShellIsDroppedFromAnArgumentListCommand()
    {
        static string Of(string json) => AgentCli.FullCommand("shell", JsonDocument.Parse(json).RootElement);
        Assert.Equal("$ npm test", Of("""{"command":["bash","-lc","npm test"]}"""));
        Assert.Equal("$ npm test", Of("""{"command":["C:\\Windows\\System32\\cmd.exe","/c","npm test"]}"""));
        Assert.Equal("$ python -c import os", Of("""{"command":["python","-c","import os"]}"""));
    }

    [Fact]
    public void BreakComesAfterTheStretchAndSnoozes()
    {
        var now = new DateTime(2026, 11, 30, 14, 0, 0);
        // starts counting at the first active minute, keeps counting, and a break (idle 5 min or locked) resets it
        var since = BreakRules.ActiveSince(null, now, TimeSpan.FromSeconds(3), false);
        Assert.Equal(now, since);
        Assert.Equal(now, BreakRules.ActiveSince(since, now.AddHours(1), TimeSpan.FromMinutes(2), false));
        Assert.Null(BreakRules.ActiveSince(since, now.AddHours(1), TimeSpan.FromMinutes(5), false));
        Assert.Null(BreakRules.ActiveSince(since, now.AddHours(1), TimeSpan.Zero, true));

        Assert.False(BreakRules.Due(TimeSpan.FromMinutes(119), 120, now, default));
        Assert.True(BreakRules.Due(TimeSpan.FromMinutes(120), 120, now, default));
        Assert.False(BreakRules.Due(TimeSpan.FromMinutes(130), 120, now, now.AddMinutes(-10))); // "Depois" 10 min ago
        Assert.True(BreakRules.Due(TimeSpan.FromMinutes(145), 120, now, now.AddMinutes(-20)));
        Assert.False(BreakRules.Due(TimeSpan.FromHours(5), 0, now, default)); // off

        Assert.Equal("45 min", BreakRules.Label(TimeSpan.FromMinutes(45)));
        Assert.Equal("2 h05", BreakRules.Label(TimeSpan.FromMinutes(125)));
    }

    [Fact]
    public void MorningSummaryTellsWeatherMeetingsAndTasks()
    {
        var now = new DateTime(2026, 11, 30, 8, 10, 0);
        var weather = new WeatherNow("Joinville", 24, 25, 70, 10, "Parcialmente nublado", 116, 18, 29);
        List<CalendarEvent> events =
        [
            new(now.Date.AddHours(9.5), now.Date.AddHours(10), "Daily", null, "ics"),
            new(now.Date.AddHours(14), now.Date.AddHours(15), "Revisão", null, "ics"),
            new(now.Date.AddDays(1).AddHours(9), now.Date.AddDays(1).AddHours(10), "Amanhã", null, "ics"),
        ];
        var (line, spoken) = IslandWindow.Morning("Matheus", now, weather, events, ["comprar pão", "pagar conta"]);
        Assert.Equal("24° parcialmente nublado · 2 compromissos, o 1º às 09:30 · 2 tarefas", line);
        Assert.StartsWith("Bom dia, Matheus. Hoje é segunda-feira, 30 de novembro.", spoken);
        Assert.Contains("Daily às 9h30, Revisão às 14h.", spoken);
        Assert.Contains("máxima de 29", spoken);
        Assert.DoesNotContain("Amanhã", spoken);

        var (empty, quiet) = IslandWindow.Morning("", now, null, [], []);
        Assert.Equal("Nada na agenda hoje. Bom dia!", empty);
        Assert.StartsWith("Bom dia. Hoje é", quiet);
    }

    static PhoneLink.PhoneCommand Parse(string json) => PhoneLink.ParseCommand(JsonDocument.Parse(json).RootElement);

    [Fact]
    public void PhoneSendsBatteryAndCopyPaste()
    {
        var battery = Parse("""{"type":"battery","level":15,"charging":false}""");
        Assert.Equal(PhoneLink.PhoneAction.Battery, battery.Action);
        Assert.Equal(15, battery.Minutes);
        Assert.False(battery.Ok);
        Assert.True(Parse("""{"type":"battery","level":100,"charging":true}""").Ok);
        Assert.Equal(PhoneLink.PhoneAction.None, Parse("""{"type":"battery","level":140}""").Action);
        Assert.Equal(PhoneLink.PhoneAction.None, Parse("""{"type":"battery"}""").Action);

        Assert.Equal(PhoneLink.PhoneAction.Key, Parse("""{"type":"key","key":"ctrl+c"}""").Action);
        Assert.Equal(PhoneLink.PhoneAction.Key, Parse("""{"type":"key","key":"ctrl+v"}""").Action);
        Assert.Equal(PhoneLink.PhoneAction.None, Parse("""{"type":"key","key":"ctrl+alt+del"}""").Action);
    }

    [Fact]
    public void ConversationForThePhoneKeepsTheNewestUnderTheLineLimit()
    {
        var big = new string('x', 6000);
        var turns = Enumerable.Range(0, 40).Select(i => (i % 2 == 0, $"{i} {big}")).ToList();
        var line = PhoneLink.JarvisHistoryLine(turns);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(line) < 64 * 1024, "linha grande demais para o celular");
        var sent = JsonDocument.Parse(line).RootElement.GetProperty("turns");
        Assert.Equal("jarvisHistory", JsonDocument.Parse(line).RootElement.GetProperty("type").GetString());
        // the newest survive, in order, each cut
        Assert.StartsWith("39 ", sent[sent.GetArrayLength() - 1].GetProperty("t").GetString());
        Assert.True(sent[0].GetProperty("t").GetString()!.Length <= 4000);
        Assert.Equal("""{"type":"jarvisHistory","turns":[{"u":true,"t":"oi"}]}""", PhoneLink.JarvisHistoryLine([(true, "oi")]));
    }
}
