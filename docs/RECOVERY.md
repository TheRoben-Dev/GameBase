# Getting the desktop back

A session closes Explorer, so the taskbar and desktop icons are gone while it runs. They come back when the session ends. This page is for the case that they don't.

## By hand, with nothing installed

1. Press **Ctrl+Shift+Esc**. Task Manager opens.
2. Choose **Run new task**.
3. Type `explorer.exe` and press Enter.

This always works, because Task Manager does not depend on Explorer.

## With the restore command

Run either of these, from Task Manager's **Run new task** or from a terminal:

```
GameMode.Host.exe --restore
GameMode.Watchdog.exe --restore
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

Display mode changes made by a session are temporary for Windows, so a restart undoes them by itself.

## Safe mode

```
GameMode.Host.exe --safe-mode
```

In safe mode a session never closes Explorer and never changes a system setting. Use it for a first try on a new PC. The same can be set for good in `config.json`:

```json
{ "flags": { "session.safeMode": "on" } }
```

## Checking a PC without changing it

```
GameMode.Host.exe --self-test
GameMode.Host.exe --self-test --with-explorer
```

The first prints pass, fail or skipped for each system feature and changes nothing. The second also closes Explorer once and brings it back, guarded by the Watchdog like a real session.

## Limits

- Don't run the Host as administrator. A desktop started from an administrator process would itself run as administrator. The Host detects this, leaves Explorer alone and says so.
- The app never writes `Winlogon\Shell` or any other value that Windows needs to start. A restart always brings the normal desktop.
