using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>"Me avisa quando terminar", "acha aquele arquivo", "lê isso pra mim" and the shortcuts.</summary>
[Collection("Jarvis statics")]
public class WatchFindReadTests
{
    sealed class Probe : IWatchProbe
    {
        public List<(int Pid, string Name, string Title)> Running = [];
        public List<string> Pending = [];
        public string? Newest;
        public Dictionary<string, long> Sizes = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<(int Pid, string Name, string Title)> Processes() => Running;
        public bool Alive(int pid) => Running.Any(p => p.Pid == pid);
        public IReadOnlyList<string> PendingDownloads() => Pending;
        public string? NewestDownload(DateTime since) => Newest;
        public long? FileSize(string path) => Sizes.TryGetValue(path, out var s) ? s : null;
    }

    static readonly DateTime T0 = new(2026, 11, 30, 10, 0, 0);

    [Fact]
    public void AProgramClosingIsNoticed()
    {
        var probe = new Probe { Running = [(10, "Adobe Premiere Pro", "Casamento - Renderizando"), (11, "chrome", "YouTube"), (12, "explorer", "")] };
        Assert.Null(Watchers.Start("processo", "photoshop", null, probe, T0).Watch);
        // by the window title too, and accents/case don't matter
        var (watch, message) = Watchers.Start("processo", "PREMIERE", "o render", probe, T0);
        Assert.NotNull(watch);
        Assert.Contains("Adobe Premiere Pro", message);
        Assert.Equal([10], watch!.Pids);
        Assert.Null(Watchers.Tick(watch, probe, T0.AddMinutes(1)));
        probe.Running.RemoveAt(0);
        Assert.Equal("Terminou: o render fechou.", Watchers.Tick(watch, probe, T0.AddMinutes(2)));
        // "ffmpeg.exe" is the same as "ffmpeg"; a 2-letter name has to be exact
        probe.Running.Add((20, "ffmpeg", ""));
        Assert.NotNull(Watchers.Start("processo", "ffmpeg.exe", null, probe, T0).Watch);
        Assert.Null(Watchers.Start("processo", "ff", null, probe, T0).Watch);
    }

    [Fact]
    public void DownloadsAndFilesFinish()
    {
        var probe = new Probe();
        Assert.Contains("Não vejo nenhum download", Watchers.Start("download", "", null, probe, T0).Message);
        probe.Pending = [@"C:\Users\x\Downloads\video.mp4.crdownload", @"C:\Users\x\Downloads\Unconfirmed 1.crdownload"];
        var (watch, message) = Watchers.Start("download", "", null, probe, T0);
        Assert.Contains("video.mp4", message);
        Assert.Null(Watchers.Tick(watch!, probe, T0.AddSeconds(5)));
        probe.Pending = [@"C:\Users\x\Downloads\Unconfirmed 1.crdownload"];
        Assert.Null(Watchers.Tick(watch!, probe, T0.AddSeconds(8))); // one still going
        probe.Pending = [];
        probe.Newest = @"C:\Users\x\Downloads\video.mp4";
        Assert.Equal("Download concluído: video.mp4.", Watchers.Tick(watch!, probe, T0.AddSeconds(10)));

        Assert.Null(Watchers.Start("arquivo", "render.mp4", null, probe, T0).Watch); // needs the whole path
        const string file = @"C:\Users\x\Videos\render.mp4";
        var (fw, _) = Watchers.Start("arquivo", file, null, probe, T0);
        Assert.Null(Watchers.Tick(fw!, probe, T0.AddSeconds(3))); // not there yet
        probe.Sizes[file] = 100;
        Assert.Null(Watchers.Tick(fw!, probe, T0.AddSeconds(6)));
        probe.Sizes[file] = 5_000_000;
        Assert.Null(Watchers.Tick(fw!, probe, T0.AddSeconds(9))); // still growing
        Assert.Null(Watchers.Tick(fw!, probe, T0.AddSeconds(20)));
        Assert.Equal("Pronto: render.mp4 (4,8 MB).", Watchers.Tick(fw!, probe, T0.AddSeconds(30)));
        Assert.StartsWith("Parei de vigiar", Watchers.Tick(fw!, probe, T0.AddHours(13)));
    }

    [Fact]
    public void PeriodsKindsAndWords()
    {
        var monday = new DateTime(2026, 11, 30, 15, 0, 0); // a Monday
        Assert.Equal((DateTime?)null, FileFinder.Period("", monday)!.Value.From);
        Assert.Equal((new DateTime(2026, 11, 29), new DateTime(2026, 11, 30)), FileFinder.Period("ontem", monday)!.Value);
        Assert.Equal((new DateTime(2026, 11, 23), new DateTime(2026, 11, 30)), FileFinder.Period("semana passada", monday)!.Value);
        Assert.Equal(new DateTime(2026, 11, 30), FileFinder.Period("essa semana", monday)!.Value.From);
        Assert.Equal((new DateTime(2026, 10, 1), new DateTime(2026, 11, 1)), FileFinder.Period("Mês passado", monday)!.Value);
        Assert.Equal(new DateTime(2026, 11, 20), FileFinder.Period("últimos 10 dias", monday)!.Value.From);
        Assert.Null(FileFinder.Period("quando eu era criança", monday));

        Assert.Equal([".pdf"], FileFinder.KindExtensions("PDF"));
        Assert.Contains(".xlsx", FileFinder.KindExtensions("planilhas")!);
        Assert.Contains(".mp4", FileFinder.KindExtensions("vídeo")!);
        Assert.Equal([".docx"], FileFinder.KindExtensions("docx"));
        Assert.Null(FileFinder.KindExtensions("coisa estranha"));

        Assert.Equal(["anatomia"], FileFinder.Words("aquele PDF de anatomia que eu baixei"));
        Assert.Equal(["orcamento", "2026"], FileFinder.Words("a planilha do Orçamento 2026"));
    }

    [Fact]
    public void FindsByNameKindAndDateSkippingProgramFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "di-find-" + Guid.NewGuid().ToString("N")[..8]);
        void Make(string relative, int daysAgo)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
            File.SetLastWriteTime(path, DateTime.Now.AddDays(-daysAgo));
        }
        try
        {
            Make(@"Downloads\Anatomia - Resumo.pdf", 6);
            Make(@"Downloads\anatomia antiga.pdf", 400);
            Make(@"Documents\Faculdade\Anatomia prova 1.docx", 2);
            Make(@"Documents\Anatomia\notas.txt", 1); // the word only in the folder
            Make(@"Documents\projeto\node_modules\anatomia\index.pdf", 1);
            Make(@"Downloads\filme.mp4.crdownload", 0);

            var pdfs = FileFinder.Find([root], "anatomia", "pdf", null, null);
            Assert.Equal(["Anatomia - Resumo.pdf", "anatomia antiga.pdf"], pdfs.Select(h => Path.GetFileName(h.Path)));

            var recent = FileFinder.Find([root], "anatomia", null, DateTime.Now.AddDays(-10), null);
            // the name match first, then the folder one; newest first among equals
            Assert.Equal(["Anatomia prova 1.docx", "Anatomia - Resumo.pdf", "notas.txt"], recent.Select(h => Path.GetFileName(h.Path)));

            Assert.Empty(FileFinder.Find([root], "filme", null, null, null)); // a download still going isn't a file yet
            Assert.Single(FileFinder.Find([root], null, "documento", DateTime.Now.AddDays(-3), null), h => h.Path.EndsWith(".docx"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task JarvisToolsReachTheIsland()
    {
        var folder = Path.Combine(Path.GetTempPath(), "jarvis-wfr-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(folder, "Arquivos", "Downloads"));
        File.WriteAllText(Path.Combine(folder, "Arquivos", "Downloads", "Contrato aluguel.pdf"), "x");
        JarvisBrain.MemoryOverride = folder;
        JarvisBrain.DryRun = true;
        var host = new FeatureTests.Host();
        var brain = new JarvisBrain(host, () => "Teste");
        try
        {
            var found = await brain.RunToolAsync("achar_arquivo", """{"busca":"contrato","tipo":"pdf"}""");
            Assert.Contains("Contrato aluguel.pdf", found);
            Assert.Contains(Path.Combine(folder, "Arquivos", "Downloads", "Contrato aluguel.pdf"), found);
            // a wrong period or kind doesn't hide the file with that name
            var outside = await brain.RunToolAsync("achar_arquivo", """{"busca":"contrato","quando":"ontem"}""");
            Assert.StartsWith("Nada de \"ontem\"", outside);
            Assert.Contains("Contrato aluguel.pdf", outside);
            var otherKind = await brain.RunToolAsync("achar_arquivo", """{"busca":"contrato","tipo":"planilha"}""");
            Assert.StartsWith("Nenhum planilha", otherKind);
            Assert.Contains("Contrato aluguel.pdf", otherKind);
            Assert.Contains("Não achei", await brain.RunToolAsync("achar_arquivo", """{"busca":"boleto","quando":"ontem"}"""));
            Assert.Contains("Não entendi o período", await brain.RunToolAsync("achar_arquivo", """{"busca":"x","quando":"na lua"}"""));
            Assert.Contains("Diga parte do nome", await brain.RunToolAsync("achar_arquivo", "{}"));

            await brain.RunToolAsync("avisar_quando_terminar", """{"tipo":"processo","alvo":"ffmpeg","nome":"o render"}""");
            Assert.Equal(["processo:ffmpeg"], host.Watches);

            await brain.RunToolAsync("ler_em_voz_alta", "{}");
            Assert.Equal("(seleção)", host.ReadAloud);
            await brain.RunToolAsync("ler_em_voz_alta", """{"texto":"olá"}""");
            Assert.Equal("olá", host.ReadAloud);
            Assert.Equal("Parei a leitura.", await brain.RunToolAsync("ler_em_voz_alta", """{"parar":true}"""));
        }
        finally
        {
            JarvisBrain.DryRun = false;
            JarvisBrain.MemoryOverride = null;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void LongTextsAreReadInPiecesAtSentenceEnds()
    {
        var text = string.Join(" ", Enumerable.Range(1, 120).Select(i => $"Esta é a frase número {i}."));
        var parts = IslandWindow.ReadingParts(text, 300);
        Assert.True(parts.Count > 5);
        Assert.All(parts, p => Assert.True(p.Length <= 300 && p.EndsWith('.'), p));
        Assert.Equal(text, string.Join(" ", parts));
        Assert.Equal(["sem pontuação nenhuma aqui"], IslandWindow.ReadingParts("  sem   pontuação\nnenhuma aqui "));
    }

    [Fact]
    public void TheSameThingIsWatchedOnce()
    {
        var probe = new Probe { Running = [(10, "ffmpeg", ""), (11, "chrome", "")], Pending = [@"C:\d\a.zip.part"] };
        var first = Watchers.Start("processo", "ffmpeg", "o render", probe, T0).Watch!;
        Assert.True(Watchers.Same(first, Watchers.Start("processo", "ffmpeg.exe", "outro nome", probe, T0).Watch!));
        Assert.False(Watchers.Same(first, Watchers.Start("processo", "chrome", null, probe, T0).Watch!));
        var download = Watchers.Start("download", "", null, probe, T0).Watch!;
        Assert.True(Watchers.Same(download, Watchers.Start("download", "", "o download", probe, T0).Watch!));
        Assert.False(Watchers.Same(download, first));
    }

    [Fact]
    public void WhatWasDoneIsToldWhenGroqStopsMidAnswer()
    {
        var folder = Path.Combine(Path.GetTempPath(), "jarvis-limit-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        JarvisBrain.MemoryOverride = folder;
        try
        {
            var brain = new JarvisBrain(new FeatureTests.Host(), () => "Teste");
            var turn = new List<System.Text.Json.Nodes.JsonObject> { new() { ["role"] = "user", ["content"] = "me lembra amanhã" } };
            Assert.Equal("limite", brain.DoneBeforeLimit([], turn, "limite"));
            var answer = brain.DoneBeforeLimit(["Agendado: 01/12 às 09:00."], turn, "limite");
            Assert.StartsWith("Já fiz: Agendado: 01/12 às 09:00.", answer);
            Assert.Contains("não precisa pedir de novo", answer);
        }
        finally
        {
            JarvisBrain.MemoryOverride = null;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void EveryShortcutHasItsOwnKeys()
    {
        var defaults = Hotkeys.All.Select(h => h.Default).ToList();
        Assert.Equal(defaults.Count, defaults.Distinct().Count());
        Assert.Equal(defaults.Count, Hotkeys.All.Select(h => h.Id).Distinct().Count());
        Assert.NotNull(Hotkeys.Parse(Hotkeys.All.Single(h => h.Key == "read").Default));
    }
}
