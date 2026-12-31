# GameBase

A Windows 11 app that turns a PC into a console-like gaming system until you exit it, then puts the normal desktop back exactly as it was. The name is set once in `Directory.Build.props`.

> **Barely tested on real Windows hardware.** Windows code is compiled and tested on GitHub's Windows runners. The owner started trying previews on a real PC on 2026-12-30; [docs/FIXES.md](docs/FIXES.md) holds what that showed, and [docs/WINDOWS_VERIFICATION.md](docs/WINDOWS_VERIFICATION.md) lists what still needs a real PC.

**Status:** in development, milestone 8 of 9 done (see [docs/PLAN.md](docs/PLAN.md)). The safety net, the focus system, all screens and the stores are complete, and preview versions can be installed: home, the whole library with search and collections, a page per game, friends, downloads, settings, a first-time setup and a quick menu with volume and power. Steam is supported in depth; GOG, Epic, Xbox and Game Pass, EA, Ubisoft Connect, Battle.net and your own programs and emulators are found on the PC and started, and a game you have in several stores is one entry. A launcher's sign-in can be written with the controller, and the optional extras (frame rate, a processor limit for handhelds, a game's own display settings, an experimental strict mode) are described in [docs/EXTRAS.md](docs/EXTRAS.md). A built-in demo with made-up games shows the UI on a PC without any store, and on macOS and Linux.

**Try it:** [docs/TRY-IT.md](docs/TRY-IT.md) has the Windows preview installer and the demo for macOS and Linux. Previews start in safe mode, which never closes Explorer and never changes a system setting.

## Build and run

You need the .NET 10 SDK, and Godot 4.8 (.NET build) for the UI. This works on macOS, Linux and Windows:

```sh
dotnet build GameBase.slnx
dotnet test --project tests/Unit
dotnet test --project tests/Simulation
godot --path src/Ui --build-solutions --headless --quit
dotnet run --project src/Host -f net10.0 -- --demo --ui godot --ui-arg --path --ui-arg src/Ui
```

The last line opens the UI on a simulated Windows with 240 made-up games. `tools/package.sh` builds the Windows installer and the demo packages; it runs on Linux and macOS.

`tests/Windows.Integration` compiles everywhere but only runs on Windows.

## Layout

| Folder | Contents |
|---|---|
| `src/Core` | OS-independent logic: session engine, focus rules, game tracking, flags, logs |
| `src/Stores/Steam` | Steam: its files, its Web API with the user's own key, its pictures, its `steam://` links |
| `src/Library` | One library over all stores, remembered in SQLite, refreshed in the background |
| `src/Protocol` | Messages and transport between UI and Host |
| `src/Host` | The host process. It also starts the UI and keeps it running |
| `src/Ui` | The UI, a Godot 4 project in C#. No Windows calls and no store logic |
| `src/Ui.Logic` | The UI's logic without Godot: springs, the row, the launch stages, caches |
| `src/Watchdog` | Restores the desktop when the Host can't |
| `src/Helper` | Optional focus helper. Only works from a signed copy under Program Files |
| `src/Platform.Windows` | Real Windows implementations |
| `src/Platform.Sim` | A simulated Windows with 240 fake games and scripted scenarios |
| `tests` | Unit, simulation and Windows integration tests, and the dummy apps they use |
| `tools` | Packaging, and the test that installs, updates and uninstalls on a Windows runner |

## Getting the desktop back by hand

If Explorer is ever missing: press **Ctrl+Shift+Esc**, choose **Run new task**, type `explorer.exe` and press Enter. [docs/RECOVERY.md](docs/RECOVERY.md) has the exit shortcuts, the restore command, safe mode and what happens automatically. [docs/FOCUS.md](docs/FOCUS.md) explains the focus system, its settings and its limits.
