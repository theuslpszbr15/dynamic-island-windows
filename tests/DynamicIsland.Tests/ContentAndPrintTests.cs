using System.Drawing;
using System.IO.Compression;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>"Acha o arquivo que fala de férias" (inside the files) and "circula o erro no print" (by what is written).</summary>
[Collection("Jarvis statics")]
public class ContentAndPrintTests
{
    static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "di-content-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    static void Docx(string path, string text)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
        writer.Write($"<w:document><w:body><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:body></w:document>");
    }

    [Fact]
    public void FindsByWhatIsWrittenInside()
    {
        var root = NewFolder();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Documents"));
            File.WriteAllText(Path.Combine(root, "Documents", "anotacoes.txt"), "Lembrar: FÉRIAS de janeiro começam dia 12.");
            Docx(Path.Combine(root, "Documents", "RH - pedido.docx"), "Pedido de férias para janeiro de 2027");
            File.WriteAllText(Path.Combine(root, "Documents", "outra.txt"), "Nada a ver com descanso.");

            var hits = ContentSearch.Find([root], "ferias janeiro", null, null, null, null, useIndex: false);
            Assert.Equal(["anotacoes.txt", "RH - pedido.docx"], hits.Select(h => Path.GetFileName(h.Path)).Order(StringComparer.OrdinalIgnoreCase));
            // the kind and the name narrow it
            Assert.Equal(["RH - pedido.docx"], ContentSearch.Find([root], "férias", null, "documento", null, null, useIndex: false)
                .Where(h => h.Path.EndsWith(".docx")).Select(h => Path.GetFileName(h.Path)));
            Assert.Single(ContentSearch.Find([root], "férias", "pedido", null, null, null, useIndex: false));
            Assert.Empty(ContentSearch.Find([root], "boleto", null, null, null, null, useIndex: false));
            // only letters and digits ever reach the index's query
            Assert.Equal(["férias", "2026", "drop", "table"], ContentSearch.Terms("férias' 2026 \"; DROP TABLE --"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task JarvisSearchesInsideFiles()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(Path.Combine(folder, "Arquivos", "Documents"));
        File.WriteAllText(Path.Combine(folder, "Arquivos", "Documents", "contrato.txt"), "Cláusula 7: multa de 10% por atraso.");
        JarvisBrain.MemoryOverride = folder;
        JarvisBrain.DryRun = true;
        try
        {
            var brain = new JarvisBrain(new FeatureTests.Host(), () => "Teste");
            Assert.Contains("contrato.txt", await brain.RunToolAsync("achar_arquivo", """{"conteudo":"clausula multa"}"""));
            // a wrong guess at the name doesn't hide the file with that text inside
            Assert.Contains("contrato.txt", await brain.RunToolAsync("achar_arquivo", """{"busca":"aluguel_final","conteudo":"multa"}"""));
            Assert.Contains("Não achei nenhum arquivo com", await brain.RunToolAsync("achar_arquivo", """{"conteudo":"piscina"}"""));
            Assert.Contains("Não tem imagem nesta conversa", await brain.RunToolAsync("editar_print", """{"acao":"marcar","alvo":"erro"}"""));
        }
        finally
        {
            JarvisBrain.DryRun = false;
            JarvisBrain.MemoryOverride = null;
            Directory.Delete(folder, true);
        }
    }

    /// <summary>INDEX_RUN=1 (on a PC with indexed files): Windows' index answers through the same query the app uses.</summary>
    [Fact]
    public void WindowsSearchIndexAnswers()
    {
        if (Environment.GetEnvironmentVariable("INDEX_RUN") != "1") return;
        var hits = ContentSearch.Find(FileFinder.DefaultRoots(), Environment.GetEnvironmentVariable("INDEX_WORD") ?? "dynamic", null, null, null, null);
        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.True(File.Exists(h.Path), h.Path));
    }

    [Fact]
    public void FindsTheTextToEditInThePicture()
    {
        List<(string, RectangleF)> lines =
        [
            ("Build started", new RectangleF(10, 10, 200, 20)),
            ("Program.cs(42,17): error CS0103: The name 'contador' does not exist", new RectangleF(10, 40, 600, 20)),
            ("Contato: joao.silva@gmail.com  CPF 123.456.789-09", new RectangleF(10, 70, 500, 20)),
            ("Ligue (47) 99876-5432", new RectangleF(10, 100, 300, 20)),
        ];
        Assert.Equal(40, Assert.Single(PrintEditor.Find(lines, "error CS0103")).Y);
        // words in any order, no accents or case; OCR's O/0 mix-ups don't matter
        Assert.Equal(40, Assert.Single(PrintEditor.Find(lines, "does CONTADOR")).Y);
        Assert.Equal(40, Assert.Single(PrintEditor.Find(lines, "CSO1O3")).Y);
        Assert.Equal(70, Assert.Single(PrintEditor.Find(lines, "meu email")).Y);
        Assert.Equal(70, Assert.Single(PrintEditor.Find(lines, "cpf")).Y);
        Assert.Equal(100, Assert.Single(PrintEditor.Find(lines, "telefone")).Y);
        Assert.Empty(PrintEditor.Find(lines, "senha"));
        Assert.Empty(PrintEditor.Find(lines, ""));
    }

    [Fact]
    public async Task MarksCropsHidesAndCaptionsARealPicture()
    {
        if (!ScreenOcr.Available) return; // no OCR language on this Windows
        var folder = NewFolder();
        var path = Path.Combine(folder, "print.png");
        using (var picture = new Bitmap(900, 300))
        using (var g = Graphics.FromImage(picture))
        using (var font = new Font("Segoe UI", 22, GraphicsUnit.Pixel))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString("Compilando o projeto agora", font, Brushes.Black, 30, 40);
            g.DrawString("error CS0103: nome contador inexistente", font, Brushes.Black, 30, 80);
            g.DrawString("Contato: joao.silva@gmail.com", font, Brushes.Black, 30, 120);
            picture.Save(path);
        }
        try
        {
            var (marked, said) = await PrintEditor.EditAsync(path, "marcar", "CS0103", "");
            using (var original = new Bitmap(path))
            {
                var seen = await ScreenOcr.ReadLinesAsync(original);
                Assert.True(marked != null, said + " | OCR: " + string.Join(" / ", seen?.Select(l => $"{l.Text}@{l.Box}") ?? []));
            }
            Assert.Contains("Marquei", said);
            using (var m = new Bitmap(marked!))
                Assert.Contains(Enumerable.Range(0, m.Width).SelectMany(x => new[] { m.GetPixel(x, 80), m.GetPixel(x, 82) }), p => p.R > 200 && p.G < 90 && p.B < 90);

            var (cropped, _) = await PrintEditor.EditAsync(path, "recortar", "contador", "");
            using (var c = new Bitmap(cropped!)) Assert.True(c.Height < 300 && c.Width <= 900);

            var (hidden, _) = await PrintEditor.EditAsync(path, "esconder", "email", "");
            using (var h = new Bitmap(hidden!))
                Assert.DoesNotContain("gmail", await ScreenOcr.ReadAsync(h) ?? "");

            var (captioned, _) = await PrintEditor.EditAsync(path, "escrever", "", "Olha esse erro");
            using (var t = new Bitmap(captioned!)) Assert.True(t.Height > 300);

            Assert.Null((await PrintEditor.EditAsync(path, "marcar", "palavra que não existe", "")).Path);
            // the original is never touched, every edit is its own file
            using (var o = new Bitmap(path)) Assert.Equal(300, o.Height);
            Assert.Equal(5, Directory.GetFiles(folder).Length);
            // PRINT_KEEP=<folder>: keeps the edited pictures to look at
            if (Environment.GetEnvironmentVariable("PRINT_KEEP") is { Length: > 0 } keep)
                foreach (var file in Directory.GetFiles(folder)) File.Copy(file, Path.Combine(keep, Path.GetFileName(file)), true);
        }
        finally { Directory.Delete(folder, true); }
    }
}
