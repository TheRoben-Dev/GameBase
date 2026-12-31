# Plan

Milestones run in order. Each ends with passing tests, updated docs and a commit.

| # | Milestone | Status |
|---|---|---|
| 1 | **Foundation:** repo, protocol, interfaces, simulator host, Windows CI, dummy apps | Done |
| 2 | **Safety:** snapshot, Watchdog, Explorer handling, safe mode, restore command, self-test | Done |
| 3 | **Focus system:** guard, classifier, game tracking, key blocking, exit shortcuts, focus helper, replay tests, diagnostics export | Done |
| 4 | **UI vertical slice:** home, sound, haptics, launch transition against the simulator. Brought forward from milestone 9 at the owner's wish: installer, updates and preview releases | Done |
| 5 | **Steam:** files, Web API with the user's key, pictures, links, the library's memory, download state on the home row | Done, apart from what needs screens (see below) |
| 6 | **Full UI:** sections, library, game page, friends, downloads, settings, first-time setup, quick menu, on-screen keyboard | Done, apart from what moved to milestones 7 and 8 (see below) |
| 7 | **Other stores:** GOG, Epic, your own games and emulators, Xbox and Game Pass, EA, Ubisoft Connect, Battle.net; one entry per game across stores with a store picker and corrections | Done, apart from what is carried forward (see below) |
| 8 | **Optional features and strict mode** | |
| 9 | **Release:** installer, uninstall, docs, performance pass, 1.0 | |

## Pinned versions (checked 2026-12-30)

| Tool | Version | Why |
|---|---|---|
| Godot | 4.8-stable, .NET build | Current stable |
| .NET | 10 LTS (supported to 2028-11) | Godot 4.8 requires it for C#. .NET 11 is a short-term release |
| Windows CI | `windows-2025` | Build 26100, the Windows 11 24H2 generation |
| Other CI | `ubuntu-26.04`, `macos-15` | macOS is Apple Silicon. `macos-26` jobs stayed queued for over 15 minutes each on 2026-12-30, so the older image is used for now |

## How it fits together

Three things guard the desktop, each one a fallback for the one before: the **Host** restores on exit, the **Watchdog** process restores when the Host dies or freezes, and a **snapshot file** lets the next start restore after a power loss. [RECOVERY.md](RECOVERY.md) lists every case.

The **session engine** in `src/Core` owns all decisions and runs on one thread. It only sees platform interfaces and a clock, so tests drive exactly the code that Windows runs. `Platform.Sim` answers those interfaces from a simulated Windows; `Platform.Windows` answers them from the real one. The **Host** steps the engine and translates it to the [protocol](PROTOCOL.md) for the UI. [FOCUS.md](FOCUS.md) describes the focus system and its limits.

## Carried forward

- Milestone 8: typing into a launcher that asks for text, with a controller. The UI's own keyboard exists; what is missing is handing its text to another program's window.
- Milestone 8: the quick menu's rows that need more of Windows: switching Wi-Fi and Bluetooth, brightness where the screen supports it, and performance settings. Volume, network state, waiting windows and power are in.
- Later: more settings for a single game. There are two kinds so far: keep the Windows shell running, and the display while it runs (resolution, refresh rate, HDR).
- Later: friends' pictures. The Host knows their addresses; fetching and caching them is not built.
- Milestone 8: emulators and game folders are set up in a file ([OWN-GAMES.md](OWN-GAMES.md)); programs from the Start menu are added on screen. An on-screen editor for emulators and for programs outside the Start menu is not built.
- Milestone 8: the controller pointer cannot click a window that runs with administrator rights (Windows does not let a normal program send input to it). Launchers that ask for those rights need a mouse until the signed focus helper exists.
- Later: pictures for EA, Ubisoft Connect, Battle.net, Xbox and your own games. GOG and Epic covers are fetched; the others show their title on a plain card.
- Milestone 9: decide whether Legendary is offered as a download from inside the app. It is GPL-3.0 and is only used when the user has it ([DECISIONS.md](DECISIONS.md), D-057).
- Milestone 8: offer to turn off known overlays and updaters.
- Milestone 9: sign the release if the owner provides a certificate, so the focus helper can run, SmartScreen stays quiet and updates are tied to a publisher.
- Milestone 9: measure the cost of process polling while a game runs.
- Milestone 9, for 1.0: the full session becomes the default (previews start in safe mode), the installer no longer needs to start the program by itself, and the release workflow fetches the last stable release instead of the last preview.
- After the first preview is out: a CI check that an installed older version updates itself from the real GitHub release.
