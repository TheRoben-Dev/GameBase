# Plan

Milestones run in order. Each ends with passing tests, updated docs and a commit.

| # | Milestone | Status |
|---|---|---|
| 1 | **Foundation:** repo, protocol, interfaces, simulator host, Windows CI, dummy apps | In progress |
| 2 | **Safety:** snapshot, Watchdog, Explorer handling, safe mode, restore command | |
| 3 | **Focus system:** guard, classifier, game tracking, input hooks, replay tests | |
| 4 | **UI vertical slice:** home, sound, haptics, launch transition against the simulator | |
| 5 | **Steam** | |
| 6 | **Full UI** | |
| 7 | **Other stores** | |
| 8 | **Optional features and strict mode** | |
| 9 | **Release:** installer, uninstall, docs, performance pass, 1.0 | |

## Pinned versions (checked 2026-12-30)

| Tool | Version | Why |
|---|---|---|
| Godot | 4.8-stable, .NET build | Current stable |
| .NET | 10 LTS (supported to 2028-11) | Godot 4.8 requires it for C#. .NET 11 is a short-term release |
| Windows CI | `windows-2025` | Build 26100, the Windows 11 24H2 generation |
| Other CI | `ubuntu-26.04`, `macos-26` | Current stable images; macOS is Apple Silicon |

## How it fits together

The **session engine** in `src/Core` owns all decisions and runs on one thread. It only sees platform interfaces and a clock, so tests drive exactly the code that Windows runs. `Platform.Sim` answers those interfaces from a simulated Windows; `Platform.Windows` answers them from the real one. The **Host** steps the engine and translates it to the [protocol](PROTOCOL.md) for the UI.
