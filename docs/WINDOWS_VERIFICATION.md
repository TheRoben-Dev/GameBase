# Windows verification

What still needs a real Windows 11 PC. Ordered by risk: desktop recovery, then focus, then stores.

Labels: `VERIFIED-LOCAL` ran on macOS or Linux, `VERIFIED-CI` ran on a Windows CI runner, `UNVERIFIED-LIVE` is complete but needs a real PC, `VERIFIED-LIVE` was confirmed on one.

## 30-minute first test

Do these in order on a real Windows 11 PC and stop at the first step that fails. Each step names its entry below.
The list grows with each milestone; at this point there is no UI yet, so it covers the safety net and the checks that need no session.

1. **Know the way out.** Read [RECOVERY.md](RECOVERY.md). Try the manual way once: Ctrl+Shift+Esc, **Run new task**, `explorer.exe`. A second Explorer window opens. Close it.
2. **Restore command, with nothing to restore.** Run `GameMode.Host.exe --restore`. Expected: it reports `Desktop: ok` and nothing visible changes.
3. **Self-test without changes.** Run `GameMode.Host.exe --self-test`. Expected: no line says `fail`. `Focus helper (optional)` says `skipped` unless a signed release is installed. Keep the output.
4. **Explorer, guarded.** Open two folder windows. Run `GameMode.Host.exe --self-test --with-explorer`. Expected: the taskbar disappears and returns within about 10 seconds, and the last check passes (WV-001).
5. **Crash recovery.** Start a session, then end `GameMode.Host.exe` in Task Manager. Expected: the taskbar returns within about 5 seconds (WV-006). *Needs the UI from milestone 4 to start a session by hand.*
6. **The way out by keyboard and controller.** In a session, press Ctrl+Alt+Backspace. Enter again and hold Back+Start for 3 seconds. Expected: the desktop is back both times (WV-010, WV-011). *Needs the UI from milestone 4.*
7. **Send the diagnostics.** Run `GameMode.Host.exe --export-diagnostics`. It writes one zip file into `%LOCALAPPDATA%\GameMode\exports` and lists what is inside. Names and secrets are removed; look inside before sharing it (WV-018).

## Verified on Windows CI

These ran on GitHub's `windows-2025` runner (Windows Server 2025, build 26100) against the dummy apps in `tests/DummyApps`.
That is the same Windows generation as Windows 11 24H2, but it is not a gaming PC: no real GPU, no exclusive fullscreen,
no Steam, no real games and no controller. Keys are injected, not typed. Each item therefore still has a live entry below where a real PC could behave differently.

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
| The exit shortcut arrives through the hotkey, and through the keyboard hook when another program holds the hotkey | VERIFIED-CI | `InputGuardTests` (injected keys) |
| The Windows key alone becomes the menu signal and never opens Start; Win combinations and Alt+Tab are held back; other keys pass | VERIFIED-CI | `InputGuardTests` (injected keys) |
| Controller polling runs on a PC without controllers | VERIFIED-CI | `InputGuardTests.Controller_polling_survives_a_pc_without_controllers` |
| Windows refuses to start the unsigned focus helper, and the guard goes on with its other methods | VERIFIED-CI | `FocusHelperTests.The_unsigned_helper_never_counts_as_ready_and_the_guard_uses_its_other_methods` |
| A signed copy of the focus helper under Program Files gets uiAccess and sets the foreground window | VERIFIED-CI | `FocusHelperTests` (certificate made on the runner) |
| A launcher that waits for a click is brought forward by the real session engine, whether it took focus or opened without it; the click starts the game and the game ends up in front | VERIFIED-CI | `LauncherTests.A_session_brings_a_waiting_launcher_forward_and_the_click_leads_into_the_game` |
| The controller pointer's output moves the pointer by exact pixels, clicks a button and sends Enter | VERIFIED-CI | `LauncherTests` (no controller on the runner; the output path is driven directly) |
| The system summary names Windows build, processor, memory and graphics card | VERIFIED-CI | `ServiceTests.System_summary_describes_this_windows` |
| A diagnostics export holds no user name, PC name or stored secret, and includes a log that is still open | VERIFIED-CI | `ServiceTests`, `DiagnosticsTests` |

## Desktop recovery

### WV-001: Explorer closes and comes back
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 for both methods)
Risk:        High
Steps:       1. Open two folder windows. 2. Run `GameMode.Host.exe --self-test --with-explorer`.
Expected:    The taskbar disappears and returns within about 10 seconds; the folder windows reopen
Assumption:  Windows 11 Home and Pro treat Explorer like Server 2025 does: no automatic restart after a Restart Manager shutdown
If it fails: Try flag `explorer.closeMethod=taskkill`, then `hide`, then export diagnostics
Code:        src/Platform.Windows/ShellController.cs

### WV-006: The Watchdog restores the desktop when the Host dies
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025)
Risk:        High
Steps:       1. Enter a session. 2. End `GameMode.Host.exe` in Task Manager (Ctrl+Shift+Esc).
Expected:    The taskbar returns within about 5 seconds. A running game keeps running
Assumption:  None beyond WV-001
If it fails: Run `GameMode.Watchdog.exe --restore`, then send the `logs` folder
Code:        src/Core/Safety/WatchdogRunner.cs, src/Watchdog/Program.cs

### WV-010: The keyboard shortcut exits to the desktop from anywhere
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 with injected keys, hotkey and hook path)
Risk:        High
Steps:       1. Enter a session and start a game in fullscreen. 2. Press Ctrl+Alt+Backspace. 3. Repeat with a game that runs as administrator.
Expected:    The taskbar is back within about 5 seconds each time. The game keeps running on the desktop
Assumption:  A registered hotkey fires whatever window has focus, including exclusive fullscreen and windows with higher rights
If it fails: Use the controller combination or Ctrl+Shift+Esc (RECOVERY.md). Try another `input.exitShortcut`, then export diagnostics
Code:        src/Platform.Windows/InputGuard.cs, src/Core/Session/SessionEngine.cs (OnSignal)

### WV-011: Holding the controller combination exits to the desktop
Status:      UNVERIFIED-LIVE (the timing logic is VERIFIED-LOCAL; CI has no controller, XInput itself answered there)
Risk:        High
Steps:       1. Enter a session and start a game. 2. Hold Back+Start (View+Menu) for 3 seconds. 3. Repeat with a second controller, and with a Bluetooth controller.
Expected:    After about 0.6 seconds the quick menu opens, after 3 seconds the taskbar is back
Assumption:  XInput reports buttons to a background process while a game has focus, for every controller slot
If it fails: Use Ctrl+Alt+Backspace. Try another `input.combo`, then export diagnostics. Controllers that are not XInput devices are a known limit
Code:        src/Platform.Windows/InputGuard.cs (Poll), src/Core/Input/Input.cs (HoldDetector)

### WV-002: Display mode and HDR are restored
Status:      UNVERIFIED-LIVE
Risk:        High
Steps:       1. Note resolution, refresh rate and HDR. 2. Run a game that changes them. 3. Exit the session.
Expected:    All three are back to what they were
Assumption:  The advanced color API used here still toggles HDR on current Windows 11 builds
If it fails: Export diagnostics and note the Windows build
Code:        src/Platform.Windows/DisplayController.cs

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

## Focus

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

### WV-012: The Windows key and Alt+Tab are held back in a real game
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 with injected keys and no game)
Risk:        High
Steps:       1. In a fullscreen game, press the Windows key, Alt+Tab, Alt+Esc, Ctrl+Esc and Win+D. 2. Hold W to walk, tap the Windows key, release W. 3. Play for 10 minutes, then press the Windows key again. 4. Press Ctrl+Shift+Esc.
Expected:    1. The game never loses the screen; the Windows key alone opens the quick menu. 2. The character stops when W is released. 3. Still blocked. 4. Task Manager opens
Assumption:  The low-level hook stays installed under load (it is renewed every 30 seconds), and typed keys behave like the injected ones on CI
If it fails: Set `input.blockKeys=off` to rule the hook out, then export diagnostics
Code:        src/Platform.Windows/InputGuard.cs (OnKey)

### WV-013: The UI is in front the moment a game closes, with no desktop flash
Status:      UNVERIFIED-LIVE
Risk:        High
Steps:       1. Start a game. 2. Quit it from its own menu. 3. Start it again and end it in Task Manager. 4. Repeat with a game in exclusive fullscreen.
Expected:    The UI fills the screen at once every time. No other window and no empty desktop shows in between
Assumption:  With the UI window directly behind the game's window, Windows activates the UI when the game's window goes away
If it fails: Export diagnostics. The timeline shows what came to the front instead
Code:        src/Core/Session/SessionEngine.cs (HandleForeground, UpdateLaunch), src/Platform.Windows/ForegroundGuard.cs (PlaceBehind)

### WV-014: A game that lives in another launcher's folder is recognized
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator, scenario `detached`)
Risk:        Medium
Steps:       1. Launch a Steam game that starts through a second launcher (for example an EA or Ubisoft title bought on Steam). 2. Wait for the game's fullscreen window. 3. Quit the game.
Expected:    The splash holds until the game shows, the game has focus, and the session returns to Home after the game ends. The timeline shows rule `adopted-fullscreen`
Assumption:  The game's window covers the whole monitor when it first comes to the front, and its process started after the launch
If it fails: Add a per-game rule with class `Game` to `window-rules.json` (FOCUS.md), then export diagnostics
Code:        src/Core/Session/SessionEngine.cs (TryAdopt)

### WV-015: The signed focus helper takes focus when the Host may not
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025: a copy signed with a throwaway certificate under Program Files got uiAccess and set the foreground window; the unsigned copy was refused with error 8235)
Risk:        Medium
Steps:       1. Install a signed release under Program Files. 2. Run `GameMode.Host.exe --self-test`. 3. Play a session and export diagnostics.
Expected:    The self-test says `Focus helper (optional): ready`. In the focus timeline some entries show method `uiaccess`
Assumption:  Windows 11 Home and Pro accept the release's certificate for uiAccess the way Server 2025 accepted a locally trusted one. One report says 24H2 refuses self-issued certificates that 23H2 accepted
If it fails: Nothing to do: the other focus methods are used. Remove `uiaccess` from `focus.takeMethods` to skip the start attempt
Code:        src/Platform.Windows/FocusHelper.cs, src/Helper

### WV-016: A game that runs as administrator is followed, with a notice
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator)
Risk:        Medium
Steps:       1. Launch a game that asks for administrator rights. 2. Confirm the UAC prompt. 3. Let another app open a window over the game. 4. Quit the game.
Expected:    The game gets focus and the UI shows the administrator notice. Step 3 may leave the other window in front (known limit). After step 4 the UI is in front
Assumption:  Windows reports such a process without path and start time to a normal process, which is how the Host recognizes it
If it fails: Export diagnostics
Code:        src/Core/Session/SessionEngine.cs (RefreshGame), src/Platform.Windows/ProcessTracker.cs

### WV-017: The quick menu opens over a game and gives focus back
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator)
Risk:        Medium
Steps:       1. In a borderless game, tap the Windows key, then tap it again. 2. Repeat in an exclusive fullscreen game.
Expected:    Borderless: the UI appears over the game and the game continues after the second tap. Exclusive fullscreen: the same, but the screen may go black for a moment each way (known limit)
Assumption:  The Host may take focus right after a key that it handled itself
If it fails: Reorder `focus.takeMethods`, then export diagnostics
Code:        src/Core/Session/SessionEngine.cs (OnSignal, OpenUi, ReturnToGame)

### WV-019: A launcher that waits for a click comes to the front by itself
Status:      UNVERIFIED-LIVE
Risk:        High
Steps:       1. Start a game that opens its own launcher first (for example one with a Play button or an update notice). 2. Touch nothing for 5 seconds.
Expected:    The launcher is in front after about 3 seconds and stays there. A launcher that only flashes a status window is never seen. After Play, the game comes up and the launcher no longer interrupts
Assumption:  The launcher's window is a normal visible window of a known launcher or of a program no rule knows, and one of the focus methods may bring it forward
If it fails: Set `launch.surfaceAfterMs` to 0. If the window still stays behind, export diagnostics; the timeline names its program for a `"launcher": true` rule. The 45-second choice **Show windows** remains
Code:        src/Core/Session/SessionEngine.cs (CheckWaiting, HandleShown)

### WV-020: The controller works as a mouse on a launcher
Status:      UNVERIFIED-LIVE
Risk:        Medium
Steps:       1. With a launcher in front as in WV-019, move the left stick and press A on its Play button. 2. In a running game, press Back + right stick click, move the stick, press the combination again.
Expected:    1. The pointer moves smoothly and the button reacts. 2. The pointer appears and moves, then the controller is the game's again
Assumption:  The controller is an XInput device, and the launcher runs with normal rights
If it fails: Set `input.pointerMove` to `relative`. An elevated launcher can't be reached at all (see Known limits in FOCUS.md)
Code:        src/Core/Input/PadPointer.cs, src/Platform.Windows/InputGuard.cs

## Stores

No entries yet. Steam follows in milestone 5.

## Everything else

### WV-005: Sleep, restart and shut down
Status:      UNVERIFIED-LIVE
Risk:        Low
Steps:       1. Use each power action.
Expected:    The PC sleeps, restarts and shuts down
Assumption:  A normal user may do all three
If it fails: Export diagnostics
Code:        src/Platform.Windows/SmallServices.cs

### WV-018: A diagnostics export from a real PC holds no names and no secrets
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 with a made-up log)
Risk:        Low
Steps:       1. After a few sessions, run `GameMode.Host.exe --export-diagnostics`. 2. Open the zip file and search it for your user name, your PC's name and your Steam key.
Expected:    None of the three is found. `README.txt` lists every file. `system.json` names the right Windows build, processor and graphics card
Assumption:  Names only appear in the forms the scrubber knows: as whole words, and as the user part of profile paths
If it fails: Don't share the file. Report which text slipped through and where
Code:        src/Core/Diagnostics/Scrubber.cs, src/Core/Diagnostics/DiagnosticsExport.cs
