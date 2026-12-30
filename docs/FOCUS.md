# Focus system

The game holds focus while it runs, and the UI takes focus the moment the game is gone. This page says how that works, how to tune it without rebuilding, and where its limits are.

Everything here is decided in `src/Core`, which knows nothing about Windows. The same code runs against the simulator in tests and against real Windows in a session.

## Prevention comes first

| Measure | Where | Switch |
|---|---|---|
| Explorer is closed, so the taskbar, Start and notifications are gone | Watchdog | `explorer.closeMethod`, `--safe-mode` |
| The Windows key, Alt+Tab, Alt+Esc and Ctrl+Esc never reach Windows | `InputGuard` (low-level keyboard hook, in the Host only) | `input.blockKeys` |
| The UI window sits directly behind the game, so Windows falls back to it when the game closes | `SessionEngine` | always on |
| Launchers are started silently | store providers, milestone 5 | |

Ctrl+Shift+Esc (Task Manager) is never blocked. It is the manual way back to the desktop.

## The guard

The Host listens for foreground changes from outside all other processes (`SetWinEventHook`, out of context). Nothing is injected into a game. Every window that comes to the front is classified, and the class decides the action:

| Class | Meaning | Action |
|---|---|---|
| Own | The UI | Allowed. While a game runs, focus is handed on to the game |
| Game | A window of the game's processes | Allowed, and the UI is placed directly behind it |
| Required | Login, EULA, anti-cheat, cloud-sync conflict, crash report | Left in front, and listed under **Needs attention** |
| Noise | Known launcher and updater windows | Sent behind without activating it, then the game or UI gets focus back |
| Unknown | No rule matches | Same as noise, and always listed under **Needs attention** |

No window is ever closed, hidden or killed. A hidden required dialog would look like a frozen game.

If a window takes focus back more than `focus.refocusLimit` times (4) within `focus.refocusPeriodMs` (5 seconds), the guard stops and leaves it in front. The user then decides in **Needs attention**. The same limit applies when a game keeps handing focus to the UI: the session then opens the quick menu instead of fighting.

Focus events can get lost. Every `focus.pollMs` (500 ms) the engine looks at the foreground window itself and treats a change it was not told about like an event.

## Which window is the game

1. Processes in the launch's job object, or descendants of the process that was started.
2. Processes whose program file lies in the game's install folder. This finds games that a launcher starts and then leaves.
3. A fullscreen window of a program that started after the launch and that no rule knows (`focus.adoptFullscreen`). This finds games that live in another launcher's folder and are started by a service. The timeline shows these as rule `adopted-fullscreen`.

Known helper programs such as crash reporters never count as the game.

## Rules

Built-in rules are in [`src/Core/Focus/window-rules.json`](../src/Core/Focus/window-rules.json). To change or add rules, create `window-rules.json` in the data folder (`%LOCALAPPDATA%\GameMode`). Your rules are read first, so they win.

```json
[
  { "id": "my-chat-app", "class": "Noise", "process": "^mychat$" },
  { "id": "launcher-login", "class": "Required", "process": "^somelauncher$", "title": "sign in|log in" },
  { "id": "one-game-only", "class": "Required", "process": "^setup$", "games": ["steam:12345"] }
]
```

- `process`, `windowClass` and `title` are case-insensitive regular expressions. All that are given must match.
- `class` is `Required`, `Noise` or `Game`.
- Rules with `games` apply to those games only and are checked before all others.
- Patterns run on an engine that can't stall, which in return has no lookarounds or backreferences. A rule that can't be used is skipped and named in the log.

## Taking focus

Windows often refuses to let a background program set the foreground window. The guard tries these in the order of `focus.takeMethods` and logs which one worked:

| Method | How | Limit |
|---|---|---|
| `direct` | `SetForegroundWindow` | Only works when Windows currently allows it for the Host |
| `uiaccess` | The optional focus helper makes the call | Needs a signed copy under Program Files, see below |
| `input` | An empty mouse event makes the Host "the process that received the last input", then the call | No effect while a window with higher rights is in front |
| `attach` | Shares input state with the foreground thread for a moment, then the call | Can stall briefly if that thread hangs, so it comes last |

Remove a method from the list to turn it off.

### The focus helper

`GameMode.FocusHelper.exe` asks Windows for `uiAccess`, which includes the right to set the foreground window at any time. Windows only grants it to a program that is **signed with a certificate the PC trusts** and **installed in a protected folder** such as Program Files. Anywhere else Windows refuses to start it, the Host logs that and uses the other methods.

So the helper is optional by nature: a portable copy never has it, and an installed copy has it only when the release is signed. A code-signing certificate costs money, which makes this the owner's decision (see [DECISIONS.md](DECISIONS.md)).

The helper connects to a pipe that only the current user can open and understands exactly two requests: `ping`, and `focus` with a window handle. It takes no paths and no commands.

## The Host's own input

These work whatever has focus and whatever the UI is doing, because the Host handles them itself.

| Input | Effect | Switch |
|---|---|---|
| **Ctrl+Alt+Backspace** | Exit to the desktop, now | `input.exitShortcut` |
| Hold **Back+Start** (View+Menu) for 3 seconds | Exit to the desktop, now | `input.combo`, `input.exitHoldMs` |
| Hold **Back+Start** for 0.6 seconds | Open or close the quick menu | `input.menuHoldMs` |
| **Windows key** alone | Open or close the quick menu | `input.blockKeys` |

The exit shortcut is a registered hotkey. If another program already holds that shortcut, the keyboard hook catches it instead, and `--self-test` says so. Controllers are read with XInput.

## Timeline and replay

Every foreground change is recorded in `logs/focus-<session>.jsonl`: time, session state, program, window class and title, the class and rule that matched, the action, the method that took focus back and how long it took.

A recorded timeline can be run through the current rules and settings again, on any system:

```sh
GameMode.Host --replay focus-abc123.jsonl
GameMode.Host --replay focus-abc123.jsonl --rules my-window-rules.json

GameMode.Host --replay focus-abc123.jsonl --in-simulator
```

Each line that would be decided differently now is marked with `!`, and the exit code is 5 when there is one. This is how a change is checked against a session that really happened, without a Windows PC.

- Without `--in-simulator` only the rules and the refocus limit are run again. That is fast and answers "what would this rule change have done".
- With `--in-simulator` the session is played back in a simulated Windows: the same windows come to the front at the same times, and the whole session engine reacts, including game detection, adoption and the quick menu.

Timelines under `tests/Timelines` are regression tests. The simulator's scripted sessions must still produce exactly the stored timelines, and every stored timeline must replay to the same decisions both ways. A timeline from a real PC goes into `tests/Timelines/recorded` and is replayed from then on.

## Known limits

- **UAC and Ctrl+Alt+Del can't be suppressed.** UAC prompts appear on Windows' secure desktop, and Ctrl+Alt+Del is reserved by Windows. Both interrupt a game, and no program may prevent that. Win+L (lock) is handled by Windows before any program sees it as well.
- **Games running as administrator can't be fully managed.** The Host runs with normal rights, on purpose. For an administrator game it can see the window and follow it, but it can't read the program's path or start time, can't ask it to close, and the `input` and `attach` methods are not expected to work against it. Windows also keeps a normal program's keyboard hook away from such a window, so key blocking and the Windows-key menu are not expected to work while it has focus. The UI shows a notice (`game-elevated`). The signed focus helper narrows this gap for focus only.
- **Overlays are unreliable over exclusive fullscreen.** The quick menu can open over a borderless game without disturbing it. Over exclusive fullscreen, bringing any other window to the front makes the game give up the screen, and some games minimize or take seconds to come back.
- **A focus steal is corrected, not prevented.** A window that slips through prevention is in front for a moment before it is sent behind. In exclusive fullscreen that moment can be enough to minimize the game. The guard restores a minimized game window when it gives focus back.
- **Games that read the keyboard at a low level** still see the Windows key and Alt+Tab being pressed. Blocking keeps the keys from Windows, not from the game.
- **Key blocking depends on a hook that Windows can remove** when the Host answers too slowly. The Host installs it again every 30 seconds, so a gap can exist for that long.
- **Controllers that are not XInput devices** can't give the hold combination. The keyboard shortcut always works.
- **Adoption can be wrong.** A fullscreen window of an unrelated new program would be taken for the game. Give that program a `Noise` rule, or turn `focus.adoptFullscreen` off.

Everything on this page that has not run on a real PC has an entry in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md).
