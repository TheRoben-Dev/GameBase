# GameMode

A Windows 11 app that turns a PC into a console-like gaming system until you exit it, then puts the normal desktop back exactly as it was. The name is a placeholder, set once in `Directory.Build.props`.

> **Not yet tested on real Windows hardware.** Windows code is compiled and tested on GitHub's Windows runners only. [docs/WINDOWS_VERIFICATION.md](docs/WINDOWS_VERIFICATION.md) lists what still needs a real PC.

**Status:** in development, milestone 3 of 9 done (see [docs/PLAN.md](docs/PLAN.md)). The safety net and the focus system are complete and tested on Windows CI. There is no UI yet.

## Build and run

You need the .NET 10 SDK. This works on macOS, Linux and Windows:

```sh
dotnet build GameBase.slnx
dotnet test --project tests/Unit
dotnet test --project tests/Simulation
dotnet run --project src/Host -f net10.0 -- --simulate
```

`tests/Windows.Integration` compiles everywhere but only runs on Windows.

## Layout

| Folder | Contents |
|---|---|
| `src/Core` | OS-independent logic: session engine, focus rules, game tracking, flags, logs |
| `src/Protocol` | Messages and transport between UI and Host |
| `src/Host` | The host process |
| `src/Watchdog` | Restores the desktop when the Host can't |
| `src/Helper` | Optional focus helper. Only works from a signed copy under Program Files |
| `src/Platform.Windows` | Real Windows implementations |
| `src/Platform.Sim` | A simulated Windows with 240 fake games and scripted scenarios |
| `tests` | Unit, simulation and Windows integration tests, and the dummy apps they use |

## Getting the desktop back by hand

If Explorer is ever missing: press **Ctrl+Shift+Esc**, choose **Run new task**, type `explorer.exe` and press Enter. [docs/RECOVERY.md](docs/RECOVERY.md) has the exit shortcuts, the restore command, safe mode and what happens automatically. [docs/FOCUS.md](docs/FOCUS.md) explains the focus system, its settings and its limits.
