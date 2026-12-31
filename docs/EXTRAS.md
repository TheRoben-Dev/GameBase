# Extras

Everything on this page is optional. Each part is off, or hidden, where the PC does not support it, and none of it is needed to play. What has and has not run on a real PC is in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md), entries WV-080 to WV-092; the reasons behind each choice are in [DECISIONS.md](DECISIONS.md), D-066 to D-074.

Most of these work only in a full session, not in safe mode, because safe mode leaves the PC's settings alone.

## The quick menu

**Start** on the home screen, or the menu button during a game, opens the quick menu: a bar of tiles along the bottom of the screen, over the dimmed game or home screen.

- The **Guide** button, the one in the middle of the controller, opens and closes it too, on the home screen and over a game. Two other programs may answer the same button. Windows opens its Game Bar: Settings, Gaming, Game Bar, "Allow your controller to open Game Bar" turns that off. Steam, while it runs, opens its own overlay or Big Picture: Steam, Settings, Controller, the Guide button options. GameBase changes neither setting for you. Settings, Controller, "Quick menu on the Guide button" turns our use of the button off. Holding Back and Start for a moment opens the menu in any case.
- **Left and right** walk the bar. Under the tile with the focus stand its name and what it says at a glance, such as the volume.
- **A**, or **up**, opens the tile's panel above it. In the panel, up and down choose a row, left and right adjust a level, A presses a row.
- **B** closes the panel, and from the bar the menu. Start closes the menu from anywhere.

The tiles, from the left: windows that wait behind the game (only when there are some, and then first), the game (back to it, or close it), sound, brightness, network, performance, hidden games (from the home screen), the way to the desktop, and power. A tile is only there where the PC or the moment offers what it is for. "Leave to the desktop" acts at one press and then asks once.

Besides the volume the panels have, where the PC offers them:

| Row | What it does | When it is there |
|---|---|---|
| Brightness | Sets the screen's brightness | Screens that let a program set it: built-in panels, and monitors that answer over their cable (DDC/CI). It stays as you leave it |
| Wi-Fi, Bluetooth | Turns the radio on or off | PCs that have the radio. The setting stays as you leave it |
| Power plan | Chooses one of Windows' power plans for the session | PCs with more than one plan. The plan from before is back when you leave |
| Processor limit | Holds the processor to 90 down to 50 percent | Only when switched on in Settings, Performance (see below) |
| Frame rate | The running game's frames per second and its lows | Only with PresentMon (see below), and only while a game runs |

## Frame rate

GameBase does not draw over games and never touches a game's process, so the frame rate is not an overlay. It is a row in the quick menu, measured from outside by [PresentMon](https://github.com/GameTechDev/PresentMon), Intel's open tool that listens to Windows' own event tracing.

PresentMon is not shipped with GameBase. To use it:

1. Download the console program, `PresentMon-2.x.x-x64.exe`, from PresentMon's releases page.
2. Put it into `%LOCALAPPDATA%\GameBase\tools` (make the folder).
3. Windows lets only some accounts listen to its event tracing. If no number appears, add your account to the group **Performance Log Users** (`lusrmgr.msc`, or `net localgroup "Performance Log Users" YOURNAME /add` in an administrator terminal), then sign out and in.

To see whether it works on your PC without starting a session, run this while a game is running:

```
"%LOCALAPPDATA%\GameBase.App\current\GameBase.Host.exe" --frames NAME-OF-THE-GAME.exe
```

It prints a reading every second, or the reason there is none. If it starts but reads nothing, try `--read file` after it; if that works, set `perf.presentMonOutput` to `file` in `%LOCALAPPDATA%\GameBase\config.json`.

Settings, Performance, "Frame rate in the quick menu" switches the whole thing off.

## Limiting the frame rate

GameBase has no frame rate limit of its own. Windows offers no way to limit another program's frames, and the tools that do it work inside the game, which GameBase never does. Use what is made for it:

- the game's own limit, where it has one;
- the limit in the graphics driver's control panel (NVIDIA: "Max Frame Rate"; AMD: "Radeon Chill" or "Frame Rate Target Control"; Intel: in its graphics software), globally or per game;
- RivaTuner Statistics Server, if you already use it. It keeps working beside GameBase.

## Processor limit, for handhelds and laptops

Settings, Performance, "Processor limit in the quick menu" adds a row to the quick menu: Off, or 90 down to 50 percent. It lowers Windows' own "maximum processor state" for the session, which saves power and heat and costs frames.

It is not a TDP control in watts. Windows documents no way to set one; the tools that do write to the processor through a kernel driver or through vendor interfaces that are not published. GameBase does neither.

It works on a copy of your power plan. Your own plans are never changed, and the plan from before is back when you leave. If the PC loses power in the middle, the next start of GameBase removes the copy.

## A game's own display settings

On a game's page, "Collections and settings" has, for an installed game:

- Resolution while it runs
- Refresh rate while it runs
- HDR while it runs (where the display has HDR)

All three start at "As it is", and that is the advice: a change of mode blanks the screen for a moment. They are for a game that runs or looks right only at one size or rate. Only sizes and rates the display itself lists are offered. The display is put back when the game ends, when the session ends, and by the safety net if anything dies in between.

## Writing into a launcher

When a launcher shows up before a game, the controller is its mouse: left stick moves, A clicks, B is Escape, the right stick scrolls. For a text box:

1. Click the box with A.
2. Press the **right stick** in. GameBase's keyboard appears.
3. Write, then choose Done. The text is typed into the box.

While the controller is the mouse, **LB** is Backspace and **RB** is Tab, to fix a typo or get to the next box. On the keyboard, **LB** hides and shows what is written, for a password.

What you write is typed as a keyboard would type it and kept nowhere: not in the log, not in the diagnostics export.

It does not work in a window that runs with administrator rights. Windows does not let a normal program send input there; such a launcher needs a mouse or keyboard.

## Programs that may interrupt

Settings, Focus and interruptions, "Programs that may interrupt" lists what is running on your PC that is known to put something over a game: overlays (Discord, NVIDIA, AMD, RivaTuner), chat programs, OneDrive, and two parts of Windows (notification banners, Xbox Game Bar). For each it says what it does during a game and where its own switch is. For the two Windows entries, **A** opens that page of Windows' settings.

GameBase does not switch any of them off itself and does not end them. Their switches are in files that their makers do not document, and ending an updater or a chat program in the middle of its work does more harm than a banner.

## Strict mode (experimental)

Off by default. Settings, Safety and recovery, "Strict mode (experimental)".

A normal session keeps other windows away from the game by watching and correcting. Strict mode runs the session on a separate Windows desktop, where the windows of your normal desktop do not exist at all. Steam is restarted inside it for the session and is back in your tray afterwards.

Read [RECOVERY.md](RECOVERY.md) before trying it. What to know:

- Apps from the Xbox store cannot run in it. Some overlays and anti-cheat programs may refuse to.
- If it cannot start, the session runs the normal way. "strict mode" stands next to the name at the top left only when it is really in use.
- **Ctrl+Alt+Backspace** brings your desktop back from it, as everywhere. If the screen stays empty: Ctrl+Alt+Del, Sign out.
- It has run on a test machine with a dummy game only. It has never met Steam or a real game.

## Xbox mode home app

Windows 11 has an "Xbox mode" (full screen experience) that starts a gaming home app in place of the desktop. GameBase is not one, and the installer does nothing about it: Microsoft documents no way for another program to register, and the ways that circulate change undocumented values that decide what Windows starts at sign-in. GameBase never writes such values.

To have GameBase at sign-in, put its Start menu shortcut into Windows' Startup folder (Win+R, `shell:startup`). Deleting the shortcut undoes it.
