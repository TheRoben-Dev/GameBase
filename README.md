# GameBase

A Windows 11 app that turns a PC into a console-like gaming system until you exit it, then puts the normal desktop back exactly as it was. The name is set once in `Directory.Build.props`.

> **Not yet tested on real Windows hardware.** All Windows code is compiled and tested on GitHub's Windows runners (Windows Server 2025, no graphics card, no Steam, no real game, no controller). On a real PC only the first steps have been seen so far: the owner has been trying versions on a Windows 11 PC since 2026-12-30, and [docs/FIXES.md](docs/FIXES.md) holds what that showed. Nothing in [docs/WINDOWS_VERIFICATION.md](docs/WINDOWS_VERIFICATION.md) is marked as verified on a real PC yet; it lists every behavior that still needs one, with a 30-minute first test at the top. Because of that, a new installation runs in safe mode, which changes nothing on the PC, until you choose the full session.

**Status:** version 1.3. All nine milestones in [docs/PLAN.md](docs/PLAN.md) are done: the safety net that always brings the desktop back, the focus system, every screen, Steam in depth, and GOG, Epic, Xbox and Game Pass, EA, Ubisoft Connect, Battle.net and your own programs and emulators, with a game you have in several stores as one entry. A launcher's sign-in can be written with the controller. The optional extras (frame rate, a processor limit for handhelds, a game's own display settings, an experimental strict mode) are in [docs/EXTRAS.md](docs/EXTRAS.md), what was measured of the UI's smoothness in [docs/PERFORMANCE.md](docs/PERFORMANCE.md). A built-in demo with made-up games shows the UI on a PC without any store, and on macOS and Linux. Since 1.1 the home screen's mood is yours to choose: backgrounds, color themes, your own pictures and music, an ambient sound and sound styles, described in [docs/LOOK.md](docs/LOOK.md). Since 1.2 the quick menu is a bar of tiles along the bottom, games you hid in Steam are hidden here too, any game can be hidden, and a PIN stands before the hidden ones. What real PCs show is fixed in small versions and written down in [docs/FIXES.md](docs/FIXES.md).

**Try it:** [docs/TRY-IT.md](docs/TRY-IT.md) has the Windows installer, the portable package, and the demo for macOS and Linux. Every installation starts in safe mode, which never closes Explorer and never changes a system setting; the first-time setup asks whether to use the full session from the next start.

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

## License

MIT, see [LICENSE](LICENSE). What GameBase is built with, and under which licenses, is in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
