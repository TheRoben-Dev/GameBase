# Third-party notices

GameBase itself is under the MIT license (`LICENSE`). It is built with the work of others. Their full license texts are in the `licenses` folder, in the repository and in every package.

| Component | What it is here | License | Shipped |
|---|---|---|---|
| [Godot Engine](https://godotengine.org) 4.8 | The UI runs on it | MIT (`licenses/godot-LICENSE.txt`) | Yes |
| Libraries inside Godot, among them FreeType, HarfBuzz, ICU, mbed TLS, zlib, zstd, libpng, ANGLE, and the Open Sans font the UI's text is set in | Part of the Godot program | Various; all listed with their texts in `licenses/godot-COPYRIGHT.txt` | Yes |
| [.NET](https://dotnet.microsoft.com) 10 runtime, with System.Security.Cryptography.ProtectedData | Runs the Host, the Watchdog and the UI's own code | MIT (`licenses/dotnet-LICENSE.txt`, and `licenses/dotnet-ThirdPartyNotices.txt` for what it contains) | Yes |
| [Velopack](https://github.com/velopack/velopack) 1.2 | The Windows installer and the updater | MIT (`licenses/velopack-LICENSE.txt`) | Yes, Windows only |
| [Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/) 10 | Reads and writes the library's memory | MIT (`licenses/dotnet-LICENSE.txt`) | Yes |
| [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) 2.1 | Brings SQLite's native library to .NET | Apache-2.0 (`licenses/sqlitepclraw-LICENSE.txt`) | Yes |
| [SQLite](https://www.sqlite.org) | The database engine itself | Public domain (https://www.sqlite.org/copyright.html) | Yes |
| Microsoft.Windows.CsWin32 | Generates the Windows bindings at build time | MIT | No, build only |
| xunit.v3 | Test framework | Apache-2.0 | No, tests only |

## Used as reference, not shipped

| Component | How it was used | License |
|---|---|---|
| [Playnite's library extensions](https://github.com/JosefNemec/PlayniteExtensions) (GOG, Epic, Xbox, EA, Ubisoft Connect, Battle.net) | Reference for where each store keeps its installed games and how a game is started. The rules were written anew in `src/Stores`; the table of Battle.net product codes in `src/Stores/BattleNet/BattleNetStore.cs` is taken from it | MIT, Copyright (c) 2020 Josef Nemec (`licenses/playnite-extensions-LICENSE.txt`) |
| [Legendary](https://github.com/derrod/legendary) | Not shipped. If the user has installed it, it is run as a separate program to list the Epic games their account owns | GPL-3.0 |
| [PresentMon](https://github.com/GameTechDev/PresentMon) | Not shipped. If the user has put its console program into the tools folder, it is run as a separate program to measure the running game's frame rate. The automated checks download it to try that | MIT |
| [heroic-gogdl](https://github.com/Heroic-Games-Launcher/heroic-gogdl) | Checked as the spec asks, and not used: GOG Galaxy's own files are read instead (D-058 in `docs/DECISIONS.md`) | GPL-3.0 |

Steam, GOG, GOG Galaxy, Epic Games, Xbox, EA, Ubisoft Connect and Battle.net are names of their owners. GameBase is not affiliated with any of them; it reads what their programs leave on the PC and asks those programs to start games.

The cover pictures and sounds in the demo are drawn and synthesized by this program's own code. The icon is drawn by `tools/make-icon.py`. None of them come from anywhere else.
