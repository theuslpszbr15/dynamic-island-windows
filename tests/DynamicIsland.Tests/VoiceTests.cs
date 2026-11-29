using System.Text;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class VoiceTests
{
    const int Rate = 22050;

    [Theory]
    [InlineData("Duas lentes. - **60 mm**: boa para retratos. - **16 mm**: mais cena.", "Duas lentes. 60 mm: boa para retratos. 16 mm: mais cena.")]
    [InlineData("Opções:\n- **rápido**\n- lento", "Opções: rápido. lento")]
    [InlineData("Ele disse “normal”, ok.", "Ele disse normal, ok.")]
    [InlineData(@"Print salvo em C:\Users\Matheus Lopes.DESKTOP\Pictures\Screenshots\Jarvis 2026-11-28 184712.png. Está no Chat.", "Print salvo em o arquivo. Está no Chat.")]
    [InlineData("Pronto.\n📎 C:\\Users\\a\\b.png", "Pronto.")]
    [InlineData("Bora lá 🚀 tudo certo ✅!", "Bora lá tudo certo !")]
    [InlineData("O link é https://www.youtube.com/watch?v=abc123 pronto.", "O link é youtube.com pronto.")]
    public void SpeechTextDropsMarkdown(string text, string spoken) => Assert.Equal(spoken, Jarvis.SpeechText(text));

    [Fact]
    public void LongAnswersAreSpokenOnlyAtTheStart()
    {
        var text = string.Concat(Enumerable.Repeat("Uma API é um contrato entre programas. ", 20));
        var spoken = Jarvis.SpeechText(text);
        Assert.True(spoken.Length < 420, spoken);
        Assert.EndsWith("O resto está na tela.", spoken);
    }

    [Theory]
    [InlineData("Ei, Jarvis.", true)]
    [InlineData("Ok Jarvis!", true)]
    [InlineData("E aí, Jarbas?", true)]
    [InlineData("Jarvis", true)]
    [InlineData("E aí!", false)]
    [InlineData("vamos jogar agora", false)]
    public void WakePhrase(string heard, bool call) => Assert.Equal(call, WakeWord.IsCall(heard));

    // 16-bit mono WAV: (seconds, loud) pieces in a row
    static byte[] Wave(params (double Seconds, bool Loud)[] pieces)
    {
        var samples = new List<short>();
        foreach (var (seconds, loud) in pieces)
            for (var i = 0; i < (int)(seconds * Rate); i++) samples.Add(loud ? (short)(Math.Sin(i * 0.2) * 8000) : (short)0);
        var data = samples.SelectMany(BitConverter.GetBytes).ToArray();
        var wav = new List<byte>();
        wav.AddRange(Encoding.ASCII.GetBytes("RIFF"));
        wav.AddRange(BitConverter.GetBytes(36 + data.Length));
        wav.AddRange(Encoding.ASCII.GetBytes("WAVEfmt "));
        wav.AddRange(BitConverter.GetBytes(16));
        wav.AddRange(BitConverter.GetBytes((short)1));
        wav.AddRange(BitConverter.GetBytes((short)1));
        wav.AddRange(BitConverter.GetBytes(Rate));
        wav.AddRange(BitConverter.GetBytes(Rate * 2));
        wav.AddRange(BitConverter.GetBytes((short)2));
        wav.AddRange(BitConverter.GetBytes((short)16));
        wav.AddRange(Encoding.ASCII.GetBytes("data"));
        wav.AddRange(BitConverter.GetBytes(data.Length));
        wav.AddRange(data);
        return [.. wav];
    }

    [Fact]
    public void ACommaPauseGetsLonger()
    {
        var wav = Wave((0.4, true), (0.11, false), (0.4, true));
        var stretched = Jarvis.StretchPauses(wav);
        Assert.Equal(0.91 + 0.17, Jarvis.Duration(stretched).TotalSeconds, 2);
    }

    [Fact]
    public void SentenceEndsAndTinyGapsStayAsTheyAre()
    {
        var wav = Wave((0.4, true), (0.4, false), (0.4, true), (0.03, false), (0.4, true), (0.3, false));
        Assert.Same(wav, Jarvis.StretchPauses(wav));
        Assert.Equal(1.93, Jarvis.Duration(wav).TotalSeconds, 2);
    }
}
