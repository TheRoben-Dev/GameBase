# Performance

What the project prompt asks of the UI, how each point is built, and what was measured. The labels are the ones used everywhere else: `VERIFIED-LOCAL` ran on Linux or macOS, `VERIFIED-CI` ran on a CI runner, `UNVERIFIED-LIVE` needs a real Windows PC.

**No frame rate was ever measured on a real display with a real graphics card.** The test machines draw with a software renderer. What can be measured there, and is, is the time the UI's own code takes in each frame and what it allocates. Whether the display's refresh rate is held on a given PC is WV-021 in [WINDOWS_VERIFICATION.md](WINDOWS_VERIFICATION.md); the UI counts its missed frames itself and writes them to the log (`ui.frames`), so a real PC answers it by being used.

## How it is built

| Asked for | How |
|---|---|
| Hold the refresh rate, also while scrolling fast with a cold picture cache | Pictures are read, decoded and resized on background threads. At most one finished picture is handed to the graphics card per frame. Cards are painted by a shader until their picture is there, so nothing waits for a file |
| Visible response within two frames | Input is read at the start of a frame and moves the focus in the same frame; the highlight's spring starts from there |
| Interruptible springs that keep their velocity | Every moving value is a spring (`src/Ui.Logic/Spring.cs`) that is given a new target and keeps its speed. There are no fixed-length fades in the scene |
| Nothing blocks the main thread | Files, pictures, the library and everything of the Host's are off the UI's thread. The UI talks to the Host over a pipe and never waits for an answer |
| Bounded texture cache | `LruBudget` keeps the pictures under a fixed number of bytes and evicts what is not on screen first |
| The home screen never shows a spinner | It is drawn from the library's cache on disk at once and updated when the stores have answered |
| Near zero while a game runs | Rendering is switched off, large pictures are released, and the UI's loop drops to 20 turns a second |
| Back immediately | What the home row shows is kept; the return starts from it in the frame the Host says the game is gone |

## The performance pass (milestone 9)

A scripted run, `--script perf`, drives the heaviest things the UI does and measures each frame's own work and allocations. It runs on the packaged build in CI after every push and fails when a part averages more than 1 ms a frame or when one frame in a hundred takes longer than a whole 120 Hz frame.

Measured on the packaged Linux build, in a shared cloud container without a graphics card (a slow machine for this purpose), two runs each. `VERIFIED-LOCAL`.

| Part | Own work, average | 99 of 100 frames under | Allocated on the UI thread |
|---|---|---|---|
| Home, fast scrolling with a cold picture cache | 0.33 to 0.35 ms | 3.1 to 4.0 ms | 2.3 KB a frame |
| Library, opening and scrolling the whole grid of 240 games, cold cache | 0.64 ms | 3.5 to 3.6 ms | 4.5 KB a frame |
| Moving through all sections and back | 0.25 to 0.27 ms | 1.1 to 1.2 ms | 2.3 KB a frame |
| A game's page, opened and closed | 0.23 to 0.25 ms | 1.4 to 2.1 ms | 1.8 KB a frame |
| Launch transition, quick menu over a game, return | 0.21 ms | 0.8 ms | 1.3 KB a frame |

The same run on GitHub's Linux runner, in CI (`VERIFIED-CI`, Linux): averages of 0.16 to 0.49 ms, 99 of 100 frames under 0.7 to 3.2 ms, every part within the limits.

On the Windows runner, the Host's own cost while a game has the screen (its focus poll, process tracking and controller polling) is measured in every run and written into the run's report; the test fails above a quarter of one core. In the run of the 1.0.0 commit it was 156 ms of processor time in the first three seconds after a game's start, 5.2 % of one core of the runner (`VERIFIED-CI`). That window includes the start itself, when the Host looks most often; what it costs minutes into a game on a real PC has not been measured, and is the first thing to look at if a real PC shows the Host in Task Manager.

For scale: a frame is 16.7 ms at 60 Hz, 6.9 ms at 144 Hz and 4.2 ms at 240 Hz. The rarer slow frames in the first two rows are the ones in which a picture is handed to the graphics card or a row of cards gets its names; the highest single frames (8 to 10 ms) are the very first frames after the start, when everything is made.

Behind a game (`--script idle`, packaged build, same machine): rendering off, 14 MB of pictures kept, 195 ms of processor time in 6 seconds, which is about 3 % of one core of that machine. `VERIFIED-LOCAL`.

### What the pass changed

- **Less garbage in every frame.** The UI thread allocated 4.5 to 8.9 KB in every frame; it now allocates 1.3 to 4.5 KB. The causes were small and everywhere: reading a label's text back from the engine to see whether it changed (each read makes a new string), putting together the names of pictures and the line under a game's title anew in every frame, and lists made only to be thrown away. Fewer allocations mean fewer pauses of the garbage collector, which are the kind of hitch nobody can place.
- **The packaged UI is compiled ahead of time** (`PublishReadyToRun`). Before, the first use of a screen waited for the just-in-time compiler in the middle of an animation. Moving through the sections went from 2.2 ms to 1.1 ms at the 99th percentile, a game's page from 3.3 ms to about 1.8 ms, the launch transition from 1.5 ms to 0.8 ms. The package grew by about 4 MB.
- **The library sets up the rows it keeps ready off screen a few cards at a time**, not a whole row in one frame.
- **The measuring run itself**, with a breakdown of where slower frames spend their time and which part of a frame allocates. It stays in the code and in CI.

### Not done, and why

- The pictures' decoded bytes are still allocated on background threads for each picture (100 to 200 KB a frame while a cold cache fills). Pooling them would save the collector work, but those threads are not the UI's, and the measured effect on frames was too small to justify the risk before 1.0.
- Handing a picture to the graphics card takes about half a millisecond on the software renderer. On a real card it is expected to be a fraction of that; it is one a frame at most either way.
