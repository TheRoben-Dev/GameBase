# Fixes from real PCs

What running on real Windows hardware has shown, newest first. An entry in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md) becomes `VERIFIED-LIVE` only when the owner has confirmed it on a PC.

## 2026-12-31 · 0.2.0 to 0.4.0 · The session ended a second after a game was started

- **Seen:** not on a PC. Found by reading the Host's code while building strict mode. On every real PC it had to show like this: choose a game, the launch picture comes up, and about a second later GameBase is gone and the desktop is back, while the game goes on starting by itself. The built-in demo was not affected.
- **Cause:** the Host ends when the desktop is back after a session. Since 0.2.0 the line that decides this asked "has the session begun?" and no longer "is the desktop back?", so the first change of any kind after the beginning, which is a game starting, counted as the end.
- **Fix:** 0.4.1. The decision is a small piece of its own now (`src/Host/SessionLifetime.cs`), with a simulator test that walks a session through a launcher, a game, the menu and the game's end.
- **Why tests missed it:** the tests that start games drive the session engine directly, on the simulator and on the Windows runner. The tests that run the real Host as a program only entered and left a session. The line in between was run by nobody. `HostSessionTests` on the Windows runner now runs the real Host through a whole game.
- **What this means for earlier findings:** nothing about focus or about returning from a game can have been seen working on a real PC before 0.4.1.

## 2026-12-30 · 0.1.0 · Controller face buttons did nothing

- **Seen:** Windows 11, 8BitDo Ultimate (3-mode) on its 2.4 GHz stick. The D-pad moved along the home row. A, B and Start did nothing.
- **Cause:** not the controller. The UI asked Godot's built-in "accept" and "cancel" actions, which only know keyboard keys. Only the built-in directions include the D-pad and the stick. Every controller was affected.
- **Fix:** 0.1.1. The UI defines its own actions for every button it uses (`src/Ui/Controls.cs`, D-043). A scripted run now presses real controller buttons through the engine's input path, on Linux and on the Windows runner.
- **Why tests missed it:** the scripted runs handed the UI "accept" directly, below the mapping from buttons to actions.
- **Still open:** WV-023, to be tried again with 0.1.1. The Host read controllers through XInput only (hold Back+Start to leave, mouse mode for launchers), so a controller that is not an XInput device drove the UI but not those two. Since the version after 0.1.1 the UI passes such controllers on to the Host (D-044, WV-031).
- **Also learned:** the installer, the first start and the home screen worked on that PC, which no entry had claimed before. They stay `UNVERIFIED-LIVE` until the owner has gone through their steps.
