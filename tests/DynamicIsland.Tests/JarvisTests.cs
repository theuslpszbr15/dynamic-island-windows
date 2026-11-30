using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("Jarvis statics")]
public class JarvisTests
{
    static readonly DateTime Now = new(2026, 11, 17, 9, 5, 0);

    [Fact]
    public void TellsTheTimeAndDate()
    {
        Assert.Equal("Agora são 09:05.", Jarvis.LocalReply("Que horas são?", Now)!.Text);
        Assert.Equal("Hoje é terça-feira, 17 de novembro de 2026.", Jarvis.LocalReply("que dia é hoje", Now)!.Text);
    }

    [Theory]
    [InlineData("quanto é 2 mais 3", "O resultado é 5.")]
    [InlineData("calcule 10 / 4", "O resultado é 2,5.")]
    [InlineData("Quanto é 1500 vezes 3", "O resultado é 4.500.")]
    [InlineData("calcule 7 dividido por 0", "Não é possível dividir por zero.")]
    public void DoesSums(string question, string answer) => Assert.Equal(answer, Jarvis.LocalReply(question, Now)!.Text);

    [Fact]
    public void PreparesSearchesOnlyToSafeLinks()
    {
        var reply = Jarvis.LocalReply("pesquise previsão do tempo & chuva", Now)!;
        Assert.Equal("https://www.google.com/search?q=previs%C3%A3o%20do%20tempo%20%26%20chuva", reply.ActionUrl);
        Assert.True(Jarvis.SafeLink(reply.ActionUrl));
        Assert.Equal("https://www.youtube.com/", Jarvis.LocalReply("abre o YouTube", Now)!.ActionUrl);
        Assert.False(Jarvis.SafeLink("http://www.google.com/"));
        Assert.False(Jarvis.SafeLink("https://evil.example.com/"));
    }

    [Fact]
    public void GreetsAndLeavesTheRestToTheAi()
    {
        Assert.Equal("À disposição. Em que posso ajudar?", Jarvis.LocalReply("Olá!", Now)!.Text);
        Assert.Null(Jarvis.LocalReply("me conta uma piada", Now));
        Assert.Null(Jarvis.OpenRequest("me conta uma piada"));
    }

    [Theory]
    [InlineData("abre a calculadora", "calc.exe")]
    [InlineData("Calculadora", "calc.exe")]
    [InlineData("Jarvis, abra o bloco de notas.", "notepad.exe")]
    [InlineData("abrir as configurações", "ms-settings:")]
    public void OpensWindowsAppsByName(string said, string target) =>
        Assert.Equal(target, Jarvis.FindApp(Jarvis.OpenRequest(said)!)!.Target);

    [Fact]
    public void NeverOpensAPathFromTheText()
    {
        Assert.Null(Jarvis.FindApp(@"C:\Windows\System32\cmd.exe /c del"));
        Assert.Equal("app que nao existe xyz", Jarvis.OpenRequest("abre o app que não existe xyz"));
        Assert.Null(Jarvis.FindApp("app que nao existe xyz"));
    }

    /// <summary>JARVIS_E2E=1: downloads the voice and microphone engines (~240 MB, checked by SHA-256), has the voice
    /// say a question and the microphone engine hear it back; JARVIS_E2E_AI=1 also asks the offline AI (1.1 GB).</summary>
    [Fact]
    public async Task VoiceAndMicrophoneRoundTrip()
    {
        if (Environment.GetEnvironmentVariable("JARVIS_E2E") != "1") return;
        Assert.Null(await Jarvis.InstallAsync(Jarvis.Engine.Voice));
        Assert.Null(await Jarvis.InstallAsync(Jarvis.Engine.Microphone));
        var wave = Path.Combine(Path.GetTempPath(), "jarvis-e2e.wav");
        await Jarvis.SynthesizeAsync(Jarvis.Folder(Jarvis.Engine.Voice)!, "Bom dia, Jarvis. Me diga que horas são agora, por favor.", wave);
        var heard = await Jarvis.TranscribeAsync(wave);
        // the small whisper model is checked on the plain words, not on how well it hears "horas"
        Assert.True(heard?.Contains("por favor", StringComparison.OrdinalIgnoreCase) == true, "ouviu: " + heard);
        File.Delete(wave);
        Assert.StartsWith("Agora são", Jarvis.LocalReply("que horas são", Now)!.Text);

        if (Environment.GetEnvironmentVariable("JARVIS_E2E_AI") != "1") return;
        Assert.Null(await Jarvis.InstallAsync(Jarvis.Engine.Ai));
        var reply = await Jarvis.AskAsync("Qual é a capital do Brasil? Responda em uma frase.", []);
        Assert.True(reply.Text.Contains("Bras") && !reply.Text.Contains("end of text"), "respondeu: " + reply.Text);
    }

    /// <summary>JARVIS_E2E_AI=1: the engines work from a folder whose path has accents (a Windows user named
    /// "João"), through a link to the downloaded ones.</summary>
    [Fact]
    public async Task EnginesWorkUnderAPathWithAccents()
    {
        if (Environment.GetEnvironmentVariable("JARVIS_E2E_AI") != "1") return;
        var real = Path.GetDirectoryName(Jarvis.Folder(Jarvis.Engine.Ai)!)!;
        var parent = Path.Combine(Path.GetTempPath(), "João Sá");
        var link = Path.Combine(parent, "jarvis");
        Directory.CreateDirectory(parent);
        // a junction needs no admin rights, unlike a symbolic link
        if (!Directory.Exists(link))
            using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, real])
                   { CreateNoWindow = true, UseShellExecute = false })!)
                mklink.WaitForExit();
        Jarvis.RootOverride = link;
        try
        {
            Assert.StartsWith(link, Jarvis.Folder(Jarvis.Engine.Ai));
            var reply = await Jarvis.AskAsync("Diga olá em uma palavra.", []);
            Assert.True(!reply.Text.Contains("falhou"), "respondeu: " + reply.Text);
            var wave = Path.Combine(parent, "fala.wav");
            await Jarvis.SynthesizeAsync(Jarvis.Folder(Jarvis.Engine.Voice)!, "Bom dia, por favor.", wave);
            Assert.True(new FileInfo(wave).Length > 1000);
            var heard = await Jarvis.TranscribeAsync(wave) ?? "";
            Assert.True(heard.Contains("favor", StringComparison.OrdinalIgnoreCase), "ouviu: " + heard);
        }
        finally
        {
            Jarvis.RootOverride = null;
            Directory.Delete(link);
        }
    }

    sealed class QuietHost : IJarvisHost
    {
        public readonly List<string> Done = [];
        public void Remind(double minutes, string text) => Done.Add("lembrete " + text);
        public void StartTimer(int minutes) => Done.Add("timer " + minutes);
        public void AddTask(string text) => Done.Add("tarefa " + text);
        public void Media(string action) => Done.Add("midia " + action);
        public Task<bool> ConfirmScriptAsync(string description, string code) { Done.Add("script " + code); return Task.FromResult(false); }
        public Task<string?> ReadScreenAsync() => Task.FromResult<string?>("Erro CS0103: o nome 'contador' não existe no contexto atual");
        public Task<System.Text.Json.Nodes.JsonArray> PluginToolsAsync() => Task.FromResult(new System.Text.Json.Nodes.JsonArray());
        public Task<string?> CallPluginAsync(string name, System.Text.Json.Nodes.JsonObject arguments) => Task.FromResult<string?>(null);
        public Task<string> UseComputerAsync(string task) { Done.Add("computador " + task); return Task.FromResult("O usuário parou."); }
        public void RemoveTask(string text) => Done.Add("sem tarefa " + text);
        public Task<string> FocusWindowAsync(string name) { Done.Add("janela " + name); return Task.FromResult("Trouxe para frente."); }
        public Task<string> ShortcutAsync(string action) { Done.Add("atalho " + action); return Task.FromResult("Apertei."); }
        public string Phone(string action) { Done.Add("celular " + action); return action == "bateria" ? "Celular: 80% de bateria." : "Tocando."; }
        public IslandSettings Settings { get; } = new() { ReadOnly = true };
        public bool Confirm(string title, string message) => true;
        public string Watch(string kind, string target, string? label) => "";
        public Task<string> ReadAloudAsync(string? text) => Task.FromResult("");
        public string StopReadingAloud() => "";
        public Task<string?> TakeScreenshotAsync() { Done.Add("print"); return Task.FromResult<string?>(null); }
        public string CloseApp(string name) { Done.Add("fechar " + name); return "Fechei."; }
    }

    /// <summary>JARVIS_E2E_GROQ=1 with a Groq key saved (or a Project.Jarvis to import it from): the brain calls its
    /// tools for real and answers with what they returned; an island action reaches the host.</summary>
    [Fact]
    public async Task BrainUsesItsTools()
    {
        if (Environment.GetEnvironmentVariable("JARVIS_E2E_GROQ") != "1") return;
        var memory = Path.Combine(Path.GetTempPath(), "jarvis-brain-e2e");
        Directory.CreateDirectory(memory);
        foreach (var old in Directory.GetFiles(memory)) File.Delete(old);
        JarvisBrain.MemoryOverride = memory;
        var host = new QuietHost();
        var brain = new JarvisBrain(host, () => "Teste");
        if (!JarvisBrain.HasKey && JarvisBrain.ProjectFolder() is { } project) brain.ImportProject(project);
        Assert.True(JarvisBrain.HasKey, "sem chave da Groq");

        // the free plan's per-minute cap is not what this test is about
        async Task<string> Ask(string text)
        {
            for (var i = 0; ; i++)
            {
                var answer = await brain.RespondAsync(text);
                if (!answer.Contains("no limite") || i == 3) return answer;
                await Task.Delay(TimeSpan.FromSeconds(30));
            }
        }

        try
        {
            var reply = await Ask("Quanto de memória RAM o meu PC está usando agora? Use a ferramenta.");
            Assert.True(reply.Contains('%') || reply.Contains("GB"), "respondeu: " + reply);
            reply = await Ask("Põe um timer de 3 minutos.");
            Assert.True(host.Done.Contains("timer 3"), "respondeu: " + reply);
            // asked again: it must act again, not just repeat the earlier answer
            reply = await Ask("Põe outro timer de 3 minutos.");
            Assert.True(host.Done.Count(d => d == "timer 3") == 2, "respondeu: " + reply);
            Assert.DoesNotContain(host.Done, d => d.StartsWith("script"));
            // it takes back what it did, and Ctrl+Z goes to the program
            reply = await Ask("Adiciona a tarefa comprar pão.");
            Assert.Contains(host.Done, d => d.StartsWith("tarefa "));
            reply = await Ask("Desfaz isso.");
            Assert.True(host.Done.Any(d => d.StartsWith("sem tarefa ")), "respondeu: " + reply);
            reply = await Ask("Dá um ctrl z.");
            Assert.True(host.Done.Contains("atalho desfazer"), "respondeu: " + reply);
        }
        finally { JarvisBrain.MemoryOverride = null; }
    }
}
