# Decisions

Newest last. Each entry says what was chosen and why.

**D-001 · The name is one MSBuild property.** `ProductName` in `Directory.Build.props` feeds executable names, data folders, pipe names and UI text. Namespaces use a neutral `App.*`, so a rename never touches code.

**D-002 · One transport: .NET named pipes.** .NET implements them with Unix sockets on macOS and Linux, so there is no second transport to maintain. `PipeOptions.CurrentUserOnly` restricts both ends to the same user.

**D-003 · JSON messages with a length prefix.** Easy to read in logs and to extend. Traffic is tiny, so a binary format would gain nothing. Serialization is source-generated.

**D-004 · One single-threaded session engine with an injected clock.** Focus bugs are timing bugs. With one owner thread and manual time, every scenario is deterministic, and a minute-long launch tests in milliseconds.

**D-005 · Exit detection combines processes and Steam's `RunningAppID`.** Either one keeps a game alive, but Steam's value alone is only trusted for 10 seconds after the last process ended, because it can go stale. Switch: `focus.exitDetection`.

**D-006 · The UI takes focus as soon as the last game process ends,** while the 2-second restart grace period still runs. If the game restarts itself, it gets focus back. Waiting first would show an empty desktop.

**D-007 · Unknown windows are sent behind, never hidden,** and always listed under Needs attention. After 4 attempts in 5 seconds the guard gives up and leaves the window in front.

**D-008 · Real sessions stay disabled until the Watchdog exists** (milestone 2). The host refuses to start without `--simulate`, because priority 1 is that the user always gets the desktop back.

**D-009 · Own small JSON Lines logger.** It is about 60 lines, writes one format from every process, and avoids a logging framework in the Watchdog.

**D-010 · The `uiaccess` focus method is used only when the helper is ready.** The method order always contains it, and the log shows which methods were really tried. See D-022 for the helper itself.

**D-011 · The Watchdog is driven over its standard input.** The Host starts it and sends one-word commands; it answers with one JSON line. A closed pipe is the crash signal, with the Host's process handle and a heartbeat as second and third signal. No named pipe means nothing else on the PC can talk to it. It takes no paths and no command lines.

**D-012 · The Watchdog owns closing and restoring Explorer.** Restart Manager can only restart what its own session shut down, so the process that survives a Host crash must be the one that holds that session.

**D-013 · The snapshot file means "a restore is owed".** It is written before anything changes and deleted once the shell is back. Every start of the Host restores a leftover file first. Deleting it from outside (the restore command does) tells a running session to stop changing the system.

**D-014 · A frozen Host is ended by the Watchdog** after 20 seconds without a heartbeat (`watchdog.heartbeatTimeoutMs`). The exit shortcuts live in the Host, so a frozen Host would otherwise leave no way out. Ending it also closes the UI's connection, so the UI can quit.

**D-015 · A Host crash ends the session; nothing restarts the Host.** The desktop comes back and the game keeps running on it. Restarting into a half-known state would put priority 1 at risk for little gain.

**D-016 · "Elevated" means holding the elevated half of a UAC split token.** Then the Host leaves Explorer alone, and the restore command starts Explorer through a scheduled task with run level "limited". An account without a split token (standard user, or UAC off) has the same rights as its desktop and is treated normally.

**D-017 · Explorer returning is closed again at most 3 times per game** (`explorer.recloseLimit`), then only the taskbar is hidden. A new launch gets a new allowance.

**D-018 · The simulator keeps its own snapshot file,** so a real Host can never "restore" simulated display or power values.

**D-019 · A real session ends the Host.** One run of the Host is one session, which keeps start-up state simple: every start begins from a restored system.

**D-020 · An unknown fullscreen window of a newly started program is taken for the game** while a game starts or runs (`focus.adoptFullscreen`). Some games can't be tied to their launch, and pushing their window behind would look like a game that never starts. Known launchers are classified by rules first, so they are never adopted. A wrong adoption costs one visible window; a missed game costs the whole session.

**D-021 · The Host owns three inputs, and they work without the UI.** Ctrl+Alt+Backspace exits (a registered hotkey, with the keyboard hook as second path). Back+Start held for 3 seconds exits, held for 0.6 seconds opens the quick menu. The Windows key alone opens the quick menu, because it is blocked anyway and is the key people press to "get out". All are flags. Ctrl+Shift+Esc is never blocked.

**D-022 · The focus helper is a pipe client with two requests.** The Host opens a pipe for the current user under a fresh random name and starts the helper through the shell, which is the only way Windows starts a uiAccess program. The helper connects, answers `ping` and `focus <handle>`, and ends when the pipe closes. It has more rights than the Host, so it accepts nothing else: no paths, no command lines. It is built always and works only from a signed copy under Program Files; everywhere else Windows refuses to start it and the Host goes on without it.

**D-023 · A recorded timeline is replayed in two ways.** The quick one re-runs the rules and the refocus limit on each record, which shows what a rule or flag change would have done. The full one plays the session back in the simulator: the same windows come to the front at the same times and the real engine reacts. A recording says what happened, not why, so the simulator replay rebuilds the rest: it launches a game when records start naming one, opens the quick menu when the recorded state says so, repeats the user's recorded choices, and takes "the UI stayed in front during a game" to mean that the game's window was gone. Both run as regression tests over every stored timeline.

**D-024 · The diagnostics export reads a fixed list of files,** never a folder: config, window rules, a leftover snapshot, and `*.jsonl` in the log folder. Text is cleaned by pattern (profile paths, user and PC name, account identifiers, mail addresses, anything shaped like a key or token) and by value (every stored secret is cut out wherever it appears). Window titles stay, because focus problems can't be diagnosed without them; the export's README says so. The Host picks the file's place when the UI asks, so a request can't name a path.

**D-025 · Focus is checked on a timer as well as on events** (`focus.pollMs`, 500 ms). Windows can drop events, and a game window that comes back without taking focus sends none.

**D-026 · A launcher window that keeps waiting during a launch is brought to the front by the Host** (`launch.surfaceWindows`, after `launch.surfaceAfterMs`, 3 seconds). The owner asked that a game's launcher can never leave them locked behind the splash. The wait keeps passing status windows out of sight, which is the "uninterrupted" half of the same goal. Only unknown windows and windows of rules marked as launchers qualify, so an overlay or updater can't use this to get in front. Windows that open without focus are watched too, because Windows does not let a background program put its window in front.

**D-027 · The controller becomes a mouse while a window that is not the game needs the user** (`input.pointerAuto`, switch by hand with Back + right stick click). Without it, a surfaced launcher would still mean getting up for a mouse. The pointer logic is plain arithmetic in Core and is unit tested; the Windows side sends ordinary system input. It never targets a process, and it is off whenever the game or the UI is in front unless the user switched it on. The pointer is moved by setting its position, because sent movement passes through the user's mouse acceleration; `input.pointerMove` selects the other way.

## Dependencies

| Package | Used by | Why |
|---|---|---|
| Microsoft.Windows.CsWin32 | Platform.Windows, build only | Generates Win32 bindings from Microsoft's metadata |
| System.Security.Cryptography.ProtectedData | Platform.Windows | DPAPI for secrets |
| xunit.v3 | Tests | Supports skipping at run time with a reason |

## Open for the owner

No license has been chosen for this repository yet. That matters before the first public release, not before.

A code-signing certificate costs money and is needed for two things: the optional focus helper only works from a signed release (D-022), and unsigned installers trigger a SmartScreen warning. The app works without both. Nothing is bought or assumed until you decide.
