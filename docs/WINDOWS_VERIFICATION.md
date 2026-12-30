# Windows verification

What still needs a real Windows 11 PC. Ordered by risk: desktop recovery, then focus, then stores.

Labels: `VERIFIED-LOCAL` ran on macOS or Linux, `VERIFIED-CI` ran on a Windows CI runner, `UNVERIFIED-LIVE` is complete but needs a real PC, `VERIFIED-LIVE` was confirmed on one.

## 30-minute first test

Written with milestone 2, when real sessions, safe mode and the restore command exist.

## Entries

### WV-001: Explorer closes and comes back
Status:      UNVERIFIED-LIVE
Risk:        High
Steps:       1. Open two folder windows. 2. Enter a session. 3. Exit it.
Expected:    The taskbar disappears and returns within a few seconds; folder windows may reopen
Assumption:  Restart Manager may shut down Explorer without elevation
If it fails: Try flag `explorer.closeMethod=taskkill`, then `hide`, then export diagnostics
Code:        src/Platform.Windows/ShellController.cs

### WV-002: Display mode and HDR are restored
Status:      UNVERIFIED-LIVE
Risk:        High
Steps:       1. Note resolution, refresh rate and HDR. 2. Run a game that changes them. 3. Exit the session.
Expected:    All three are back to what they were
Assumption:  The advanced color API used here still toggles HDR on current Windows 11 builds
If it fails: Export diagnostics and note the Windows build
Code:        src/Platform.Windows/DisplayController.cs

### WV-003: Focus returns to a fullscreen game after a popup
Status:      UNVERIFIED-LIVE
Risk:        High
Steps:       1. Start a game in exclusive fullscreen. 2. Let another app open a window over it.
Expected:    The game is focused again within a few frames and does not minimize
Assumption:  One of the `direct`, `input` or `attach` methods is permitted at that moment
If it fails: Reorder `focus.takeMethods`, then export diagnostics
Code:        src/Platform.Windows/ForegroundGuard.cs

### WV-004: A Steam game's end is noticed
Status:      UNVERIFIED-LIVE
Risk:        High
Steps:       1. Launch a Steam game. 2. Quit it from its own menu.
Expected:    The UI is in front at once, and the session is back on Home after about 2 seconds
Assumption:  `RunningAppID` resets when the game closes
If it fails: Try flag `focus.exitDetection=process`, then export diagnostics
Code:        src/Core/Games/GameLifetime.cs, src/Platform.Windows/SmallServices.cs

### WV-005: Sleep, restart and shut down
Status:      UNVERIFIED-LIVE
Risk:        Low
Steps:       1. Use each power action.
Expected:    The PC sleeps, restarts and shuts down
Assumption:  A normal user may do all three
If it fails: Export diagnostics
Code:        src/Platform.Windows/SmallServices.cs
