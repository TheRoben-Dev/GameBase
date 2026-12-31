# Look and atmosphere

What the user can change about the home screen's mood, how each part is built, and what has and has not been seen working. The labels are the ones used everywhere else: `VERIFIED-LOCAL` ran on Linux, `VERIFIED-CI` ran on a CI runner, `UNVERIFIED-LIVE` needs a real Windows PC.

Everything here is in Settings, "Look and atmosphere". Every row acts at once, so pressing through a row is trying each of its choices. The choices are kept in `ui.json` with the UI's other settings.

## What there is

| Row | Choices | Kept as |
|---|---|---|
| Background | Soft light (as before), Aurora, Stars, Floating lights, Waves, Grid, Your pictures | `backdrop` |
| Colors | From the game in focus (as before), Midnight, Ember, Forest, Violet, Rose, Grey | `colors` |
| Background strength | Calm, Normal, Vivid | `backdropLevel` |
| Ambient sound | Off, Drift, Deep, Tide, Rain, Your music | `ambience` |
| Ambient volume | 20 to 100 % | `ambienceVolume` |
| Sound style | Soft (as before), Glass, Retro | `soundSet` |

A new installation and an update from an earlier version both start with the soft light in the focused game's colors, as before, and with the ambient sound Drift at 40 %. That last one is new behavior: the home screen is no longer silent. Ambient sound, Off, ends it.

## The user's own pictures and music

Two folders in the data folder (`%LOCALAPPDATA%\GameBase`, or `data` beside a portable copy) are made at the first start:

- `backgrounds`: PNG, JPEG or WebP pictures. With one or more there, Background offers "Your pictures". Several take turns, a minute each, with a slow fade. The colors of the game in focus stay as a tint over the picture.
- `music`: OGG, MP3 or WAV files. With one or more there, Ambient sound offers "Your music". The pieces play one after another in an order of chance, each once before any repeats.

The folders are looked into at the start and each time the settings open, so files can be added while the program runs. At most 200 files of each are considered. Nothing is copied or changed, and nothing leaves the PC. Uninstalling never deletes what you put there: the two folders are removed only while they are empty. The two rows "Your own pictures" and "Your own music" say how many files were found and name the folders.

## Motion that feels alive

None of this has a setting of its own. It is small on purpose, and all of it is left out with reduced motion (`src/Ui.Logic/Organic.cs`).

- **The focused card breathes.** Once the focus has rested for a second, its glow and, by a little over half a percent, its size rise and fall every 4.6 seconds, in a little quicker than out. The text under it and the launch transition follow the card's place, not its breath.
- **A light passes over a card once** when it takes the focus, on the home row and in the library.
- **A move runs through the home row.** Cards further from the focus follow on slightly slower springs, so the row moves like beads on a string and not like a ruler.
- **Cards lean into their movement**, by under two degrees, and stand straight when they arrive.
- **Resting cards float** by about two units, each in its own time.
- **Lists**: the highlight stretches in the direction it travels, and the text of the row it is on, or passing, is drawn a few units toward the middle.

## How it is built

- **One shader** (`src/Ui/shaders/backdrop.gdshader`) draws every background. The fields of color that were there before are the base of all of them; the chosen style is added on top, and the brightest parts are held back so that white text stays readable on every combination. With reduced motion the background stands still, as before.
- **A short swell of light** answers each move of the focus and each launch (`Backdrop.Pulse`). Not with reduced motion.
- **The ambient loops are computed**, like the UI's other sounds (`src/Ui.Logic/AmbienceSynth.cs`): 32 seconds of stereo each, made on a background thread when chosen, about 2.8 MB in memory, one at a time. Every tone fits the loop a whole number of times and the noise is folded over its own end, so a loop repeats without a seam; a test checks the seam of each. No recording is shipped, so there is nothing to license.
- **The ambient sound never plays under a game.** It fades out when a launch begins, the player is paused for as long as a game has the screen, also under the quick menu, and it fades in again at home (`Atmosphere.AmbienceWanted`, `Ambience.Silence`).
- **Other threads hand over plain bytes, never the engine's objects.** The first CI run of this work ended with the UI crashing as it closed (exit code 139, twice, then not again in six tries on the same code): a loop was still being made on another thread while the engine shut down. Loops and music files now arrive as bytes and become the engine's sound objects on the main thread, and a picture that is still being read is waited for before the program closes. The covers' worker threads are waited for in the same way (`Artwork.Finish`). The scripted runs used not to notice a UI that crashes while closing, because the Host still ended with code 0; since 1.1 the Host ends with code 5 then (D-085), and the runs fail.
- **Pictures and music are read off the UI's thread.** A picture is made no larger than 1920 by 1080 before it goes to the graphics card, and only the shown one and the one fading in are kept.
- **The sound styles** are two more sets of the same seven sounds (`SoundSynth.Render(sound, set)`), computed when chosen. They are this program's own: struck-glass tones, and plain square waves.

## What was seen working

- `VERIFIED-LOCAL`: the scripted run `--script look` shows every background, two themes, two pictures put into the folder taking the background, a WAV file put into the music folder playing and being followed by the next piece, and the ambient sound leaving for a game and the quick menu and returning at home. `--script screens` steps through the three rows in the settings with real input. Unit tests cover the settings file, every row, the loops' seams and levels, all three sound styles, the order of pictures and music, and the folders.
- The machines these ran on have no sound device (the engine falls back to a silent driver) and no graphics card. So:
The entries with steps are in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md): WV-098 (backgrounds and the refresh rate), WV-099 (ambient sound and sound styles), WV-100 (motion), WV-101 (your own pictures and music). The decisions are D-083 and D-084 in [DECISIONS.md](DECISIONS.md).

- `UNVERIFIED-LIVE`: how any of the four loops and the two new sound styles actually sound, on TV speakers and on headphones, and whether 40 % is a good first volume.
- `UNVERIFIED-LIVE`: how the motion above feels at 60, 120 and 144 Hz on a TV, which is the only test of it that counts.
- `UNVERIFIED-LIVE`: how each background looks and whether it holds the refresh rate on a real graphics card, integrated ones included. The shader's heaviest style loops 14 times a pixel.
- `UNVERIFIED-LIVE`: MP3 and OGG files as the user's music (the scripted run uses a WAV file), and large photos as backgrounds.
- `UNVERIFIED-LIVE`: that Windows shows the ambient sound in its volume mixer under this program's name and that the quick menu's PC volume moves it along with everything else.
