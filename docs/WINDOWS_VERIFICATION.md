# Windows verification

What still needs a real Windows 11 PC. Ordered by risk: desktop recovery, then focus, then the stores, then everything else. Within a section the entries with the higher risk come first.

Labels: `VERIFIED-LOCAL` ran on macOS or Linux, `VERIFIED-CI` ran on a Windows CI runner, `UNVERIFIED-LIVE` is complete but needs a real PC, `VERIFIED-LIVE` was confirmed on one.

## 30-minute first test

Do these in order on a real Windows 11 PC and stop at the first step that fails. Each step names its entry below.
`GameBase.Host.exe` is in `%LOCALAPPDATA%\GameBase.App\current` after installing; open a terminal there for the commands.

1. **Know the way out.** Read [RECOVERY.md](RECOVERY.md). Try the manual way once: Ctrl+Shift+Esc, **Run new task**, `explorer.exe`. A second Explorer window opens. Close it.
2. **Install.** Run the installer from the releases page ([TRY-IT.md](TRY-IT.md) has the steps). Expected: after the SmartScreen warning it installs without an administrator prompt and the UI opens, with "safe mode" next to the name (WV-026). The setup asks how a session should run. Choose **Safe mode** for now (WV-094).
3. **Safe mode session.** Move around, answer the update question either way, open the demo and start a few of its games. Leave with Esc, Enter. Expected: your desktop was never changed, and the taskbar is where it was (WV-021, WV-023).
4. **The way out by keyboard and controller.** Start GameBase again and press Ctrl+Alt+Backspace. Start it again and hold Back+Start for 3 seconds. Expected: the desktop is back both times (WV-010, WV-011).
5. **Restore command, with nothing to restore.** Run `GameBase.Host.exe --restore`. Expected: it reports `Desktop: ok` and nothing visible changes. If nothing is printed at all, see WV-029 and go on.
6. **Self-test without changes.** Run `GameBase.Host.exe --self-test`. Expected: no line says `fail`. `Focus helper (optional)` says `skipped`. Keep the output.
7. **Explorer, guarded.** Open two folder windows. Run `GameBase.Host.exe --self-test --with-explorer`. Expected: the taskbar disappears and returns within about 10 seconds, and the last check passes (WV-001).
8. **The full session, once.** Run `GameBase.Host.exe --full`. Expected: the taskbar is gone behind the UI and nothing of the desktop shows, and the arrow keys and the controller move along the row at once (WV-095, WV-096). Leave with "Exit to desktop" from the menu. Expected: "Leaving to the desktop" shows at once and the desktop is back as it was (WV-001, WV-002, WV-097).
9. **Crash recovery.** Run `GameBase.Host.exe --full` again, then end `GameBase.Host.exe` in Task Manager (Ctrl+Shift+Esc still works). Expected: the taskbar returns within about 5 seconds (WV-006).
10. **Make it the rule.** If steps 7 to 9 went well: Settings, Safety and recovery, switch **Safe mode** off. From the next start every session is a full one (WV-094).
11. **Send the diagnostics.** Run `GameBase.Host.exe --export-diagnostics`. It writes one zip file into `%LOCALAPPDATA%\GameBase\exports` and lists what is inside. Names and secrets are removed; look inside before sharing it (WV-018). The file also holds the UI's frame numbers from your PC (WV-021).

## Verified on Windows CI

These ran on GitHub's `windows-2025` runner (Windows Server 2025, build 26100) against the dummy apps in `tests/DummyApps`.
That is the same Windows generation as Windows 11 24H2, but it is not a gaming PC: no real GPU, no exclusive fullscreen,
no Steam, no real games and no controller. Keys are injected, not typed. Each item therefore still has a live entry below where a real PC could behave differently.

| Behavior | Status | Test |
|---|---|---|
| The installer installs silently for the current user: program, Watchdog, UI, Start menu entry, uninstall entry, no administrator prompt | VERIFIED-CI | `tools/test-installed.ps1` |
| The installed copy passes `--self-test --with-explorer`: Explorer closed and restored by the installed Watchdog | VERIFIED-CI | `tools/test-installed.ps1` |
| The installed Host starts the installed UI, which draws (without a graphics card) and saves screenshots; a copy whose user has not chosen the full session starts in safe mode | VERIFIED-CI | `tools/test-installed.ps1` |
| The answer "no" to the update question is saved and nothing is looked up | VERIFIED-CI | `tools/test-installed.ps1` |
| The demo opens from the installed copy and runs the whole scripted tour, launch transition and quick menu included | VERIFIED-CI | `tools/test-installed.ps1` |
| An update whose content does not match its checksum is refused and the installed version stays | VERIFIED-CI | `tools/test-installed.ps1` |
| A good update is found, downloaded, checked, installed only after the Host ended, keeps the settings and does not start the program | VERIFIED-CI | `tools/test-installed.ps1` |
| Uninstalling removes the program, its settings and logs, the UI's folder, the Start menu entry and the uninstall entry; a tool still running out of the data folder is ended, and a leftover copy of a power plan from the processor limit is removed from Windows' list | VERIFIED-CI | `tools/test-installed.ps1` |
| The portable package is unpacked, runs the demo with its UI, keeps settings and logs in the `data` folder beside it, adds nothing to Windows' list of apps or the Start menu, and is deleted as a whole. The UI engine's own folder with compiled shaders in the roaming application data is the one thing it leaves | VERIFIED-CI | `tools/test-installed.ps1` |
| The real Host with nothing chosen runs its session in safe mode: Explorer stays, no snapshot is written | VERIFIED-CI | `SafetyProcessTests.A_copy_whose_user_has_not_chosen_starts_in_safe_mode` |
| What the Host costs while a game runs (focus poll, process tracking, controller polling) is measured in every run and reported; the test fails above a quarter of one core | VERIFIED-CI | `HostSessionTests.A_session_goes_on_while_a_game_starts_runs_and_ends` |
| The packaged Linux build's scripted performance run stays within its limits: the UI's own work per frame while scrolling with a cold picture cache, moving through sections and launching ([PERFORMANCE.md](PERFORMANCE.md)). This is the UI's code, not a frame rate on a graphics card | VERIFIED-CI (Linux runner) | CI job `package` (script `perf`) |
| The Host restarts a UI that ends early and gives up after five starts in a minute | VERIFIED-CI | `UiSupervisorTests` |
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
| Installing over the first preview under its former name (GameMode 0.1.0, the real installer): its settings are taken over and the former program is removed | VERIFIED-CI | `tools/test-installed.ps1` |
| Controller buttons sent through the engine's input path do their jobs in the installed UI: D-pad, A, B, Start (no controller on the runner; a real one is WV-031) | VERIFIED-CI | `tools/test-installed.ps1` (script `pad`) |
| The installed UI walks through every screen against the simulator's store: library with filters, sorting and search, a game's page, collections, friends, downloads, settings, button capture, the menu from home | VERIFIED-CI | `tools/test-installed.ps1` (script `screens`, 24 screenshots) |
| A first start of the installed demo shows the setup, takes the answers on the full session, on updates and the Steam key, and does not show it again | VERIFIED-CI | `tools/test-installed.ps1` (script `setup`) |
| On a PC without a sound device the volume answers "none" and refuses to be set, without an error (the runner has no device; with one it is WV-054) | VERIFIED-CI | `ServiceTests.The_volume_is_read_and_setting_it_to_itself_changes_nothing` |
| Windows' list of installed programs is read from all three places (this user, and both views of the whole PC), which is where the stores' games are found | VERIFIED-CI | `StoreTests.The_registry_is_read_in_both_views_and_what_is_missing_is_simply_not_there` |
| Start menu shortcuts read from their files by this program's own reader name the same program and arguments as the shell's own reader (53 of 53 on the runner) | VERIFIED-CI | `StoreTests.Start_menu_shortcuts_are_read_like_the_shell_reads_them` |
| The family name of a packaged app, worked out from its name and publisher, equals the one Windows reports (all 48 packages on the runner) | VERIFIED-CI | `StoreTests.A_packages_family_name_is_worked_out_the_way_Windows_does` |
| A packaged app (the Settings app) is started by its id and Windows answers with its process; an id nobody has is a plain no | VERIFIED-CI | `StoreTests.A_packaged_app_is_started_by_its_id_and_an_unknown_id_is_only_a_no` |
| A program from the user's own list starts as a job with its arguments, and one started through the shell (the way for programs that ask for administrator rights) is found by its folder | VERIFIED-CI | `StoreTests.A_program_the_user_added_is_started_as_a_job_with_its_arguments`, `StoreTests.A_program_can_be_started_through_the_shell_when_it_cannot_be_started_directly` |
| Every store reads a PC that has none of its programs without an error and reports that its program is missing (the runner has no store client and no game; with them it is WV-060 to WV-067) | VERIFIED-CI | `StoreTests.Every_store_looks_at_this_real_pc_without_an_error` |
| The installed UI shows a game that several stores have as one entry, lets the copy be chosen, takes a wrong match apart and joins two entries by hand, lists the stores in the settings, and adds and removes a program (against the simulator's made-up stores) | VERIFIED-CI | `tools/test-installed.ps1` (script `stores`) |
| The real Host, run as a program in safe mode, starts a program from the user's own list as a game, stays in the session while it runs and after it ends, and ends only when the session is left | VERIFIED-CI | `HostSessionTests.A_session_goes_on_while_a_game_starts_runs_and_ends` |
| Strict mode: Windows makes a second desktop, shows it, and shows the user's again; a program started on it has its window there and none on the user's desktop, and closes when its window is asked to | VERIFIED-CI | `SafetyProcessTests.A_program_started_on_a_session_desktop_has_its_windows_there_and_nowhere_else` |
| Strict mode: the real Host, with the flag on, runs its session on a desktop of its own with Explorer untouched, a dummy game runs there, and leaving shows the user's desktop again | VERIFIED-CI | `SafetyProcessTests.A_strict_session_is_shown_on_a_desktop_of_its_own_and_leaving_it_shows_the_users_again` |
| Strict mode: with the Host of the session killed during a game, the Watchdog shows the user's desktop again and the copy at the door closes the game that was left on the session desktop | VERIFIED-CI | `SafetyProcessTests.Killing_the_host_of_a_strict_session_shows_the_users_desktop_again_and_closes_what_was_left_there` |
| The self-test makes a second desktop, shows it and comes back (`--self-test --with-explorer`) | VERIFIED-CI | `SelfTest` ("Strict mode's own desktop") |
| The main display is found, lists its modes (13 on the runner) and the one that is set is among them | VERIFIED-CI | `ServiceTests.The_main_display_lists_its_modes_and_the_one_that_is_set_is_among_them` |
| The PC's power plans are listed by name, the active one among them (3 on the runner: Balanced, High performance, Power saver) | VERIFIED-CI | `ServiceTests.The_power_plans_of_this_pc_are_listed_by_name_and_the_active_one_is_among_them` |
| Asking for brightness, Wi-Fi and Bluetooth does no harm on a PC that has none of them, and none is offered (the runner has no panel, no monitor that answers and no radio; with them it is WV-086 and WV-087) | VERIFIED-CI | `ServiceTests.Brightness_and_radios_are_asked_without_harm_and_only_what_is_there_is_offered` |
| PresentMon 2.6.1 (fetched from its releases, Intel's signature valid) is started for a process and ended again when the meter lets go, read from its output and from its file, with no access problem on the runner's administrator account and nothing left on disk | VERIFIED-CI | `FrameMeterTests.The_real_PresentMon_is_started_read_and_ended_again` |
| A meter that lets go and leaves at once leaves nothing behind: no PresentMon running and its trace session gone from Windows' own list (`logman query -ets`) | VERIFIED-CI | `FrameMeterTests.Leaving_right_after_letting_go_leaves_no_trace_session_behind` |
| What PresentMon sees on the runner at all: listening to the whole machine for six seconds it said "Started recording", ended with code 0 and wrote no line for any program, Windows' own compositor included. The runner's virtual display gives it nothing to count, so **no frame rate reading was ever obtained on a test machine**, for the plain test window or for the installed UI (WV-089) | VERIFIED-CI (as a finding, not as a feature) | `FrameMeterTests.What_PresentMon_sees_on_this_machine_is_written_down`, `tools/test-installed.ps1` |
| A copy of the power plan in use is made under our own id, limited to 70 % "maximum processor state", made active and listed as "GameBase: processor limited to 70 %"; afterwards the plan from before is active, unchanged at 100 %, and the copy is gone | VERIFIED-CI | `ServiceTests.A_limited_copy_of_the_plan_in_use_is_made_used_and_removed_again` |
| Text typed with `SendInput` arrives in another program's text box exactly as written: 46 characters with capitals, digits, signs and letters outside ASCII, into a dummy launcher's Win32 edit box | VERIFIED-CI | `LauncherTests.Typed_text_arrives_in_a_launchers_text_box_as_it_was_written` |
| The installed app's scripted run of writing for a simulated launcher: keyboard asked for with the right stick, text handed over, keyboard closed | VERIFIED-CI | `tools/test-installed.ps1` (UI script `typing`) |
| Another listed mode is set temporarily and the one from before comes back (1024x768 to 1152x864 and back on the runner's virtual display) | VERIFIED-CI | `ServiceTests.Another_listed_mode_can_be_set_and_the_one_before_comes_back` |
| The real Host at the home screen, with a window beyond every screen that takes the keyboard four times: the UI's window has the keyboard back or was told to listen regardless, the controller is no mouse for it, the window is still there, and leaving is announced before the desktop is back | VERIFIED-CI | `HostSessionTests` |
| A minimized window and a window beyond every screen are described as out of sight | VERIFIED-CI | `ForegroundTests` |
| The exit shortcut asked through hotkey and key block together leaves; a Windows key held since before the session is released to Windows and the shortcut still works | VERIFIED-CI | `InputGuardTests` |
| A Steam key is kept encrypted under the names the app really uses, found again by a new start, and removed | VERIFIED-CI | `ServiceTests` |
| The installed copy says that no Steam key is kept, asks Steam's real service about a made-up key, is refused in words, and keeps nothing | VERIFIED-CI | `tools/test-installed.ps1` |

## Desktop recovery

### WV-001: Explorer closes and comes back
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 for both methods)
Risk:        High
Steps:       1. Open two folder windows. 2. Run `GameBase.Host.exe --self-test --with-explorer`.
Expected:    The taskbar disappears and returns within about 10 seconds; the folder windows reopen
Assumption:  Windows 11 Home and Pro treat Explorer like Server 2025 does: no automatic restart after a Restart Manager shutdown. Seen once on the runner (2026-12-31): Explorer was running again four seconds after a Restart Manager close that came less than a second after another restart of it. The session closes a returned Explorer again (`CloseShell("returned")`), and the test now does the same and writes down whether it came back; in the run after that it stayed closed for both methods
If it fails: Try flag `explorer.closeMethod=taskkill`, then `hide`, then export diagnostics
Code:        src/Platform.Windows/ShellController.cs

### WV-006: The Watchdog restores the desktop when the Host dies
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025)
Risk:        High
Steps:       1. Enter a session. 2. End `GameBase.Host.exe` in Task Manager (Ctrl+Shift+Esc).
Expected:    The taskbar returns within about 5 seconds. A running game keeps running
Assumption:  None beyond WV-001
If it fails: Run `GameBase.Watchdog.exe --restore`, then send the `logs` folder
Code:        src/Core/Safety/WatchdogRunner.cs, src/Watchdog/Program.cs

### WV-010: The keyboard shortcut exits to the desktop from anywhere
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 with injected keys, hotkey and hook path)
Risk:        High
Steps:       1. Enter a session and start a game in fullscreen. 2. Press Ctrl+Alt+Backspace. 3. Repeat with a game that runs as administrator.
Expected:    The taskbar is back within about 5 seconds each time. The game keeps running on the desktop
Assumption:  A registered hotkey fires whatever window has focus, including exclusive fullscreen and windows with higher rights
If it fails: Use the controller combination or Ctrl+Shift+Esc (RECOVERY.md). Try another `input.exitShortcut`, then export diagnostics
Note:        On the owner's PC the keyboard "did not work" at a home screen of 1.0.0 that took no input; whether this shortcut was pressed is not known. Since 1.0.1 the key block listens for the shortcut beside the hotkey, and a Windows key held when the session begins no longer stays down (VERIFIED-CI)
Code:        src/Platform.Windows/InputGuard.cs, src/Core/Input/Input.cs (SystemKeyFilter), src/Core/Session/SessionEngine.cs (OnSignal)

### WV-011: Holding the controller combination exits to the desktop
Status:      UNVERIFIED-LIVE (the timing logic is VERIFIED-LOCAL; CI has no controller, XInput itself answered there)
Risk:        High
Steps:       1. Enter a session and start a game. 2. Hold Back+Start (View+Menu) for 3 seconds. 3. Repeat with a second controller, and with a Bluetooth controller.
Expected:    After about 0.6 seconds the quick menu opens, after 3 seconds the taskbar is back
Assumption:  XInput reports buttons to a background process while a game has focus, for every controller slot
If it fails: Use Ctrl+Alt+Backspace. Try another `input.combo`, then export diagnostics. Controllers that are not XInput devices take another path (WV-031)
Note:        Seen once on the owner's PC (2026-12-31, 1.0.0, Windows 11, 8BitDo Ultimate on its 2.4 GHz stick): from the home screen of a full session it brought the desktop back. Not yet tried with a game running or with a second controller, so the status stays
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
Steps:       1. End Explorer in Task Manager. 2. Open an administrator terminal from Task Manager. 3. Run `GameBase.Watchdog.exe --restore`. 4. Open Task Manager's Details tab and show the "Elevated" column.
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

### WV-095: The home screen always answers, whatever takes the keyboard
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator; VERIFIED-CI on Windows Server 2025 with the real Host, in safe mode, and a dummy window beyond the screen). Reported failing on 1.0.0 on the owner's PC; fixed in 1.0.1, not yet tried there
Risk:        High
Steps:       1. With Steam installed and not running, start the full session ten times in a row and leave each time. 2. Each time, move along the row with the keyboard's arrow keys and with the controller as soon as the home screen shows. 3. Once at home, start a program from another window that minimizes itself, or let Steam finish starting in the background. 4. Open Steam's downloads from the app, so that a window you can see is in front.
Expected:    1 to 3. Keys and controller work every time, within a second of the home screen showing; the controller never moves a mouse pointer over our own screen. 4. Steam's window keeps the keyboard and the controller is its mouse, as before
Assumption:  Windows lets the UI take the keyboard back from a window of another program. Where it refuses, the UI still acts on the controller (not on the keyboard, which Windows gives to one window only)
If it fails: Hold Back+Start for 3 seconds to leave. Then send the diagnostics file: the Host's log has `focus.take` lines with the window that had the keyboard
Code:        src/Core/Session/SessionEngine.cs (CheckFocus, Retake), src/Platform.Windows/ForegroundGuard.cs (Describe), src/Ui/Main.cs (ReadInput)

### WV-096: With Steam running, one press of a controller button is one press
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL: a scripted run sends buttons with the keys Steam is reported to make of them). Seen on 1.0.0 on the owner's PC as a "Select button menu"; fixed in 1.0.1, not yet tried there
Risk:        High
Steps:       1. With Steam running, at the home screen press Select, then Start, then Start again, then B, each once. 2. Open the menu and move in it with the D-pad. 3. Open the search and write a word with the controller. 4. With no controller button touched, press Tab and Escape on the keyboard.
Expected:    1. Select does nothing. Start opens the menu, Start closes it, B asks nothing because nothing is open. 2. One step per press. 3. No letter appears twice and none by itself. 4. Tab opens the menu, Escape closes it
Assumption:  Steam's keys arrive within 0.3 seconds of the button they stand for. Which keys Steam sends by default was not checked on a PC
If it fails: In Steam: Settings, Controller, Desktop layout, Edit, and remove the bindings. Then send the diagnostics file
Code:        src/Ui.Logic/PadEcho.cs, src/Ui/Main.cs (ReadInput)

### WV-097: "Exit to desktop" in a menu is answered at once
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator, where a question to Windows was made to hang; VERIFIED-CI for the announcement). Reported failing on 1.0.0 on the owner's PC; fixed in 1.0.1, not yet tried there
Risk:        High
Steps:       1. Full session. Open the menu, wait ten seconds, choose "Exit to desktop" and confirm. 2. Repeat right after the session began, while Steam is still starting. 3. Repeat with the quick menu open over a game.
Expected:    "Leaving to the desktop" shows at once, and the taskbar is back within about 5 seconds. If the desktop takes longer, the screen says how to get it by hand
Assumption:  What made it fail on 1.0.0 is one of the causes in FIXES.md; none is confirmed
If it fails: Hold Back+Start for 3 seconds, or Ctrl+Alt+Backspace. Then send the diagnostics file: the Host's log has `ipc.request` for the request and `ipc.request-slow` for any that hung
Code:        src/Host/HostServer.cs (Urgent, Answer), src/Core/Session/SessionEngine.cs (ExitNow), src/Ui/Main.cs (AskToLeave, WatchLeaving)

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
Steps:       1. Install a signed release under Program Files. 2. Run `GameBase.Host.exe --self-test`. 3. Play a session and export diagnostics.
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

Everything Steam was built against a stand-in Steam folder written in Steam's own file formats, and against a stand-in web server. No part of it has met a real Steam client.

### WV-040: The Steam library shows up, with the right games
Status:      UNVERIFIED-LIVE (reading Steam's file formats is VERIFIED-LOCAL against files written to the documented formats, not against files a real client wrote)
Risk:        High
Steps:       1. With Steam installed and games in at least two library folders, start GameBase. 2. Compare the home row with Steam's "Installed" list. 3. Play a game in Steam, come back, look at its playtime and position.
Expected:    1. Installed games appear within a second or two, with no key and no network. 2. No game is missing; no tool (Proton, redistributables, Steam Linux Runtime) is shown. 3. Playtime and "last played" follow, and the game moves to the front
Assumption:  `HKCU\Software\Valve\Steam\SteamPath` names the folder; `libraryfolders.vdf`, `appmanifest_*.acf`, `loginusers.vdf` and `localconfig.vdf` look as documented
If it fails: Export diagnostics (they hold the log lines `steam.*` and `library.*`, no key). Say which games are missing or extra. Hide a tool with `steam.hiddenApps`
Code:        src/Stores/Steam/SteamFiles.cs, src/Stores/Steam/Vdf.cs, src/Platform.Windows/SmallServices.cs (SteamRuntime)

### WV-104: Games hidden in Steam are hidden in GameBase
Status:      UNVERIFIED-LIVE (the reader is VERIFIED-LOCAL against a file written to the layout that tools for this file describe, never against one a real client wrote)
Risk:        High
Steps:       1. In Steam, right-click a game, Manage, Hide this game. 2. Wait a minute, look at GameBase's library and home row. 3. If the game is still there, close Steam completely, start it again, wait a minute, look again. 4. Menu, Hidden games, choose a PIN, look at the list. 5. In Steam, View, Hidden games, unhide it; repeat 2 and 3.
Expected:    2. The game is gone from the home row, the library and the search. 4. It is listed under Hidden, and its page says "Hidden in Steam". 5. It is back. The log says `steam.hidden` with a count and `found=True`
Assumption:  The client mirrors its collections in `userdata/<id>/config/cloudstorage/cloud-storage-namespace-1.json` with the entry `user-collections.hidden`, and writes a change there while it runs or at the latest when it exits
If it fails: Say whether step 3 was needed (then the client writes late), and whether the log says `found=False` (then the file is elsewhere or looks different; a diagnostics export does not hold it, so say whether the file exists and how its first 200 characters look, without the list of numbers). Until fixed: "Hide this game" on the game's page in GameBase does the same. `steam.respectHidden` = `off` stops the reading
Code:        src/Stores/Steam/SteamFiles.cs (HiddenApps), src/Stores/Steam/SteamStore.cs (ReadHidden), src/Library/MergedLibrary.cs (HiddenBy)

### WV-105: Hiding a game here, and the PIN before the hidden games
Status:      UNVERIFIED-LIVE on a real PC with a controller and with the PIN's file (VERIFIED-LOCAL for the logic: pipe tests and the scripted run `hidden`; the demo keeps its PIN in memory, so no test writes the file through the whole program)
Risk:        Medium
Steps:       1. Open a game's page, Collections and settings, Hide this game. 2. Open the menu from the home screen, Hidden games, choose a PIN of 4 digits, enter it twice. 3. Go back to Home, open Hidden games again, enter a wrong PIN, then the right one. 4. On the hidden game's page: Show this game again. 5. Settings, Stores and accounts, PIN for hidden games: change it to 6 digits. 6. Enter a wrong PIN five times.
Expected:    1. The game leaves the home row, library and search at once. 2. The library opens on the filter Hidden with that game. 3. Leaving the library locked it; the wrong PIN says "That is not the PIN." and shows nothing. 4. It is back in the library. 5. The old PIN is asked first; afterwards only the new one opens. 6. The fifth costs 30 seconds, and says so. `hidden-pin.json` in the data folder holds no PIN, and deleting it lets a new one be chosen
Assumption:  The on-screen keyboard's number row is comfortable enough for a PIN with a controller
If it fails: Say which step, and what the screen said. A forgotten PIN: delete `hidden-pin.json` in the data folder
Code:        src/Core/Config/PinLock.cs, src/Host/HostServer.cs, src/Ui/HiddenGames.cs, src/Ui.Logic/LibraryView.cs

### WV-041: A Steam game starts from GameBase, and the session follows it
Status:      UNVERIFIED-LIVE (the launch through a stand-in client is VERIFIED-LOCAL)
Risk:        High
Steps:       1. In safe mode, start an installed Steam game from the home row. 2. Do the same in the full session (`--full`), where Explorer is closed. 3. Do it once with Steam closed beforehand. 4. Try a game with its own launcher.
Expected:    The game comes to the front behind the launch screen, and the quick menu and the way back work. With Steam closed, Steam starts without its window and the game follows. The log says `steam.link` with `method=exe` and `accepted=True`
Assumption:  `steam.exe steam://rungameid/<id>` reaches a running client and starts one that is not running; the game's process runs from the folder its manifest names
If it fails: Set `steam.linkMethod` to `shell` and try again; say which of the four cases failed. The way out always works (RECOVERY.md)
Code:        src/Stores/Steam/SteamStore.cs (LaunchAsync, Open), src/Platform.Windows/SmallServices.cs (SteamRuntime.Open)

### WV-042: Steam starts quietly when a session begins
Status:      UNVERIFIED-LIVE
Risk:        Medium
Steps:       1. Close Steam completely. 2. Start GameBase and wait 20 seconds on the home screen.
Expected:    Steam is running (tray icon after leaving, or Task Manager) and never showed a window over the UI. With Steam set to ask for a password or a code, its sign-in window comes to the front instead, and can be used
Assumption:  `steam.exe -silent` starts the client without its main window
If it fails: Set `steam.startSilently` to `off` and start Steam yourself before GameBase. Say what appeared
Code:        src/Stores/Steam/SteamStore.cs (EnsureClient)

### WV-043: A download shows on the home row
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL with a manifest written by hand)
Risk:        Medium
Steps:       1. Start a large download or update in Steam. 2. Look at the game on the home row for a minute. 3. Pause it in Steam. 4. Press A on it, then X.
Expected:    2. A bar on its cover and "Downloading · about N %" under its name, moving every few seconds. 3. "Download paused". 4. A says it is still downloading and starts nothing; X opens Steam's downloads page. When the download is done, the game is ready again
Assumption:  Steam rewrites the manifest's `BytesDownloaded` and `StateFlags` while it downloads, often enough to follow
If it fails: Say what the row showed and what Steam showed at the same time
Code:        src/Stores/Steam/SteamFiles.cs (SteamApp.State, Progress), src/Ui.Logic/HomeRow.cs (Status), src/Ui/Card.cs (SetProgress)

### WV-044: Covers and backgrounds are the real ones
Status:      UNVERIFIED-LIVE (downloading from Steam's image servers is VERIFIED-LOCAL from this project's build machine; Steam's own cache folder was never read from a real client)
Risk:        Medium
Steps:       1. Look at the home row after the first start with Steam installed. 2. Start GameBase again without a network connection.
Expected:    1. Every game has its Steam cover within seconds, and the background takes its colors. Games without a cover on Steam keep a painted one with their name. 2. The same pictures, at once
Assumption:  `appcache\librarycache` holds `<id>\<hash>\library_600x900.jpg` or `<id>_library_600x900.jpg`; `cdn.cloudflare.steamstatic.com` serves the rest
If it fails: Say which games have no picture. `steam.artDownload` = `off` stops all downloading
Code:        src/Stores/Steam/SteamArt.cs, src/Ui/Artwork.cs

### WV-045: Signing in with your own Steam key
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against a stand-in web server; VERIFIED-CI for keeping a key encrypted under its real names and for a made-up key refused by Steam's real service; no real key was ever used). Failed on the owner's PC up to 1.0.1 for every key; fixed in 1.0.2. Owner, 2026-12-31: "steam API works now" and "friends work" (step 2 and the friends part of step 3; version and Windows build not stated, presumably 1.0.2). Not yet reported: the library with games that are not installed, playtime, and step 4
Risk:        High
Steps:       1. Get a key at https://steamcommunity.com/dev/apikey and copy it. 2. In GameBase: Settings, Stores and accounts, Enter your Steam Web API key, choose Paste on the keyboard, then Done. (Or in PowerShell: `Get-Clipboard | & "$env:LOCALAPPDATA\GameBase.App\current\GameBase.Host.exe" --steam-sign-in`.) 3. Look at Settings again, then at the library and at Friends. 4. Export diagnostics and search the zip for the key.
Expected:    2. Only the last four characters of the key are readable while typing. "Connected to Steam as <your Steam name>". 3. "Connected"; the library also lists games that are not installed, Friends lists your friends. 4. The key is nowhere in the zip or the logs. Playtime now matches Steam's own numbers
Assumption:  The Web API answers as documented at https://partner.steamgames.com/doc/webapi; the installed Host can read piped input (see WV-029 for its output)
If it fails: Quote the sentence it printed. "Nothing for this account" means the profile's game details are private. "This PC could not store it" means Steam said yes and the file could not be written: send the diagnostics file (`steam.sign-in.not-kept` in the Host's log names the kind of error)
Code:        src/Host/StoreCommand.cs, src/Stores/Steam/SteamWebApi.cs, src/Stores/Steam/SteamKeySignIn.cs, src/Core/Platform/Interfaces.cs (SecretNames)

## The other stores

None of these has met the real program of its store. Each store's rules were checked against made-up files and registry entries (`OtherStoresTests`), which also run on Windows CI. The CI runner has none of these stores installed.

### WV-060: Installed GOG games show up and start without GOG Galaxy
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against made-up uninstall entries and `goggame-<id>.info` files)
Risk:        Medium
Steps:       1. Have a GOG game installed, with Galaxy or with GOG's offline installer. 2. Start GameBase and look at the library. 3. Start the game. 4. Leave it and look at its time played.
Expected:    2. The game is there, marked GOG, without its add-ons as separate entries. 3. The game itself starts, with no launcher window first, and the session follows it. 4. The session's minutes were added
Assumption:  GOG's installers write an uninstall entry named `<id>_is1` with publisher "GOG.com", and the game's folder holds `goggame-<id>.info` with one primary task of type FileTask
If it fails: A game that is missing: send the diagnostics and say how it was installed. A game that does not start directly: Settings, Stores and accounts, "Start GOG games" = "Through GOG Galaxy"
Code:        src/Stores/Gog/GogFiles.cs, src/Stores/Gog/GogStore.cs

### WV-061: GOG games you own but have not installed, and playtime, come from Galaxy's files
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against a database made up with the table and column names of Galaxy 2.0; a real Galaxy database was never read)
Risk:        High (the layout of another program's private database)
Steps:       1. With GOG Galaxy installed and signed in, start GameBase. 2. Filter the library by "Not installed". 3. Compare a game's time played with Galaxy. 4. Open a game that is not installed and choose "Install with GOG Galaxy". 5. Look at Galaxy afterwards: does it still start and sync normally?
Expected:    2. Your GOG games are there, without add-ons and without games hidden in Galaxy. 3. The same hours. 4. Galaxy opens the game's page. 5. Yes: GameBase only ever opens a copy of the database
Assumption:  `C:\ProgramData\GOG.com\Galaxy\storage\galaxy-2.0.db` with the tables ProductPurchaseDates, GamePieces, GamePieceTypes, GameTimes, LastPlayedDates and UserReleaseProperties, and release keys of the form `gog_<id>`
If it fails: Installed GOG games keep working without this. Send the diagnostics (a `gog.galaxy-db` line says why the file could not be read). `stores.off` = `gog` in config.json switches the store off
Code:        src/Stores/Gog/GalaxyDb.cs

### WV-062: Installed Epic games show up and start through the Epic Games Launcher
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against made-up `.item` manifests)
Risk:        High (the launcher's window comes first, and may ask for a sign-in or an update)
Steps:       1. Have an Epic game installed. 2. Look at the library. 3. Start the game in a full session. 4. Close the game.
Expected:    2. The game is there, marked Epic Games. 3. The launcher starts in the background and then the game; if the launcher wants something, its window is brought forward and can be used with the controller's pointer. 4. GameBase notices the end and comes back
Assumption:  Manifests are in `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests`, and `com.epicgames.launcher://apps/<namespace>:<item>:<app>?action=launch&silent=true` starts a game without showing the launcher
If it fails: Say whether the launcher's window showed and whether the game started. Switch "Keep the Windows shell running" on for the game and try again. Export diagnostics with the focus timeline
Code:        src/Stores/Epic/EpicFiles.cs, src/Stores/Epic/EpicStore.cs

### WV-063: Epic games you own but have not installed are listed by Legendary
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against a stand-in program that prints what `legendary list --json` prints; the real Legendary never ran)
Risk:        Medium
Steps:       1. Install Legendary, or Heroic, and sign in there. 2. Start GameBase and look at Settings, Stores and accounts, Epic Games. 3. Filter the library by "Not installed". 4. Sign out of Legendary (`legendary auth --delete`) and look again after a refresh.
Expected:    2. It says owned games are listed by Legendary. 3. Your Epic games are there with covers. 4. The row says how to sign in, and the games that were known stay
Assumption:  `legendary.exe` is on the PATH or named in `epic.legendaryPath`, or Heroic keeps its copy under `%LOCALAPPDATA%\Programs\heroic\resources\app.asar.unpacked\build\bin\x64\win32` with its settings in `%APPDATA%\heroic\legendaryConfig`
If it fails: Installed Epic games work without this. Say where Legendary is installed, and export diagnostics
Code:        src/Stores/Epic/Legendary.cs

### WV-064: Xbox app and Game Pass games show up, start, and keep the shell
Status:      UNVERIFIED-LIVE (VERIFIED-CI: the family name worked out from name and publisher, and starting a packaged app by its id; VERIFIED-LOCAL against made-up `MicrosoftGame.config` files. No Xbox game was ever on a test machine)
Risk:        High
Steps:       1. Have a game installed through the Xbox app. 2. Look at the library. 3. Start it in a full session and look at Task Manager for `explorer.exe`. 4. Close the game. 5. On the game's page, Collections and settings: look at "Keep the Windows shell running".
Expected:    2. The game is there, marked Xbox, with its logo. 3. It starts; Explorer keeps running with the taskbar hidden. 4. GameBase comes back, and in a full session Explorer is closed again for the next game. 5. It is "On" without having been switched on
Assumption:  The user's packages are listed under `HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages` with their folder, or the game is under `<drive>:\XboxGames\<name>\Content`; the folder holds `MicrosoftGame.config`
If it fails: A missing game: try `xbox.find` = `folders` or `registry` in config.json, and send the diagnostics. A game that does not start: say what happened on screen
Code:        src/Stores/Xbox/XboxFiles.cs, src/Stores/Xbox/XboxStore.cs, src/Platform.Windows/StoreServices.cs (PackagedApps)

### WV-065: EA games show up and start through their own program
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against made-up `installerdata.xml` files)
Risk:        High (the game's program restarts itself through the EA app)
Steps:       1. Have an EA game installed with the EA app, and the EA app signed in. 2. Look at the library. 3. Start the game in a full session.
Expected:    2. The game is there, marked EA. Games installed through Steam are not listed twice. 3. The EA app comes up in the background if it was not running, and the game starts; the session follows the game by its folder
Assumption:  An installed EA game has `__Installer\installerdata.xml` in its folder, which names the program to start
If it fails: Say whether the EA app showed, and whether GameBase came back to its own screen while the game was still starting. Export diagnostics with the focus timeline
Code:        src/Stores/Ea/EaStore.cs

### WV-066: Ubisoft Connect games show up and start
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against made-up registry entries)
Risk:        Medium
Steps:       1. Have a Ubisoft game installed through Ubisoft Connect. 2. Look at the library. 3. Start it in a full session.
Expected:    2. The game is there, marked Ubisoft Connect, under its real name. 3. Ubisoft Connect starts the game
Assumption:  `HKLM\SOFTWARE\WOW6432Node\ubisoft\Launcher\Installs\<id>\InstallDir`, the name from the uninstall entry `Uplay Install <id>`, and `uplay://launch/<id>` to start
If it fails: A game named by its folder instead of its title: say which. A game that does not start: export diagnostics
Code:        src/Stores/Ubisoft/UbisoftStore.cs

### WV-067: Battle.net games show up and start
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against made-up uninstall entries)
Risk:        High (the launcher has to be running and signed in before it takes a start request)
Steps:       1. Have a Blizzard game installed, and Battle.net signed in with "keep me logged in". 2. Look at the library. 3. Start the game in a full session with Battle.net closed. 4. The same with Battle.net already running.
Expected:    2. The game is there, marked Battle.net. 3. Battle.net starts, then the game about 12 seconds later. 4. The game starts right away
Assumption:  The uninstall command names the product (`--uid=<code>`), the code is in our table, and `Battle.net.exe --exec="launch <code>"` starts a game once the launcher runs
If it fails: A game that is missing is probably newer than the table: the log line `battlenet.unknown-product` names its code; send it. A game that does not start: say what Battle.net showed
Code:        src/Stores/BattleNet/BattleNetStore.cs

### WV-068: A program from the Start menu becomes a game
Status:      UNVERIFIED-LIVE (VERIFIED-CI: Start menu shortcuts read from their files name the same programs as the shell's own reader; a listed program starts as a job with its arguments; a program starts through the shell. Windows' question for a program that needs administrator rights never appeared on a test machine)
Risk:        Medium
Steps:       1. Settings, Stores and accounts, Add a program from this PC. 2. Choose a game that no store lists. 3. Start it from the library. 4. Add a launcher that asks for administrator rights, and start it in a full session. 5. On a game's page choose "Take off my list".
Expected:    1. The Start menu's programs, without uninstallers and Windows' own tools. 3. It starts and the session follows it. 4. Windows' question appears and can be answered; the launcher and then the game come up. 5. It leaves the library and stays on the PC
Assumption:  Windows shows its question in front of a session. A program with administrator rights cannot be clicked by the controller's pointer, because Windows does not let a normal program send input to it
If it fails: For step 4 say what was on screen. Use the mouse for such a launcher's own window; switching "Keep the Windows shell running" on for it may help
Code:        src/Core/Stores/Shortcuts.cs, src/Stores/Manual/ManualStore.cs, src/Core/Stores/StoreSupport.cs (StorePlaces.Start)

### WV-069: Emulators and the folders of their games
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL: the file, the titles and the arguments)
Risk:        Low
Steps:       1. Add an emulator to `manual.json` as [OWN-GAMES.md](OWN-GAMES.md) shows. 2. Look at the library without restarting GameBase (a refresh comes within half a minute). 3. Start one of the games.
Expected:    2. Every game file is a game, named without region tags. 3. The emulator starts with that game
Assumption:  The emulator takes the game file on its command line
If it fails: Send `manual.json` and say which emulator
Code:        src/Stores/Manual/ManualList.cs

### WV-070: The same game from several stores is one entry
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL; VERIFIED-CI for the screens against the simulator's stores)
Risk:        Medium (real titles differ between stores in ways made-up ones do not)
Steps:       1. Own a game in two stores, for example on Steam and GOG. 2. Look for it in the library. 3. On its page choose "Store" and pick the other copy. 4. Under Collections and settings choose "Not the same game", then on one of the two entries "Same game as another entry".
Expected:    2. One entry; its page names both stores, and its time played is the sum. 3. The page now shows that store's copy, and Start starts it. 4. Two entries, then one again
Assumption:  Titles that are equal as letters and digits are the same game
If it fails: Say which two titles were wrongly joined, or were not joined. Both corrections are in `games.json`
Code:        src/Core/Stores/StoreSupport.cs (GameMatcher), src/Library/MergedLibrary.cs, src/Ui/GamePage.cs

### WV-071: Time played is counted for games outside Steam
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL)
Risk:        Low
Steps:       1. Play a game from another store, or one you added, for a few minutes. 2. Look at its page afterwards. 3. For a GOG game with Galaxy installed, compare with Galaxy after a day of playing both ways.
Expected:    2. The minutes were added and "last played" is now. 3. The numbers stay close; a session is not counted twice
Assumption:  The game's first window marks the start
If it fails: `playtime.count` = `off` in config.json stops the counting
Code:        src/Library/MergedLibrary.cs (PlayClock), src/Host/Program.cs

### WV-072: Covers for GOG and Epic games
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against a stand-in web server; `api.gog.com` and Epic's servers were never asked)
Risk:        Low
Steps:       1. With Galaxy signed in, or Legendary, look at the GOG and Epic games in the library. 2. Switch "Fetch covers for GOG and Epic games" off, delete `cache\art\gog` in the data folder, start again.
Expected:    1. Real covers after a moment, upright ones for GOG, and a background on the game's page. 2. Drawn covers, and nothing is fetched
Assumption:  The addresses in Galaxy's database and Legendary's list point to pictures on the stores' own hosts
If it fails: Drawn covers are the fallback and nothing else depends on this
Code:        src/Core/Stores/ArtCache.cs

## The UI

### WV-021: The UI holds the screen's refresh rate
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL and VERIFIED-CI for the UI's own work per frame; no machine it ran on had a graphics card)
Risk:        High
Steps:       1. Open the demo. 2. Hold right until the row ends, then left. 3. Start a game and close it from the quick menu, three times. 4. Leave, then run `GameBase.Host.exe --export-diagnostics` and look for `ui.frames` in the newest `host` log inside the zip file.
Expected:    Nothing stutters to the eye. In the log, `missed` is 0 in the `idle` and `leaving` lines, `refreshHz` is your screen's rate, and `worstWorkMs` stays under 2
Assumption:  With a graphics card, drawing a frame takes far less than the UI's own work. Here every frame was drawn by the processor, so only the UI's own work could be measured: 0.2 ms on average, under 5 ms at worst after the first frames
If it fails: Send the diagnostics file. The `startup` line shows whether the first frames are the problem, the others whether scrolling or the launch is
Code:        src/Ui/Main.cs (Mark, ReportFrames), src/Ui.Logic/FrameStats.cs

### WV-022: The UI costs next to nothing while a game runs
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL on Linux: drawing stops, under 2% of one core)
Risk:        Medium
Steps:       1. With `--full` or in safe mode, start any real game from a second monitor or beforehand so that it covers the UI, or wait for Steam support. 2. Open Task Manager's Details tab on a second screen and watch `GameBase.Ui.exe` for a minute.
Expected:    Processor 0 to 1%, graphics card 0%, memory steady
Assumption:  Windows does not keep a hidden fullscreen window of ours drawing, and Godot's idle loop behaves on Windows as on Linux
If it fails: Note the three numbers and export diagnostics
Code:        src/Ui/Main.cs (SetIdle)

### WV-023: A controller drives the UI, and only while the UI is in front
Status:      UNVERIFIED-LIVE (0.1.0 on the owner's PC, 8BitDo Ultimate on its 2.4 GHz stick: the D-pad moved, A and B did nothing; fixed in 0.1.1, see FIXES.md, and not yet tried again)
Risk:        High
Steps:       1. In the demo, move with the D-pad and with the left stick, start a game with A, open the quick menu with Start. 2. Check that the hints at the bottom name controller buttons after a button press and keys after a key press. 3. Press Alt+Tab is blocked, so in safe mode click another window on a second monitor, then move the stick.
Expected:    1. Every input answers at once, with a short rumble on moves and a stronger one at the row's end and on launch. 2. The hints follow the device. 3. The UI does not move while another window has the focus
Assumption:  Godot reports XInput controllers on Windows as it does on other systems, and rumble reaches the controller that was used last
If it fails: Say which controller, and whether it is connected by cable, Bluetooth or a dongle
Code:        src/Ui/Main.cs (ReadInput, Rumble)

### WV-024: A UI that crashes comes back
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL with the real UI on Linux; VERIFIED-CI for the restart rule with real programs on Windows)
Risk:        Medium
Steps:       1. In a session, end `GameBase.Ui.exe` in Task Manager. 2. Do it five times within a minute.
Expected:    1. The UI is back within about a second, on the home screen. 2. After the fifth time the session ends, the desktop is as it was, and a message window says that the screen could not be shown
Assumption:  None beyond what CI covers
If it fails: Export diagnostics; `ui.started` and `ui.ended-early` tell the story
Code:        src/Host/UiSupervisor.cs, src/Core/Session/UiRestartPolicy.cs

### WV-098: Every background holds the screen's refresh rate
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL and VERIFIED-CI for the UI's own work per frame with every background, `--script look` and `--script perf`; no machine it ran on had a graphics card)
Risk:        High
Steps:       1. Settings, Look and atmosphere. Press through Background (Soft light, Aurora, Stars, Floating lights, Waves, Grid) and Background strength, and stay on each for a few seconds. 2. With each, go home and hold right along the row. 3. Do the same on a laptop's or handheld's built-in graphics. 4. Leave and look at `ui.frames` as in WV-021.
Expected:    Nothing stutters, on any of them. White text stays readable on every background and strength. `missed` is 0
Assumption:  One screen-sized shader with at most 14 loops a pixel is light work for any graphics card of the last ten years
If it fails: Say which background and which PC. Soft light is the one from before 1.1 and the lightest
Code:        src/Ui/shaders/backdrop.gdshader, src/Ui/Backdrop.cs

### WV-099: The ambient sound and the sound styles, on real speakers
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL: the loops' levels and seams are checked as numbers, and the scripted run sees them start, leave for a game and return; no machine it ran on had a sound device, so nobody has heard any of it)
Risk:        High
Steps:       1. Start GameBase after updating to 1.1 and listen at the home screen. 2. Settings, Look and atmosphere: press through Ambient sound (Drift, Deep, Tide, Rain, Off) and Ambient volume, then Sound style (Soft, Glass, Retro). 3. Stay on one loop for two minutes. 4. Start a game, open the quick menu over it, close the game. 5. Open Windows' volume mixer.
Expected:    1. A quiet sound fades in (Drift at 40 %). 2. Each choice is heard at once. 3. No click and no audible seam when the 32 seconds repeat. 4. The sound fades out as the game starts, is silent under the game and under the quick menu, and fades in again at home. 5. The program is listed, and the quick menu's PC volume moves it with everything else. Nothing is unpleasant on TV speakers or headphones
Assumption:  What was computed and measured sounds the way it was meant to, and 40 % is a good first volume
If it fails: Ambient sound, Off, ends it. Say which loop or style and what is wrong with it
Code:        src/Ui.Logic/AmbienceSynth.cs, src/Ui/Ambience.cs, src/Ui.Logic/SoundSynth.cs

### WV-100: The livelier motion feels right at the screen's rate
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL: the numbers behind each motion are unit-tested and every scripted run passes with them; how motion feels can only be judged on a real screen)
Risk:        Medium
Steps:       1. At home, let the focus rest for a few seconds, then move along the row slowly and fast. 2. Do the same in the library and in the settings' lists. 3. Repeat on a 120 or 144 Hz screen if there is one. 4. Switch on Reduced motion and repeat.
Expected:    1. The focused card breathes slightly; a light passes over a card once when it takes the focus; neighbours follow a move a moment later; cards lean a little and stand straight when they arrive. 2. The list's highlight stretches as it travels. 3. The same, smoother, not faster. 4. None of it; the background stands still
Assumption:  Motion tuned as numbers on machines without a display reads as calm, not as restless
If it fails: Say which motion disturbs. Reduced motion switches all of it off meanwhile
Code:        src/Ui.Logic/Organic.cs, src/Ui/Shelf.cs, src/Ui/Card.cs, src/Ui/ListView.cs

### WV-101: Your own pictures and music
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL with two small PNG pictures and WAV files in the scripted run; MP3, OGG and large photos were never tried; VERIFIED-LOCAL that an uninstall removes the two folders only while they are empty)
Risk:        Medium
Steps:       1. Put a few photos (JPEG from a phone or camera, a 4K PNG) into `%LOCALAPPDATA%\GameBase\backgrounds` and a few MP3 and OGG files into `%LOCALAPPDATA%\GameBase\music`. 2. Open Settings, Look and atmosphere. 3. Choose Background, Your pictures, and Ambient sound, Your music. Wait a few minutes. 4. Remove the files while the program runs and open the settings again. 5. Uninstall with files in the folders.
Expected:    2. The two rows say how many files were found. 3. A picture shows behind the home screen with the focused game's colors as a tint and changes after a minute with a slow fade; the music plays, piece after piece, and leaves for a game like the ambient sound. Moving along the home row stays smooth while a picture is read. 4. Background and sound fall back without an error. 5. The files and their two folders are still there; everything else of GameBase is gone
Assumption:  The engine reads the common kinds of JPEG, PNG, WebP, MP3 and OGG files; a picture is made no larger than 1920 by 1080 before it is shown
If it fails: Say which file. A file that cannot be read is passed over
Code:        src/Ui.Logic/Atmosphere.cs (MediaFiles), src/Ui/Backdrop.cs, src/Ui/Ambience.cs, src/Core/AppInfo.cs (UserMedia)

### WV-102: Steam's own windows come in front when you ask for them
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator: asked for and coming to the front, opening behind and fetched, opened from an invited window, never fetched when it cannot be told which; no real Steam window has met this). On the owner's PC with 1.1.0 the chat was pushed away; changed in 1.1.1
Risk:        High
Steps:       1. With a Steam key entered and Steam running, open Friends, choose a friend and press A for Chat. 2. Write a line: press the right stick in, type on the keyboard that opens, Done, then click Steam's send button or press Enter. 3. Press the menu button (Back, or the Windows key), then ask for the same chat again. 4. Close the chat window with the pointer. 5. From a game's page open Store page and Community hub; from Downloads open Steam's downloads. 6. In Steam's friends list (opened in step 1 or by Steam itself), click another friend. 7. Start a game and have a friend write to you.
Expected:    1. Steam's chat with that friend is in front within about two seconds, and the left stick moves its pointer. 2. The line arrives in the chat. 3. The home screen is back; the second time the same window comes forward again. 4. The home screen has the controller and keyboard again without any further press. 5. Steam's window with that page is in front each time. 6. The second chat stays in front. 7. Nothing comes in front of the game
Assumption:  Steam's windows belong to a process named `steamwebhelper` or `steam`; a chat window is new, or carries the friend's name in its title; Windows lets the Host bring a window of another program forward the same way it does for a game's window
If it fails: Say which step, and whether the window showed for a moment and went, never showed, or the wrong window came. Export diagnostics: the Host's log has `focus.invite`, `focus.invited` with `how`, and the focus timeline has Steam's window titles
Code:        src/Core/Session/SessionEngine.cs (InviteWindow, CheckInvited, OpenedFromInvited), src/Host/HostServer.cs (OpenInStore)

### WV-103: The Friends page with pictures and the friend under the focus
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL: fetching and keeping pictures against a stand-in web server, the page by the scripted run `screens` with the simulator's ten friends). On the owner's PC with 1.1.0 the page "looks empty"; changed in 1.1.1
Risk:        Medium
Steps:       1. Open Friends with a Steam key entered. 2. Leave the section and come back after half a minute. 3. Move through the list, also to a friend who plays a game you own. 4. Press Y there. 5. In Settings, Stores and accounts, switch "Fetch missing covers" off, leave GameBase, delete the `friend-` folders in `%LOCALAPPDATA%\GameBase\cache\art\steam`, start it and look again.
Expected:    1. Every row has a square tile and a colored dot for the friend's state; the panel beside the list shows the focused friend, what they play, and how many are in a game, around and offline. 2. The tiles are now the friends' real pictures. 3. The panel follows without a pause; for a game of this library its cover shows. 4. That game's page opens, and B leads back to the friends. 5. Painted tiles stay, nothing is fetched
Assumption:  Steam's answer names pictures on `avatars.steamstatic.com` (other hosts are refused); a list of a few hundred friends scrolls as smoothly as ten
If it fails: Say what the rows show and how many friends the account has. `store.art.refused` or `store.art.unreachable` in the Host's log says why a picture did not come
Code:        src/Ui/FriendsScreen.cs, src/Ui/ListView.cs, src/Library/LibraryService.cs (FetchAvatarsAsync), src/Core/Stores/ArtCache.cs

## The screens of milestone 6

### WV-050: The library, a game's page, friends and downloads with a real Steam account
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL against the simulator's store with 240 games, by the scripted run `screens`). Owner, 2026-12-31, version not stated: friends load, but the page "looks empty", and the chat that Steam opens is pushed away by GameBase. Changed in 1.1.1 (WV-102, WV-103), not yet tried there
Risk:        Medium
Steps:       1. With a Steam key entered (WV-045), go through the sections with LB and RB. 2. In the library: scroll fast to the end, press the triggers, X to sort, Y to search for a word, choose the filters above the grid. 3. Open a game that is not installed and choose Install. 4. Open an installed game, look at Achievements, then Store page and Community hub. 5. Look at Friends and Downloads.
Expected:    1. Sections change without a pause. 2. Scrolling stays smooth with covers appearing as they load; the triggers jump by letter; search and filters narrow the grid at once. 3. Steam opens its install dialog; afterwards the download shows in Downloads and on the cover. 4. Achievements as Steam shows them; Steam opens the pages. 5. Friends with what they play, the ones in a game first
Assumption:  Steam's install dialog comes to the front like a launcher's window does; the Web API answers within a few seconds
If it fails: Say which step and what the screen said, and export diagnostics. For stutter, say how many games the library has
Code:        src/Ui/LibraryScreen.cs, src/Ui/GamePage.cs, src/Ui/ListScreens.cs, src/Ui/Pages.cs

### WV-051: Settings act at once, or from the next start as they say
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL; the Host's part is covered by `IpcTests.Settings_are_read_and_only_offered_values_are_stored`)
Risk:        Low
Steps:       1. Settings, Display and sound: change the text size, the size of everything, reduced motion, the volume of the sounds, vibration. 2. Focus and interruptions: switch "Block the Windows key and Alt+Tab" off, leave, start GameBase again and press the Windows key. 3. Open `%LOCALAPPDATA%\GameBase\ui.json` and `config.json`.
Expected:    1. Each acts in the same moment. 2. In the next session the Windows key opens Start again. 3. Both files hold what was chosen
Assumption:  The data folder is writable for the user
If it fails: "The settings could not be written" names the case. Send both files
Code:        src/Ui/SettingsScreen.cs, src/Ui.Logic/SettingsModel.cs, src/Core/Config/UserSettings.cs

### WV-052: A controller button gets another job
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL with the choice handed to the screen by the scripted run; no real controller pressed it)
Risk:        Medium
Steps:       1. Settings, Controller, Confirm: press A on the row, then press B. 2. Use the UI. 3. Try to assign the D-pad or the middle button. 4. Choose "Use the usual buttons again" (with B, which now confirms).
Expected:    1. Confirm shows B, Back shows A, and the hints at the bottom say so. 2. B confirms and A goes back, everywhere. 3. Refused with a sentence. 4. A confirms again
Assumption:  The engine numbers the buttons of your controller by position, as it does for the built-in names
If it fails: Delete `"buttons"` from `ui.json`, or the whole file, to get the usual buttons back. Say which controller
Code:        src/Ui/Controls.cs, src/Ui.Logic/ButtonMap.cs, src/Ui/SettingsScreen.cs

### WV-053: The first-time setup
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL by the scripted run `setup`)
Risk:        Low
Steps:       1. Delete `ui.json` from the data folder, or choose "Show the first-time setup again" in the settings. 2. Go through it with the controller only. 3. Start GameBase again.
Expected:    2. Welcome, how to leave (with the real hold time), updates only if never answered, Steam only if Steam is installed and no key is kept. B goes one step back and never out. 3. It does not come again
Assumption:  None beyond the settings file being writable
If it fails: Say at which step it stopped. Ctrl+Alt+Backspace leaves from anywhere
Code:        src/Ui/SetupScreen.cs, src/Ui.Logic/SetupModel.cs

### WV-054: The volume in the quick menu is the PC's volume
Status:      UNVERIFIED-LIVE (the interop is generated from Microsoft's metadata; on Windows CI it asked for the playback device and got "none", because the runner has no sound device. Reading and setting a real device's volume has never run)
Risk:        Medium
Steps:       1. On the home screen press Start, or in a game hold Back+Start for 0.6 s. 2. On Volume press right and left. 3. Compare with the volume in the taskbar after leaving. 4. Mute the PC with the keyboard, open the menu again, press right. 5. Plug in a headset and repeat step 2.
Expected:    2. It moves in steps of 5 and the sound changes with it. 3. The same value. 4. "Muted", then the mute is off. 5. It changes the headset's volume, the device that plays now
Assumption:  The default playback device offers an endpoint volume (some HDMI and USB devices have a fixed volume and may refuse)
If it fails: Without a tile "Sound" the device could not be asked. Say which device plays the sound, and export diagnostics (`system.volume-failed`)
Code:        src/Platform.Windows/SmallServices.cs (AudioControl), src/Ui.Logic/QuickMenuModel.cs

### WV-055: Windows that wait behind a game can be brought forward from the quick menu
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator; the guard and its list are VERIFIED-CI, the menu row is new)
Risk:        Medium
Steps:       1. In a full session, start a game. 2. Let another program open a window (for example a chat program's call window). 3. Open the quick menu.
Expected:    3. The bar starts on a tile "Waiting windows" with an amber dot; its panel lists the window by its title. Choosing it brings it in front of the game
Assumption:  The window is one the guard sent behind the game and listed, not one it let through
If it fails: Say which program, and export diagnostics with the focus timeline
Code:        src/Ui.Logic/QuickMenuModel.cs, src/Core/Session/SessionEngine.cs (ResolveAttention)

### WV-056: Collections and "keep the Windows shell running"
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL; the Host's part is covered by `IpcTests.Collections_and_a_games_own_setting_are_kept_by_the_host_and_sent_with_the_library`)
Risk:        Low
Steps:       1. On a game's page choose Collections and settings, put it into Favorites and into a new collection with a name of your own. 2. Look at the filters in the library. 3. Switch "Keep the Windows shell running" on for a game, start it in a full session, and look at the Task Manager for `explorer.exe`. 4. Start GameBase again.
Expected:    2. Both collections are filters, with their games. 3. Explorer keeps running for this game, with the taskbar hidden, and is closed again afterwards. 4. Everything is still there (`games.json`)
Assumption:  As WV-002 for Explorer
If it fails: Send `games.json` and the diagnostics
Code:        src/Core/Config/GameChoices.cs, src/Ui/GamePage.cs, src/Core/Session/SessionEngine.cs (KeepExplorer)

## Installing and updating

### WV-026: The installer on a real PC
Status:      UNVERIFIED-LIVE (VERIFIED-CI for a silent install on Windows Server 2025)
Risk:        Medium
Steps:       1. Download the installer with a browser and run it. 2. Look at the Start menu and at **Settings, Apps, Installed apps**.
Expected:    1. SmartScreen warns once because the file is not signed; after **More info** and **Run anyway** it installs with no administrator prompt and the UI opens in safe mode. 2. GameBase is in both places, with its icon
Assumption:  SmartScreen offers **Run anyway** for an unsigned installer. A managed PC can forbid that, and some antivirus programs hold back unsigned installers
If it fails: Say what Windows or the antivirus program reported, word for word
Code:        tools/package.sh, src/Host/Installed.cs

### WV-027: An update arrives from GitHub
Status:      UNVERIFIED-LIVE (VERIFIED-CI with a folder as the source: found, downloaded, checked, installed after leaving; a tampered package was refused)
Risk:        Medium
Steps:       1. With a preview installed and a newer one published, start GameBase and answer the update question with yes. 2. Wait for the line "Version … is ready". 3. Leave. 4. A minute later run `GameBase.Host.exe --version`.
Expected:    The newer version's number. The program was not started again by the update
Assumption:  GitHub's release list answers without signing in (60 requests an hour per address), and nothing on the PC blocks the download
If it fails: Export diagnostics; the `update.` lines say whether the look, the download or the installation failed
Code:        src/Core/Updates/Updates.cs, src/Host/Installed.cs

### WV-028: Uninstalling leaves nothing behind
Status:      UNVERIFIED-LIVE (VERIFIED-CI: program, settings, logs, Start menu entry and uninstall entry gone; a running tool from the data folder ended; the processor limit's plan copy removed)
Risk:        Low
Steps:       1. Uninstall under **Settings, Apps, Installed apps**. 2. Look for `%LOCALAPPDATA%\GameBase.App`, `%LOCALAPPDATA%\GameBase` and `%APPDATA%\GameBase`. 3. Run `powercfg /list`.
Expected:    None of the three folders exists, the Start menu entry is gone, and no plan named "GameBase: processor limited" is listed
Assumption:  Nothing else, such as an antivirus scan, holds a file in those folders open at that moment
If it fails: Say what was left
Code:        src/Host/Installed.cs (Uninstall), src/Core/AppInfo.cs (Owned)

### WV-094: The choice of the full session, in the setup and after an update from a preview
Status:      UNVERIFIED-LIVE (the question, both answers and "from the next start" are VERIFIED-LOCAL in a scripted run of the UI and VERIFIED-CI in the installed demo; that the real Host with nothing chosen stays in safe mode is VERIFIED-CI)
Risk:        High
Steps:       1. On a PC that had a preview installed with the setup done, let it update to 1.0 and start it. 2. Answer "Safe mode", leave, start again. 3. Settings, Safety and recovery: switch Safe mode off, leave, start again. 4. On a fresh installation, go through the setup and choose "The full session", leave, start again.
Expected:    1. "safe mode" next to the name, Explorer untouched, and one question: "How should a session run?". 2. Safe mode again, and no question. 3. The taskbar is gone behind the UI; leaving brings the desktop back as it was. 4. The first run is in safe mode whatever was chosen; the second is a full session
Assumption:  Nobody is moved into the full session without having chosen it: `session.safeMode` is unset on every installation that never touched the setting
If it fails: `GameBase.Host.exe --safe-mode` starts in safe mode whatever the setting says. Setting `session.safeMode` to `on` in `%LOCALAPPDATA%\GameBase\config.json` makes that the rule
Code:        src/Host/Program.cs (safeMode), src/Ui.Logic/SetupModel.cs, src/Ui/Main.cs (ChooseSession), src/Core/Config/UserSettings.cs (SessionDecided)

### WV-093: The portable package on a real PC
Status:      UNVERIFIED-LIVE (VERIFIED-CI on the Windows runner: unpacked, ran the demo, kept its data beside itself, deleted as a whole)
Risk:        Low
Steps:       1. Download `GameBase.App-win-x64-Portable.zip`, unpack it into a folder of your own (not under Program Files), and start `GameBase.exe`. 2. Use it, leave. 3. Look into the folder, and for `%LOCALAPPDATA%\GameBase`. 4. Delete the folder.
Expected:    1. Windows may warn about an unsigned program; then it starts like the installed one. 3. A `data` folder with `config.json`, `logs` and the library is inside the unpacked folder; `%LOCALAPPDATA%\GameBase` was not made (if GameBase is not also installed). 4. Everything is gone except `%APPDATA%\GameBase\ui`, where the UI engine keeps compiled shaders
Assumption:  The stub `GameBase.exe` of the package starts the Host in `current` with the folder as it is; a portable copy and an installed one do not disturb each other apart from only one running at a time
If it fails: Start `current\GameBase.Host.exe` directly. If the data went to `%LOCALAPPDATA%\GameBase` after all, the folder was not writable or the marker file `.portable` is missing; say which
Code:        src/Core/AppInfo.cs (AppPaths.PortableData), src/Host/Program.cs, tools/package.sh

### WV-031: A controller that is not an XInput device opens the menu, leaves, and moves the pointer
Status:      UNVERIFIED-LIVE (the path from engine input to the Host's signal is VERIFIED-CI with events handed to the engine; no such controller was ever connected)
Risk:        High
Steps:       1. Connect a PlayStation or Switch Pro controller (cable, then Bluetooth), with Steam closed so that nothing translates it. 2. In the demo, move and press A. 3. Start a real game, hold Back+Start (Share+Options, Minus+Plus) for 1 second, then for 3 seconds. 4. Start a game with a launcher and use the stick as a mouse on it.
Expected:    2. The UI answers as with any controller. 3. The quick menu opens after 0.6 s; the session ends after 3 s. 4. The pointer moves and A clicks
Assumption:  Godot (SDL 3) keeps reading such controllers while another window has the focus and while the UI idles at 20 looks a second, and a game reading the same controller does not shut the UI out
If it fails: Use Ctrl+Alt+Backspace. Say which controller and how it is connected, and export diagnostics. `input.reportedPads` = `off` switches this path off. The fallback is to read such controllers in the Host with Raw Input (D-044)
Code:        src/Ui/PadRelay.cs, src/Ui.Logic/PadRelayPolicy.cs, src/Core/Input/Input.cs (ReportedPad), src/Platform.Windows/InputGuard.cs

### WV-029: The installed Host prints into the terminal it was started from
Status:      UNVERIFIED-LIVE (CI reads its output through a file, which works)
Risk:        Low
Steps:       1. In Windows Terminal or cmd, run `GameBase.Host.exe --version`, then `GameBase.Host.exe --self-test`.
Expected:    The text appears in that terminal. The prompt may return before the text does, because the installed Host is built without a console window of its own
Assumption:  A program without a console can attach to the one it was started from and write to it
If it fails: Add `> out.txt 2>&1` to the command and read the file. That path is the one CI uses
Code:        src/Platform.Windows/UserNotice.cs (UseParentConsole)

### WV-030: The demo package on a real Mac
Status:      UNVERIFIED-LIVE (VERIFIED-CI on GitHub's macOS 15 runner, Apple Silicon, where nothing is downloaded through a browser)
Risk:        Low
Steps:       1. Download the macOS demo with a browser, unpack it, run `xattr -dr com.apple.quarantine GameBase-demo`, then `GameBase-demo/run-demo.sh`.
Expected:    The demo opens fullscreen and reacts to keyboard and controller
Assumption:  Removing the download mark is enough for programs with an ad-hoc signature on current macOS
If it fails: Say what macOS reported. Building from source ([TRY-IT.md](TRY-IT.md)) avoids the question
Code:        tools/package.sh

## Strict mode and optional features

### WV-080: A strict session runs on its own desktop and leaving it brings yours back
Status:      UNVERIFIED-LIVE (VERIFIED-CI with a dummy game on the Windows runner: the real Host ran its session on a desktop of its own and leaving showed the user's again. Never with Steam, a real game, an overlay or anti-cheat)
Risk:        High
Steps:       1. Read [RECOVERY.md](RECOVERY.md), "Limits", first. 2. Close Epic, GOG Galaxy and other launchers; leave Steam running, with a few windows open on the desktop. 3. In Settings, Safety and recovery, switch Safe mode off and "Strict mode (experimental)" on, leave, and start GameBase again. 4. Look at the top left: "strict mode". 5. Start a Steam game, play a minute, open the quick menu, go back, end the game. 6. Leave to the desktop.
Expected:    3. Your desktop stays on screen for a few seconds, then GameBase appears without a flash. 5. The game starts and has focus; nothing from your desktop appears over it; GameBase is back when the game ends. 6. Your desktop is as it was, with the same windows open, the taskbar there, and Steam running again in the tray
Assumption:  A normal user may create and show a second desktop in the interactive window station; Steam started inside the session shows its games there
If it fails: If the screen is empty and nothing reacts: Ctrl+Alt+Backspace, then Ctrl+Alt+Del and Sign out. Afterwards set `session.strictDesktop` to off in `config.json` and export diagnostics (`strict.*` lines)
Code:        src/Platform.Windows/SessionDesktop.cs, src/Platform.Windows/StrictSession.cs, src/Host/Program.cs

### WV-081: Your desktop comes back when the Host of a strict session dies or freezes
Status:      UNVERIFIED-LIVE (VERIFIED-CI for a killed Host with a dummy game: the Watchdog showed the user's desktop and the game left behind was closed. A frozen Host, and a real game, were never tried)
Risk:        High
Steps:       1. In a strict session, start a game. 2. From another PC or a script that was started before, end the newer of the two `GameBase.Host.exe` processes (`taskkill /f /pid`). 3. Repeat without a game.
Expected:    Your desktop is on screen within a few seconds. With a game: after up to 15 seconds a message names the game as closed. Nothing of GameBase or the game is left in Task Manager. The next start is normal
Assumption:  The Watchdog, on the session's desktop, may put another desktop on screen; a job object reaches everything the session started
If it fails: Ctrl+Alt+Del, Sign out. Export diagnostics after signing in again
Code:        src/Platform.Windows/StrictSession.cs, src/Core/Safety/WatchdogRunner.cs

### WV-082: Steam is moved into a strict session and back
Status:      UNVERIFIED-LIVE (Steam has never run on a test machine)
Risk:        Medium
Steps:       1. With Steam running and a download going, enter a strict session. 2. Look at the Downloads section. 3. Leave. 4. Look at the tray and at Steam's downloads.
Expected:    1. Steam ends within 30 seconds and the session starts. 2. The download goes on inside the session. 4. Steam is in the tray again and the download goes on
Assumption:  `steam.exe -shutdown` ends the running client, also when it is asked from another desktop's process; a client that was running is started again with `-silent`
If it fails: Start Steam by hand. If the session never started, the log line `strict.steam-moved` says whether Steam ended in time
Code:        src/Platform.Windows/StrictSession.cs, src/Platform.Windows/SmallServices.cs (SteamRuntime.Shutdown)

### WV-083: UAC, the lock screen and Ctrl+Alt+Del during a strict session
Status:      UNVERIFIED-LIVE
Risk:        Medium
Steps:       In a strict session: 1. start something that asks for administrator rights and answer the question; 2. press Win+L and sign in again; 3. press Ctrl+Alt+Del, then Cancel; 4. press Ctrl+Alt+Del and choose Task Manager.
Expected:    1 to 3. Afterwards the session is on screen again, by itself or within two seconds (the Host puts its desktop back up to three times, then ends the session where you are). 4. Task Manager may open on your normal desktop, where it can't be seen from the session; this is a known limit
Assumption:  Windows returns to the desktop that was on screen before its own; if it returns to the user's desktop instead, the Host's check brings the session back
If it fails: If you end up on your normal desktop with the session still running in the background, start `GameBase.Host.exe --leave`
Code:        src/Core/Session/SessionEngine.cs (CheckSafety), src/Platform.Windows/SessionDesktop.cs (SessionDesktopShell.State)

### WV-084: A game's own resolution, refresh rate and HDR
Status:      UNVERIFIED-LIVE (that the engine sets a wish at the start of a game and puts the display back at its end, at the end of the session and from the snapshot is VERIFIED-LOCAL in the simulator; setting another listed mode and putting the old one back is VERIFIED-CI on the runner's virtual display; no real game was ever started with one, no real monitor changed its mode, and HDR was never switched)
Risk:        Medium
Steps:       1. In a full session, open an installed game's page, "Collections and settings", and set "Resolution while it runs" to a size other than the desktop's, and "Refresh rate while it runs" to another rate. 2. Start the game. 3. Quit the game. 4. Start it again and leave the session with Ctrl+Alt+Backspace while it runs. 5. On an HDR screen, set "HDR while it runs" to the opposite of what Windows has, and repeat 2 and 3.
Expected:    2. The screen goes black once, briefly, and the game opens at the chosen size and rate. 3. One more black moment, and Home is back at the desktop's own size and rate. 4. The desktop is back at its own size and rate. 5. HDR is switched for the game and back afterwards. Windows' own display settings show the old values at the end in every case
Assumption:  A temporary mode change (without CDS_UPDATEREGISTRY) is enough for a game that starts afterwards, and the UI's borderless window follows the new size by itself
If it fails: If the display stays in the game's mode, start `GameBase.Host.exe --restore`, or sign out and in again: the change is temporary and Windows drops it. Then set the game's rows back to "As it is"
Code:        src/Core/Session/SessionEngine.cs (ApplyGameDisplay, RestoreGameDisplay), src/Platform.Windows/DisplayController.cs, src/Host/HostServer.cs (SetGameDisplay)

### WV-085: The list of sizes and rates matches what the screen can really show
Status:      UNVERIFIED-LIVE
Risk:        Low
Steps:       Open "Resolution while it runs" and "Refresh rate while it runs" for a game and compare with Windows Settings, System, Display, Advanced display.
Expected:    The same sizes, and for the size that is set the same rates, rounded to whole Hz (59.94 shows as 59 or 60). No interlaced modes
Assumption:  EnumDisplaySettings lists only what both the adapter and the monitor support, as its documentation says
If it fails: Nothing is harmed: a mode Windows refuses leaves the display as it is and the game starts. Note which entry was wrong
Code:        src/Platform.Windows/DisplayController.cs (Modes)

### WV-086: Brightness in the quick menu
Status:      UNVERIFIED-LIVE (no test machine has a screen whose brightness a program can set)
Risk:        Low
Steps:       1. On a laptop or handheld: open the quick menu, go to Brightness, press left and right. 2. On a desktop PC with a monitor: look whether the row is there, and if so do the same. 3. Look at `quick.brightness` in the newest `host-*.jsonl` under `%LOCALAPPDATA%\GameBase\logs`.
Expected:    1. The screen gets darker and brighter in steps of ten percent, and Windows' own slider shows the same value. 2. The row is there only if the monitor answers DDC/CI, and then it changes the monitor's own brightness, a little slower. Without an answer there is no row. 3. The log names the route: `wmi` for a built-in panel, `ddc` for a monitor, `none`
Assumption:  A built-in panel answers WmiMonitorBrightness in root\wmi; a monitor that supports DDC/CI answers GetMonitorBrightness
If it fails: Set `quick.brightness` in config.json to `wmi`, `ddc` or `off` and note which screen it was
Code:        src/Platform.Windows/QuickSettings.cs

### WV-087: Wi-Fi and Bluetooth in the quick menu
Status:      UNVERIFIED-LIVE (the test machines have no radios; asking for them there did no harm)
Risk:        Medium
Steps:       1. Open the quick menu, Network. 2. Switch Wi-Fi off and on. 3. Choose Bluetooth, read the question, answer No; then again with Yes while a Bluetooth controller is connected and a keyboard is at hand; switch it on again with the keyboard.
Expected:    1. A row for each radio this PC has, with its state as Windows shows it. 2. Windows' own quick settings show the same change, and the Network row says "No connection" while it is off. 3. No changes nothing. Yes turns Bluetooth off, the controller disconnects, and On brings it back
Assumption:  A desktop program is allowed to switch radios through Windows.Devices.Radios without a question to the user, as Radio.RequestAccessAsync answers
If it fails: Use Windows' own quick settings (Win+A) from the desktop, and set `quick.radios` to `off` in config.json to hide the rows. Note what the log says under `quick.radio-set`
Code:        src/Platform.Windows/QuickSettings.cs (SetRadio), src/Ui.Logic/QuickMenuModel.cs

### WV-088: Choosing a power plan for the session
Status:      UNVERIFIED-LIVE (choosing a plan in the menu and getting the old one back at the end is VERIFIED-LOCAL in the simulator)
Risk:        Low
Steps:       1. In a full session on a PC with more than one power plan (`powercfg /list`), open the quick menu, Power plan, and choose another one. 2. Run `powercfg /getactivescheme` from a remote shell, or look after step 3. 3. Leave to the desktop and run it again.
Expected:    1. The list names the plans as Windows does, with "In use" on the active one. 2. The chosen plan is active. 3. The plan from before the session is active again. On a PC with one plan, and in safe mode, there is no such row
Assumption:  PowerEnumerate lists the same plans as powercfg, and the session's snapshot holds the plan from before
If it fails: `powercfg /setactive SCHEME_BALANCED` puts the usual plan back
Code:        src/Platform.Windows/SmallServices.cs (PowerController.Plans), src/Host/HostServer.cs (SetPowerPlan)

### WV-089: The frame rate of a running game in the quick menu
Status:      UNVERIFIED-LIVE (reading PresentMon's lines and following the game's process are VERIFIED-LOCAL; starting and ending the real PresentMon is VERIFIED-CI. **No reading was ever obtained anywhere real:** on the Windows runner PresentMon sees no frames of any program. No real game was ever measured)
Risk:        Low
Steps:       1. Download PresentMon's console program (`PresentMon-2.x-x64.exe`) from its releases page and put it into `%LOCALAPPDATA%\GameBase\tools` (make the folder). 2. Start a game from GameBase and open the quick menu. 3. If there is no "Frame rate" row, run `GameBase.Host.exe --frames NAME-OF-THE-GAME.exe` from a terminal while the game runs; if that starts but reads nothing, once more with `--read file` at the end. 4. Leave the game and look in Task Manager for PresentMon.
Expected:    2. A row "Frame rate" with a number close to what the game's own counter shows, and "lows" under it or beside it. 3. Either readings every second, or the reason: PresentMon not found, or Windows did not let it listen (then add your account to the group "Performance Log Users" and sign out and in). 4. PresentMon is gone a few seconds after the game
Assumption:  PresentMon sees the game's frames without administrator rights when the account is in "Performance Log Users"; games protected by anti-cheat do not mind a program that only listens to Windows' own events
If it fails: If only `--read file` gives readings, set `perf.presentMonOutput` to `file` in config.json. Otherwise set `perf.frameRate` to `off`. If PresentMon keeps running, end it in Task Manager; `logman stop GameBase.Frames -ets` ends its trace session
Code:        src/Platform.Windows/PresentMonMeter.cs, src/Core/Platform/Frames.cs, src/Core/Session/SessionEngine.cs (WatchFrames)

### WV-090: The processor limit for handhelds and laptops
Status:      UNVERIFIED-LIVE (the limit, a plan change under it, taking it off and the cleanup are VERIFIED-LOCAL in the simulator; making, using and removing the limited copy of a plan is VERIFIED-CI on an administrator account. Never from a normal account, and nothing was ever measured on a handheld)
Risk:        Medium
Steps:       1. Settings, Performance, switch "Processor limit in the quick menu" on, and start the app again in a full session (not safe mode), from a normal account without administrator rights. 2. Open the quick menu, go to "Processor limit" and press left until it says 70 %. 3. From a remote shell run `powercfg /list` and `powercfg /query 8dddab0c-5a2c-4794-943a-37b7050e3444 SUB_PROCESSOR PROCTHROTTLEMAX`; in a game, watch the processor's clock speed or the device's power draw. 4. Leave to the desktop and run `powercfg /list` again.
Expected:    2. The row shows 70 %, the "Power plan" row still names your own plan. 3. A plan "GameBase: processor limited to 70 %" is the active one and its value is 70 on mains and battery; the processor stays clearly below its usual speed and the device draws less. 4. Your plan from before is active and the limited one is no longer listed
Assumption:  A normal account may copy, change and delete power plans (the test machine's account is an administrator); the processor honours "maximum processor state" on mains as well as on battery; a limit of 50 to 90 % is enough to be useful on a handheld
If it fails: `powercfg /setactive SCHEME_BALANCED`, then `powercfg /delete 8dddab0c-5a2c-4794-943a-37b7050e3444`. Switch the setting off again; it is off by default
Code:        src/Core/Session/SessionPower.cs, src/Platform.Windows/SmallServices.cs (PowerController.ActivateLimited), src/Host/HostServer.cs (SetProcessorLimit)

### WV-091: Writing into a launcher's text box with the controller
Status:      UNVERIFIED-LIVE (the whole flow is VERIFIED-LOCAL in the simulator and in a scripted run of the UI; typed text arriving in another program's plain text box is VERIFIED-CI. No real launcher, and no web page inside one, was ever written into)
Risk:        Medium
Steps:       1. Start a game whose launcher asks for a sign-in (EA app, Ubisoft Connect, Battle.net, Rockstar), signed out. 2. When the launcher is in front, move the pointer into the name box with the left stick and click with A. 3. Press the right stick. 4. Write a name with a capital letter, a digit and an @, press Start. 5. Press RB, press the right stick again, write the password, press LB once to hide it, press Start, then Y for Enter.
Expected:    3. The app's keyboard appears, titled "Write for" and the launcher's window name. 4. The launcher is in front again and the name stands in its box exactly as written. 5. RB moves to the password box; the keyboard shows dots and the last four characters after LB; the launcher signs in. Nothing of the text is in `%LOCALAPPDATA%\GameBase\logs`
Assumption:  The launcher's sign-in page (usually a web page inside the launcher) takes Unicode key events from SendInput like typed keys; Windows gives the keyboard back to the box that had it when the launcher's window returns to the front; the launcher does not run as administrator
If it fails: Use a keyboard for that launcher, or sign in once on the desktop and let the launcher remember it. If the text lands in the wrong box, click into the right one first and try again. Tell which launcher it was: `docs/FIXES.md` collects them
Code:        src/Core/Session/SessionEngine.cs (AskForText, TypeText, CheckTyping), src/Platform.Windows/InputGuard.cs (Type), src/Core/Input/PadPointer.cs (TextButton), src/Ui/Main.cs (AskText)

### WV-092: The list of programs that may interrupt, and opening Windows' settings from it
Status:      UNVERIFIED-LIVE (the list, the welcome for the window that opens and the way back are VERIFIED-LOCAL in the simulator and a scripted run of the UI)
Risk:        Low
Steps:       1. With Discord (or the NVIDIA app, OneDrive, Teams) running, open Settings, Focus and interruptions, "Programs that may interrupt". 2. Choose "Xbox Game Bar" and press A. 3. Use the left stick and A in the window that opens, then hold Back + Start. 4. Repeat step 2 in a full session (not safe mode).
Expected:    1. The two Windows entries and each of those programs with "Running now", each with a text that says where it is turned off. 2. Windows' settings open on Gaming, Game Bar, in front of the app. 3. The controller works as a mouse there; Back + Start brings the app's screen back. 4. The same with Explorer closed
Assumption:  The process names in the table are the ones these programs really use; `ms-settings:` pages open without Explorer running; the settings window is not classified as known noise before the welcome reaches it
If it fails: The texts still say where each switch is; open Windows' settings from the desktop. A program that is missing or misnamed: tell which, the table is in `src/Core/Focus/Interrupters.cs`
Code:        src/Core/Focus/Interrupters.cs, src/Host/HostServer.cs (GetInterrupters, OpenInterrupterSettings), src/Core/Session/SessionEngine.cs (WelcomeNextWindow)

## Everything else

### WV-005: Sleep, restart and shut down
Status:      UNVERIFIED-LIVE (the order, session first and the PC afterwards, is VERIFIED-LOCAL; no PC was ever put to sleep or shut down by this program)
Risk:        Medium
Steps:       1. In a full session press Start on the home screen, choose Power, then Sleep. Wake the PC. 2. Choose Power, Restart the PC, then "Yes, restart". 3. After the restart look at the desktop. 4. The same with Shut down, once from the home screen and once from the quick menu over a running game with unsaved progress.
Expected:    1. The PC sleeps and wakes into GameBase as it was. 2. GameBase closes, the desktop comes back, then Windows restarts. 3. The desktop is the normal one: taskbar, power plan, display as before the session. 4. Over a game, Windows shows its own "programs still need to close" screen instead of cutting the game off
Assumption:  A normal user may do all three; `shutdown.exe /s /t 0` without `/f` lets programs object
If it fails: If the desktop was not normal after the restart, run `GameBase.Host.exe --restore` and export diagnostics (`system.power` says whether the desktop was back first)
Code:        src/Host/PowerRequests.cs, src/Platform.Windows/SmallServices.cs (PowerController)

### WV-XXX (number to be given by the build thread): The Guide button opens and closes the quick menu
Status:      UNVERIFIED-LIVE (VERIFIED-LOCAL in the simulator with button events; no real controller has pressed it)
Risk:        Medium
Steps:       1. On the home screen press the button in the middle of the controller, then again. 2. Start a game, press it, then again. 3. Repeat 2 with Steam running and with Steam closed. 4. Say which controller and how it is connected.
Expected:    1. The quick menu opens and closes. 2. It opens over the game and the game is back after the second press. 3. The same; nothing of Steam and no Game Bar comes up, or if one does, it stops after the setting named in EXTRAS.md is changed
Assumption:  The engine reports the Guide button of this controller on Windows, also while another program is in front; Windows or Steam do not swallow it first
If it fails: Hold Back and Start for a moment instead. Export diagnostics after pressing Guide a few times (`input.signal` appears in the Host's log when a press arrived) and say what came up instead
Code:        src/Ui/PadRelay.cs, src/Core/Input/Input.cs (HoldDetector), src/Ui/Main.cs (ReadInput)

### WV-018: A diagnostics export from a real PC holds no names and no secrets
Status:      UNVERIFIED-LIVE (VERIFIED-CI on Windows Server 2025 with a made-up log)
Risk:        Low
Steps:       1. After a few sessions, run `GameBase.Host.exe --export-diagnostics`. 2. Open the zip file and search it for your user name, your PC's name and your Steam key.
Expected:    None of the three is found. `README.txt` lists every file. `system.json` names the right Windows build, processor and graphics card
Assumption:  Names only appear in the forms the scrubber knows: as whole words, and as the user part of profile paths
If it fails: Don't share the file. Report which text slipped through and where
Code:        src/Core/Diagnostics/Scrubber.cs, src/Core/Diagnostics/DiagnosticsExport.cs
