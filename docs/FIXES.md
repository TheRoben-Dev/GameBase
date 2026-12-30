# Fixes from real PCs

What running on real Windows hardware has shown, newest first. An entry in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md) becomes `VERIFIED-LIVE` only when the owner has confirmed it on a PC.

## 2026-12-30 · 0.1.0 · Controller face buttons did nothing

- **Seen:** Windows 11, 8BitDo Ultimate (3-mode) on its 2.4 GHz stick. The D-pad moved along the home row. A, B and Start did nothing.
- **Cause:** not the controller. The UI asked Godot's built-in "accept" and "cancel" actions, which only know keyboard keys. Only the built-in directions include the D-pad and the stick. Every controller was affected.
- **Fix:** 0.1.1. The UI defines its own actions for every button it uses (`src/Ui/Controls.cs`, D-043). A scripted run now presses real controller buttons through the engine's input path, on Linux and on the Windows runner.
- **Why tests missed it:** the scripted runs handed the UI "accept" directly, below the mapping from buttons to actions.
- **Still open:** WV-023, to be tried again with 0.1.1. The Host read controllers through XInput only (hold Back+Start to leave, mouse mode for launchers), so a controller that is not an XInput device drove the UI but not those two. Since the version after 0.1.1 the UI passes such controllers on to the Host (D-044, WV-031).
- **Also learned:** the installer, the first start and the home screen worked on that PC, which no entry had claimed before. They stay `UNVERIFIED-LIVE` until the owner has gone through their steps.
