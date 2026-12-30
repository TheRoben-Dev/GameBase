# Windows verification

What still needs a real Windows 11 PC. Ordered by risk: desktop recovery, then focus, then stores.

Labels: `VERIFIED-LOCAL` ran on macOS or Linux, `VERIFIED-CI` ran on a Windows CI runner, `UNVERIFIED-LIVE` is complete but needs a real PC, `VERIFIED-LIVE` was confirmed on one.

## 30-minute first test

Do these in order on a real Windows 11 PC and stop at the first step that fails. Each step names its entry below.
The list grows with each milestone; at this point there is no UI yet, so it covers the safety net only.

1. **Know the way out.** Read [RECOVERY.md](RECOVERY.md). Try the manual way once: Ctrl+Shift+Esc, **Run new task**, `explorer.exe`. A second Explorer window opens. Close it.
2. **Restore command, with nothing to restore.** Run `GameMode.Host.exe --restore`. Expected: it reports `Desktop: ok` and nothing visible changes.
3. **Self-test without changes.** Run `GameMode.Host.exe --self-test`. Expected: no line says `fail`. Keep the output.
4. **Explorer, guarded.** Open two folder windows. Run `GameMode.Host.exe --self-test --with-explorer`. Expected: the taskbar disappears and returns within about 10 seconds, and the last check passes (WV-001).
5. **Crash recovery.** Start a session, then end `GameMode.Host.exe` in Task Manager. Expected: the taskbar returns within about 5 seconds (WV-006). *Needs the UI from milestone 4 to start a session by hand.*
6. **Send the logs.** Zip the `logs` folder from `%LOCALAPPDATA%\GameMode` if anything failed. *An export command follows in milestone 3.*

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
| Explorer closes with Restart Manager and with taskkill, stays closed, and comes back | VERIFIED-CI | `SafetyProcessTests.A_clean_session_closes_explorer_and_brings_it_back` |
| A killed Host, a closed pipe and a frozen Host each get the desktop back through the Watchdog | VERIFIED-CI | `SafetyProcessTests` |
| The real Host with the real Watchdog: enter closes Explorer, exit and a kill restore it | VERIFIED-CI | `SafetyProcessTests.Killing_the_host_in_a_session_restores_the_desktop` and the next one |
| Safe mode leaves Explorer alone | VERIFIED-CI | `SafetyProcessTests.Safe_mode_never_touches_explorer` |
| A leftover snapshot is restored at the next start and by both restore commands | VERIFIED-CI | `SafetyProcessTests` |
| The taskbar can be hidden and shown | VERIFIED-CI | `SafetyProcessTests.The_taskbar_can_be_hidden_and_shown` |
| A second Host refuses to start | VERIFIED-CI | `SafetyProcessTests.A_second_host_refuses_to_start` |

## Entries

### WV-001: Explorer closes and comes back
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 for both methods)
Risk:        High
Steps:       1. Open two folder windows. 2. Run `GameMode.Host.exe --self-test --with-explorer`.
Expected:    The taskbar disappears and returns within about 10 seconds; the folder windows reopen
Assumption:  Windows 11 Home and Pro treat Explorer like Server 2025 does: no automatic restart after a Restart Manager shutdown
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

### WV-006: The Watchdog restores the desktop when the Host dies
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025)
Risk:        High
Steps:       1. Enter a session. 2. End `GameMode.Host.exe` in Task Manager (Ctrl+Shift+Esc).
Expected:    The taskbar returns within about 5 seconds. A running game keeps running
Assumption:  None beyond WV-001
If it fails: Run `GameMode.Watchdog.exe --restore`, then send the `logs` folder
Code:        src/Core/Safety/WatchdogRunner.cs, src/Watchdog/Program.cs

### WV-007: Restore from an administrator prompt starts a normal desktop
Status:      UNVERIFIED-LIVE
Risk:        Medium
Steps:       1. End Explorer in Task Manager. 2. Open an administrator terminal from Task Manager. 3. Run `GameMode.Watchdog.exe --restore`. 4. Open Task Manager's Details tab and show the "Elevated" column.
Expected:    Explorer is running and its "Elevated" column says No
Assumption:  A scheduled task with run level "limited" starts with the user's normal rights. CI can't test this, because its account has no split token
If it fails: Sign out and in again to get a normal desktop. Use the manual way from RECOVERY.md instead of the command
Code:        src/Platform.Windows/ShellController.cs (StartUnelevated)

### WV-008: Explorer returning in a session is closed again
Status:      UNVERIFIED-LIVE
Risk:        Medium
Steps:       1. In a session, make an app open a folder (for example "Show in folder" in a launcher).
Expected:    The folder window does not take over the screen, and the taskbar is gone again within a few seconds
Assumption:  An Explorer started for a folder window becomes the shell again and shows a taskbar
If it fails: Try flag `explorer.closeMethod=hide`, then export diagnostics
Code:        src/Core/Session/SessionEngine.cs (CheckSafety)

### WV-009: A game that needs Explorer gets it, with the taskbar hidden
Status:      UNVERIFIED-LIVE
Risk:        Medium
Steps:       1. Launch a game with **Keep Explorer running** on, for example a Game Pass game. 2. Quit it.
Expected:    No taskbar is visible before, during or after the game
Assumption:  Explorer does not show the taskbar again by itself after it was hidden. The Host re-hides it every 2 seconds in case it does
If it fails: Export diagnostics
Code:        src/Core/Session/SessionEngine.cs, src/Platform.Windows/ShellController.cs
