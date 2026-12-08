<p align="center"><img src="docs/img/icon.png" width="96" alt="Icon"></p>

# Dynamic Island for Windows

An iPhone-style dynamic island at the top of your screen, built in C# / WPF (.NET 10). It shows music, volume,
battery, system stats, timers, notifications, the mic and camera in use, a file tray and what your AI coding agents
(Copilot in VS Code, Claude Code, Codex, Gemini CLI…) are doing, without getting in the way: clicks go through it.

Free, open source (MIT), no account, no ads. One executable, installs without admin rights and updates itself
(only versions signed by the author's release key). The app's interface is in Portuguese; this page is the English summary.

<p align="center">
  <img src="docs/img/carrossel-3d.gif" width="640" alt="3D carousel with the island's newest features">
</p>

<p align="center">
  ▶ <a href="https://youtu.be/E4HRs39h20M">3D tour on YouTube</a> ·
  <a href="docs/video/dynamic-island-3d.mp4">same video here</a>
  (<a href="docs/video/dynamic-island-3d-vertical.mp4">vertical</a>) ·
  <a href="README.md">Português</a>
</p>

## Recent changes (1.9.41 to 1.9.43): how to use them

▶ <a href="docs/video/novidades-1941.mp4">30-second video of what's new</a> (the app's labels are in Portuguese, shown in quotes below) · full history in [CHANGELOG.md](CHANGELOG.md)

| Feature | How to ask or where to look |
|---|---|
| **Free AI key** | Settings → **Jarvis (IA)** → **"Pegar chave grátis"**. Groq's page opens: create a key and copy it (`Ctrl+C`). Within 15 minutes the island saves it by itself. Backup AIs (Gemini, OpenRouter…) have the same button on that page. |
| **Jarvis reads the open page** | Keep the site in front in Chrome, Edge or Firefox, press `Ctrl+Alt+J` (or say **"Ei Jarvis"**) and ask *"resume essa página"* (summarize this page) or any question about it. |
| **Your Ctrl+C on the phone** | Settings → **Celular** → turn on **"Área de transferência junto com o celular"**. In the Android app: **Histórico** → **"Copiados do PC"**. Tap an item to copy it on the phone. |
| **Focus with music** | Settings → **Produtividade** → Focus mode → turn on **"Tocar a música quando o foco começar"**. Then start the timer (`Ctrl+Alt+T`, the island's timer or *"Jarvis, timer de 25 minutos"*): notifications wait and your last player starts. |
| **Copied keys stay private** | Automatic. Copied API keys and tokens never enter the history or go to the phone; AI keys get a **"Usar no Jarvis"** button. |
| **Signed updates** | Automatic. To check: Settings → **Atualizações e sobre** → **"Procurar agora"**. A version only installs if the author's signature matches. |
| **Refused key** | Automatic. If Groq (or another AI) stops accepting your key, the island says so once with **"Pegar nova"** (get a new one). |
| **Lighter** | Automatic: the idle island's animations draw fewer frames. On the author's PC idle CPU went from ~9% to ~4% of one core (Task Manager, music playing); it varies by machine. |

> **Android:** the app is now signed with the project's own key. If you already had it, **uninstall and reinstall once**
> and pair with the QR again; after that updates install over it as usual.

## What it does

**On the PC**
- **Music:** cover, controls and progress for any player (Spotify, YouTube, Windows apps), **synced lyrics** on the
  island and full screen (karaoke).
- **System:** volume, monitor brightness (DDC/CI), CPU, RAM, disk, laptop and **Bluetooth** battery, internet drops,
  browser **download progress**.
- **Notifications:** Windows notifications with the app icon, **mic and camera in use** (and by which app), who joins
  your **Discord call**, Caps Lock / Num Lock and what you copied.
- **Productivity:** timer and Pomodoro with **focus mode**, tasks, water reminder, quick note, calendar with weather and
  "meeting in 5 min" with a Join button, a drag-and-drop file tray, clipboard history.
- **OCR** of any part of the screen, **smart screenshots** (save, copy, send to phone, read text, translate),
  **quick translation** of the selected text and **dictation** into any app.
- **Game mode:** notifications wait until the game closes; a discreet HUD shows **FPS**, **ping**, match time, the song
  playing, GPU and CPU.

**Jarvis, the AI assistant inside the island**
- `Ctrl+Alt+J` or say **"Ei Jarvis"**. It answers on the island and out loud.
- **Does things**, not just chat (free Groq key): opens apps and sites, controls music and volume, sets timers and
  reminders, writes notes, **finds files** by name, date or **what's inside them**, **edits screenshots** (mark, crop,
  hide an email or card number), **tells you when something finishes** (a program, a download, a file), **reads text
  aloud**, reads the screen, and runs PowerShell scripts only after you read and allow them.
- **Uses the computer for you** *(experimental, off by default)*: mouse and keyboard, every step shown live, Esc stops it,
  never types into password fields, asks before risky actions, stops at 20 steps or 5 minutes. Each step sends a
  screenshot to the AI, so it is slow, and text on screen could try to trick the model: see [SECURITY.md](SECURITY.md).
  A single request to Jarvis runs at most 14 rounds of tools.
- **5 personalities** and **backup AIs**: when Groq hits its free limit it continues on Gemini, GitHub Models, Mistral,
  OpenRouter or Cerebras. **"Pegar chave grátis"** opens the provider's page and the island saves the key you copy.
- Works **offline** too, with optional local AI (Qwen 2.5), voice (Piper) and speech recognition (whisper.cpp).

**For developers using AI agents**
- Copilot, Claude Code, Codex CLI, Gemini CLI, Antigravity and OpenCode live on the island: working, waiting for you
  or done, with steps and the last diff.
- **Allow / Deny** permission requests on the island or **on your phone** with your fingerprint.
- Plan usage for Copilot, Claude and Codex, GitHub CI/PR/release alerts, a weekly summary.

**With your phone (Android app included)**
- QR pairing, encrypted link (TLS with the PC's certificate pinned), at home or **away** through a relay that only
  sees encrypted bytes (*experimental*). The built-in public relay, `wss://dynamic-island-relay.dynamic-island-relay.workers.dev`,
  runs on the author's free Cloudflare account with no uptime guarantee and limits per pairing: 300 MB a day, 30 new connections a
  minute, up to 6 phones, files up to 60 MB; 60 new connections a minute per IP. You can deploy your own ([relay/](relay)).
- Clipboard both ways, files, photos and videos between PC and phone, PC notifications on the phone, phone calls on
  the island.
- Remote control, **touchpad and keyboard**, an **Xbox/PS4 controller** that PC games recognize, **Wake-on-LAN**.
- Ask Jarvis from the phone, a quick settings tile or a home screen widget.
- History with multi-select to delete received files; over the lock screen only the agents' requests show.

**Your way:** animated mascots, frosted glass, 8 colors, light theme, pill or notch shape, seasonal looks, shareable
themes, follows the active monitor, hides in full screen.

## Security

- Your API keys stay on your PC, encrypted for your Windows user (DPAPI). Everyone who downloads the island uses their own.
- Keys and tokens you copy never go into the clipboard history or to the phone.
- Jarvis asks before opening links that could carry data to another site, stays out of the folders where programs keep
  logins and keys (AppData, .ssh, .git, .env) and never runs a script you didn't approve.
- **Signed updates:** a new version is installed only if the release's SHA-256 list carries the author's signature
  (ECDSA, the private key never leaves the author's PC). Even someone who took over the GitHub account couldn't ship a fake.
- What stays on your PC, where, how to delete it and how to report a vulnerability: [SECURITY.md](SECURITY.md).
  What isn't ready yet: [ROADMAP.md](ROADMAP.md).

## Download

1. Get **[DynamicIsland.exe](https://github.com/theuslpszbr15/dynamic-island-windows/releases/latest/download/DynamicIsland.exe)**
   (about 80 MB, no .NET needed) or the **[light version](https://github.com/theuslpszbr15/dynamic-island-windows/releases/latest/download/DynamicIsland-Leve.exe)**
   (about 29 MB, needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)).
2. Open it. The exe is **not Authenticode-signed**, so SmartScreen warns the first time: click *More info → Run anyway*.
   To check the file, compare `Get-FileHash .\DynamicIsland.exe -Algorithm SHA256` with the release's `SHA256SUMS.txt`
   (or the sha256 GitHub shows next to each file). Automatic updates do this check themselves and also require the
   author's signature on `SHA256SUMS.txt`.
3. In the tray icon, click **Instalar no computador** (install): it goes to `%LOCALAPPDATA%\Programs\DynamicIsland`,
   starts with Windows and can be removed in *Settings → Apps*. No admin rights.
4. Phone: install `DynamicIsland-Android.apk` from the
   [latest release](https://github.com/theuslpszbr15/dynamic-island-windows/releases/latest) and scan the QR code in
   the island's settings (*Celular*).

## Build

```powershell
dotnet build DynamicIsland.csproj -c Release
dotnet test tests\DynamicIsland.Tests\DynamicIsland.Tests.csproj -c Release
```

Android: `cd android; .\gradlew.bat testReleaseUnitTest assembleRelease`. See [CONTRIBUTING.md](CONTRIBUTING.md).

License: [MIT](LICENSE).
