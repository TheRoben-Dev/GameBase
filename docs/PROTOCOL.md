# UI and Host protocol, version 1

**Transport:** a named pipe called `GameBase.host` (`GameBase.demo` for the demo), limited to the current user. On macOS and Linux .NET backs it with a Unix socket.

**Frame:** a 4-byte little-endian length, then that many bytes of UTF-8 JSON. Requests may be 64 KiB, host messages 8 MiB.

**Envelope:** every message has a `type`. A request with a non-zero `seq` gets exactly one reply with the same `seq`. Host messages with `seq` 0 are events.

**Handshake:** the first request must be `hello` with the exact protocol version. Otherwise the host answers `failure` with code `protocol` and closes. After `welcome` the host sends the current `session` event.

**Validation:** an unreadable frame ends that connection only. A valid request with bad content gets `failure` and the connection stays open. Failure codes: `protocol`, `invalid`, `not-found`, `unsupported`, `failed`. `launchGame` can also answer `strict`: the game is a packaged app and the session is in strict mode, where Windows cannot show it (feature `strict` in `welcome` says that the session runs on a desktop of its own, D-066).

| Request | Fields | Reply |
|---|---|---|
| `hello` | `protocol`, `client`, `processId`, `windowHandle` | `welcome` |
| `getLibrary` | | `library` |
| `refreshLibrary` | | `ack`; a `library` event follows when something changed |
| `installGame`, `uninstallGame` | `gameId` | `ack` once the store's client took the request; it does the work |
| `getAchievements` | `gameId` | `achievements` |
| `getFriends` | | `friends` |
| `openInStore` | `store`, `what`: `storePage`, `workshop`, `hub` (with `gameId`), `downloads`, `friends`, `chat` (with `friendId`) | `ack`; the store's client opens that page |
| `signInStore` | `store`, `secret`, `account` or null | `signedIn`, or `failure` with the reason |
| `signOutStore` | `store` | `ack` |
| `enterSession`, `exitSession` | | `ack` |
| `launchGame` | `gameId` | `ack` |
| `chooseLaunch` | `choice`: `keepWaiting`, `showWindows`, `cancel` | `ack` |
| `openUi`, `returnToGame` | | `ack` |
| `closeGame` | `force` | `ack` |
| `resolveAttention` | `id`, `show` | `ack` |
| `getInterrupters` (feature `interrupters`) | | `interrupters`: `programs` with `id`, `name`, `kind` (`overlay`, `chat`, `sync`, `windows`), `does`, `turnOff`, `running`, `canOpen` |
| `openInterrupterSettings` | `id` of an entry with `canOpen` | `ack` |
| `typeText` (the answer to the `type` signal) | `text`: one line of at most 256 characters, or null for "gave up" | `ack` |
| `exportDiagnostics` | `preview` | `diagnostics` |
| `startDemo` (feature `demo`) | | `ack` |
| `getUpdates` (feature `updates`) | | `updates` |
| `chooseUpdates` (feature `updates`) | `automatic` | `updates` |
| `reportPad` | `buttons` (XInput's bit values), `leftX`, `leftY`, `rightX`, `rightY` (-1 to 1, up and right positive) | `ack`, or `failure` `invalid` / `unsupported` |
| `reportFrames` | `when` (`startup`, `idle`, `leaving`), `frames`, `missed`, `worstFrameMs`, `worstWorkMs`, `averageWorkMs`, `refreshHz` | `ack` |
| `getSettings` (feature `settings`) | | `settings` |
| `setSetting` (feature `settings`) | `name`, `value` | `settings`, or `failure` `invalid` for a name or value that is not offered |
| `setGameCollection` (feature `choices`) | `gameId`, `collection`, `member` | `ack`, then `library` |
| `setGameOption` (feature `choices`) | `gameId`, `option`: `keepShell`, or `hidden` (feature `hidden`), `on` | `ack`, then `library`; failure `locked` for showing a hidden game again while the hidden games are locked |
| `getHiddenLock` (feature `hidden`) | | `hiddenLock`: `pinSet`, `unlocked`, `waitSeconds` |
| `unlockHidden` (feature `hidden`) | `pin` | `hiddenLock`, then `library` with the hidden games; failure `wrong-pin`, `wait` (its message is the seconds) or `no-pin` |
| `lockHidden` (feature `hidden`) | | `ack`, then `library` without them |
| `setHiddenPin` (feature `hidden`) | `old` (null while there is no PIN), `new`: 4 or 6 digits | `hiddenLock`; failure `invalid`, `wrong-pin` or `wait` |
| `getDisplayModes` (feature `gameDisplay`) | none | `displayModes` |
| `setGameDisplay` (feature `gameDisplay`) | `gameId`, and any of `width` with `height`, `refreshHz`, `hdr`; none of them leaves the display alone | `ack`, then `library` |
| `chooseCopy` (feature `copies`) | `gameId`: the copy to show and start | `ack`, then `library` |
| `setGameMatch` (feature `copies`) | `gameId`, `sameAs`: another entry's id or null, `separate` | `ack`, then `library` |
| `getPrograms` (feature `programs`) | | `programs` |
| `addProgram` (feature `programs`) | `programId` from `programs` | `gameAdded` with `gameId`, then `library` |
| `removeGame` | `gameId` of a game the user added | `ack`, then `library` |
| `getSystem` (feature `system`) | | `system` |
| `setVolume` (feature `system`) | `level` (0 to 1) | `system` |
| `setBrightness` (where `system` carries `brightness`) | `level` (0 to 1) | `system` |
| `setRadio` (where `system` carries that radio) | `radio`: `wifi` or `bluetooth`, `on` | `system` |
| `setPowerPlan` (where `system` carries `plans`) | `id` from `plans` | `system` |
| `setProcessorLimit` (where `system` carries `processorLimit`) | `percent`: 100, 90, 80, 70, 60 or 50 | `system` |
| `powerOff` (feature `system`) | `action`: `sleep`, `restart`, `shutDown` | `ack` |
| `simControl` (simulator only) | `scenario` or null, or `signal`: `menu`, `exit`, `pointer`, `type` | `ack` |

`ack` means the request was accepted. Its effect arrives as a `session` event, which always carries the complete state: `state`, `gameId`, `phase`, `launchTimedOut`, `online`, `attention`, `error`, `guarded`, `notices`.

`notices` lists things the user should know right now:

| Notice | Meaning |
|---|---|
| `game-elevated` | The game runs as administrator and can't be fully managed. |
| `launcher-window` | A launcher or dialog of the starting game is in front and waits for the user. The UI is behind it and should say so. |
| `pointer` | The controller currently drives the mouse pointer (see [FOCUS.md](FOCUS.md)). The UI must ignore controller input while this is set, like whenever it isn't focused. |

**Features:** `welcome` carries `features`, the list of things this Host can do beyond the basics. `demo`: the Host can end its session and open the simulator demo (`startDemo`); the UI offers that on an empty home screen and closes when the session reaches `desktop`. `updates`: this is an installed copy that can update itself. `settings`, `choices`, `system`: see below.

**Settings:** `settings` lists the flags a user may change from the UI, each with `name`, `value` and the `allowed` values in the order the screen steps through them. `setSetting` writes one of them to `config.json`; it holds from the Host's next start. Nothing but these names and values is accepted. The UI's own settings are not the Host's business: the UI keeps them in `ui.json` in the data folder it was started with.

**One game, several stores:** the Host puts the same game from several stores into one entry (D-063). Such an entry carries `copies`, each with `id`, `store`, `installed` and `state`; the entry's own fields describe the copy that is shown, and `playtimeMinutes` and `lastPlayed` cover all copies. Every copy's id is a game id for every request, so `launchGame` with a copy's id starts that copy. `chooseCopy` makes a copy the shown one. `setGameMatch` with `separate` takes a copy out of its entry; with `sameAs` it joins two entries, which is refused when both have a copy from the same store; with neither it lets the titles decide again. A game's `keepShell` is the user's choice, or the store's own default where they made none.

**The user's own games:** `getPrograms` lists the programs in the Start menu as `id`, `name`, `gameId` and `added`. `addProgram` takes only an id from that list as it is now; a path or command line is never sent, and anything else is answered with `not-found`. `removeGame` takes a game off the user's list and removes nothing from the PC. Stores whose list the user keeps name the feature `userList`.

**Hidden games:** a game is hidden when the user hid it here (`setGameOption` with `hidden`) or when its store's own program hides it and the user did not say otherwise (D-088). The Host leaves hidden games out of `library` until `unlockHidden` succeeds, and takes them out again on `lockHidden` and whenever a UI says `hello`. While they are sent, each carries `hiddenBy`: `user`, or the store's id. Every id still works in requests, so a hidden game that runs is a game like any other. The PIN is checked by the Host only and never logged.

**Collections and a game's own settings:** each game in `library` carries `collections` (null when it is in none) and `keepShell`. A collection exists for as long as a game is in it. Names are tidied by the Host (trimmed, single spaces, at most 40 characters, no control characters); the same name in other letters is the same collection.

**A game's own display settings:** `displayModes` carries `modes` (each `width`, `height`, `refreshHz`, as the main display lists them) and how that display is set now: `width`, `height`, `refreshHz`, `hdr` (null without HDR). `setGameDisplay` takes only a size and rate from that list, a size only whole, and `hdr` only where the display has it; anything else is `invalid`. Each game in `library` carries `display` (null when it asks for nothing). The Host sets the display when the game starts and puts it back when it ends (D-067); if that fails the session's `notices` name `display-not-set`.

**System:** `system` carries `volume` (0 to 1, or null when there is no device that plays sound), `muted`, and `power`, the power actions this Host can carry out. It also carries `brightness` (0 to 1), `wifi` and `bluetooth` (on or off), each null where this PC has nothing to set, and `plans` (the PC's power plans as `id` and `name`) with `plan`, the active one; `plans` is null when there is only one or the session would not put the old one back. `setBrightness` (`level`), `setRadio` (`radio`: `wifi` or `bluetooth`, `on`) and `setPowerPlan` (`id`, only one from `plans`) are answered with `system` as it is afterwards (D-068). While a game runs and the Host can measure it, `fps` and `lowFps` carry its frame rate and the rate of its slowest frames (D-069); both are null otherwise. `processorLimit` is how fast the processor may run in this session, in percent, with 100 for no limit; it is null where the limit is not offered (flag off, or no session that would take it away again). `setProcessorLimit` takes the six steps and nothing else; while a limit holds, `plan` still names the user's plan, not the limited copy the PC runs on (D-071). `setVolume` also takes the mute off when the level is above zero. `powerOff` with `sleep` happens at once. With `restart` or `shutDown` the Host ends the session first; the UI sees the session go to `desktop` and closes, and the PC goes down when the desktop is back.

**Updates:** the `updates` message is the reply to `getUpdates` and `chooseUpdates`, and an event whenever something changes. It carries `choice` (`ask`, `on`, `off`), `current`, `available` (a newer version, or null), `ready` (downloaded and checked; it installs when the Host ends) and `problem` (`check-failed`, `download-failed`, `not-newer`, or null). While `choice` is `ask` the Host looks nothing up; the UI asks the user once and sends the answer with `chooseUpdates`. The UI never installs anything and can't name a source.

**Controller reports:** offered when `welcome.features` has `pads`. The Host reads XInput controllers itself. With `reportPad` the UI passes on what it sees on every other controller, merged into one state: at once on every change, every tenth of a second while something is held, once more at rest, and never while all are at rest. The Host counts such a state like a controller of its own, for the held combination and for the pointer, and forgets it after 0.4 seconds without a new report. Unknown buttons and values outside the range are refused.

**Library:** `library` carries every game the Host knows, sorted by last played, then title: `id`, `store`, `title`, `installed`, `owned`, `playtimeMinutes`, `lastPlayed`, `state` (`ready`, `updateWaiting`, `working`, `paused`, `needsRepair`, `uninstalling`, `notInstalled`), `progress` (0 to 1 while the store downloads, approximate, or null), `sizeBytes`, and `cover` and `hero` as paths of picture files on this PC, or null while there is none. `stores` lists each store with its `features`, whether its client is installed, whether the user is signed in, and the `problem` that kept account data from being fetched (`notSignedIn`, `keyRefused`, `private`, `offline`, `busy`, `dailyLimit`, `failed`). The Host answers `getLibrary` at once from what it remembers and sends `library` again as an event, at most once a second, whenever it learned something. `achievements` and `friends` answer from memory too and say `fresh: false` when the store could not be asked. A secret sent with `signInStore` is checked with the store, kept encrypted for the Windows user, and never logged or sent back.

**Frame reports:** with `reportFrames` the UI tells the Host how smoothly it ran since its last report: after its first frames, each time a game takes the screen, and when the user leaves. The Host only writes the numbers into its log (`ui.frames`), where a diagnostics export finds them.

**Reserved input:** the Host handles the exit shortcut, the controller combination and the Windows key itself (see [FOCUS.md](FOCUS.md)). After the session state has reacted, the Host sends an `input` event with `signal` `menu`, `exit` or `pointer`, so the UI can play the matching motion. The UI never has to act on those for the session to be correct. The fourth signal, `type`, is a question: the user pressed the keyboard button on a launcher or dialog, the Host has put the UI in front, and `detail` names the window. The UI shows its keyboard and answers with `typeText`: the text, or null when the user gave up. Either answer brings that window back; text is typed into it once it is in front, and thrown away if it is not there within two seconds (the session then carries the notice `text-not-typed`). `typeText` without a question before it does nothing. The text may be a password: the Host does not log it, and the UI keeps no copy. While the UI is not in front it must ignore controller input, because XInput also reaches background programs.

**Diagnostics:** `exportDiagnostics` with `preview` true answers with the list of files an export would contain (`name`, `bytes`, `contains`) and writes nothing. With `preview` false the Host writes the zip file into the data folder's `exports` folder and answers with the same list and the file's `path`. The UI can't choose the path.

`guarded` is false in safe mode and after the session had to stop changing the system. `error` then says why: `elevated`, `watchdog-failed`, `watchdog-lost` or `restored-externally`. Other error codes: `launch-failed`, `game-ended-early`, `restore-incomplete`.

**Entering:** the UI sends `enterSession` only after its fullscreen window is showing, because the Host closes Explorer right away. After `exitSession` the UI waits for state `desktop` and then closes. A real Host ends itself about a second later.

**Starting and losing the UI:** the Host starts the UI with `--pipe NAME --data FOLDER` and starts it again if it ends during a session (D-034 in [DECISIONS.md](DECISIONS.md)). A UI that connects while a session is running gets the current `session` event like any other and shows that state without the entry motion. Closing the UI's window sends `exitSession`.

**Losing the Host:** when the connection drops, the Host has crashed or was ended, and the Watchdog is restoring the desktop. The UI closes.

Raise `ProtocolInfo.Version` whenever an older peer could misread a message.
