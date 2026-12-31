# Fixes from real PCs

What running on real Windows hardware has shown, newest first. An entry in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md) becomes `VERIFIED-LIVE` only when the owner has confirmed it on a PC.

## 2026-12-31 · 1.0.0 · Full session: the home screen took no key, and later "Exit to desktop" did nothing

- **Entries:** WV-095, WV-096, WV-097, WV-010, WV-011.
- **Seen:** the owner's PC, Windows 11, an 8BitDo Ultimate (3-mode) on its 2.4 GHz stick, the full session of 1.0.0, three starts in a row with no setting changed in between. First start after the setup: the home screen was there and alive, but took no input, and the keyboard did nothing. The Select button opened the menu. Holding Select and Start left to the desktop. Second start: everything worked, leaving included. Third start: "Exit to desktop" in the menus did nothing at all.
- **Cause: not confirmed.** No log from that PC has been read yet, so nothing below is proven to be what happened there. Reading the code against what was seen turned up five mistakes, each of which can produce a part of it, and each of which is a mistake by itself:
  1. **Nobody watched the keyboard at the home screen.** The Host checked twice a second who has the keyboard, but only while a game was starting or running. At home, a window that took the keyboard kept it. If it was one nobody can see (minimized, off every screen, a few pixels small: Steam and other background programs have such windows, and the Host starts Steam quietly when a session begins), the UI was drawn and deaf, with nothing on screen to explain it. Worse, such a window was treated like a launcher: the controller became a mouse for it. In the simulator this is reproduced exactly: four of the five new tests fail on the code of 1.0.0.
  2. **Steam turns controller buttons into keys.** While Steam runs and a program that is no Steam game is in front, its desktop layout sends keys for controller buttons. The UI then got a button and a key for one press. Select arrived as Tab, which is the menu's key here: that is the "Select button menu", which this app does not have. Start arrives as Escape, which closes a menu the same press opened.
  3. **The menu's questions to Windows could hold up leaving.** The UI's requests were answered one after another. While a menu is open it asks every second and a half for volume, brightness, radios and power plan. Had one of those answers hung in Windows, "Exit to desktop" waited behind it without a word.
  4. **Leaving said nothing.** The Host first put the desktop back and only then told the UI. While that took time (starting Explorer can take long seconds), the screen looked as if the button had done nothing, and the Host's own ways out are switched off once leaving has begun.
  5. **A Windows key could get stuck.** The key block held back the release of a Windows key whose press it had not seen, for one that was down when the session began. Windows then believed the key stayed down, and Ctrl+Alt+Backspace is a hotkey that asks for exactly Ctrl and Alt.
- **Fix:** 1.0.1.
  1. The Host looks at the keyboard in every state of a session. At home and in the menu, a window that cannot be seen never keeps it: the UI takes it back, with growing pauses if the window insists. It is never hidden or closed. A window that can be seen is left alone, as before. While the keyboard is with a window nobody sees, or with nobody, the UI listens to the controller regardless and the controller is no mouse (D-079).
  2. A key that arrives together with a controller button is not counted (D-080).
  3. What the session needs (leaving, starting, the menu, the controller) is answered at once on a lane of its own; questions to Windows wait in another (D-081).
  4. "Leaving to the desktop" shows the moment it is asked, by button, key or controller hold. If the Host does not begin within 3 seconds, the screen names the two other ways out; if the desktop takes more than 12 seconds, it names Task Manager's.
  5. Such a release reaches Windows. The key block also listens for the exit shortcut itself now, beside the hotkey.
- **Tests added:** 5 for the keyboard at home, 1 for the lanes and the announcement (simulator); 8 for echoed keys and the key block (unit); the scripted controller run presses Select and Start together with Tab and Escape, and every scripted run fails if leaving was not announced. On the Windows runner: the real Host at the home screen with a real window beyond the screen that takes the keyboard four times, a minimized window, the exit shortcut with a Windows key held from before the session.
- **Why tests missed it:** every focus test had a game in it. The home screen was assumed to have the keyboard because it had been given it once. No test machine runs Steam, so no key ever came with a button. No test made Windows answer slowly.
- **Also learned:** holding Back and Start left a full session on that PC with that controller, from a home screen that took nothing else (WV-011, noted there). The full session began and ended correctly once (WV-001). Both stay `UNVERIFIED-LIVE` until their steps were gone through.
- **Still open:** which of the five it was. A diagnostics file from that PC would show it (`focus.take`, `input.started`, `ipc.request-slow` in the Host's log). Whether Ctrl+Alt+Backspace was tried and failed is not known.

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
