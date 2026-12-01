using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Jarvis's personalities and the game meter.</summary>
[Collection("Jarvis statics")]
public class PersonalityAndHudTests
{
    [Theory]
    [InlineData("zoeiro", "zoeiro")]
    [InlineData("fica sério", "serio")]
    [InlineData("modo mãe", "mae")]
    [InlineData("Mãe preocupada", "mae")]
    [InlineData("volta ao normal", "padrao")]
    [InlineData("mais engraçado", "zoeiro")]
    [InlineData("FORMAL", "formal")]
    public void PersonalitiesByWhatPeopleSay(string said, string id) => Assert.Equal(id, Personalities.Find(said)!.Id);

    [Fact]
    public void UnknownPersonalityFallsBackToTheDefault()
    {
        Assert.Null(Personalities.Find("pirata"));
        Assert.Equal("padrao", Personalities.For("pirata").Id);
        Assert.Equal("padrao", Personalities.For(null).Id);
        Assert.All(Personalities.All, p => Assert.InRange(p.Rate, 0.8, 1.3));
    }

    [Fact]
    public async Task JarvisChangesHowHeTalksAndUndoBringsItBack()
    {
        var folder = Path.Combine(Path.GetTempPath(), "jarvis-jeito-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        JarvisBrain.MemoryOverride = folder;
        var host = new FeatureTests.Host();
        var before = Jarvis.Personality;
        try
        {
            var brain = new JarvisBrain(host, () => "Teste");
            Assert.Contains("Zoeiro", await brain.RunToolAsync("mudar_personalidade", """{"personalidade":"zoeiro"}"""));
            Assert.Equal("zoeiro", host.Settings.JarvisPersonality);
            Assert.Equal("zoeiro", Jarvis.Personality.Id);
            Assert.Contains("Não conheço", await brain.RunToolAsync("mudar_personalidade", """{"personalidade":"pirata"}"""));
            Assert.Contains("Padrão", await brain.RunToolAsync("desfazer", "{}"));
            Assert.Equal("padrao", host.Settings.JarvisPersonality);
        }
        finally
        {
            Jarvis.Personality = before;
            JarvisBrain.MemoryOverride = null;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void TheGameMeterShowsPingTimeAndSong()
    {
        var parts = IslandWindow.HudParts(144, 63, 87, 41, 28, TimeSpan.FromMinutes(65.5), "Blinding Lights (Extended Version Remix)");
        Assert.Equal(["144", "63° 87%", "41%", "28", "1:05:30", "♫ Blinding Lights (Extended…"], parts.Select(p => p.Value));
        Assert.Equal(["FPS", "GPU", "CPU", "ms", "", ""], parts.Select(p => p.Label));
        Assert.Equal(IslandWindow.HudLevel.Good, parts[3].Level);
        // the first minute and an unknown ping or song don't take space
        Assert.Equal(["FPS", "CPU"], IslandWindow.HudParts(25, null, null, 10, null, TimeSpan.FromSeconds(30), null).Select(p => p.Label));
        Assert.Equal(IslandWindow.HudLevel.Bad, IslandWindow.HudParts(25, null, null, 10, 300, TimeSpan.Zero, null)[2].Level);
        Assert.Equal("12:04", IslandWindow.HudParts(null, null, null, 10, null, new TimeSpan(0, 12, 4), null)[1].Value);
    }
}
