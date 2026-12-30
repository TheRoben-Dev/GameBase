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

**D-010 · `uiaccess` focus method is skipped until the signed helper exists.** The method order already contains it, and the log shows which methods were really tried.

## Dependencies

| Package | Used by | Why |
|---|---|---|
| Microsoft.Windows.CsWin32 | Platform.Windows, build only | Generates Win32 bindings from Microsoft's metadata |
| System.Security.Cryptography.ProtectedData | Platform.Windows | DPAPI for secrets |
| xunit.v3 | Tests | Supports skipping at run time with a reason |

## Open for the owner

No license has been chosen for this repository yet. That matters before the first public release, not before.
