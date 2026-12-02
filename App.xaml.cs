using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DynamicIsland.Services;
using WinForms = System.Windows.Forms;

namespace DynamicIsland;

public partial class App : Application
{
    public IslandSettings Settings { get; private set; } = null!;
    IslandWindow _window = null!;
    TrayIcon _tray = null!;

    public string? SnapshotFolder { get; init; }
    public string? RecordFolder { get; init; }
    public string? PerfFolder { get; init; }
    public string? ComputerTask { get; init; }
    public string? ComputerFolder { get; init; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        // the tray menu is WinForms: its errors go to the log, not to .NET's "Continuar" dialog
        System.Windows.Forms.Application.ThreadException += (_, args) => Log.Error("Tray menu", args.Exception);
        // Background failures (pipe, phone link, fire-and-forget tasks) used to vanish; now they leave a trace.
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Error("Background task", args.Exception); args.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) Log.Error("Fatal", ex);
        };
        // Layered windows are read back to system memory anyway; software rendering avoids loading
        // the GPU driver's D3D9 stack (hundreds of MB on some Intel drivers) for a tiny overlay.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        if (SnapshotFolder != null || PerfFolder != null || RecordFolder != null) PhoneLink.DemoMode = true;

        if (RecordFolder != null)
        {
            Settings = new IslandSettings { ReadOnly = true, DiscreetIdle = false };
            _window = new IslandWindow(Settings) { SnapshotMode = true };
            _window.Show();
            await _window.RunRecordingAsync(RecordFolder);
            try { File.Delete(PhoneLink.SecretFile); } catch { }
            Shutdown();
            return;
        }

        if (SnapshotFolder != null)
        {
            Settings = new IslandSettings { ReadOnly = true, DiscreetIdle = false };
            _window = new IslandWindow(Settings) { SnapshotMode = true };
            _window.Show();
            await _window.RunSnapshotsAsync(SnapshotFolder);
            try { File.Delete(PhoneLink.SecretFile); } catch { }
            Shutdown();
            return;
        }

        if (ComputerTask != null && ComputerFolder != null)
        {
            // a developer's check of computer use: one real task, every step and approval saved to the folder
            Directory.CreateDirectory(ComputerFolder);
            Settings = new IslandSettings { ReadOnly = true, DiscreetIdle = false, ComputerUse = true, ComputerUseApproval = "perigosas" };
            _window = new IslandWindow(Settings) { ComputerTestFolder = ComputerFolder };
            _window.Show();
            await Task.Delay(1500);
            var result = await ((IJarvisHost)_window).UseComputerAsync(ComputerTask);
            File.WriteAllText(Path.Combine(ComputerFolder, "result.txt"), result);
            Shutdown();
            return;
        }

        if (PerfFolder != null)
        {
            Settings = new IslandSettings { ReadOnly = true, DiscreetIdle = false };
            _window = new IslandWindow(Settings) { SnapshotMode = true };
            _window.Show();
            await _window.RunPerfAsync(PerfFolder);
            try { File.Delete(PhoneLink.SecretFile); } catch { }
            Shutdown();
            return;
        }

        Settings = IslandSettings.Load();
        CrashDumps.Report();
        IslandThemes.CustomColor = IslandThemes.ParseHex(Settings.CustomThemeColor) ?? IslandThemes.CustomColor;
        PetView.LoadCustomImage(IslandSettings.CustomMascotFile);
        PetView.SetDefaultSpecies(Settings.Mascot);
        PetView.SetDefaultOutfit(Settings.Outfit);
        ListenForQuit();
        _window = new IslandWindow(Settings);
        _window.Show();
        _tray = new TrayIcon(this);
        if (Installer.IsInstalled) RepairInstalledPaths();
        if (Settings.DesktopPet) ShowDesktopPet(true);

        // Look for a new release shortly after start, then twice a day.
        var updates = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        updates.Tick += (_, _) =>
        {
            updates.Interval = TimeSpan.FromHours(12);
            if (Settings.CheckUpdates) CheckForUpdates(false);
        };
        updates.Start();

        _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromMinutes(1)); DiskCleanup.Run(); });
    }

    // Lets a new version being installed close this one cleanly.
    void ListenForQuit()
    {
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Installer.QuitEventName);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(new Action(Quit)), null, Timeout.Infinite, true);
    }

    public DesktopPetWindow? DesktopPet { get; private set; }
    public UpdateInfo? Update { get; private set; }

    public static readonly (PetOutfit Outfit, string Label)[] Outfits =
    [
        (PetOutfit.Auto, "Automática (datas especiais)"),
        (PetOutfit.None, "Nenhuma"),
        (PetOutfit.Gorro, "Gorro"),
        (PetOutfit.Festa, "Chapéu de festa"),
        (PetOutfit.Noel, "Gorro de Natal"),
        (PetOutfit.Palha, "Chapéu de palha"),
        (PetOutfit.Oculos, "Óculos escuros"),
        (PetOutfit.Coroa, "Coroa"),
        (PetOutfit.Bruxa, "Chapéu de bruxa"),
    ];

    public void SetOutfit(PetOutfit outfit)
    {
        Settings.Outfit = outfit;
        Settings.Save();
        PetView.SetDefaultOutfit(outfit);
    }

    public void ToggleLyrics()
    {
        Settings.ShowLyrics = !Settings.ShowLyrics;
        Settings.Save();
        _window.ApplyLyrics();
    }

    public void ToggleClipboard()
    {
        Settings.ShowClipboard = !Settings.ShowClipboard;
        Settings.Save();
    }

    public void ToggleLockKeys()
    {
        Settings.ShowLockKeys = !Settings.ShowLockKeys;
        Settings.Save();
    }

    public void ToggleQuietApprovals()
    {
        Settings.QuietApprovals = !Settings.QuietApprovals;
        Settings.Save();
        _window.ApprovalStyleChanged();
    }

    public void ToggleQuietVideos()
    {
        Settings.QuietVideos = !Settings.QuietVideos;
        Settings.Save();
        _window.ApplyShape();
    }

    public void SetMediaPreset(MediaFilterPreset preset)
    {
        Settings.MediaFilterPreset = preset;
        Settings.Save();
        _window.Media.FilterChanged();
    }

    public void SetMediaAppAllowed(string key, bool allowed)
    {
        Settings.MediaFilterPreset = MediaFilterPreset.Custom;
        Settings.SetMediaAppAllowed(key, allowed);
        _window.Media.FilterChanged();
    }

    public void ResetMediaFilter()
    {
        Settings.MediaFilterPreset = MediaFilterPreset.MusicOnly;
        Settings.MediaAppFilter.Clear();
        Settings.Save();
        _window.Media.FilterChanged();
    }

    public bool IslandHidden => _window.UserHidden;

    public IslandWindow Island => _window;

    SettingsWindow? _settingsWindow;
    /// <summary>The "Enviar e receber" tab of the settings: send files, folders, text or the clipboard to the phone, and the history.</summary>
    public void ShowPhoneWindow(string tab = "send")
    {
        ShowSettings();
        _settingsWindow!.ShowTransfers(tab);
    }

    /// <summary>Settings › Celular with the QR code that downloads the Android app.</summary>
    public void ShowAppDownload()
    {
        ShowSettings();
        _settingsWindow!.ShowDownloadQr();
    }

    public void ShowSettings(string? page = null)
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        if (page != null) _settingsWindow.Navigate(page);
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    public void TogglePhoneTray()
    {
        Settings.PhoneTray = !Settings.PhoneTray;
        Settings.Save();
        _window.PublishPhoneTray();
    }

    public void TogglePhoneFiles()
    {
        Settings.PhoneFiles = !Settings.PhoneFiles;
        Settings.Save();
        _window.UpdatePhoneSend();
    }

    public void TogglePhoneUsb()
    {
        Settings.PhoneUsb = !Settings.PhoneUsb;
        Settings.Save();
        _window.ApplyPhoneUsb();
    }

    public void Balloon(string title, string text) => _tray.Balloon(title, text);

    public void TogglePhoneLink()
    {
        Settings.PhoneLink = !Settings.PhoneLink;
        Settings.Save();
        _window.ApplyPhoneLink();
        if (Settings.PhoneLink) ShowPhonePairing();
    }

    /// <summary>Saves the user's own relay (already checked with PhoneLink.NormalizeRelay) and reconnects.</summary>
    public void SetPhoneRelay(string relay)
    {
        Settings.PhoneRelay = relay;
        Settings.Save();
        _window.ApplyPhoneLink();
    }

    /// <summary>Public relay, own relay or none; reconnects.</summary>
    public void SetPhoneRelayMode(PhoneRelayMode mode)
    {
        Settings.PhoneRelayMode = mode;
        Settings.Save();
        _window.ApplyPhoneLink();
    }

    public void ShowPhonePairing()
    {
        if (!Settings.PhoneLink)
        {
            Settings.PhoneLink = true;
            Settings.Save();
            _window.ApplyPhoneLink();
        }
        ShowSettings("phone");
    }

    public void ToggleHidden() => _window.SetUserHidden(!_window.UserHidden);

    public void HideFor(TimeSpan duration)
    {
        _window.SetUserHidden(true, duration);
        _tray.Balloon("Ilha escondida", $"Volta sozinha em {duration.TotalMinutes:0} min. {Hotkeys.Keys(Settings, "hide")} ou clique no ícone para mostrar antes.");
    }

    public void ToggleUpdates()
    {
        Settings.CheckUpdates = !Settings.CheckUpdates;
        Settings.Save();
    }

    public void ToggleDesktopPet()
    {
        Settings.DesktopPet = !Settings.DesktopPet;
        Settings.Save();
        ShowDesktopPet(Settings.DesktopPet);
    }

    void ShowDesktopPet(bool show)
    {
        if (show && DesktopPet == null)
        {
            DesktopPet = new DesktopPetWindow(Settings);
            DesktopPet.Show();
        }
        else if (!show && DesktopPet != null)
        {
            DesktopPet.Close();
            DesktopPet = null;
        }
    }

    public void ShowRecap() => new RecapWindow(AgentStats.LastWeek()).Show();

    public async void CheckForUpdates(bool manual)
    {
        try
        {
            Update = await Updater.CheckAsync();
            if (Update != null)
                _window.ShowInfo("\uE896", $"Versão {Update.Version.ToString(3)} disponível", "Atualizar",
                    glyphColor: System.Windows.Media.Color.FromRgb(0x0A, 0x84, 0xFF), action: InstallUpdate, seconds: 10);
            else if (manual)
                _tray.Balloon("Tudo em dia", $"Você já tem a versão mais recente ({Updater.Current.ToString(3)}).");
        }
        catch (Exception ex)
        {
            if (manual) _tray.Balloon("Não foi possível procurar atualizações", ex.Message);
        }
    }

    public async void InstallUpdate()
    {
        if (Update is null) return;
        // Ask GitHub again first: the version found earlier may have been replaced by a newer one (or removed), and the
        // cached digest would then be stale. Discard the old result and work with what the release says now.
        try
        {
            var fresh = await Updater.CheckAsync();
            if (fresh == null) { Update = null; _tray.Balloon("Tudo em dia", $"Você já tem a versão mais recente ({Updater.Current.ToString(3)})."); return; }
            Update = fresh;
        }
        catch { }
        var update = Update;
        if (update == null) return;
        if (!DarkDialog.Ask(null, "Atualizar Dynamic Island",
                $"Baixar e instalar a versão {update.Version.ToString(3)} agora? A ilha reinicia sozinha.", "Atualizar")) return;
        try
        {
            _tray.Balloon("Baixando atualização", $"Versão {update.Version.ToString(3)}…");
            var exe = await Updater.DownloadAsync(update);
            Process.Start(new ProcessStartInfo(exe, "--update") { UseShellExecute = true });
            Quit();
        }
        catch (Exception ex)
        {
            // Back to the initial state so the next click searches again instead of retrying a stale result.
            Update = null;
            _tray.Balloon("Não foi possível atualizar", ex.Message);
        }
    }

    // Keeps autostart and the Copilot hook pointing at this installed copy (e.g. after an update).
    static void RepairInstalledPaths()
    {
        try
        {
            if (StartupRegistration.Command is { } command && !command.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase))
                StartupRegistration.Set(true);
            if (CopilotConnected && JsonNode.Parse(File.ReadAllText(CopilotHookFile))?["hooks"]?["Stop"]?[0]?["exec"]?.GetValue<string>() is { } exec
                && !string.Equals(exec, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                WriteCopilotHooks(Environment.ProcessPath!);
        }
        catch { }
    }

    public static IReadOnlyList<(string Id, string Label)> MonitorChoices()
    {
        var list = new List<(string, string)> { ("primary", "Tela principal"), ("active", "Seguir a janela ativa") };
        var screens = WinForms.Screen.AllScreens;
        if (screens.Length > 1)
            for (var i = 0; i < screens.Length; i++)
                list.Add((screens[i].DeviceName, $"Tela {i + 1} — {screens[i].Bounds.Width}×{screens[i].Bounds.Height}"));
        return list;
    }

    public void SetMonitor(string id)
    {
        Settings.Monitor = id;
        Settings.Save();
        _window.PositionWindow();
    }

    public void ToggleDiscord()
    {
        Settings.DiscordCalls = !Settings.DiscordCalls;
        Settings.Save();
        _window.ApplyDiscord();
    }

    public void SetDiscordSource(DiscordSource source)
    {
        Settings.DiscordSource = source;
        Settings.Save();
        _window.ApplyDiscord();
    }

    public void ToggleDiscordLeaves()
    {
        Settings.DiscordLeaves = !Settings.DiscordLeaves;
        Settings.Save();
    }

    public void ToggleDiscordToPhone()
    {
        Settings.DiscordToPhone = !Settings.DiscordToPhone;
        Settings.Save();
    }

    public void ToggleNotifications()
    {
        Settings.ShowNotifications = !Settings.ShowNotifications;
        Settings.Save();
        _window.ApplyNotifications();
    }

    public static void RefreshCopilotHooks(string exe)
    {
        if (CopilotConnected) WriteCopilotHooks(exe);
    }

    public void Install()
    {
        if (!DarkDialog.Ask(null, "Instalar Dynamic Island",
                $"A ilha será instalada em:\n{Installer.InstallDir}\n\nCom atalho no menu Iniciar, iniciando junto com o Windows " +
                "e aparecendo em Configurações → Aplicativos (para desinstalar). Continuar?", "Instalar")) return;
        try
        {
            var exe = Installer.Install();
            RefreshCopilotHooks(exe);
            Process.Start(new ProcessStartInfo(exe, "--replace") { UseShellExecute = true });
            Quit();
        }
        catch (Exception ex)
        {
            _tray.Balloon("Não foi possível instalar", ex.Message);
        }
    }

    public void Uninstall()
    {
        if (!DarkDialog.Ask(null, "Desinstalar", "Remover a Dynamic Island deste computador?", "Desinstalar", danger: true)) return;
        Installer.Uninstall();
        Quit();
    }

    public void SetShape(IslandShape shape)
    {
        Settings.Shape = shape;
        Settings.Save();
        _window.ApplyShape();
    }

    public void ToggleDiscreet()
    {
        Settings.DiscreetIdle = !Settings.DiscreetIdle;
        Settings.Save();
        _window.ApplyShape();
    }

    public void SetTheme(string theme)
    {
        Settings.Theme = theme;
        Settings.Save();
        _window.ApplyShape();
    }

    public static readonly (PetSpecies Species, string Label)[] Mascots =
    [
        (PetSpecies.Bit, "Bit (gatinho de capuz)"),
        (PetSpecies.Coco, "Coco (coquinho)"),
        (PetSpecies.Pipoca, "Pipoca (gatinho)"),
        (PetSpecies.Bu, "Bu (fantasminha)"),
        (PetSpecies.Custom, "Meu mascote (PNG)"),
        (PetSpecies.None, "Nenhum"),
    ];

    public void SetMascot(PetSpecies species)
    {
        Settings.Mascot = species;
        Settings.Save();
        _window.ApplyShape();
    }

    public void ToggleStartup()
    {
        if (StartupRegistration.IsEnabled)
        {
            try { StartupRegistration.Set(false); } catch { }
            return;
        }
        // Autostart must point at a path that survives rebuilds and moved folders.
        if (!Installer.IsInstalled) { Install(); return; }
        try { StartupRegistration.Set(true); } catch { }
    }

    public void CopyClaudeHooks()
    {
        var exe = (Environment.ProcessPath ?? "DynamicIsland.exe").Replace('\\', '/');
        var command = $"\"{exe}\" hook claude";

        JsonArray Entry(string? matcher, int? timeout = null)
        {
            var entry = new JsonObject();
            if (matcher != null) entry["matcher"] = matcher;
            var hook = new JsonObject { ["type"] = "command", ["command"] = command };
            if (timeout != null) hook["timeout"] = timeout;
            entry["hooks"] = new JsonArray(hook);
            return new JsonArray(entry);
        }

        var hooks = new JsonObject
        {
            ["UserPromptSubmit"] = Entry(null),
            ["PreToolUse"] = Entry("*"),
            ["PostToolUse"] = Entry("*"),
            ["Notification"] = Entry(null),
            // waits up to 55 s for Allow/Deny on the island, then Claude asks in the terminal as usual
            ["PermissionRequest"] = Entry("*", ApprovalTiming.HookTimeoutSeconds),
            ["Stop"] = Entry(null),
            ["SessionEnd"] = Entry(null),
        };
        var json = new JsonObject { ["hooks"] = hooks }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try { Clipboard.SetText(json); break; }
            catch { Thread.Sleep(50); }
        }
        _tray.Balloon("Hooks copiados", "Mescle o conteúdo em ~/.claude/settings.json (chave \"hooks\").");
    }

    static string CopilotHookFile => System.IO.Path.Combine(
        Environment.GetEnvironmentVariable("COPILOT_HOME") is { Length: > 0 } home
            ? home
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot"),
        "hooks", "dynamic-island.json");

    public static bool CopilotConnected => File.Exists(CopilotHookFile);

    public static void RemoveCopilotHooks()
    {
        try { File.Delete(CopilotHookFile); } catch { }
    }

    // exec runs without a shell, so the JSON payload reaches stdin intact.
    // No PreToolUse: a failing preToolUse command hook would deny the agent's tools.
    static void WriteCopilotHooks(string exe)
    {
        JsonArray Entry() => new(new JsonObject
        {
            ["type"] = "command",
            ["exec"] = exe,
            ["args"] = new JsonArray("hook", "copilot"),
            ["timeoutSec"] = 5,
        });
        var config = new JsonObject
        {
            ["version"] = 1,
            ["hooks"] = new JsonObject
            {
                ["UserPromptSubmit"] = Entry(),
                ["PostToolUse"] = Entry(),
                ["Notification"] = Entry(),
                ["Stop"] = Entry(),
                ["SessionEnd"] = Entry(),
            },
        };
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CopilotHookFile)!);
        File.WriteAllText(CopilotHookFile, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Installs (or removes) a user-level hook file read by Copilot in VS Code and Copilot CLI.</summary>
    public void ToggleCopilotHooks()
    {
        try
        {
            if (CopilotConnected)
            {
                File.Delete(CopilotHookFile);
                _tray.Balloon("Copilot desconectado", "Os hooks da ilha foram removidos.");
                return;
            }
            WriteCopilotHooks(Environment.ProcessPath!);
            _tray.Balloon("Copilot conectado", "Abra um novo chat no VS Code para a ilha começar a mostrar o Copilot.");
        }
        catch (Exception ex)
        {
            _tray.Balloon("Não foi possível alterar os hooks", ex.Message);
        }
    }

    public ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action click, bool? check = null)
        {
            var item = new MenuItem { Header = header };
            if (check is bool c) { item.IsCheckable = true; item.IsChecked = c; }
            item.Click += (_, _) => click();
            return item;
        }

        var hide = Item("Esconder a ilha", ToggleHidden, IslandHidden);
        hide.InputGestureText = Hotkeys.Keys(Settings, "hide");
        menu.Items.Add(Item("Configurações…", () => ShowSettings()));
        menu.Items.Add(new Separator());
        menu.Items.Add(hide);
        menu.Items.Add(Item("Esconder por 1 hora", () => HideFor(TimeSpan.FromHours(1))));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Pílula flutuante", () => SetShape(IslandShape.Pill), Settings.Shape == IslandShape.Pill));
        menu.Items.Add(Item("Notch no topo", () => SetShape(IslandShape.Notch), Settings.Shape == IslandShape.Notch));
        menu.Items.Add(Item("Recolher quando ocioso", ToggleDiscreet, Settings.DiscreetIdle));
        var themes = new MenuItem { Header = "Tema" };
        foreach (var (id, name, color) in IslandThemes.All)
        {
            var item = Item(name, () => SetTheme(id), Settings.Theme == id);
            item.Icon = new System.Windows.Shapes.Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)),
                Stroke = (System.Windows.Media.Brush)FindResource("MenuBorder"),
                StrokeThickness = 1,
            };
            themes.Items.Add(item);
        }
        menu.Items.Add(themes);
        var mascots = new MenuItem { Header = "Mascote" };
        foreach (var (species, label) in Mascots)
            mascots.Items.Add(Item(label, () => SetMascot(species), Settings.Mascot == species));
        menu.Items.Add(mascots);
        var outfits = new MenuItem { Header = "Roupinha do mascote" };
        foreach (var (outfit, label) in Outfits)
            outfits.Items.Add(Item(label, () => SetOutfit(outfit), Settings.Outfit == outfit));
        menu.Items.Add(outfits);
        menu.Items.Add(Item("Mascote na área de trabalho", ToggleDesktopPet, Settings.DesktopPet));
        var monitors = new MenuItem { Header = "Monitor" };
        foreach (var (id, label) in MonitorChoices())
            monitors.Items.Add(Item(label, () => SetMonitor(id), Settings.Monitor == id));
        menu.Items.Add(monitors);
        var shows = new MenuItem { Header = "Mostrar na ilha" };
        shows.Items.Add(Item("Notificações do Windows", ToggleNotifications, Settings.ShowNotifications));
        shows.Items.Add(Item("Letra da música (LRCLIB)", ToggleLyrics, Settings.ShowLyrics));
        shows.Items.Add(Item("O que foi copiado", ToggleClipboard, Settings.ShowClipboard));
        shows.Items.Add(Item("Caps Lock / Num Lock", ToggleLockKeys, Settings.ShowLockKeys));
        shows.Items.Add(Item("Vídeos (YouTube, Netflix…)", ToggleQuietVideos, !Settings.QuietVideos));
        menu.Items.Add(shows);
        menu.Items.Add(Item("Resumo da semana", ShowRecap));
        menu.Items.Add(Item("Enviar pro celular…", () => ShowPhoneWindow("send")));
        if (_window.PhoneReady)
            menu.Items.Add(Item("Mandar o que copiei pro celular", _window.SendClipboardToPhone));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Iniciar com o Windows", ToggleStartup, StartupRegistration.IsEnabled));
        menu.Items.Add(Item("Conectar Copilot (VS Code)", ToggleCopilotHooks, CopilotConnected));
        menu.Items.Add(Item("Copiar hooks do Claude Code", CopyClaudeHooks));
        var phone = new MenuItem { Header = "Celular Android" };
        phone.Items.Add(Item("Aprovar pelo celular", TogglePhoneLink, Settings.PhoneLink));
        phone.Items.Add(Item("Parear celular (QR)…", ShowPhonePairing));
        phone.Items.Add(Item("Recebidos e enviados…", () => ShowPhoneWindow("received")));
        menu.Items.Add(phone);
        menu.Items.Add(new Separator());
        menu.Items.Add(Update is { } update
            ? Item($"Atualizar para {update.Version.ToString(3)}", InstallUpdate)
            : Item("Procurar atualizações", () => CheckForUpdates(true)));
        menu.Items.Add(Item("Avisar quando houver atualização", ToggleUpdates, Settings.CheckUpdates));
        menu.Items.Add(Installer.IsInstalled ? Item("Desinstalar", Uninstall) : Item("Instalar no computador", Install));
        menu.Items.Add(Item("Sair", Quit));
        return menu;
    }

    public void Quit()
    {
        _tray.Dispose();
        DesktopPet?.Close();
        _window.Teardown();
        Settings.Save();
        Shutdown();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("UI thread", e.Exception);
        e.Handled = true;
    }
}
