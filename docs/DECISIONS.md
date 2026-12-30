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

**D-028 · The UI is one scene that draws itself.** Godot's layout containers and themes are not used for the screens. Every element is placed each frame from a few springs, so any motion can be interrupted and keeps its speed, and nothing is ever swapped out with a cut. The renderer is Godot's Compatibility renderer: the UI is flat 2D, it starts fastest, and it runs on the widest range of graphics hardware (on Windows through ANGLE when the OpenGL driver is weak).

**D-029 · The home row starts at the left edge, holds the focus in the middle, and ends at the right edge.** A focus that always sits in the middle leaves half the screen empty at both ends of the row. The rule is in `ShelfModel.AnchorX` and unit tested for every focus position.

**D-030 · The simulator's covers, backgrounds and sounds are made by code.** `CoverPainter` and `SoundSynth` produce them from the game's id, so the demo needs no artwork from anyone else and looks the same on every start. Real covers arrive with the stores.

**D-031 · A launch starts moving in the frame the button is pressed.** The UI does not wait for the Host's answer. If the Host refuses, the same spring turns around and a line says why. Waiting for an answer first would cost at least a frame on every launch to save an unusual case a short motion.

**D-032 · While a game runs, the UI stops drawing.** The render loop is switched off, the main loop sleeps 50 ms between looks at the Host's messages, and all images except the running game's two are released. Measured on Linux without a graphics card: under 2% of one slow core, most of it outside the UI's own loop. The picture is back in the frame the session leaves the game, because the splash image was kept.

**D-033 · First-use costs are paid before anything moves.** Every text style and shader is drawn once, nearly invisible, in the first four frames, and a new image reaches the graphics card at most once per frame. Without this the first launch stumbled by 10 to 20 ms.

**D-034 · The Host starts the UI and keeps it running.** A UI that ends during a session is started again after 0.25, 0.5, 1 and 2 seconds. The fifth end within a minute ends the session instead: the desktop comes back, the Host exits with code 4, and a plain message window says so. A session nobody can see must not go on. The restart rule is `UiRestartPolicy`; `UiSupervisorTests` run it with real programs on all three systems.

**D-035 · Installer and updates are made with Velopack.** It builds the Windows installer on Linux, installs per user without an administrator prompt, updates with small difference packages, and its .NET library fits into the Host in a few lines. Considered: Inno Setup (no updater, builds only on Windows), MSIX (needs a certificate to install at all), and writing our own (the riskiest kind of code to leave untested on real PCs). The package id is `GameBase.App`, so the program lives in `%LOCALAPPDATA%\GameBase.App` and its data stays in `%LOCALAPPDATA%\GameBase`. Every program in the package brings its own .NET. The focus helper is not in it: it needs a signed copy under Program Files (D-022), which a per-user installation can't provide. The installer starts the program when it is done; before 1.0 that is a safe-mode session.

**D-036 · Updates wait for a yes, and install only after the session.** This was not in the original brief; the owner asked for it. The brief says nothing leaves the PC unless the user sends it, so the UI asks once, on the home screen, whether to look for new versions (`update.check`: `ask`, `on`, `off`). Until the answer is yes, no request is made. With a yes, the Host asks GitHub's release list at start, downloads a newer version in the background, and hands it over for installation only when the Host ends, with the desktop back. It never installs during a session and never restarts the program. Velopack compares each download with the SHA-256 checksum and size in the release list and refuses a mismatch; on top of that the Host takes nothing that is not newer than what is installed. What this does not protect against: someone who can publish releases in the repository can publish an update. Signed releases would close that gap and need a certificate (see Open for the owner). `update.source` points the updater at another repository or a folder, for tests and forks.

**D-037 · Before 1.0, a session starts in safe mode unless asked otherwise.** Nothing here has run on a real gaming PC yet, so a preview leaves Explorer and the system's settings alone by default: the UI covers the desktop, and the guard for focus and keys still runs. `--full`, or `"session.safeMode": "off"` in `config.json`, gives the session the finished program will have. The UI shows "safe mode" next to the name. From 1.0 the default flips; the test that pins this rule says so.

**D-038 · The demo is the simulator.** `--demo` runs the simulated Windows with its 240 made-up games on its own pipe, with the same UI. An installation without games offers it on the empty home screen: the Host ends its session, puts the desktop back and starts itself again as the demo. The demo is also what the macOS and Linux packages contain.

**D-039 · Godot repeats the product name in two places.** `project.godot` carries it as the window's first title and as the name of the UI's cache folder, because Godot reads both before any of our code runs. A unit test compares them with `Directory.Build.props`, so a rename can't leave them behind. Godot also wants the project file, the solution file and the assembly to share a name, which is why all three are plain `Ui`.

**D-040 · Uninstalling removes exactly what the program wrote.** The data folder can be moved with `GAMEBASE_HOME`, possibly to a place it shares. So the uninstall deletes the files and folders the program itself creates (`AppPaths.Owned`, with a test that every path the code names is on the list) and removes the folder only if nothing else is left. Before that it restores the desktop if a session's snapshot is still there. One file is not ours: Velopack's tool writes its own log to `%LOCALAPPDATA%\velopack` and is still writing while the uninstall runs, so a fixed command started from the Windows folder deletes that one file ten seconds later. CI checks that it is gone.

**D-041 · Every version is published by itself.** The owner chose this on 2026-12-30. A version goes out when CI has passed on `main` for a commit (which includes installing, updating and uninstalling the very packages on a Windows runner), `docs/releases/v1.2.3.md` holds its notes, and it was not published before (`.github/workflows/release.yml`). So a release is made by raising `<Version>` in `Directory.Build.props` and writing the notes. "Passed" is judged job by job: packaging, the Windows tests, the install test and the Linux tests must have succeeded and nothing may have failed. GitHub's macOS runners were not to be had for two releases in a row and their jobs were cancelled after 15 minutes of waiting. The macOS checks (portable tests and the demo package) therefore run in their own workflow after CI (`macos.yml`), and a Windows release does not wait for them. A release must be tagged at the head of `main`: GitHub refuses a workflow's token a tag on an older commit whose workflow files differ from the ones in force. Versions below 1.0 are published as pre-releases, and the program looks among pre-releases for as long as it is one itself.

**D-042 · The app is called GameBase.** The owner said so on 2026-12-30, after the first preview had gone out under the placeholder name GameMode. The name changes in `Directory.Build.props` and everything follows: programs, data folders (`%LOCALAPPDATA%\GameBase`), pipe names, the installer's product (`GameBase.App`). The installer treats another product name as another program, so a copy of GameMode 0.1.0 cannot update to GameBase. Instead, GameBase takes over that copy's settings when it is installed and then asks that copy's own uninstaller to remove it (`Installed.ReplaceFormerProduct`). CI installs the real 0.1.0 from the releases page first and checks exactly this. The updater does not compare product names either: it takes the highest version in the list it reads. So GameBase publishes its list under another name (`UpdateChannel` `win-x64` instead of `win`), which the old copy never reads. This is the one place where the former name stays in the code. Remove it and the CI step once nobody can still have 0.1.0.

**D-043 · The UI names its own inputs.** Godot's built-in `ui_accept` and `ui_cancel` know keys only; of the built-in actions, only the directions include the D-pad and the stick (checked on 4.8 by listing the input map). The first preview relied on them, so A, B and Start did nothing on any controller, which the owner found on a real PC. `src/Ui/Controls.cs` now defines every action the UI uses, with keys and controller buttons, listening to all controllers. Buttons are named by position, so A is the lower face button on every brand. The scripted run `pad` hands the engine real controller events and goes through the whole UI with them; the earlier scripted runs entered below the input mapping, which is why they could not catch this.

**D-044 · Controllers that are not XInput devices reach the Host through the UI.** The owner asked on 2026-12-30 for the most common controller protocols to work, so that a new controller brings no surprises. The Host reads XInput itself, which covers Xbox controllers and the many others that present themselves as one. For the rest (PlayStation, Switch Pro, controllers in their own modes) Windows offers no ready mapping of buttons: each model numbers them differently. Godot 4.8 reads controllers through SDL 3 with its controller database, knows these models, and tells which controllers are XInput devices (`xinput_index` in `Input.get_joy_info`, see `drivers/sdl/joypad_sdl.cpp`). So the UI reports the state of every controller that is not an XInput device to the Host (`reportPad`), also while idle behind a game, and the Host counts it for the held combination and the pointer (`ReportedPad`, `input.reportedPads`). Alternatives looked at: Raw Input with HID parsing in the Host would not depend on the UI, but needs a button table per model, which is what SDL's database already is; Windows.Gaming.Input has no mapping for such controllers either. What this costs: these controllers depend on the UI's program being alive, which XInput controllers and the keyboard never do. If the engine turns out not to see such controllers while a game has the focus (WV-031), Raw Input in the Host is the fallback.

## Dependencies

| Package | Used by | Why |
|---|---|---|
| Microsoft.Windows.CsWin32 | Platform.Windows, build only | Generates Win32 bindings from Microsoft's metadata |
| System.Security.Cryptography.ProtectedData | Platform.Windows | DPAPI for secrets |
| xunit.v3 | Tests | Supports skipping at run time with a reason |
| Godot 4.8 (.NET) and Godot.NET.Sdk | Ui | The engine the brief asks for |
| Velopack | Host on Windows, and `vpk` at packaging time | Installer and updater (D-035) |

## Open for the owner

No license has been chosen for this repository yet. That matters before the first public release, not before.

A code-signing certificate costs money and is needed for three things: the optional focus helper only works from a signed release (D-022), unsigned installers trigger a SmartScreen warning ("Windows protected your PC", then **More info**, **Run anyway**), and signed releases would let the updater check who made an update, not only that it arrived intact (D-036). The app works without all three. Nothing is bought or assumed until you decide.

Previews are published as GitHub pre-releases of this repository, which is public. Anyone can download them.
