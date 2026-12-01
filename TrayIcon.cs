using System.Drawing;
using WinForms = System.Windows.Forms;

namespace DynamicIsland;

sealed class TrayIcon : IDisposable
{
    const int WM_GETOBJECT = 0x003D;
    static bool _accessibilityLogged;

    /// <summary>Screen readers, UI Automation and some Windows tools ask menus for their accessibility object. On PCs where
    /// Windows' accessibility type library is broken WinForms throws there (and showed an error dialog): the menu then just
    /// answers that it has none.</summary>
    static bool BrokenAccessibility(ref WinForms.Message m, Exception ex)
    {
        if (m.Msg != WM_GETOBJECT || ex is not (TypeInitializationException or System.Runtime.InteropServices.COMException)) return false;
        if (!_accessibilityLogged) Services.Log.Warn("Tray menu", "acessibilidade do Windows indisponível: " + ex.GetBaseException().Message);
        _accessibilityLogged = true;
        m.Result = IntPtr.Zero;
        return true;
    }

    internal sealed class SafeMenu : WinForms.ContextMenuStrip
    {
        protected override void WndProc(ref WinForms.Message m)
        {
            try { base.WndProc(ref m); }
            catch (Exception ex) when (BrokenAccessibility(ref m, ex)) { }
        }
    }

    internal sealed class SafeDropDown : WinForms.ToolStripDropDownMenu
    {
        protected override void WndProc(ref WinForms.Message m)
        {
            try { base.WndProc(ref m); }
            catch (Exception ex) when (BrokenAccessibility(ref m, ex)) { }
        }
    }

    static WinForms.ToolStripMenuItem Submenu(string text) => new(text) { DropDown = new SafeDropDown() };

    readonly WinForms.NotifyIcon _icon;
    readonly Icon _image;

    public TrayIcon(App app)
    {
        var pill = new WinForms.ToolStripMenuItem("Pílula flutuante", null, (_, _) => app.SetShape(IslandShape.Pill));
        var notch = new WinForms.ToolStripMenuItem("Notch no topo", null, (_, _) => app.SetShape(IslandShape.Notch));
        var shape = Submenu("Formato");
        shape.DropDownItems.AddRange([pill, notch]);
        var discreet = new WinForms.ToolStripMenuItem("Recolher quando ocioso", null, (_, _) => app.ToggleDiscreet());
        var theme = Submenu("Tema");
        var pet = Submenu("Mascote");
        var startup = new WinForms.ToolStripMenuItem("Iniciar com o Windows", null, (_, _) => app.ToggleStartup());
        var copilot = new WinForms.ToolStripMenuItem("Conectar Copilot (VS Code)", null, (_, _) => app.ToggleCopilotHooks());
        var hooks = new WinForms.ToolStripMenuItem("Copiar hooks do Claude Code", null, (_, _) => app.CopyClaudeHooks());
        var phoneLink = new WinForms.ToolStripMenuItem("Aprovar pelo celular", null, (_, _) => app.TogglePhoneLink());
        var phonePair = new WinForms.ToolStripMenuItem("Parear celular (QR)…", null, (_, _) => app.ShowPhonePairing());
        var phone = Submenu("Celular Android");
        phone.DropDownItems.AddRange([phoneLink, phonePair]);
        var monitor = Submenu("Monitor");
        var notifications = new WinForms.ToolStripMenuItem("Notificações do Windows", null, (_, _) => app.ToggleNotifications());
        var lyrics = new WinForms.ToolStripMenuItem("Letra da música (LRCLIB)", null, (_, _) => app.ToggleLyrics());
        var clipboard = new WinForms.ToolStripMenuItem("O que foi copiado", null, (_, _) => app.ToggleClipboard());
        var lockKeys = new WinForms.ToolStripMenuItem("Caps Lock / Num Lock", null, (_, _) => app.ToggleLockKeys());
        var videos = new WinForms.ToolStripMenuItem("Vídeos (YouTube, Netflix…)", null, (_, _) => app.ToggleQuietVideos());
        var shows = Submenu("Mostrar na ilha");
        shows.DropDownItems.AddRange([notifications, lyrics, clipboard, lockKeys, videos]);
        var settings = new WinForms.ToolStripMenuItem("Configurações…", null, (_, _) => app.ShowSettings()) { Font = new Font(WinForms.Control.DefaultFont, FontStyle.Bold) };
        var hide = new WinForms.ToolStripMenuItem("Esconder a ilha", null, (_, _) => app.ToggleHidden()) { ShortcutKeyDisplayString = Hotkeys.Keys(app.Settings, "hide") };
        var hideHour = new WinForms.ToolStripMenuItem("Esconder por 1 hora", null, (_, _) => app.HideFor(TimeSpan.FromHours(1)));
        var outfit = Submenu("Roupinha do mascote");
        var desktopPet = new WinForms.ToolStripMenuItem("Mascote na área de trabalho", null, (_, _) => app.ToggleDesktopPet());
        var recap = new WinForms.ToolStripMenuItem("Resumo da semana", null, (_, _) => app.ShowRecap());
        var update = new WinForms.ToolStripMenuItem("Procurar atualizações", null, (_, _) =>
        {
            if (app.Update != null) app.InstallUpdate();
            else app.CheckForUpdates(true);
        });
        var install = new WinForms.ToolStripMenuItem("Instalar no computador", null, (_, _) =>
        {
            if (Services.Installer.IsInstalled) app.Uninstall();
            else app.Install();
        });
        var exit = new WinForms.ToolStripMenuItem("Sair", null, (_, _) => app.Quit());

        var menu = new SafeMenu();
        var renderer = new IslandMenuRenderer(() => app.Settings.Theme);
        menu.Items.AddRange([settings, new WinForms.ToolStripSeparator(), hide, hideHour, new WinForms.ToolStripSeparator(), shape, theme, pet, outfit, desktopPet, discreet, monitor, shows, recap, startup, new WinForms.ToolStripSeparator(),
            copilot, hooks, phone, new WinForms.ToolStripSeparator(), update, install, exit]);
        menu.Opening += (_, _) =>
        {
            phoneLink.Checked = app.Settings.PhoneLink;
            hide.Checked = app.IslandHidden;
            videos.Checked = !app.Settings.QuietVideos;
            copilot.Checked = App.CopilotConnected;
            discreet.Checked = app.Settings.DiscreetIdle;
            lyrics.Checked = app.Settings.ShowLyrics;
            clipboard.Checked = app.Settings.ShowClipboard;
            lockKeys.Checked = app.Settings.ShowLockKeys;
            desktopPet.Checked = app.Settings.DesktopPet;
            update.Text = app.Update is { } u ? $"Atualizar para {u.Version.ToString(3)}" : "Procurar atualizações";
            outfit.DropDownItems.Clear();
            foreach (var (o, label) in App.Outfits)
                outfit.DropDownItems.Add(new WinForms.ToolStripMenuItem(label, null, (_, _) => app.SetOutfit(o))
                {
                    Checked = app.Settings.Outfit == o,
                });
            pet.DropDownItems.Clear();
            foreach (var (species, label) in App.Mascots)
                pet.DropDownItems.Add(new WinForms.ToolStripMenuItem(label, null, (_, _) => app.SetMascot(species))
                {
                    Checked = app.Settings.Mascot == species,
                });
            theme.DropDownItems.Clear();
            foreach (var (id, name, color) in IslandThemes.All)
                theme.DropDownItems.Add(new WinForms.ToolStripMenuItem(name, IslandMenuRenderer.SwatchSlot, (_, _) => app.SetTheme(id))
                {
                    Checked = app.Settings.Theme == id,
                    Tag = color,  // painted as a colour dot by IslandMenuRenderer
                });
            notifications.Checked = app.Settings.ShowNotifications;
            pill.Checked = app.Settings.Shape == IslandShape.Pill;
            notch.Checked = app.Settings.Shape == IslandShape.Notch;
            startup.Checked = StartupRegistration.IsEnabled;
            install.Text = Services.Installer.IsInstalled ? "Desinstalar" : "Instalar no computador";
            monitor.DropDownItems.Clear();
            foreach (var (id, label) in App.MonitorChoices())
                monitor.DropDownItems.Add(new WinForms.ToolStripMenuItem(label, null, (_, _) => app.SetMonitor(id))
                {
                    Checked = app.Settings.Monitor == id,
                });
            // submenus were just rebuilt: give them the theme's look too
            IslandMenuRenderer.Style(menu, renderer);
        };
        IslandMenuRenderer.Style(menu, renderer);

        _image = CreateIcon();
        _icon = new WinForms.NotifyIcon
        {
            Icon = _image,
            Text = "Dynamic Island",
            ContextMenuStrip = menu,
            Visible = true,
        };
        // left click: hide / show the island
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) app.ToggleHidden();
        };
    }

    public void Balloon(string title, string text) =>
        _icon.ShowBalloonTip(4000, title, text, WinForms.ToolTipIcon.Info);

    static Icon CreateIcon()
    {
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("DynamicIsland.ico")!;
        return new Icon(stream, WinForms.SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }
}
