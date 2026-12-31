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

### Windows the user asked for

Some windows of a known program are wanted: Steam's chat after "Chat" on the Friends page, its store page, the community hub, the Workshop, its downloads and its friends list. A rule calls Steam's windows noise, and Windows lets no program in the background put its window in front, so such a window would either be sent behind or never show at all. When the UI asks Steam for one of them, the Host invites that program (`SessionEngine.InviteWindow`, D-086):

- For 15 seconds a real window of that program that comes to the front stays there (`focus.invited`, how `front`), and for three more seconds whatever it shows right after.
- One that opened behind our screen is fetched at the focus poll: a new window first; after a second and a half one whose title holds what was asked for (a friend's name), then the window fetched the last time, then the only one there is. If none of this tells which window is meant, nothing is fetched.
- A window that the same program opens while an invited one is in front stays too, however much later (how `from-invited`): the user clicked a friend in Steam's list, or a link in a chat.
- Only at the home screen and in the menu. During a launch and over a game nothing changes.

An invited window is treated like one the user chose under **Needs attention**: the controller is its pointer, pressing the right stick in opens the keyboard to write into it, the menu button leads back, and when it closes the home screen has the keyboard again. A window of Steam's that comes in front by itself while our own screen is in front is sent behind as before.

## Launchers that wait

Some games open a launcher of their own first, and it waits: for a Play button, an update notice, a choice between versions. Sent behind the splash, nobody would see it and the launch would hang. So while a game starts and has no window yet, launcher windows get different treatment:

1. A window of a known launcher (rules marked `"launcher": true`) or of a program no rule knows is a candidate. Overlays, updaters and other plain noise never are.
2. If it takes focus, it goes behind the splash at first, like any interruption. If it opens in the background, which is what Windows makes a program do that is not in front, it is noted as well.
3. If it is still there after `launch.surfaceAfterMs` (3 seconds), it waits for the user. The Host brings it to the front and leaves it there. Status windows that pass by are gone before that and are never seen.
4. From then on, the next windows of that launch come through at once, because the user is in the middle of dealing with a launcher.
5. A `Required` dialog that opens in the background gets the screen immediately.
6. When the game's own window shows, launcher windows are ordinary noise again.

The session reports `launcher-window` while this is going on, so the UI can explain what is on screen. The timeline shows these decisions as `launcher-surfaced`. `launch.surfaceWindows` turns the behavior off, and `launch.surfaceAfterMs` set to 0 lets candidates through without the wait. After `launch.timeoutMs` (45 seconds) the UI still offers **Keep waiting**, **Show windows** and **Cancel**, as a last way out.

A launcher that belongs to the game itself (started by it, or in its install folder) counts as the game and is in front anyway.

### The controller as a mouse

A launcher wants a mouse, and the user holds a controller. While a window that is neither the UI nor the game is deliberately left in front, such as a launcher that waits, a required dialog or a window the user chose to show, the Host turns the controller into a mouse:

| Control | Does |
|---|---|
| Left stick | Moves the pointer. Small movements are fine, a full push is fast |
| **A** | Left mouse button. Hold it to drag |
| **X** | Right mouse button |
| Right stick | Scrolls |
| D-pad | Arrow keys |
| **B** / **Y** | Escape / Enter |
| **LB** / **RB** | Backspace / Tab |
| Right stick click | The on-screen keyboard, to write into the window |

**Back + right stick click** switches the mode on or off by hand (`input.pointerCombo`). That is how to use it on a launcher that counts as part of the game, where the Host can't know that a mouse is needed. Switching it off on a window keeps it off for that window. `input.pointerAuto` turns the automatic part off.

**At home, the keyboard belongs to what you see.** Since 1.0.1 the Host also watches the keyboard while no game runs. A window that cannot be seen (minimized, beyond every screen, or a few pixels small) does not keep it at the home screen or in the menu: the UI gets it back, and until it has it, the UI listens to the controller regardless. Such a window is not hidden or closed, and the controller is not turned into a mouse for it. A window you can see keeps the keyboard, as described above. The log says `focus.take` with the reason (`unseen`, `guard-again`, `front-gone`, `nothing-focused`).

**Keys that are really controller buttons.** Steam, while it runs, sends keys for controller buttons to programs that are not Steam games. The UI ignores a key that arrives with a controller button (D-080).

**Back to our own screen.** At home, with another program's window in front (Steam's downloads, a page of Windows' settings that was opened from Settings), holding Back + Start for the menu brings the app's own screen back. The other window stays open behind it.

**Writing with the controller.** A launcher that asks for a name, a password or a code has no keyboard for a controller. Click into its text box with **A**, then press the right stick (alone, not together with Back). The app's own keyboard comes up over whatever is on screen, named after the window it writes for. Write, and press **Start** for done: the launcher's window comes back and the text is typed into it, as if on a keyboard. **B** gives up and brings the window back with nothing written. **LB** hides and shows what is written, for a password on a screen others can see; the last four characters stay readable. The Host types only when the window that was asked for is really in front again, and into no other window: if it closed or does not come forward within two seconds, the text is thrown away and the UI says so. A game's own window is never written into. What is written is never logged, and it is kept only until it is typed. The typing is ordinary system input (`SendInput`, one Unicode key press per character), so the keyboard layout plays no part, and like the pointer's clicks it does not reach a window that runs as administrator.

The mode ends by itself when the game or the UI comes to the front, and always when the session ends. The pointer is moved by setting its position (`input.pointerMove` `cursor`), with sent mouse movement as the other way (`relative`). Clicks and keys are ordinary system input (`SendInput`), which goes to the window under the pointer like a real mouse would. Nothing is sent into a game's process.

If a window takes focus back more than `focus.refocusLimit` times (4) within `focus.refocusPeriodMs` (5 seconds), the guard stops and leaves it in front. The user then decides in **Needs attention**. The same limit applies when a game keeps handing focus to the UI: the session then opens the quick menu instead of fighting.

Focus events can get lost. Every `focus.pollMs` (500 ms) the engine looks at the foreground window itself and treats a change it was not told about like an event.

## Which window is the game

1. Processes in the launch's job object, or descendants of the process that was started.
2. Processes whose program file lies in the game's install folder. This finds games that a launcher starts and then leaves.
3. A fullscreen window of a program that started after the launch and that no rule knows (`focus.adoptFullscreen`). This finds games that live in another launcher's folder and are started by a service. The timeline shows these as rule `adopted-fullscreen`.

Known helper programs such as crash reporters never count as the game.

## Rules

Built-in rules are in [`src/Core/Focus/window-rules.json`](../src/Core/Focus/window-rules.json). To change or add rules, create `window-rules.json` in the data folder (`%LOCALAPPDATA%\GameBase`). Your rules are read first, so they win.

```json
[
  { "id": "my-chat-app", "class": "Noise", "process": "^mychat$" },
  { "id": "launcher-login", "class": "Required", "process": "^somelauncher$", "title": "sign in|log in" },
  { "id": "one-game-only", "class": "Required", "process": "^setup$", "games": ["steam:12345"] }
]
```

- `process`, `windowClass` and `title` are case-insensitive regular expressions. All that are given must match.
- `class` is `Required`, `Noise` or `Game`.
- `"launcher": true` on a `Noise` rule marks a game launcher. Its windows are brought forward when they keep waiting while a game starts (see below).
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

`GameBase.FocusHelper.exe` asks Windows for `uiAccess`, which includes the right to set the foreground window at any time. Windows only grants it to a program that is **signed with a certificate the PC trusts** and **installed in a protected folder** such as Program Files. Anywhere else Windows refuses to start it, the Host logs that and uses the other methods.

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
| **Guide** button, as the UI reports it (the Host's documented XInput state does not have it) | Open or close the quick menu | `input.guideMenu` |
| **Back + right stick click** | Controller as mouse, on or off | `input.pointerCombo` |

The exit shortcut is a registered hotkey. If another program already holds that shortcut, the keyboard hook catches it instead, and `--self-test` says so. The Host reads controllers with XInput. Controllers that are not XInput devices (PlayStation, Switch Pro, others in their own modes) are read by the UI, whose engine knows them, and the UI passes on what it sees (`input.reportedPads`, D-044). The Host forgets such a report after 0.4 seconds, so a UI that stops can never leave a button held.

## Timeline and replay

Every foreground change is recorded in `logs/focus-<session>.jsonl`: time, session state, program, window class and title, the class and rule that matched, the action, the method that took focus back and how long it took.

A recorded timeline can be run through the current rules and settings again, on any system:

```sh
GameBase.Host --replay focus-abc123.jsonl
GameBase.Host --replay focus-abc123.jsonl --rules my-window-rules.json
GameBase.Host --replay focus-abc123.jsonl --in-simulator
```

Each line that would be decided differently now is marked with `!`, and the exit code is 5 when there is one. This is how a change is checked against a session that really happened, without a Windows PC.

- Without `--in-simulator` only the rules and the refocus limit are run again. That is fast and answers "what would this rule change have done".
- With `--in-simulator` the session is played back in a simulated Windows: the same windows come to the front at the same times, and the whole session engine reacts, including game detection, adoption and the quick menu.

Timelines under `tests/Timelines` are regression tests. The simulator's scripted sessions must still produce exactly the stored timelines, and every stored timeline must replay to the same decisions both ways. A timeline from a real PC goes into `tests/Timelines/recorded` and is replayed from then on.

## Strict mode (experimental)

Off unless you switch it on: Settings, Safety and recovery, "Strict mode (experimental)", or the flag `session.strictDesktop`. It only applies outside safe mode.

Windows can hold several desktops in one sign-in and shows one of them at a time. A window belongs to the desktop it was made on and can never appear on another. Strict mode uses that: the session runs on a desktop of its own, so a window from your normal desktop, whatever program it belongs to, cannot get in front of a game. It is not a virtual desktop from Task View; those all share one real desktop.

How a strict session runs:

1. The copy of the Host you started stays on your desktop, "at the door". It makes the new desktop and starts a second copy of the Host on it. That copy is the Host of the session. Everything it starts, the UI, the Watchdog, Steam, games, is on the new desktop by itself.
2. If Steam is running on your desktop, it is asked to end first (`steam.exe -shutdown`) and started again inside the session. A game appears where its launcher runs, so Steam has to be there. When the session is over, Steam is started on your desktop again.
3. When the UI is up, the Watchdog puts the session's desktop on screen. That is strict mode's version of closing Explorer. Explorer itself is not touched at all: it keeps running on your desktop, which is simply not shown.
4. Leaving the session, a crash, or a freeze puts your desktop back on screen. Three programs can each do it alone: the Host of the session, its Watchdog, and the copy at the door.
5. Afterwards the copy at the door looks at what is still running on the session's desktop: launchers the session started, or a game if the Host crashed. Nobody can see or reach them there any more. They are asked to close like a click on their X, get 15 seconds, and what is still there is ended. The log names them (`strict.left-behind`, `strict.ended`). After a crash, a message says which programs were closed.

If the desktop cannot be made, or Windows will not show it, nothing stays changed and the session runs the normal way. The log says which one ran (`strict.fallback`).

What does not work in strict mode, by its nature:

- **Windows apps from the Xbox store and Game Pass.** Windows starts them itself, on your normal desktop. The game's page says so instead of starting them.
- **A launcher that is already running on your desktop** (Epic, GOG Galaxy, EA, Ubisoft Connect, Battle.net). It would show the game on your desktop, where the session can't see it, and the start would run into the 45-second choice. Close such launchers before you enter, or let the session start them. Only Steam is moved for you.
- **Overlays and tools that run on your desktop** (Discord, recording tools, performance overlays started before the session) can't draw over a game on another desktop. That is the point of the mode, and its price.
- **Some anti-cheat programs** may refuse a game on a second desktop. Nothing here can be done about that.
- **A game that is still running when the Host crashes is closed.** On your normal desktop it would simply keep running. On a desktop nobody can show any more it can't be left.
- **Starting takes a moment longer and shows nothing at first.** Until the UI is up on the new desktop, your own desktop stays on screen.

## Known limits

- **UAC and Ctrl+Alt+Del can't be suppressed.** UAC prompts appear on Windows' secure desktop, and Ctrl+Alt+Del is reserved by Windows. Both interrupt a game, and no program may prevent that. Win+L (lock) is handled by Windows before any program sees it as well.
- **Games running as administrator can't be fully managed.** The Host runs with normal rights, on purpose. For an administrator game it can see the window and follow it, but it can't read the program's path or start time, can't ask it to close, and the `input` and `attach` methods are not expected to work against it. Windows also keeps a normal program's keyboard hook away from such a window, so key blocking and the Windows-key menu are not expected to work while it has focus. The UI shows a notice (`game-elevated`). The signed focus helper narrows this gap for focus only.
- **Overlays are unreliable over exclusive fullscreen.** The quick menu can open over a borderless game without disturbing it. Over exclusive fullscreen, bringing any other window to the front makes the game give up the screen, and some games minimize or take seconds to come back.
- **A focus steal is corrected, not prevented.** A window that slips through prevention is in front for a moment before it is sent behind. In exclusive fullscreen that moment can be enough to minimize the game. The guard restores a minimized game window when it gives focus back.
- **Games that read the keyboard at a low level** still see the Windows key and Alt+Tab being pressed. Blocking keeps the keys from Windows, not from the game.
- **Key blocking depends on a hook that Windows can remove** when the Host answers too slowly. The Host installs it again every 30 seconds, so a gap can exist for that long.
- **Controllers that are not XInput devices** give the hold combination and drive the pointer only while the UI's program is running, because the UI is what reads them. If the UI has ended and not yet been restarted, the keyboard shortcut still works, and so does every XInput controller.
- **The controller mouse can't reach a window with higher rights.** Windows drops input that a normal program sends to a window running as administrator. A launcher that runs elevated needs a real mouse or keyboard. The same holds for UAC prompts.
- **Writing into a launcher is one line at a time.** The keyboard types text; it does not know which box it lands in. Click into the box first, and move on with Tab (**RB**) or the pointer. A launcher that reads keys in an unusual way (a few read hardware key codes only, as some games do) will not see typed text; that is UNVERIFIED-LIVE per launcher (WV-091).
- **A launcher that never shows a window** while it waits, or waits inside a window that already counts as the game, can't be told apart from a slow start. The pointer switch and the 45-second choice cover it.
- **Adoption can be wrong.** A fullscreen window of an unrelated new program would be taken for the game. Give that program a `Noise` rule, or turn `focus.adoptFullscreen` off.

Everything on this page that has not run on a real PC has an entry in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md).
