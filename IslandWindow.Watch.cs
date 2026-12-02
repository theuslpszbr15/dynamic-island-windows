using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

// "Me avisa quando terminar" (a program closing, a download, a file that stops growing), "lê isso pra mim" (the
// selected text out loud, also on a shortcut) and the bigger island for whoever needs larger text.
public partial class IslandWindow
{
    readonly List<JarvisWatch> _watches = [];
    readonly IWatchProbe _watchProbe = new SystemWatchProbe();
    DispatcherTimer? _finishTimer;
    CancellationTokenSource? _reading;

    string IJarvisHost.Watch(string kind, string target, string? label)
    {
        if (kind == "parar")
        {
            var count = _watches.Count;
            _watches.Clear();
            _finishTimer?.Stop();
            return count == 0 ? "Não estava vigiando nada." : $"Parei de vigiar ({count}).";
        }
        if (_watches.Count >= Watchers.Max) return "Já estou vigiando coisas demais; peça para parar alguma antes.";
        var (watch, message) = Watchers.Start(kind, target, label, _watchProbe, DateTime.Now);
        if (watch == null) return message;
        if (_watches.Any(w => Watchers.Same(w, watch))) return "Já estou vigiando isso; aviso quando terminar.";
        _watches.Add(watch);
        _finishTimer ??= MakeTimer(3, WatchesTick);
        _finishTimer.Start();
        return message;
    }

    void WatchesTick()
    {
        var now = DateTime.Now;
        foreach (var watch in _watches.ToList())
        {
            if (Watchers.Tick(watch, _watchProbe, now) is not { } done) continue;
            _watches.Remove(watch);
            if (done.Length == 0) continue;
            ShowActions("Terminou", done, [], glyph: "\uE930", seconds: 15, important: true, pet: PetView.Mood.Happy);
            PlayChime();
            _phone?.PublishNotification("Jarvis", "Terminou", done);
            if (_settings.JarvisSpeak && Jarvis.CanSpeak && _reading == null) _ = Jarvis.SpeakAsync(done);
        }
        if (_watches.Count == 0) _finishTimer?.Stop();
    }

    async Task<string> IJarvisHost.ReadAloudAsync(string? text)
    {
        if (!Jarvis.CanSpeak) return "Não há voz instalada: baixe a voz nas configurações do Jarvis ou instale a voz em português do Windows.";
        if (string.IsNullOrWhiteSpace(text))
        {
            var target = _jarvisTarget;
            if (target == IntPtr.Zero || !Native.IsWindowVisibleNow(target)) return "Não sei de qual janela: selecione o texto e use o atalho de ler em voz alta.";
            _jarvisWindow?.Close();
            await Task.Delay(80);
            if (!Native.BringForward(target)) return "O Windows não deixou voltar para a janela do texto.";
            await Task.Delay(150);
            text = await TextPaster.CopySelectionAsync();
            if (string.IsNullOrWhiteSpace(text)) return "Não tem texto selecionado nessa janela. Selecione o texto e peça de novo.";
        }
        var words = ReadAloud(text);
        return $"Lendo em voz alta no PC agora ({words} palavras). Diga isso em uma frase curta e que é só pedir para parar " +
               $"(ou apertar {Hotkeys.Keys(_settings, "read")}).";
    }

    /// <summary>The shortcut: reads the selection in the app in front; pressed again while reading, stops.</summary>
    async void ReadSelectionAloud()
    {
        if (_reading != null)
        {
            StopReading();
            ShowInfo("\uE767", "Leitura parada", "", glyphColor: JarvisColor, seconds: 1.5);
            return;
        }
        if (!Jarvis.CanSpeak)
        {
            ShowInfo("\uE767", "Sem voz instalada", "Configurar", glyphColor: JarvisColor,
                action: () => ((App)System.Windows.Application.Current).ShowSettings("jarvis"), seconds: 5);
            return;
        }
        if (await TextPaster.CopySelectionAsync() is not { Length: > 0 } selected)
        {
            ShowInfo("\uE767", "Selecione um texto para ouvir", "", glyphColor: JarvisColor, seconds: 2.5, asked: true);
            return;
        }
        ReadAloud(selected);
    }

    /// <summary>Speaks a long text a piece at a time (the voices take up to 4000 characters); returns the word count.</summary>
    int ReadAloud(string text)
    {
        StopReading();
        var cancel = _reading = new CancellationTokenSource();
        var parts = ReadingParts(text);
        ShowInfo("\uE767", "Lendo em voz alta", Hotkeys.Keys(_settings, "read") + " para parar", glyphColor: JarvisColor, seconds: 4);
        _ = Read();
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        async Task Read()
        {
            try
            {
                foreach (var part in parts)
                {
                    if (cancel.IsCancellationRequested) break;
                    await Jarvis.SpeakAsync(part);
                }
            }
            finally { if (_reading == cancel) _reading = null; }
        }
    }

    string IJarvisHost.StopReadingAloud()
    {
        if (_reading == null) return "Não estava lendo nada.";
        StopReading();
        return "Parei a leitura.";
    }

    void StopReading()
    {
        if (_reading == null) return;
        _reading.Cancel();
        _reading = null;
        Jarvis.StopSpeaking();
    }

    /// <summary>Pieces of about 1200 characters, cut at the end of a sentence (or a space) so the voice doesn't stop mid-word.</summary>
    internal static List<string> ReadingParts(string text, int size = 1200)
    {
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        var parts = new List<string>();
        while (text.Length > size)
        {
            var cut = text.LastIndexOfAny(['.', '!', '?', ';', ':'], size - 1, size / 2);
            if (cut < 0) cut = text.LastIndexOf(' ', size - 1);
            if (cut <= 0) cut = size - 1;
            parts.Add(text[..(cut + 1)].Trim());
            text = text[(cut + 1)..].TrimStart();
        }
        if (text.Length > 0) parts.Add(text);
        return parts;
    }

    /// <summary>The whole island (text, icons, cards) drawn bigger: 100% to 150%.</summary>
    internal double IslandScale => Math.Clamp(_settings.IslandSize, 100, 150) / 100.0;

    public void ApplyIslandSize() => PositionWindow();
}
