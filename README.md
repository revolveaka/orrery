# Orrery

A Windows 10/11 (64-bit) optimizer with a live 3D system chart. One file, no installer, no kernel driver, no telemetry.

## Get it

**[Download Orrery.exe](https://github.com/revolveaka/orrery/releases/latest/download/Orrery.exe)**. You only need to do this once. It updates itself from then on.

## Run it

Double-click `Orrery.exe`. It is not code-signed, so SmartScreen may say "Windows protected your PC": choose **More info**, then **Run anyway**. It needs Microsoft Edge WebView2, which Windows 11 includes and most Windows 10 PCs have. Orrery offers the download page if it is missing.

To remove it, open Settings > History and choose **Undo all** first if you want your old settings back. Then exit from the tray icon, delete the file, and delete `%LOCALAPPDATA%\Orrery`.

## How it is built

| Part | Folder | Notes |
|---|---|---|
| Interface | `webui/`, bundled to `ui/` | Three.js star chart and plain JavaScript in WebView2, served from inside the program. All web addresses are blocked. |
| Monitoring | `src/Monitoring` | Performance counters, NVIDIA NVML, AMD ADL, DXGI, WMI |
| Optimization | `src/Optimize` | Settings catalogue, scanner, change-verify-undo pipeline |
| Gaming | `src/Gaming` | Game detection, profiles, ETW frame timing, benchmark |
| Debloat | `src/Debloat` | Reviewed app list with a hard lock list |
| Startup and services | `src/Control` | |
| Network | `src/Network` | |
| Assistant | `src/Assistant` | Narration, chat, Windows speech, optional AI |
| Privileged operations | `src/Privileged` | See below |
| Updates | `src/Update` | Check, verify, swap, roll back |
| Backup | `src/Backup` | Undo journal, restore points |

It targets .NET Framework 4.8 instead of modern .NET because every Windows 10 and 11 PC already has it. That keeps the program at 2 MB with nothing to install.

### The assistant

Vesper reports every change out loud and in the chat panel. Each message has two separate parts: the fact, worded from the undo journal or a live reading, and a remark picked from `Lines.cs`. `tests/run.sh` fails if a remark contains a figure.

She speaks through the voices installed in Windows, or through an optional natural voice (Kokoro, one download of 339 MB, pinned by fingerprint). Both work offline. The natural voice runs in its own process, which is unloaded when idle and during games. Open conversation is optional and off by default. With Claude, your messages, recent chat, live readings, hardware, the change list and the names of your biggest programs go to Anthropic under your own API key, which is encrypted for your Windows account. With Ollama, nothing leaves the PC. An AI can only offer buttons from a fixed list. It cannot change anything.

### Administrator rights

The window runs without them. The first action that needs them starts a second copy of Orrery behind one UAC prompt. That helper accepts a fixed list of operations, checks every argument itself, talks only to the window that started it, and closes with it. There is no "run this command" operation.

### Why there is no kernel driver

The only thing a driver would add is per-core temperature. Drivers that expose it are a well-known attack route, are blocked by some anti-cheats, and need Microsoft signing. Orrery reads the board's thermal sensor and the processor's power meter through Windows, where the hardware reports them.

### Updates

Orrery asks its GitHub page for a newer release a few times a day, downloads it, checks its SHA-256 fingerprint and installs it while the window is closed. It never does so during a game, and anyone can turn it off in Settings > Preferences. The old program waits until the new one reports that it is running. If it does not, the old file comes back and that version is skipped. Only newer versions and only GitHub's own HTTPS addresses are accepted.

To release: raise `Number` in `src/App/Version.cs`, add an entry to `CHANGELOG.md` and push to `main`. The pipeline builds it, tests it on Windows, opens the real window, and only then publishes. Whoever can push to this project can put code on every user's PC, so protect the account with two-factor sign-in.

## Build

On Windows: `cd webui && npm install && bash build.sh`, then `dotnet build -c Release`. `build.sh` is the Linux cross-build that made the shipped file. `tests/run.sh` runs the engine tests on the Windows .NET runtime under Wine; three checks fail there because Wine lacks power plan and adapter APIs. `tests/BrainTests.cs` checks the AI connection with `tests/fake_ollama.py`. `tests/ui/mock.js` holds made-up data for screenshots and is never part of the program.

## Third-party parts

Three.js (MIT), Saira typeface (SIL OFL 1.1), Microsoft WebView2 SDK (Microsoft licence, unmodified signed files). The optional voices have their own notices in `voice/`. The Irish voice is Jenny (Dioco).
