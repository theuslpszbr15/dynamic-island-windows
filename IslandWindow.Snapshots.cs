using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

// Dev tool: `DynamicIsland.exe --snapshot <folder>` renders every island state to PNG with demo data.
public partial class IslandWindow
{
    public bool SnapshotMode { get; init; }

    public async Task RunSnapshotsAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        _ready = true;
        PetView.Still = true;
        PetView.SetDefaultOutfit(PetOutfit.None);

        // DI_SNAPSHOT_ALPHA=1: also the island alone on transparency (alpha\<name>.png), for videos
        var alpha = Environment.GetEnvironmentVariable("DI_SNAPSHOT_ALPHA") == "1";
        if (alpha) Directory.CreateDirectory(System.IO.Path.Combine(folder, "alpha"));

        async Task Shot(string name, FrameworkElement? what = null)
        {
            await Task.Delay(1100);
            const double scale = 2;
            var target = what ?? Root;
            var bounds = new Rect(0, 0, target.ActualWidth, target.ActualHeight);
            async Task Save(string path, bool backdrop)
            {
                var bitmap = new RenderTargetBitmap((int)(bounds.Width * scale), (int)(bounds.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                if (backdrop)
                {
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen())
                        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1F, 0x4E, 0x8C), Color.FromRgb(0x6A, 0x8F, 0xC9), 90), null, bounds);
                    bitmap.Render(visual);
                }
                bitmap.Render(target);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                await using var stream = File.Create(path);
                encoder.Save(stream);
            }
            await Save(System.IO.Path.Combine(folder, name + ".png"), backdrop: true);
            if (alpha) await Save(System.IO.Path.Combine(folder, "alpha", name + ".png"), backdrop: false);
        }

        await Shot("01-compact-clock");

        OnMedia(new MediaSnapshot("Blinding Lights", "The Weeknd", DemoArt(), Color.FromRgb(0xFF, 0x6B, 0x8A), true,
            TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(200), DateTimeOffset.Now, "Spotify"));
        await Shot("02-now-playing");
        _transient = Transient.None; Retarget();
        await Shot("03-compact-media");

        OnVolume(0.62f, false);
        await Shot("04-volume");
        _transient = Transient.None;

        SetExpanded(true, PageMedia);
        await Shot("05-expanded-media");
        ShowPage(PageSystem, 1);
        await Shot("06-expanded-system");
        foreach (var path in new[] { Environment.ProcessPath!, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"C:\Windows\notepad.exe" })
            Files.Add(new FileItem(path));
        var phoneLink = _settings.PhoneLink;
        _settings.PhoneLink = true;
        UpdatePhoneSend();
        ShowPage(PageFiles, 1);
        await Shot("07-expanded-files");
        _settings.PhoneLink = phoneLink;
        UpdatePhoneSend();
        SetExpanded(false);

        // Real end-to-end path: hook process -> named pipe -> island.
        _hub.Start();
        await Task.Delay(300);
        async Task Hook(string json)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "hook claude")
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
            };
            using var process = System.Diagnostics.Process.Start(psi)!;
            await process.StandardInput.WriteAsync(json);
            process.StandardInput.Close();
            await process.WaitForExitAsync();
        }

        await Hook("""{"hook_event_name":"PostToolUse","session_id":"s1","cwd":"C:\\dev\\dynamic-island","tool_name":"Read","tool_input":{"file_path":"C:\\dev\\dynamic-island\\IslandWindow.xaml.cs"}}""");
        await Hook("""{"hook_event_name":"PreToolUse","session_id":"s1","cwd":"C:\\dev\\dynamic-island","tool_name":"Edit","tool_input":{"file_path":"C:\\dev\\dynamic-island\\IslandWindow.xaml.cs","old_string":"if (_expanded) return ExpandedSize;\n    var h = CompactHeight;","new_string":"if (_expanded) return ExpandedFor(_page);\n    var h = CompactHeight;"}}""");
        OnAgent(new AgentMessage("Codex", "s2", "working", "$ npm test", @"C:\dev\api", "run"));
        await Shot("08-compact-agent");
        await Hook("""{"hook_event_name":"Notification","session_id":"s1","cwd":"C:\\dev\\dynamic-island","message":"Claude needs your permission to use Bash"}""");
        await Shot("09-agent-alert");
        SetExpanded(true, PageAgents);
        await Shot("10-expanded-agents");
        OnAgent(new AgentMessage("Codex", "s2", "end", null, null));
        await Hook("""{"hook_event_name":"PostToolUse","session_id":"s1","cwd":"C:\\dev\\dynamic-island","tool_name":"Edit","tool_input":{"file_path":"C:\\dev\\dynamic-island\\IslandWindow.xaml.cs","old_string":"if (_expanded) return ExpandedSize;\n    var h = CompactHeight;","new_string":"if (_expanded) return ExpandedFor(_page);\n    var h = CompactHeight;"}}""");
        RefreshPage();
        await Shot("10b-agent-detail");
        SetExpanded(false);

        _settings.Shape = IslandShape.Notch;
        ApplyShape();
        await Shot("11-notch-compact");
        SetExpanded(true, PageMedia);
        await Shot("12-notch-expanded");
        SetExpanded(false);

        _settings.DiscreetIdle = true;
        Agents.Clear();
        ApplyShape();
        await Shot("13-discreet-handle");

        _settings.Shape = IslandShape.Pill;
        ApplyShape();
        SetExpanded(true, PageTimer);
        await Shot("14-timer-presets");
        StartTimer(25);
        _timerEnd = DateTime.Now + TimeSpan.FromSeconds(18 * 60 + 42);
        await Shot("15-expanded-timer");
        SetExpanded(false);
        await Shot("16-compact-timer");
        StopTimer();

        OnNotification(new IslandNotification("Slack", "Gabriel Paiva", "Bora testar a ilha nova hoje? Ficou muito boa", null));
        await Shot("17-notification");
        _transient = Transient.None;
        OnPrivacy(new PrivacyState(["Teams"], []));
        await Shot("18-microphone");
        _transient = Transient.None;
        Retarget();
        OnPrivacy(new PrivacyState(["Teams"], ["Teams"]));
        _transient = Transient.None;
        Retarget();
        await Shot("19-privacy-dots");

        OnPrivacy(PrivacyState.None);
        _settings.DiscreetIdle = false;
        _mediaSnap = null;
        ApplyShape();
        _lastActivity = DateTime.Now - TimeSpan.FromMinutes(5);
        UpdatePet();
        await Shot("20-pet-sleep");
        Touch();
        UpdatePet();
        CompactPet.React(PetView.Mood.Dizzy, 3);
        await Shot("21-pet-dizzy");

        _settings.Theme = "plum";
        ApplyShape();
        OnMedia(new MediaSnapshot("Blinding Lights", "The Weeknd", DemoArt(), Color.FromRgb(0xFF, 0x6B, 0x8A), true,
            TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(200), DateTimeOffset.Now));
        _transient = Transient.None;
        SetExpanded(true, PageMedia);
        await Shot("22-theme-ameixa");
        SetExpanded(false);
        _settings.Theme = "ocean";
        ApplyShape();
        await Shot("23-theme-oceano-dance");

        // every solid colour and the Aurora rim, the same song open (the promo film's theme montage)
        foreach (var (id, _, _) in IslandThemes.All)
        {
            if (id is IslandThemes.Glass or IslandThemes.Custom) continue;
            _settings.Theme = id;
            ApplyShape();
            _transient = Transient.None;
            SetExpanded(true, PageMedia);
            await Shot("70-theme-" + id);
            SetExpanded(false);
        }
        _settings.Theme = IslandThemes.Default;
        _settings.AuroraLook = true;
        ApplyShape();
        SetExpanded(true, PageMedia);
        await Shot("70-aurora");
        SetExpanded(false);
        _settings.AuroraLook = false;
        ApplyShape();

        _settings.Theme = IslandThemes.Default;
        _mediaSnap = null;
        Agents.Clear();
        foreach (var (species, name) in new[] { (PetSpecies.Bit, "bit"), (PetSpecies.Coco, "coco"), (PetSpecies.Pipoca, "pipoca"), (PetSpecies.Bu, "bu") })
        {
            _settings.Mascot = species;
            ApplyShape();
            await Shot("25-mascot-" + name);
        }
        _settings.Mascot = PetSpecies.Bit;
        ApplyShape();

        // Bit up close: idle, working (blue hoodie), waiting (orange), happy, annoyed, asleep
        var moods = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7)),
        };
        foreach (var (mood, tint) in new (PetView.Mood, Color?)[]
                 {
                     (PetView.Mood.Idle, null), (PetView.Mood.Working, AgentSession.Working), (PetView.Mood.Waiting, AgentSession.Waiting),
                     (PetView.Mood.Happy, null), (PetView.Mood.Annoyed, null), (PetView.Mood.Sleep, null),
                 })
        {
            var bit = new PetView { Species = PetSpecies.Bit, Active = false };
            bit.Tint(tint);
            bit.BaseMood = mood;
            moods.Children.Add(new System.Windows.Controls.Viewbox { Width = 110, Height = 110, Margin = new Thickness(12, 22, 12, 12), Child = bit });
        }
        var moodCard = new System.Windows.Controls.Border { Child = moods };
        moodCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        moodCard.Arrange(new Rect(moodCard.DesiredSize));
        moodCard.UpdateLayout();
        await Task.Delay(400);
        RecapWindow.SaveCard(moodCard, System.IO.Path.Combine(folder, "25-bit-moods.png"));

        // PatPat: the five frames of a pat, Bit on the top row and the other mascots below
        var patRows = new System.Windows.Controls.StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)) };
        foreach (var species in new[] { PetSpecies.Bit, PetSpecies.Coco, PetSpecies.Pipoca, PetSpecies.Bu })
        {
            var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            for (var frame = 0; frame < 5; frame++)
            {
                var pet = new PetView { FixedSpecies = species, Active = false };
                pet.ShowPatFrame(frame);
                row.Children.Add(new System.Windows.Controls.Viewbox { Width = 96, Height = 96, Margin = new Thickness(14, 30, 14, 8), Child = pet });
            }
            patRows.Children.Add(row);
        }
        var patCard = new System.Windows.Controls.Border { Child = patRows };
        patCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        patCard.Arrange(new Rect(patCard.DesiredSize));
        patCard.UpdateLayout();
        RecapWindow.SaveCard(patCard, System.IO.Path.Combine(folder, "26-patpat.png"));

        OnPetDizzy();
        await Shot("24-dizzy-card");

        // Glass blurs whatever is really on screen behind the island.
        _transient = Transient.None;
        _settings.Theme = IslandThemes.Glass;
        ApplyShape();
        OnMedia(new MediaSnapshot("Blinding Lights", "The Weeknd", DemoArt(), Color.FromRgb(0xFF, 0x6B, 0x8A), true,
            TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(200), DateTimeOffset.Now, "Spotify"));
        _transient = Transient.None;
        SetExpanded(true, PageMedia);
        await Task.Delay(600);
        CaptureGlass(true);
        await Shot("26-glass-media");
        SetExpanded(false);
        await Task.Delay(600);
        CaptureGlass(true);
        await Shot("27-glass-compact");

        // ── 1.3: approvals, info pill, lyrics, system extras, calendar, outfits, light theme, recap
        _settings.Theme = IslandThemes.Default;
        ApplyShape();
        var approval = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "hook claude")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        using (var hook = System.Diagnostics.Process.Start(approval)!)
        {
            await hook.StandardInput.WriteAsync("""{"hook_event_name":"PermissionRequest","session_id":"s9","cwd":"C:\\dev\\dynamic-island","tool_name":"Bash","tool_input":{"command":"git push origin main"}}""");
            hook.StandardInput.Close();
            await Task.Delay(1500);
            await Shot("28-approval-pill");
            OpenApproval();
            await Task.Delay(600);
            await Shot("28-approval");
            Answer("allow");
            var output = await hook.StandardOutput.ReadToEndAsync();
            await hook.WaitForExitAsync();
            File.WriteAllText(System.IO.Path.Combine(folder, "approval-output.txt"), output);
        }
        Agents.Clear();
        _transient = Transient.None;
        Retarget();

        ShowInfo("\uE8C8", "git commit -m \"feat: ilha 1.3\"", "Copiado");
        await Shot("29-info-clipboard");
        ShowInfo("\uE765", "Caps Lock ativado", "ABC", glyphColor: AgentSession.Done);
        await Shot("30-info-caps");
        _transient = Transient.None;

        OnMedia(new MediaSnapshot("Blinding Lights", "The Weeknd", DemoArt(), Color.FromRgb(0xFF, 0x6B, 0x8A), true,
            TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(200), DateTimeOffset.Now, "Spotify"));
        _transient = Transient.None;
        _lyrics = LyricsService.Parse(DemoLyrics);
        Retarget();
        await Shot("31-compact-lyrics");
        SetExpanded(true, PageMedia);
        await Shot("31b-expanded-lyrics");
        SetExpanded(false);
        _lyrics = null;
        UpdateLyric();

        SetExpanded(true, PageSystem);
        BrightnessRow.Visibility = Visibility.Visible;
        ShowBrightness(70);
        ShowBluetooth([new("Galaxy Buds2", 80), new("MX Master 3", 12)]);
        await Shot("32-system-brightness-bt");
        SetWeather(new WeatherNow("Joinville", 24, 26, 78, 11, "Parcialmente nublado", 116, 19, 28));
        SetEvents([
            new(DateTime.Now.AddMinutes(5), DateTime.Now.AddMinutes(35), "Daily do time", "https://teams.microsoft.com/l/meetup-join/demo", "Outlook"),
            new(DateTime.Today.AddHours(16), DateTime.Today.AddHours(17), "Revisão do app", "https://meet.google.com/abc-defg-hij", "google"),
        ]);
        ShowPage(PageCalendar, 1);
        await Shot("33-calendar-weather");
        SetExpanded(false);
        _mediaSnap = null;
        _transient = Transient.None;
        Retarget();

        var lineup = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)),
        };
        var outfits = new[] { PetOutfit.Gorro, PetOutfit.Festa, PetOutfit.Noel, PetOutfit.Palha, PetOutfit.Oculos, PetOutfit.Coroa };
        for (var i = 0; i < outfits.Length; i++)
        {
            var dressed = new PetView { Species = i % 2 == 0 ? PetSpecies.Bit : (PetSpecies)(1 + i / 2 % 3), BaseMood = PetView.Mood.Happy };
            dressed.Outfit = outfits[i];
            lineup.Children.Add(new System.Windows.Controls.Viewbox { Width = 96, Height = 96, Margin = new Thickness(14, 34, 14, 10), Child = dressed });
        }
        var lineupCard = new System.Windows.Controls.Border { CornerRadius = new CornerRadius(24), Child = lineup, ClipToBounds = true };
        lineupCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        lineupCard.Arrange(new Rect(lineupCard.DesiredSize));
        lineupCard.UpdateLayout();
        RecapWindow.SaveCard(lineupCard, System.IO.Path.Combine(folder, "34-outfits.png"));

        _settings.Theme = IslandThemes.Light;
        ApplyShape();
        OnMedia(new MediaSnapshot("Blinding Lights", "The Weeknd", DemoArt(), Color.FromRgb(0xFF, 0x6B, 0x8A), true,
            TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(200), DateTimeOffset.Now, "Spotify"));
        _transient = Transient.None;
        SetExpanded(true, PageMedia);
        await Shot("35-light-media");
        ShowPage(PageSystem, 1);
        await Shot("36-light-system");
        SetExpanded(false);
        await Shot("37-light-compact");
        _settings.Theme = IslandThemes.Default;
        ApplyShape();

        var card = RecapWindow.BuildCard(new WeekRecap(DateOnly.FromDateTime(DateTime.Today.AddDays(-7)), DateOnly.FromDateTime(DateTime.Today.AddDays(-1)),
            5 * 3600 + 47 * 60, 128, 342, 23, 9, "dynamic-island", DayOfWeek.Wednesday, 6));
        card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        card.Arrange(new Rect(card.DesiredSize));
        card.UpdateLayout();
        RecapWindow.SaveCard(card, System.IO.Path.Combine(folder, "38-recap.png"));

        _settings.Theme = IslandThemes.Default;
        _mediaSnap = null;
        Agents.Clear();
        _transient = Transient.None;
        ApplyShape();
        var perf = "default: " + await MeasureFrames() + Environment.NewLine;
        File.WriteAllText(System.IO.Path.Combine(folder, "perf.txt"), perf);
        File.WriteAllText(System.IO.Path.Combine(folder, "phone-link.txt"), await TestPhoneLink());

        // The settings panel, one image per section (with the phone link on, to show the pairing code).
        _settings.PhoneLink = true;
        _settings.PhoneUsb = true;
        ApplyPhoneLink();
        await Task.Delay(7000); // the USB bridge needs a few seconds to look for a phone
        var settingsWindow = new SettingsWindow((App)Application.Current) { Left = 40, Top = 40 };
        settingsWindow.Show();
        foreach (var section in new[] { "home", "general", "look", "island", "productivity", "jarvis", "jarvis-plugins", "chat", "agents", "phone", "phone-end", "tray", "updates", "phone-download" })
        {
            if (section == "chat")
            {
                JarvisHistory.Add((true, "Escreve uma receita de bolo de cenoura no Bloco de Notas"));
                JarvisHistory.Add((false, "Pronto, a receita de bolo de cenoura com cobertura de chocolate está no Bloco de Notas."));
                JarvisHistory.Add((true, "Volta para a receita anterior"));
                JarvisHistory.Add((false, "Abri de novo a Receita de Bolo Sem Glúten (Documentos\\Jarvis). Quer que eu mude algo nela?"));
            }
            if (section == "phone-download") settingsWindow.ShowDownloadQr();
            else settingsWindow.Navigate(section switch { "phone-end" => "phone", "jarvis-plugins" => "jarvis", _ => section });
            await Task.Delay(700);
            var root = (FrameworkElement)settingsWindow.Content;
            if (section is "phone-end" or "jarvis-plugins")
            {
                // the page's scroller is the tallest one; the Wake-on-LAN card sits at its end
                System.Windows.Controls.ScrollViewer? page = null;
                System.Windows.Controls.TextBlock? plugins = null;
                void Find(DependencyObject node)
                {
                    if (node is System.Windows.Controls.ScrollViewer s && (page == null || s.ExtentHeight > page.ExtentHeight)) page = s;
                    if (node is System.Windows.Controls.TextBlock { Text: "Plugins do Jarvis" } t) plugins = t;
                    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Find(VisualTreeHelper.GetChild(node, i));
                }
                Find(root);
                if (section == "phone-end") page?.ScrollToEnd();
                else if (page?.Content is Visual content && plugins != null)
                    page.ScrollToVerticalOffset(plugins.TransformToAncestor(content).Transform(new Point()).Y - 40);
                await Task.Delay(300);
            }
            var image = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            await using var file = File.Create(System.IO.Path.Combine(folder, $"40-settings-{section}.png"));
            png.Save(file);
        }
        settingsWindow.Close();
        JarvisHistory.Clear();
        _settings.PhoneLink = false;
        _settings.PhoneUsb = false;
        ApplyPhoneLink();

        // The Jarvis chat box with a short demo conversation.
        JarvisHistory.Add((true, "Que horas são?"));
        JarvisHistory.Add((false, Jarvis.LocalReply("Que horas são?", DateTime.Now)!.Text));
        JarvisHistory.Add((true, "Me explica em uma frase o que é um commit."));
        JarvisHistory.Add((false, "Um commit é um registro das mudanças no código, com uma mensagem dizendo o que mudou."));
        OpenJarvis();
        await Task.Delay(600);
        if (_jarvisWindow?.Content is FrameworkElement chat)
        {
            var image = new RenderTargetBitmap((int)(chat.ActualWidth * 1.5), (int)(chat.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            image.Render(chat);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            await using var file = File.Create(System.IO.Path.Combine(folder, "45-jarvis.png"));
            png.Save(file);
        }
        _jarvisWindow?.Close();
        // a steady made-up voice so the glow has something to show
        _glow.Source = () => (0.55, 0.5, 0.6, 0.35);
        SetExpanded(true, PageJarvis);
        SetJarvisState("Falando…");
        await Task.Delay(900);
        await Shot("46-jarvis-page");
        // a long answer half read: scrolled down, faded at the bottom
        JarvisHistory.Add((true, "o que você pode fazer?"));
        JarvisHistory.Add((false, "Posso abrir sites e apps, criar arquivos e pastas, escrever textos, listar e ler arquivos, controlar o volume e a " +
            "música, buscar na web, ver o clima, lembrar de coisas, criar lembretes e timers, pôr tarefas na ilha, usar o mouse e o " +
            "teclado por você e rodar comandos do PowerShell. Se quiser algo específico, é só pedir: eu explico o que vou fazer antes. " +
            "Também leio a tela, traduzo textos, mando coisas pro celular, aviso quando a internet cai e conto quanto falta do seu plano."));
        UpdateJarvisUi();
        await Task.Delay(300);
        JarvisScroll.ScrollToVerticalOffset(JarvisScroll.ScrollableHeight / 2);
        await Task.Delay(300);
        await Shot("46-jarvis-long");
        JarvisScroll.ScrollToVerticalOffset(0);
        // a print Jarvis took: the picture in the corner, the link, Copiar and Celular
        var print = System.IO.Path.Combine(folder, "01-compact-clock.png");
        JarvisHistory.Add((true, "tira print da tela"));
        JarvisHistory.Add((false, "Print tirado e enviado para o chat.\n" + JarvisBrain.Attachment + print));
        SetJarvisState("Pronto");
        UpdateJarvisUi();
        await Task.Delay(300);
        await Shot("46-jarvis-print");
        JarvisHistory.Clear();
        SetJarvisState("Pensando…");
        await Task.Delay(900);
        await Shot("47-jarvis-thinking");
        SetJarvisState("Pronto");
        SetExpanded(false);
        SetJarvisState("Ouvindo…");
        await Task.Delay(900);
        await Shot("48-jarvis-compact-listening");
        SetJarvisState("Pronto");
        _glow.Source = () => _mic?.Read() ?? Jarvis.SpeechLevel();

        // quick translation, plan usage and the karaoke screen (made-up song and lines)
        ShowTranslation(new Translation("Inglês", "Português",
            "Oi! Podemos remarcar a reunião para quinta às 15h? Vou mandar o relatório antes, assim você já chega sabendo dos números."));
        await Shot("50-translation");
        TransientEnded();
        ShowGitHub(new GitHubEvent("ci-failed", "theuslpszbr15/dynamic-island-windows", "CI · release/1.8.6", "O CI falhou",
            "https://github.com/theuslpszbr15/dynamic-island-windows/actions"));
        await Shot("53-github-ci");
        TransientEnded();
        // clipboard history, the internet line and a download (made-up data, in memory only)
        _clips = new ClipboardHistory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "island-snapshot-clips"));
        foreach (var text in new[] { "pedido #48213 enviado", "https://github.com/theuslpszbr15/dynamic-island-windows", "Reunião às 15h na sala 2", "matheus@exemplo.com" })
            _clips.Add(text);
        _clips.TogglePin(_clips.Items.First(i => i.Text.StartsWith("Reunião")));
        SetExpanded(true, PageClipboard);
        await Shot("54-clipboard");
        _clips.Clear();
        _clips.TogglePin(_clips.Items[0]);
        _clips = null;
        ShowPage(PageSystem, 0);
        NetLine.Text = "↓ 4.2 MB/s   ↑ 310 KB/s   ·   ping 18 ms";
        await Shot("55-system-internet");
        SetExpanded(false);
        _downloads = new DownloadWatch(Dispatcher);
        _downloads.GetType().GetField("_active", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(_downloads, new Dictionary<string, Download>(StringComparer.OrdinalIgnoreCase)
            {
                ["x"] = new Download { TempPath = "x", Name = "ubuntu-26.04-desktop.iso", Bytes = 1_840_000_000, BytesPerSecond = 12_400_000 },
            });
        Retarget();
        await Shot("56-download");
        _downloads.Dispose();
        _downloads = null;
        Retarget();
        ComputerPill("Jarvis no controle · passo 3");
        await Shot("57-computer-pill");
        var primary = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        var ask = new ComputerAskWindow("Clicar em “Finalizar compra”\nconcluir o pedido que o usuário pediu", risky: true, offerRest: false, primary, null);
        ask.Show();
        await Task.Delay(500);
        {
            var root = (FrameworkElement)ask.Content;
            var image = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            await using var file = File.Create(System.IO.Path.Combine(folder, "57-computer-ask.png"));
            png.Save(file);
        }
        ask.Finish(ComputerAnswer.Stop);
        if (_transient == Transient.Info) TransientEnded();
        // the Jarvis page while it works on the screen
        _computer = new CancellationTokenSource();
        JarvisHistory.Add((true, "No Bloco de Notas, escreva a lista de compras"));
        _computerSteps.AddRange(["Clicar em “Bloco de Notas”", "Clicar em “Sem título”", "Apertar ctrl+a"]);
        _computerNow = "Esperando sua permissão: Digitar “arroz, feijão, café”";
        SetJarvisState("Pensando…");
        ShowJarvisPage();
        Retarget();
        UpdateJarvisUi();
        await Shot("58-computer-steps");
        _computer = null;
        _computerSteps.Clear();
        _computerNow = null;
        JarvisHistory.Clear();
        SetJarvisState("Pronto");
        SetExpanded(false);
        // the Celular page: the latest from the phone and sending to it
        Resources["PhoneActionsVisibility"] = Visibility.Visible;
        History.Add(new TransferEntry("a1", DateTime.Now.AddMinutes(-3), false, "Texto", 0, 1, "Copiado", [], "Código do Wi-Fi: casa2026"));
        History.Add(new TransferEntry("a2", DateTime.Now.AddMinutes(-1), false, "foto da lousa.jpg", 1_800_000, 1, "Recebido", [], null));
        SetExpanded(true, PagePending);
        await Shot("59-phone-page");
        SetExpanded(false);
        UpdatePhoneSend();
        // a screenshot with what to do with it, the question before a heavy video goes to the phone, the game meter
        _shot = new ScreenShot { Image = DemoScreenshot(), InClipboard = true, IsPrint = true };
        ShowShot(_shot);
        await Shot("71-print");
        TransientEnded();
        _shot = null;
        ShowActions("Esse vídeo pode travar no celular", "1080p a 60 fps · gameplay de sábado.mp4",
            [new("\uE895", "Converter", () => { }, Primary: true), new("\uE724", "Mandar assim", () => { })], glyph: "\uE714");
        await Shot("72-video-convert");
        TransientEnded();
        // the break reminder: the mascot crouches, stretches up tall, leans and settles
        ShowBreak(TimeSpan.FromMinutes(125));
        await Task.Delay(150);
        await Shot("74-break-a");
        await Task.Delay(250);
        await Shot("74-break-b");
        await Task.Delay(350);
        await Shot("74-break-c");
        TransientEnded();
        _hiddenFullscreen = true;
        Root.Opacity = 0;
        ShowGameHud(HudParts(144, 63, 87, 41, 28, TimeSpan.FromMinutes(47.5), "Blinding Lights"));
        await Shot("73-game-hud", Stage);
        GameHud.Visibility = Visibility.Collapsed;
        _hiddenFullscreen = false;
        Root.Opacity = 1;
        // "me avisa quando terminar", reading aloud, files Jarvis found, an edited print and a personality
        ShowActions("Terminou", "O download do ubuntu-26.04-desktop.iso terminou", [], glyph: "\uE930", seconds: 30, pet: PetView.Mood.Happy);
        await Shot("75-watch-done");
        TransientEnded();
        ShowInfo("\uE767", "Lendo em voz alta", Hotkeys.Keys(_settings, "read") + " para parar", glyphColor: JarvisColor, seconds: 30);
        await Shot("76-reading");
        TransientEnded();
        var found = System.IO.Path.Combine(folder, "achados");
        Directory.CreateDirectory(found);
        string[] names = ["gastos-novembro.xlsx", "contrato-aluguel.pdf"];
        foreach (var name in names) File.WriteAllText(System.IO.Path.Combine(found, name), "");
        JarvisHistory.Add((true, "acha a planilha de gastos que mexi semana passada"));
        JarvisHistory.Add((false, "Achei 2 arquivos com “gastos” da semana passada:\n" +
            string.Join("\n", names.Select(n => JarvisBrain.Attachment + System.IO.Path.Combine(found, n)))));
        SetJarvisState("Pronto");
        ShowJarvisPage();
        UpdateJarvisUi();
        await Shot("77-find-file");
        var edited = System.IO.Path.Combine(found, "print-editado.png");
        {
            var picture = DemoScreenshot();
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(picture, new Rect(0, 0, picture.PixelWidth, picture.PixelHeight));
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), null,
                    new Rect(picture.PixelWidth * 0.01, picture.PixelHeight * 0.01, picture.PixelWidth * 0.62, picture.PixelHeight * 0.08), 10, 10);
            }
            var bitmap = new RenderTargetBitmap(picture.PixelWidth, picture.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            await using var file = File.Create(edited);
            png.Save(file);
        }
        JarvisHistory.Clear();
        JarvisHistory.Add((true, "esconde o nome do relatório nesse print"));
        JarvisHistory.Add((false, "Pronto, escondi o nome. Ficou assim:\n" + JarvisBrain.Attachment + edited));
        UpdateJarvisUi();
        await Shot("78-print-edit");
        JarvisHistory.Clear();
        JarvisHistory.Add((true, "fica mais zoeiro"));
        JarvisHistory.Add((false, Personalities.Find("zoeiro")!.Sample));
        UpdateJarvisUi();
        await Shot("79-personality");
        JarvisHistory.Clear();
        SetExpanded(false);
        // the seasonal looks: rim colours and the mascot's outfit, by themselves
        PetView.SetDefaultOutfit(PetOutfit.Auto);
        foreach (var (day, name) in new[] { (new DateTime(2026, 10, 31), "60-season-halloween"), (new DateTime(2026, 12, 20), "60-season-natal") })
        {
            PetView.CalendarDay = day;
            ApplyAurora();
            PetView.CalendarChanged();
            SetExpanded(true, PageMedia);
            await Shot(name);
            SetExpanded(false);
        }
        PetView.CalendarDay = null;
        PetView.SetDefaultOutfit(PetOutfit.None);
        ApplyAurora();
        PetView.CalendarChanged();
        _plans =
        [
            new PlanUse("Copilot", PlanUsage.CopilotColor, 52, "mês", DateTimeOffset.Now.AddDays(8)),
            new PlanUse("Claude", PlanUsage.ClaudeColor, 23, "5 h", DateTimeOffset.Now.AddHours(3)),
            new PlanUse("Codex", PlanUsage.CodexColor, 91, "semana", DateTimeOffset.Now.AddDays(2)),
        ];
        _mediaSnap = null;
        Agents.Clear();
        Retarget();
        await Shot("51-plan-usage");
        _plans = [];
        Retarget();
        _lyricsKey = "Luzes da Cidade|Banda Demo";
        _lyrics = LyricsService.Parse(DemoLyrics);
        OnMedia(new MediaSnapshot("Luzes da Cidade", "Banda Demo", DemoArt(), Color.FromRgb(0xFF, 0x6B, 0x8A), true,
            TimeSpan.FromSeconds(49), TimeSpan.FromSeconds(196), DateTimeOffset.Now, "Spotify"));
        _transient = Transient.None;
        var karaoke = new KaraokeWindow(this, fullScreen: false) { Width = 1280, Height = 720, Left = -4000, Top = 0, ShowActivated = false };
        karaoke.Show();
        await Task.Delay(1200);
        karaoke.Refresh();
        await Task.Delay(500);
        {
            var image = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
            image.Render((Visual)karaoke.Content);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            await using var file = File.Create(System.IO.Path.Combine(folder, "52-karaoke.png"));
            png.Save(file);
        }
        karaoke.Close();
        _lyrics = null;
        OnMedia(null);
        _transient = Transient.None;
        Retarget();

        // the demo, caught at its main moments
        var clock = System.Diagnostics.Stopwatch.StartNew();
        async Task At(double seconds, string name)
        {
            var wait = seconds - 1.1 - clock.Elapsed.TotalSeconds;
            if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
            await Shot(name);
        }
        var demo = RunDemoAsync();
        await At(1.6, "60-demo-start");
        await At(4.5, "61-demo-song");
        await At(9, "62-demo-lyrics");
        await At(15, "63-demo-media");
        await At(23.5, "64-demo-agents");
        await At(29.5, "65-demo-jarvis");
        await At(34.8, "66-demo-answer");
        await At(38.5, "67-demo-message");
        await demo;
        await At(clock.Elapsed.TotalSeconds + 1.2, "68-demo-end");

        var info = GC.GetGCMemoryInfo();
        File.WriteAllText(System.IO.Path.Combine(folder, "memory.txt"),
            $"managed={GC.GetTotalMemory(true) / 1048576.0:0.0}MB heap={info.HeapSizeBytes / 1048576.0:0.0}MB " +
            $"committed={info.TotalCommittedBytes / 1048576.0:0.0}MB private={Environment.WorkingSet / 1048576.0:0.0}MB");
    }

    /// <summary>Frame pacing and CPU while the island opens and closes a few times.</summary>
    async Task<string> MeasureFrames()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var process = System.Diagnostics.Process.GetCurrentProcess();
        List<double> gaps = [];
        double last = -1;
        void OnFrame(object? sender, EventArgs e)
        {
            var now = clock.Elapsed.TotalMilliseconds;
            if (_animating && last >= 0) gaps.Add(now - last);
            last = now;
        }
        var cpuBefore = process.TotalProcessorTime;
        CompositionTarget.Rendering += OnFrame;
        for (var i = 0; i < 4; i++)
        {
            SetExpanded(true, PageMedia);
            await Task.Delay(900);
            SetExpanded(false);
            await Task.Delay(900);
        }
        CompositionTarget.Rendering -= OnFrame;
        process.Refresh();
        var cpu = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        gaps.Sort();
        if (gaps.Count == 0) return "no frames";
        return $"frames={gaps.Count} avg={gaps.Average():0.0}ms p95={gaps[(int)(gaps.Count * 0.95)]:0.0}ms max={gaps[^1]:0.0}ms " +
               $"slow(>25ms)={gaps.Count(g => g > 25)} cpu={cpu:0}ms";
    }

    /// <summary>Plays the phone over loopback: wrong token, pairing, a real hook's permission request, Allow from the "phone".</summary>
    async Task<string> TestPhoneLink()
    {
        var log = new System.Text.StringBuilder();
        try
        {
            _settings.PhoneLink = true;
            ApplyPhoneLink();
            if (_phone?.Running != true) throw new InvalidOperationException("link não iniciou: " + PhoneError);
            var query = System.Web.HttpUtility.ParseQueryString(new Uri(_phone!.PairingLink()).Query);
            var (fingerprint, token, port) = (query["fp"]!, query["token"]!, int.Parse(query["port"]!));

            async Task<(System.Net.Security.SslStream Ssl, StreamReader Reader)> Connect(string secret)
            {
                var tcp = new System.Net.Sockets.TcpClient();
                await tcp.ConnectAsync("127.0.0.1", port);
                var ssl = new System.Net.Security.SslStream(tcp.GetStream(), false, (_, cert, _, _) =>
                    cert != null && Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant() == fingerprint);
                await ssl.AuthenticateAsClientAsync("dynamic-island");
                await ssl.WriteAsync(System.Text.Encoding.UTF8.GetBytes($"{{\"type\":\"hello\",\"v\":1,\"token\":\"{secret}\",\"device\":\"teste\"}}\n"));
                return (ssl, new StreamReader(ssl));
            }

            var (bad, badReader) = await Connect("token-errado");
            log.AppendLine("token errado -> " + await badReader.ReadLineAsync());
            bad.Dispose();

            var (ssl, reader) = await Connect(token);
            log.AppendLine("pareado -> " + await reader.ReadLineAsync());
            log.AppendLine("primeiro -> " + await reader.ReadLineAsync());

            var hook = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "hook claude")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            })!;
            await hook.StandardInput.WriteAsync("""{"hook_event_name":"PermissionRequest","session_id":"p1","cwd":"C:\\dev\\api","tool_name":"Bash","tool_input":{"command":"npm publish --access public"}}""");
            hook.StandardInput.Close();

            string? approvalFp = null, trayId = null;
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (approvalFp == null && await reader.ReadLineAsync(wait.Token) is { } line)
            {
                log.AppendLine("recebido -> " + (line.Length > 300 ? line[..300] + "…" : line));
                using var doc = System.Text.Json.JsonDocument.Parse(line);
                var type = doc.RootElement.GetProperty("type").GetString();
                if (type == "approval")
                    approvalFp = doc.RootElement.GetProperty("fingerprint").GetString();
                else if (type == "tray" && doc.RootElement.GetProperty("items").GetArrayLength() > 0)
                    trayId = doc.RootElement.GetProperty("items")[0].GetProperty("id").GetString();
            }
            await ssl.WriteAsync(System.Text.Encoding.UTF8.GetBytes("{\"type\":\"decision\",\"fingerprint\":\"0000\",\"decision\":\"allow\"}\n"));
            await ssl.WriteAsync(System.Text.Encoding.UTF8.GetBytes($"{{\"type\":\"decision\",\"fingerprint\":\"{approvalFp}\",\"decision\":\"allow\"}}\n"));
            log.AppendLine("hook respondeu -> " + await hook.StandardOutput.ReadToEndAsync());
            await hook.WaitForExitAsync();
            for (var i = 0; i < 2; i++) log.AppendLine("depois -> " + await reader.ReadLineAsync(wait.Token));
            await ssl.WriteAsync(System.Text.Encoding.UTF8.GetBytes("{\"type\":\"open\",\"id\":\"naoexiste\"}\n"));
            await ssl.WriteAsync(System.Text.Encoding.UTF8.GetBytes($"{{\"type\":\"open\",\"id\":\"{trayId}\"}}\n"));
            await Task.Delay(800);
            log.AppendLine("aberto pelo celular -> " + string.Join(", ", PhoneOpened));
            ssl.Dispose();
        }
        catch (Exception ex) { log.AppendLine("ERRO: " + ex); }
        finally
        {
            _settings.PhoneLink = false;
            ApplyPhoneLink();
            Agents.Clear();
        }
        return log.ToString();
    }

    /// <summary>Made-up lines for the demo song (screenshots and the demo).</summary>
    const string DemoLyrics =
        "[00:40.00]Uma ilha no topo da tela\n[00:44.00]mostra o que está tocando agora\n[00:48.00]o volume, o timer e os agentes\n" +
        "[00:52.00]sem tirar você do que está fazendo\n[00:56.00]passe o mouse para abrir\n[01:00.00]e role para ver as outras páginas\n" +
        "[01:04.00]a letra aparece aqui embaixo\n[01:08.00]no ritmo da música\n[01:12.00]segure o atalho e fale\n" +
        "[01:16.00]solte e o texto aparece\n[01:20.00]a ilha cuida do resto\n[01:24.00]♪";

    static BitmapSource DemoArt()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x0F, 0x4C), Color.FromRgb(0xE8, 0x3A, 0x6A), 45), null, new Rect(0, 0, 240, 240));
            dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(0xFF, 0xC8, 0x6B), Colors.Transparent), null, new Point(150, 95), 90, 90);
        }
        var bitmap = new RenderTargetBitmap(240, 240, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
