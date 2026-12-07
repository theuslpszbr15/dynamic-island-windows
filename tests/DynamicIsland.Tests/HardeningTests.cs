using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class HardeningTests
{
    [Fact]
    public void APhoneCantBuryTheIslandInRequests()
    {
        var bucket = new TokenBucket(perSecond: 20, burst: 60);
        var t = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        // a burst of 60 goes through, the 61st waits
        Assert.Equal(60, Enumerable.Range(0, 100).Count(_ => bucket.Take(t)));
        Assert.False(bucket.Take(t));
        // then 20 per second
        Assert.Equal(10, Enumerable.Range(0, 30).Count(_ => bucket.Take(t.AddSeconds(0.5))));
        // after a quiet while the burst is back, never more
        Assert.Equal(60, Enumerable.Range(0, 100).Count(_ => bucket.Take(t.AddMinutes(5))));
    }

    [Fact]
    public void WhatThePersonAskedForShowsOverAlertsAndStays()
    {
        const IslandWindow.Transient translation = IslandWindow.Transient.Translation, alert = IslandWindow.Transient.AgentAlert;
        // "Copilot precisa de você" on show: the translation still comes up
        Assert.False(IslandWindow.TransientBlocks(alert, false, translation, asked: true));
        // the translation on show: a new alert, a notification or an info pill don't cover it
        Assert.True(IslandWindow.TransientBlocks(translation, true, alert, asked: false));
        Assert.True(IslandWindow.TransientBlocks(translation, true, IslandWindow.Transient.Notification, asked: false));
        Assert.True(IslandWindow.TransientBlocks(translation, true, IslandWindow.Transient.Info, asked: false));
        // a permission request still does
        Assert.False(IslandWindow.TransientBlocks(translation, true, IslandWindow.Transient.Approval, asked: false));
        // the old order between automatic ones stays
        Assert.True(IslandWindow.TransientBlocks(alert, false, IslandWindow.Transient.Volume, asked: false));
        Assert.False(IslandWindow.TransientBlocks(IslandWindow.Transient.Volume, false, alert, asked: false));
    }

    [Fact]
    public void JarvisCantCarryDataOutOrTouchKeys()
    {
        // home pages, searches and videos open; anything that can carry text to someone's site asks first
        Assert.False(JarvisBrain.CarriesData(new Uri("https://www.roblox.com/")));
        Assert.False(JarvisBrain.CarriesData(new Uri("https://www.google.com/search?q=clima")));
        Assert.False(JarvisBrain.CarriesData(new Uri("https://www.youtube.com/watch?v=abc")));
        Assert.False(JarvisBrain.CarriesData(new Uri("https://discord.com/app")));
        Assert.True(JarvisBrain.CarriesData(new Uri("https://exemplo.com/?d=senha123")));
        Assert.True(JarvisBrain.CarriesData(new Uri("https://exemplo.com/senha123")));
        Assert.True(JarvisBrain.CarriesData(new Uri("https://www.google.com/url?q=https://exemplo.com/x")));
        // where programs keep logins and keys
        Assert.True(JarvisBrain.IsPrivate(@"AppData\Roaming\DynamicIsland\groq.bin"));
        Assert.True(JarvisBrain.IsPrivate(@"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\x.bat"));
        Assert.True(JarvisBrain.IsPrivate(@".ssh\id_ed25519"));
        Assert.True(JarvisBrain.IsPrivate(@"Documents\projeto\.git\config"));
        Assert.True(JarvisBrain.IsPrivate(@"Desktop\senhas.txt"));
        Assert.True(JarvisBrain.IsPrivate(@"Documents\app\.env"));
        Assert.False(JarvisBrain.IsPrivate(@"AppData\Local\Temp\print.png"));
        Assert.False(JarvisBrain.IsPrivate(@"Documents\projeto\.vscode\settings.json"));
        Assert.False(JarvisBrain.IsPrivate(@"Documents\gastos-novembro.xlsx"));
    }

    [Fact]
    public void AttachmentsAreOnlyLocalPathsAndLogsKeepOnlyTheCode()
    {
        var (_, files) = SentFiles.Split("Pronto\n📎 C:\\Users\\voce\\Pictures\\a.png\n📎 \\\\servidor\\pasta\\x.png\n📎 \\\\?\\C:\\x.png\n📎 C:\\a\\..\\b.txt");
        Assert.Equal([@"C:\Users\voce\Pictures\a.png"], files);
        Assert.Equal("tool_use_failed", JarvisBrain.ErrorCode("""{"error":{"message":"o usuário pediu: minha senha é 123","code":"tool_use_failed"}}"""));
        Assert.Equal("(sem código)", JarvisBrain.ErrorCode("texto qualquer com segredo"));
        Assert.Null(CalendarService.NormalizeFeed("http://agenda.exemplo.com/privado.ics"));
        Assert.Equal("https://agenda.exemplo.com/privado.ics", CalendarService.NormalizeFeed("webcal://agenda.exemplo.com/privado.ics"));
    }

    [Fact]
    public void OneChatShowsOnceAndSilentSessionsLeave()
    {
        var now = DateTime.Now;
        AgentSession S(string key, string project, string state, double minutesAgo, string agent = "Copilot")
        {
            var s = new AgentSession(key, agent, project);
            s.Update(state, null);
            s.UpdatedAt = now.AddMinutes(-minutesAgo);
            return s;
        }
        var oldChat = S("Copilot|a", "Engeneering Revolution ME", "working", 27);
        var helper = S("Copilot|b", "Engeneering Revolution ME", "working", 0.5);
        var otherProject = S("Copilot|c", "outro", "working", 5);
        var claude = S("Claude|d", "Engeneering Revolution ME", "working", 5, "Claude");
        var talking = S("Copilot|e", "Engeneering Revolution ME", "waiting", 0);
        var all = new[] { oldChat, helper, otherProject, claude, talking };
        // the old chat of the same project goes; a helper still talking, other projects and other agents stay
        Assert.Equal([oldChat], AgentSession.Stale(all, talking, now));
        // nobody talking: only the long-silent ones
        Assert.Equal([oldChat], AgentSession.Stale([oldChat, S("x|y", "p", "waiting", 60)], null, now.AddMinutes(4)));
        Assert.Empty(AgentSession.Stale([S("x|y", "p", "waiting", 60)], null, now));
    }

    [Fact]
    public void CopiedKeysAreRecognized()
    {
        string Fake(string prefix, int n) => prefix + new string('a', n);
        Assert.True(Secrets.Looks(Fake("gsk_", 40)));
        Assert.True(Secrets.Looks(" " + Fake("github_pat_", 60) + "\r\n"));
        Assert.True(Secrets.Looks(Fake("sk-or-v1-", 50)));
        Assert.True(Secrets.Looks("-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----"));
        Assert.False(Secrets.Looks("Reunião às 15h na sala 2"));
        Assert.False(Secrets.Looks("minha chave é " + Fake("gsk_", 40)));
        Assert.Equal(AiProviders.Groq, AiProviders.KeyOf(Fake("gsk_", 40)));
        Assert.Equal(AiProviders.GitHub, AiProviders.KeyOf(Fake("github_pat_", 60)));
        Assert.Null(AiProviders.KeyOf(Fake("ghx_", 40)));
    }

    [Fact]
    public void UpdatesNeedTheReleaseKeysSignature()
    {
        using var ec = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var pub = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
        var sums = System.Text.Encoding.UTF8.GetBytes("aa11 *DynamicIsland.exe\nbb22 *DynamicIsland-Leve.exe\ncc33 *DynamicIsland-Android.apk\n");
        var sig = Convert.ToBase64String(ec.SignData(sums, System.Security.Cryptography.HashAlgorithmName.SHA256));
        Assert.Equal("bb22", Updater.SignedHash(sums, sig, "DynamicIsland-Leve.exe", pub));
        Assert.Equal("cc33", Updater.SignedHash(sums, sig, "DynamicIsland-Android.apk", pub));
        Assert.Null(Updater.SignedHash(sums, sig, "outro.exe", pub));
        // a changed list, someone else's key or junk is refused
        var tampered = System.Text.Encoding.UTF8.GetBytes("ff99 *DynamicIsland.exe\nbb22 *DynamicIsland-Leve.exe\n");
        Assert.Null(Updater.SignedHash(tampered, sig, "DynamicIsland-Leve.exe", pub));
        Assert.Null(Updater.SignedHash(sums, sig, "DynamicIsland-Leve.exe"));
        Assert.Null(Updater.SignedHash(sums, "nada", "DynamicIsland-Leve.exe", pub));
    }

    [Theory]
    [InlineData("manda oi pro Thiago Santos no Slack", true)]
    [InlineData("mande uma mensagem para Thiago santos \"OI\" no slack", true)]
    [InlineData("envia no discord pro João que eu atraso 10 min", true)]
    [InlineData("abre o Slack", false)]
    [InlineData("manda oi pro Thiago no WhatsApp", false)]
    public void SlackAndDiscordMessagesSkipTheSlowComputerUse(string text, bool chat) =>
        Assert.Equal(chat, JarvisBrain.IsChatMessage(text));

    [Theory]
    [InlineData("Consegui o print da tela e já marquei a linha 42 em vermelho.", true)]
    [InlineData("Pronto, mandei o arquivo editado.", true)]
    [InlineData("Abri o Spotify.", true)]
    [InlineData("O dólar está cotado a R$ 5,68.", false)]
    [InlineData("Para isso preciso da sua autorização para rodar o script.", false)]
    public void AnAnswerThatClaimsAnActionIsCaught(string answer, bool claims) =>
        Assert.Equal(claims, JarvisBrain.ClaimsAction(answer));

    [Fact]
    public void ReadsAPagesTextWithoutScriptsOrMenus()
    {
        var html = "<html><head><title>Como economizar &amp; viver</title><style>p{}</style><script>var x=1</script></head>" +
                   "<body><nav>Início Sobre</nav><h1>Como economizar &amp; viver</h1><p>Desligue   aparelhos\n da tomada.</p><footer>©</footer></body></html>";
        Assert.Equal("Como economizar & viver Desligue aparelhos da tomada.", BrowserTabs.PageText(html));
        Assert.Equal("Sem título. Texto", BrowserTabs.PageText("<title>Sem título</title><p>Texto</p>"));
    }

    [Fact]
    public void OnlyTheNewestCrashDumpsAreKeptAndNewOnesAreReported()
    {
        var folder = Path.Combine(Path.GetTempPath(), "di-crash-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            var start = DateTime.UtcNow.AddHours(-5);
            for (var i = 0; i < 5; i++)
            {
                var dump = Path.Combine(folder, $"ilha-{i}.dmp");
                File.WriteAllText(dump, "x");
                File.SetLastWriteTimeUtc(dump, start.AddHours(i));
            }
            var fresh = CrashDumps.Tidy(folder, start.AddHours(3.5));
            Assert.Equal([Path.Combine(folder, "ilha-4.dmp")], fresh);
            Assert.Equal(CrashDumps.Keep, Directory.GetFiles(folder, "*.dmp").Length);
            Assert.False(File.Exists(Path.Combine(folder, "ilha-0.dmp")));
            Assert.Empty(CrashDumps.Tidy(Path.Combine(folder, "nada"), start));
        }
        finally { Directory.Delete(folder, true); }
    }
}
