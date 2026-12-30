# UI and Host protocol, version 1

**Transport:** a named pipe called `GameMode.host`, limited to the current user. On macOS and Linux .NET backs it with a Unix socket.

**Frame:** a 4-byte little-endian length, then that many bytes of UTF-8 JSON. Requests may be 64 KiB, host messages 8 MiB.

**Envelope:** every message has a `type`. A request with a non-zero `seq` gets exactly one reply with the same `seq`. Host messages with `seq` 0 are events.

**Handshake:** the first request must be `hello` with the exact protocol version. Otherwise the host answers `failure` with code `protocol` and closes. After `welcome` the host sends the current `session` event.

**Validation:** an unreadable frame ends that connection only. A valid request with bad content gets `failure` and the connection stays open. Failure codes: `protocol`, `invalid`, `not-found`, `unsupported`, `failed`.

| Request | Fields | Reply |
|---|---|---|
| `hello` | `protocol`, `client`, `processId`, `windowHandle` | `welcome` |
| `getLibrary` | | `library` |
| `enterSession`, `exitSession` | | `ack` |
| `launchGame` | `gameId` | `ack` |
| `chooseLaunch` | `choice`: `keepWaiting`, `showWindows`, `cancel` | `ack` |
| `openUi`, `returnToGame` | | `ack` |
| `closeGame` | `force` | `ack` |
| `resolveAttention` | `id`, `show` | `ack` |
| `exportDiagnostics` | `preview` | `diagnostics` |
| `simControl` (simulator only) | `scenario` or null, or `signal`: `menu`, `exit`, `pointer` | `ack` |

`ack` means the request was accepted. Its effect arrives as a `session` event, which always carries the complete state: `state`, `gameId`, `phase`, `launchTimedOut`, `online`, `attention`, `error`, `guarded`, `notices`.

`notices` lists things the user should know right now:

| Notice | Meaning |
|---|---|
| `game-elevated` | The game runs as administrator and can't be fully managed. |
| `launcher-window` | A launcher or dialog of the starting game is in front and waits for the user. The UI is behind it and should say so. |
| `pointer` | The controller currently drives the mouse pointer (see [FOCUS.md](FOCUS.md)). The UI must ignore controller input while this is set, like whenever it isn't focused. |

**Reserved input:** the Host handles the exit shortcut, the controller combination and the Windows key itself (see [FOCUS.md](FOCUS.md)). After the session state has reacted, the Host sends an `input` event with `signal` `menu`, `exit` or `pointer`, so the UI can play the matching motion. The UI never has to act on it for the session to be correct. While the UI is not in front it must ignore controller input, because XInput also reaches background programs.

**Diagnostics:** `exportDiagnostics` with `preview` true answers with the list of files an export would contain (`name`, `bytes`, `contains`) and writes nothing. With `preview` false the Host writes the zip file into the data folder's `exports` folder and answers with the same list and the file's `path`. The UI can't choose the path.

`guarded` is false in safe mode and after the session had to stop changing the system. `error` then says why: `elevated`, `watchdog-failed`, `watchdog-lost` or `restored-externally`. Other error codes: `launch-failed`, `game-ended-early`, `restore-incomplete`.

**Entering:** the UI sends `enterSession` only after its fullscreen window is showing, because the Host closes Explorer right away. After `exitSession` the UI waits for state `desktop` and then closes. A real Host ends itself about a second later.

**Losing the Host:** when the connection drops, the Host has crashed or was ended, and the Watchdog is restoring the desktop. The UI closes.

Raise `ProtocolInfo.Version` whenever an older peer could misread a message.
