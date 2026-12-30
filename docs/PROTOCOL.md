# UI and Host protocol, version 1

**Transport:** a named pipe called `GameMode.host`, limited to the current user. On macOS and Linux .NET backs it with a Unix socket.

**Frame:** a 4-byte little-endian length, then that many bytes of UTF-8 JSON. Requests may be 64 KiB, host messages 8 MiB.

**Envelope:** every message has a `type`. A request with a non-zero `seq` gets exactly one reply with the same `seq`. Host messages with `seq` 0 are events.

**Handshake:** the first request must be `hello` with the exact protocol version. Otherwise the host answers `failure` with code `protocol` and closes. After `welcome` the host sends the current `session` event.

**Validation:** an unreadable frame ends that connection only. A valid request with bad content gets `failure` and the connection stays open. Failure codes: `protocol`, `invalid`, `not-found`, `unsupported`.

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
| `simControl` (simulator only) | `scenario` or null | `ack` |

`ack` means the request was accepted. Its effect arrives as a `session` event, which always carries the complete state: `state`, `gameId`, `phase`, `launchTimedOut`, `online`, `attention`, `error`, `guarded`.

`guarded` is false in safe mode and after the session had to stop changing the system. `error` then says why: `elevated`, `watchdog-failed`, `watchdog-lost` or `restored-externally`. Other error codes: `launch-failed`, `game-ended-early`, `restore-incomplete`.

**Entering:** the UI sends `enterSession` only after its fullscreen window is showing, because the Host closes Explorer right away. After `exitSession` the UI waits for state `desktop` and then closes. A real Host ends itself about a second later.

**Losing the Host:** when the connection drops, the Host has crashed or was ended, and the Watchdog is restoring the desktop. The UI closes.

Raise `ProtocolInfo.Version` whenever an older peer could misread a message.
