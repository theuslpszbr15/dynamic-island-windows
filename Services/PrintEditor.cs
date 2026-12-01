using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// "Circula o erro", "recorta só a mensagem", "esconde meu e-mail", "escreve 'olha isso' embaixo": Jarvis edits a
/// picture by what is written in it (Windows OCR finds where). The original stays; the edited copy is a new file.
/// </summary>
public static class PrintEditor
{
    // what people want hidden, by kind instead of the exact text
    static readonly Dictionary<string, Regex> Kinds = new()
    {
        ["email"] = new(@"[\w.+-]+@[\w-]+\.[\w.]+", RegexOptions.IgnoreCase),
        ["cpf"] = new(@"\d{3}\.?\d{3}\.?\d{3}-?\d{2}"),
        ["telefone"] = new(@"(\(?\d{2}\)?\s?)?9?\d{4}-?\d{4}"),
        ["cartao"] = new(@"(\d{4}[ -]?){3}\d{4}"),
    };

    static string? KindOf(string target) => Watchers.Plain(target) switch
    {
        "email" or "e-mail" or "meu email" or "meu e-mail" or "emails" => "email",
        "cpf" or "meu cpf" => "cpf",
        "telefone" or "celular" or "numero" or "meu telefone" or "meu numero" => "telefone",
        "cartao" or "numero do cartao" or "cartao de credito" => "cartao",
        _ => null,
    };

    /// <summary>Where <paramref name="target"/> is among the OCR lines: the lines that contain it (accents and case don't
    /// matter), else the lines with all its words; "email", "cpf", "telefone" and "cartão" find those kinds of text.</summary>
    public static List<RectangleF> Find(IReadOnlyList<(string Text, RectangleF Box)> lines, string target)
    {
        target = target.Trim().Trim('"', '\'');
        if (target.Length == 0) return [];
        if (KindOf(target) is { } kind) return lines.Where(l => Kinds[kind].IsMatch(l.Text)).Select(l => l.Box).ToList();
        var plain = Loose(target);
        // OCR also splits words ("CSOI 03"): the whole text is compared without spaces
        var compact = Regex.Replace(plain, @"\s+", "");
        var whole = lines.Where(l => Regex.Replace(Loose(l.Text), @"\s+", "").Contains(compact)).Select(l => l.Box).ToList();
        if (whole.Count > 0) return whole;
        var words = Regex.Split(plain, @"\W+").Where(w => w.Length > 1).ToList();
        return words.Count == 0 ? [] : lines.Where(l => words.All(w => Loose(l.Text).Contains(w))).Select(l => l.Box).ToList();
    }

    /// <summary>Without accents or case, and with the letters OCR mistakes for digits (O/0, l/I/1) made the same.</summary>
    static string Loose(string text) => Watchers.Plain(text).Replace('o', '0').Replace('l', '1').Replace('i', '1');

    /// <summary>The edited copy's path (next to the original, never over it), or null and why.</summary>
    public static async Task<(string? Path, string Message)> EditAsync(string path, string action, string target, string caption)
    {
        Bitmap image;
        using (var file = new Bitmap(path)) image = new Bitmap(file); // a copy: the original file isn't kept locked
        using var _ = image;
        List<RectangleF> boxes = [];
        if (action is "marcar" or "recortar" or "esconder")
        {
            if (target.Trim().Length == 0) return (null, "Diga o que procurar na imagem (um trecho do texto, ou email/cpf/telefone/cartão).");
            if (await ScreenOcr.ReadLinesAsync(image) is not { } lines) return (null, "O Windows não tem leitura de texto (OCR) instalada.");
            boxes = Find(lines, target).Take(8).ToList();
            if (boxes.Count == 0) return (null, $"Não achei \"{target}\" escrito na imagem.");
        }
        var scale = Math.Max(1f, image.Width / 1600f);
        Bitmap result;
        string suffix;
        switch (action)
        {
            case "marcar":
                result = new Bitmap(image);
                using (var g = Graphics.FromImage(result))
                using (var pen = new Pen(Color.FromArgb(255, 255, 59, 48), 4 * scale) { LineJoin = LineJoin.Round })
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    foreach (var box in boxes) g.DrawPath(pen, Rounded(Inflate(box, 8 * scale, 6 * scale), 10 * scale));
                }
                suffix = "marcado";
                break;
            case "recortar":
                var area = boxes.Aggregate(RectangleF.Union);
                area = Rectangle.Round(Inflate(area, 160 * scale, 110 * scale));
                area.Intersect(new RectangleF(0, 0, image.Width, image.Height));
                result = image.Clone(Rectangle.Round(area), PixelFormat.Format32bppArgb);
                suffix = "recortado";
                break;
            case "esconder":
                result = new Bitmap(image);
                using (var g = Graphics.FromImage(result))
                using (var cover = new SolidBrush(Color.FromArgb(255, 44, 44, 46)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    foreach (var box in boxes) g.FillPath(cover, Rounded(Inflate(box, 6 * scale, 4 * scale), 6 * scale));
                }
                suffix = "escondido";
                break;
            case "escrever":
                if (caption.Trim().Length == 0) return (null, "Diga o texto para escrever na imagem.");
                var bar = (int)(56 * scale);
                result = new Bitmap(image.Width, image.Height + bar, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(result))
                using (var font = new Font("Segoe UI Semibold", 20 * scale, GraphicsUnit.Pixel))
                {
                    g.DrawImage(image, 0, 0, image.Width, image.Height);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(255, 28, 28, 30)), 0, image.Height, image.Width, bar);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    var layout = new RectangleF(16 * scale, image.Height, image.Width - 32 * scale, bar);
                    g.DrawString(caption.Trim(), font, Brushes.White, layout, new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter });
                }
                suffix = "com texto";
                break;
            default:
                return (null, "Use marcar, recortar, esconder ou escrever.");
        }
        using (result)
        {
            var output = NewName(path, suffix);
            result.Save(output, ImageFormat.Png);
            var what = action switch
            {
                "marcar" => $"Marquei em vermelho {boxes.Count} lugar(es) com \"{target}\"",
                "recortar" => $"Recortei em volta de \"{target}\"",
                "esconder" => $"Escondi {boxes.Count} trecho(s) com \"{target}\"",
                _ => "Escrevi o texto embaixo da imagem",
            };
            return (output, what + ". A original continua igual.");
        }
    }

    static RectangleF Inflate(RectangleF r, float x, float y) => RectangleF.FromLTRB(r.Left - x, r.Top - y, r.Right + x, r.Bottom + y);

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static string NewName(string path, string suffix)
    {
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var output = Path.Combine(folder, $"{name} ({suffix}).png");
        for (var i = 2; File.Exists(output); i++) output = Path.Combine(folder, $"{name} ({suffix} {i}).png");
        return output;
    }
}
