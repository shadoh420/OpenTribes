# OpenTribes — Interactive Demo Viewer (`demo-viewer` branch)

<img width="1282" height="752" alt="image" src="https://github.com/user-attachments/assets/74bcafcf-bd56-4315-a9ef-8039a361ab80" />


The [demo-viewer branch](https://github.com/shadoh420/OpenTribes/tree/demo-viewer) adds an interactive 3D viewer for Starsiege: Tribes `.rec` recordings (wire versions 1.0, 1.1, and 1.2). It also reads Tribes 1.40/1.41 packed assets, including `.zip` archives, `.png` textures, and `.ogg` audio and voice packs.

This repository is a public fork of [victorprocure/OpenTribes](https://github.com/victorprocure/OpenTribes). Upstream license clarification is pending. Supply your own Tribes installation and recordings.

## Quick start: view a `.rec` demo

1. Clone the viewer branch.

```powershell
git clone --branch demo-viewer https://github.com/shadoh420/OpenTribes.git
cd OpenTribes
```

2. Build the client with the .NET 10 SDK. On Windows, put `SDL3.dll` next to `tribes.exe` after the build.

```powershell
dotnet build OpenTribes.Client/OpenTribes.Client.csproj -c Release
```

3. Start the viewer with a `.rec` file. Set `--root` to a writable copy of your Tribes folder.

```powershell
.\OpenTribes.Client\bin\Release\net10.0\tribes.exe `
  --root "C:\Path\To\TribesCopy" `
  --windowed --size 1280x720 `
  --view "C:\Path\To\Recordings\match.rec"
```

## Demo viewer features

- **Fast seeking and rewind:** Builds periodic 8-second in-memory world checkpoints on load so scrubbing forward or backward is instantaneous without reloading the map.
- **Timeline event markers and live stats:**
  - **Blood Eagle (BE) flag captures:** tall orange-red markers with a white top pip.
  - **Diamond Sword (DS) flag captures:** tall cyan markers with a white top pip.
  - **Midairs (`MA`):** gold markers; **Kills (`K`):** green markers; **Deaths (`D`):** muted rose markers.
  - Live running counters (`BE`, `DS`, `K`, `D`, and `MA` when present) update up to the current playback time.
  - Hovering over the timeline shows the timestamp and nearest event without spoiling future events during playback.
- **Top-left chat HUD:** Displays color-coded game chat (system, broadcast, global, team, commander) with voice tags stripped, synchronized across seeks and rewinds.
- **Tribes 1.40/1.41 compatibility:** Reads v1.0, v1.1, and v1.2 `.rec` streams, mounts `.zip` volumes and `base/voices/*.zip` voice packs, decodes `.png` textures, and decodes `.ogg` SFX and voice audio.
- **Smooth playback:** Interpolates camera movement and thrown item/flag arcs between server packets.

## Demo viewer controls

| Input | Action |
|---|---|
| Click / drag timeline | Seek or rewind immediately |
| Click HUD buttons | `\|<` start, `-5S`, `PLAY`/`PAUSE`, `+5S`, `>\|` end, `<EV`/`EV>` prev/next event, `SPD-`, `1X`, `SPD+` |
| `Space` or `K` | Play / Pause |
| `Left` / `Right` | Seek `-5 s` / `+5 s` (hold `Shift` for `-30 s` / `+30 s`) |
| `,` / `.` | Step backward / forward one `32 ms` tick |
| `[` / `]` or `-` / `=` | Decrease / increase speed (`0.1x`, `0.25x`, `0.5x`, `1x`, `2x`, `4x`, `8x`, `16x`) |
| `1` or `Backspace` | Reset speed to `1x` |
| `P`, `B`, or `PageUp` | Jump to previous event (`3 s` lead-in; hold `Shift` for exact time) |
| `N` or `PageDown` | Jump to next event (`3 s` lead-in; hold `Shift` for exact time) |
| `Home` / `End` | Jump to demo start / near end |
| `C` | Show / hide top-left chat HUD |
| `M` | Mute / unmute audio |
| `H` | Show / hide bottom timeline HUD |

---

## Upstream OpenTribes documentation

OpenTribes is a reimplementation of Starsiege: Tribes (version 1.11) in C#. It has a dedicated server and a game
client, and runs on Linux, Windows and macOS.
It uses the data files from your own copy of the game. No game data is included here.

## What you need

- The .NET 10 SDK.
- SDL3. On Linux install your distribution's `SDL3` package. On Windows and macOS put `SDL3.dll` or
  `libSDL3.0.dylib` next to the `tribes` executable, or install it system-wide.
- A graphics driver with OpenGL 3.3.
- An installed copy of Tribes 1.11. The folder that contains `base/` is the game directory used below.

## Build

    dotnet build OpenTribes.sln
    dotnet publish OpenTribes.sln -o out

Publishing puts the programs in `out/`:

| Program | What it is |
|---|---|
| `tribes` | The game client |
| `tribes-server` | The dedicated server |
| `tribes-netclient` | A headless client for testing connections and reading `.rec` demos |
| `scriptrun` | Runs a Tribes console script outside the game |

## Run a server

    out/tribes-server --root /path/to/Tribes -- -dedicated Broadside

Replace `Broadside` with any mission name. The server listens on UDP port 28001 by default (`$Server::Port` in the
server scripts). Run `out/tribes-server` with a wrong option to see all its options. The main ones are `--port`,
`--hostname`, `--password` and `--max-players`.

## Run the client

The client writes settings into the game directory (`config/`, `temp/`), so point it at a copy of your install if you
want to keep the original untouched.
If the game directory is read-only, the client keeps its files in a per-user folder instead.

    out/tribes --root /path/to/Tribes --windowed

This starts the stock menus. To join a server directly:

    out/tribes --root /path/to/Tribes --windowed +connect 127.0.0.1:28001

Useful options:

| Option | Effect |
|---|---|
| `--windowed` | Stay in a window, even when the game settings ask for full screen |
| `--fullscreen-windowed` | Full screen as a borderless window at the desktop resolution, instead of switching the display to the game's full screen resolution. The Video options page has the same setting as a check box |
| `--no-audio` | Start without sound |
| `--allow-remote` | Allow connecting to servers outside this machine, and let a hosted public game announce itself to master servers outside it. Without it the client only talks to 127.0.0.1 |
| `--allow-browser` | Let in-game links open in your web browser |
| `--stock-aim` (on `main`) | Turn the view only when a move is sent, every 32 ms, as the original does. Without it the view also follows the mouse input of the move still being built |
| `+connect HOST:PORT` | Join that server at start-up |
| `-host MISSION` | Host that mission from this process and join it |
| `-mod NAME` | Load a mod folder |

The master server list is empty, so join servers by address.

## Run the tests

    dotnet test OpenTribes.sln

## Run the benchmarks on `main`

    dotnet run -c Release --project OpenTribes.Benchmarks -- --filter '*'

See [the benchmark README](OpenTribes.Benchmarks/README.md) for single benchmarks and the short run.

## Builds for other platforms

    dotnet publish OpenTribes.Client -c Release -r win-x64 --self-contained -o dist/win-x64

Other targets are `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64` and `osx-arm64`. Copy the SDL3 library for that
platform into the output folder. macOS builds are not signed. After downloading one, run
`xattr -dr com.apple.quarantine <folder>` before starting it.

Only Linux x64 and Windows x64 (under Wine) have been tried so far.

## Status

The server and client are playable. Open gaps are tracked in [GitHub issues](https://github.com/victorprocure/OpenTribes/issues). [TODO.md](TODO.md) is a frozen list of what was done and open on 2026-11-05.
