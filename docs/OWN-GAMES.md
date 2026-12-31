# Your own games and emulators

Games that no store knows about can be added by hand. They show up in the library like every other game, start the same way, and their time played is counted.

## A program

In GameBase: **Settings**, **Stores and accounts**, **Add a program from this PC**. The list shows the programs in the Start menu. Choose one and it is in the library. To take it off again, open its page and choose **Take off my list**. Nothing on the PC is removed by that.

A program that is not in the Start menu can be added in the file described below.

A program that asks for administrator rights when it starts (some launchers do) shows Windows' usual question first. GameBase then finds the game by its folder.

## The file

Everything on your own list is in `manual.json` in GameBase's data folder, `%LOCALAPPDATA%\GameBase`. GameBase reads it again whenever it changes, so there is no need to restart. Paths use two backslashes, as JSON wants them.

```json
{
  "games": [
    { "title": "My Game", "program": "D:\\Games\\MyGame\\game.exe", "arguments": "-fullscreen", "workingDirectory": "D:\\Games\\MyGame" }
  ],
  "emulators": [
    {
      "name": "DuckStation",
      "program": "D:\\Emulators\\DuckStation\\duckstation-qt-x64-ReleaseLTCG.exe",
      "arguments": "-fullscreen -batch \"{rom}\"",
      "folder": "D:\\Roms\\PlayStation",
      "extensions": [".chd", ".cue"]
    }
  ]
}
```

**games**: `program` is needed; `title`, `arguments` and `workingDirectory` are optional. A program that is no longer where the file says is left out of the library until it is back.

**emulators**: every file in `folder` (and its subfolders, three levels deep) with one of the `extensions` becomes a game. Its title is the file's name without the usual tags, so `Some_Game (USA) [!].chd` is shown as "Some Game". The emulator is started with `arguments`, where `{rom}` stands for the file; without `{rom}` the file is put at the end. Which arguments an emulator takes to start a game directly and in full screen is in that emulator's own documentation. GameBase ships no emulator and no game files.

Limits: 500 programs, 40 emulators, 5,000 game files per emulator.

If the same game is also in a store, both become one entry and the store can be chosen on the game's page.
