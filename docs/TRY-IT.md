# Trying it

There are three ways to look at the program today. None of them needs a game.

> **Not yet tested on real Windows hardware.** The packages are built and run on GitHub's runners (Windows Server 2025, macOS 15 on Apple Silicon, Ubuntu). The owner has been trying versions on a real Windows 11 PC since 2026-12-30; [FIXES.md](FIXES.md) holds what that showed. [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md) says what the runners cover and what they do not.

## The demo on macOS (Apple Silicon) and Linux (x64)

The demo is the real UI and the real Host over a simulated Windows with 240 made-up games, a few of them in a second or third made-up store. Nothing real is started or changed.

1. Download `GameBase-demo-macos-arm64-<version>.zip` or `GameBase-demo-linux-x64-<version>.zip` from the [releases page](https://github.com/TheRoben-Dev/GameBase/releases) and unpack it.
2. **macOS only:** the programs are not signed by an Apple developer account, so macOS blocks them after a download. In Terminal, take the download mark off the unpacked folder:
   ```sh
   xattr -dr com.apple.quarantine GameBase-demo
   ```
3. Start it from a terminal:
   ```sh
   GameBase-demo/run-demo.sh
   ```

It opens fullscreen. Add `--ui-arg -- --ui-arg --windowed` to get a window instead.

| Do | Keyboard | Controller |
|---|---|---|
| Move | Arrow keys | D-pad or left stick |
| Start a game, say yes | Enter | A |
| Back, leave, say no | Esc | B |
| Menu: on the home screen, and while "in a game" | Tab | Start |
| Next and previous section | E and Q | RB and LB |
| A game's page, from the home row | Y | Y |
| In the library: sort, search, jump by letter | X, Y, Page Up and Down | X, Y, the triggers |

The first games in the row each play out one situation: a launcher that waits for a click, a game that takes long to start, one that closes right away, one that steals focus. The rest simply start.

What to look for: the row should follow the stick without a stumble, also when you hold a direction to the end; the launch should grow out of the cover in one motion and reverse when the game ends; sounds and controller rumble should come with the motion, not after it.

## On Windows 11

1. Download `GameBase.App-win-x64-Setup.exe` from the [releases page](https://github.com/TheRoben-Dev/GameBase/releases) and run it.
2. Windows shows "Windows protected your PC", because the installer is not signed. Choose **More info**, then **Run anyway**.
3. It installs for your user only, with no administrator prompt, adds **GameBase** to the Start menu, and starts.

There is also a **portable package**, `GameBase.App-win-x64-Portable.zip`: unpack it anywhere you may write, start `GameBase.exe`, and delete the folder to be rid of it. It installs nothing and keeps its settings, library and logs in a `data` folder inside its own (the UI engine alone keeps compiled shaders in `%APPDATA%\GameBase\ui`).

What to expect:

- It starts in **safe mode**: the UI covers the desktop, and Explorer and your system's settings are left alone. "SAFE MODE" stands next to the name. The first-time setup asks how a session should run; choose **The full session** there, or later under Settings, Safety and recovery, and from the next start Explorer is closed while you play and put back when you leave. Leave with **Esc** or **B**, then **Enter** or **A**. From anywhere: **Ctrl+Alt+Backspace**, or hold **Back+Start** on the controller for three seconds.
- The first start shows a short setup: what this is, how to get back to the desktop, whether to look for new versions, and Steam. **B** goes one step back. It comes once; "Show the first-time setup again" in the settings brings it back.
- The home screen shows your installed Steam games, read from Steam's own files. Without Steam, or without an installed game, it says so, and **Enter** or **A** opens the demo described above.
- **Hidden games:** a game you hid in Steam (Manage, Hide this game) is hidden in GameBase too, and any game can be hidden on its page under "Collections and settings". Hidden games are in the menu under **Hidden games**, behind a PIN of 4 or 6 digits that you choose the first time; leaving the library locks them again. Settings, Stores and accounts changes the PIN. A forgotten PIN is reset by deleting `hidden-pin.json` in the data folder. The PIN keeps people at the controller out; the games are still in Steam and on the disk.
- Games from **GOG, Epic, the Xbox app and Game Pass, EA, Ubisoft Connect and Battle.net** that are installed on the PC are in the library too, with no sign-in and no network. A game you have in more than one store is one entry; its page has a "Store" row that chooses which copy is started, and "Collections and settings" takes a wrong match apart ("Not the same game") or joins two entries by hand ("Same game as another entry"). Settings, Stores and accounts shows what each store's program reported. GOG games you own but have not installed are read from GOG Galaxy's files if Galaxy is installed; Epic's are listed by [Legendary](https://github.com/derrod/legendary) if you have it and are signed in to it. Neither is shipped with GameBase.
- **Any program** can be put in the library: Settings, Stores and accounts, "Add a program from this PC" lists the Start menu. Emulators and folders of games go into a file; [OWN-GAMES.md](OWN-GAMES.md) shows how.
- **The mood of the home screen** is in Settings, Look and atmosphere: backgrounds, colors, an ambient sound, sound styles, and your own pictures and music from two folders. [LOOK.md](LOOK.md) has the details.
- A launcher that shows up before a game is used with the controller as its mouse; pressing the **right stick** in brings a keyboard for its text boxes. That, the frame rate in the quick menu, the processor limit, a game's own display settings and the experimental strict mode are described in [EXTRAS.md](EXTRAS.md).
- **LB** and **RB** move between Home, Library, Friends, Downloads and Settings. **Start** on the home screen opens the menu with the volume, the way to the desktop and power.
- With your own Steam Web API key the library also lists what you own but have not installed, with playtime, achievements and friends. Get the key at https://steamcommunity.com/dev/apikey, copy it, and in GameBase choose Settings, Stores and accounts, "Enter your Steam Web API key", then Paste and Done. The key is encrypted for your Windows user and goes to Steam only.
- With a yes to updates, it asks GitHub at each start, downloads a newer version in the background and installs it after you leave. With a no, it asks nobody. The answer can be changed in the settings; it is the flag `update.check` in `%LOCALAPPDATA%\GameBase\config.json`.
- To see the full session, the one that closes Explorer and brings it back, read [RECOVERY.md](RECOVERY.md) first and follow the first test in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md). Then start `"%LOCALAPPDATA%\GameBase.App\current\GameBase.Host.exe" --full`.

Uninstall under **Settings, Apps, Installed apps**. That removes the program, its settings, its library and its logs, and leaves nothing of it on the PC.

If something looks wrong, `"%LOCALAPPDATA%\GameBase.App\current\GameBase.Host.exe" --export-diagnostics` writes one zip file with logs and a system summary, with names and secrets removed, and lists what is in it.

## From source, on any system

You need the .NET 10 SDK and Godot 4.8 (.NET build).

```sh
dotnet build GameBase.slnx
src/Host/bin/Debug/net10.0/GameBase.Host --demo --ui godot --ui-arg --path --ui-arg src/Ui
```

`tools/package.sh` builds the installer and the demo packages; it says at its top what it needs.

The UI can drive itself and save pictures, which is how it is checked in CI: add `--ui-arg -- --ui-arg --script --ui-arg tour --ui-arg --shots --ui-arg FOLDER`. Other scripts: `hidden`, `launcher`, `scroll`, `idle`, `updates` (with `--sim-update`), `empty` (with `--simulate --sim-empty` in place of `--demo`).
