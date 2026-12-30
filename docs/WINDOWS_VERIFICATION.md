# Windows verification

What still needs a real Windows 11 PC. Ordered by risk: desktop recovery, then focus, then stores.

Labels: `VERIFIED-LOCAL` ran on macOS or Linux, `VERIFIED-CI` ran on a Windows CI runner, `UNVERIFIED-LIVE` is complete but needs a real PC, `VERIFIED-LIVE` was confirmed on one.

## 30-minute first test

Written with milestone 2, when real sessions, safe mode and the restore command exist.

## Verified on Windows CI

These ran on GitHub's `windows-2025` runner (Windows Server 2025, build 26100) against the dummy apps in `tests/DummyApps`.
That is the same Windows generation as Windows 11 24H2, but it is not a gaming PC: no real GPU, no exclusive fullscreen,
no Steam and no real games. Each item therefore still has a live entry below where a real PC could behave differently.

| Behavior | Status | Test |
|---|---|---|
| A job object follows the game after its launcher exits | VERIFIED-CI | `ProcessTrackerTests.Job_follows_the_game_after_its_launcher_exits` |
| A game that restarts itself is not declared closed | VERIFIED-CI | `ProcessTrackerTests.A_self_restarting_game_is_not_declared_closed` |
| A close request ends a game; a forced close never hits a reused PID | VERIFIED-CI | `ProcessTrackerTests` |
| Window events (shown, foreground, destroyed) arrive from outside the process | VERIFIED-CI | `ForegroundTests.Reports_shown_foreground_and_destroyed` |
| Focus is taken back from a popup, and the popup stays alive and visible | VERIFIED-CI | `ForegroundTests.Focus_returns_to_the_game_after_a_popup` |
| Secrets are DPAPI-encrypted on disk | VERIFIED-CI | `ServiceTests.Secrets_are_encrypted_on_disk` |
| Display mode and power plan can be read and re-applied unchanged | VERIFIED-CI | `ServiceTests` |
| Named-pipe protocol between UI and Host, limited to the current user | VERIFIED-CI | `IpcTests` |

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
