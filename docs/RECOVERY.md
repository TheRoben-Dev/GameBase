# Getting the desktop back

A session closes Explorer, so the taskbar and desktop icons are gone while it runs. They come back when the session ends. This page is for the case that they don't.

## From inside a session

- Press **Ctrl+Alt+Backspace**, or
- hold **Back+Start** (View+Menu on an Xbox controller) for 3 seconds.

Both are handled by the Host itself, so they work when the UI or the game is frozen. If the Host is frozen too, the Watchdog restores the desktop after 20 seconds.

The screen says "Leaving to the desktop" as soon as leaving was asked for, whichever way. If "Exit to desktop" in a menu is not answered within 3 seconds, the screen names these two ways itself. If neither does anything: end `GameBase.Host.exe` in Task Manager (Ctrl+Shift+Esc), and the Watchdog puts the desktop back within about 5 seconds.

## By hand, with nothing installed

1. Press **Ctrl+Shift+Esc**. Task Manager opens.
2. Choose **Run new task**.
3. Type `explorer.exe` and press Enter.

This always works, because Task Manager does not depend on Explorer.

## From another window or a script

```
GameBase.Host.exe --leave
```

This asks a running session to end as if you had left it yourself, and waits until it has. The exit code is 0 when a session ended and 1 when none was running.

An installed copy is in `%LOCALAPPDATA%\GameBase.App\current`. Open a terminal there, or give the full path.

## With the restore command

Run either of these, from Task Manager's **Run new task** or from a terminal:

```
GameBase.Host.exe --restore
GameBase.Watchdog.exe --restore
```

Both put back the display mode, HDR state and power plan from before the session, start Explorer if it is missing, and show the taskbar. Running them twice does no harm. If a session is still running, it notices and stops changing the system.

The Watchdog variant has no other dependencies, so it works even when the Host is broken. It prints nothing; its exit code is 0 when the desktop is back.

## What happens automatically

| Situation | Result |
|---|---|
| You exit the session | The Host asks the Watchdog to restore everything, then ends |
| The Host crashes or is killed | The Watchdog notices at once and restores everything |
| The Host freezes | The Watchdog waits 20 seconds for a sign of life, restores everything and ends the Host |
| The Watchdog crashes | The Host starts a new one. If that fails, the Host restores everything itself and the session goes on without closing Explorer |
| The PC loses power or Windows is shut down in a session | The next start restores what is left, before anything else |
| The UI crashes | Nothing changes for the system. The game keeps running |
| In strict mode: any of the above | The same, and first of all your own desktop is put back on screen. The copy of the Host that waits on your desktop does this too, as the third after the Host of the session and its Watchdog |

Display mode changes made by a session are temporary for Windows, so a restart undoes them by itself.

## Safe mode

```
GameBase.Host.exe --safe-mode
```

In safe mode a session never closes Explorer and never changes a system setting. **Every installation runs in safe mode until the full session is chosen**, in the first-time setup or under Settings, Safety and recovery. `--full` asks for the full session once, `--safe-mode` for safe mode once. The choice is the flag `session.safeMode` in `config.json`, with `on` or `off`:

```json
{ "flags": { "session.safeMode": "on" } }
```

## Checking a PC without changing it

```
GameBase.Host.exe --self-test
GameBase.Host.exe --self-test --with-explorer
```

The first prints pass, fail or skipped for each system feature and changes nothing. The second also closes Explorer once and brings it back, guarded by the Watchdog like a real session.

## Sending diagnostics

```
GameBase.Host.exe --export-diagnostics
```

This writes one zip file into `%LOCALAPPDATA%\GameBase\exports` and lists what is in it: logs, focus timelines, your settings, the Windows build and a hardware summary. User name, PC name and anything that looks like a key or token are removed. Nothing is sent anywhere; the file stays on your disk until you share it.

## Limits

- Don't run the Host as administrator. A desktop started from an administrator process would itself run as administrator. The Host detects this, leaves Explorer alone and says so.
- In strict mode (experimental, off by default) the session is on a Windows desktop of its own. If its screen ever stays up with nothing on it: press Ctrl+Alt+Del and choose **Sign out**, which ends everything on it. The restore command also puts your desktop back on screen, from wherever it is run. A game that is still running when the Host crashes in strict mode is closed, because nobody could reach it any more.
- The app never writes `Winlogon\Shell` or any other value that Windows needs to start. A restart always brings the normal desktop.
