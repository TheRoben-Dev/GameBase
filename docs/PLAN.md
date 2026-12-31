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
| 8 | **Optional features and strict mode:** strict mode on its own desktop (experimental, off), a game's own display settings, brightness, radios and power plan in the quick menu, frame rate through PresentMon, processor limit for handhelds (off), writing into launchers with the controller, the list of programs that may interrupt | Done. No FPS limit of our own and no Xbox mode registration, each for a recorded reason ([EXTRAS.md](EXTRAS.md)) |
| 9 | **Release:** installer, portable package, clean uninstall, docs, performance pass, 1.0 | Done. Unsigned, because a certificate is the owner's to buy ([DECISIONS.md](DECISIONS.md)) |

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

- Later: more settings for a single game. There are two kinds so far: keep the Windows shell running, and the display while it runs (resolution, refresh rate, HDR).
- Done in 1.1.1: friends' pictures are fetched and kept (D-087).
- Later, from 1.2.0: games hidden in GOG Galaxy are still left out entirely; they could sit behind the same PIN as Steam's (D-088).
- Later, from 1.2.0: the wait after wrong PINs starts over when GameBase is started again.
- Later, from 1.1.1: chat while a game runs. Steam's windows are only invited at the home screen and in the menu; over a game the chat is still sent behind, and Steam's own overlay is the way to chat there.
- Later: emulators and game folders are set up in a file ([OWN-GAMES.md](OWN-GAMES.md)); programs from the Start menu are added on screen. An on-screen editor for emulators and for programs outside the Start menu is not built.
- With a certificate: the controller pointer cannot click or write into a window that runs with administrator rights (Windows does not let a normal program send input to it). Launchers that ask for those rights need a mouse until the release is signed and the focus helper can be installed.
- Later: pictures for EA, Ubisoft Connect, Battle.net, Xbox and your own games. GOG and Epic covers are fetched; the others show their title on a plain card.
- Decided for 1.0: Legendary is not offered as a download from inside the app ([DECISIONS.md](DECISIONS.md), D-077). It is used when the user has it.
- Open, for the owner: a code-signing certificate. With one, the focus helper can run, SmartScreen stays quiet and updates are tied to a publisher. 1.0 is unsigned.
- Done: what the Host costs while a game runs is measured on the Windows runner in every CI run (`HostSessionTests`), and the UI's side is in [PERFORMANCE.md](PERFORMANCE.md).
- Decided differently for 1.0: the full session is not the default. Every installation is in safe mode until the user chooses the full session in the setup ([DECISIONS.md](DECISIONS.md), D-075).
- Later, from 1.0.1: a question to Windows that never returns (volume, brightness, radios) no longer holds up the session, but it still holds up the questions behind it, so a menu would show old values until the next start. Each such call should get a time limit of its own.
- Later, from 1.0.1: the Host starts Steam quietly at the moment a session begins. Starting it a few seconds later, once the home screen has the keyboard, would keep its windows out of the first moments.
- Later: a CI check that an installed older version updates itself from the real GitHub release. Today the update is tested against a feed built in the same run.
