# RageForge

Independent open-source research and visualization toolkit for RAGE engine game files:
**Grand Theft Auto VI** (`RPF9` archives, `TTPF` texture stores), **Grand Theft Auto V**
(`RPF7`) and **Red Dead Redemption 2** (`RPF8`). GUI + CLI, Windows x64.

Designed for local inspection of lawfully accessible files. Resources are decoded in memory for display and written to disk only when you export them.

[![Discord](https://img.shields.io/badge/Discord-join-5865F2?logo=discord&logoColor=white)](https://discord.gg/4MGdMd2Jh9)

## Features

The GUI opens on a game picker: **GTA VI**, **GTA V** or **RDR2**, each with its own folder.
3D views render with Direct3D 12 (an OpenGL renderer stays available with `--viewport gl`).

### All games

- **Explorer**: browse archives and categories (vehicles, weapons, peds, props, world,
  textures, audio...), search by name, open models, textures, audio, text and hex in viewers.
- **World**: fly over the map in 3D. Map blocks stream around the camera through the game's
  LOD hierarchy, with interiors, water, LOD lights at night, time of day and weather.
- **Export**: raw files, or converted: models as glTF (`.glb`) with PNG textures, textures as
  PNG (and DDS), audio as WAV. A selection or a whole folder exports in one go
  (**File › Export selection converted...**).

### GTA VI

- **World**: the game's own LOD hierarchy (HD, LOD, SLOD1-4, prop batches) up to 16 km,
  timecycle lighting, fog and clouds, sun shadows, placed lights, game shading models.
- **Peds**: cutscene, story and world characters and animals assembled from their modular
  pieces, with outfits, face presets, skin overlays, tattoos and makeup, simulated hair and
  animation clips. Characters export as one skinned glTF, one glTF per part, PNG textures or raw pieces.
- **Library**: every model as thumbnails, with favourites and recents.
- **Textures**: every texture of the texture stores, with the models that use it.
- **Map 2D**: top-down map with terrain, roads, junctions and placements.
- **Textures** (`.ttpf`) decoded to images: AMD Gfx10/RDNA2 detiling + BC1-BC7, Xbox BCPack
  BC1, BC3, BC4, BC5, BC6H and BC7 streams, mip counts recovered from the store layout.
- **Audio** (AWC / Opus) playback and export; **video** (Bink 2) header information.
- **Shaders**: RDNA2 pipeline cache parsed and disassembled (GFX10.3 ISA, pseudo-HLSL).
- **Game data** through the CLI: vehicles, weapons, world layers (roads, navmesh, scenarios,
  lights, water...), environment, cutscenes, animations, audio metadata, meta/PSO, UI and scripts.

### GTA V and RDR2

- Archives opened with the key material you provide (GTA V: your game executable or a
  `magic.dat`; RDR2: a `magic.dat` and a name list from your own tools).
- **World**: the map streamed in 3D with its LODs, interiors, water, lights and terrain blending.
  A map area exports as one GLB (**Export area...** in the World view, **File › Export world area...**).
- Models, texture dictionaries and audio banks open in viewers and export as GLB, PNG and WAV.

## Download

Grab the latest build from [Releases](../../releases):

- `RageForge-gui-win-x64.zip` — the desktop app
- `RageForge-cli-win-x64.zip` — the command line tool

Windows x64, self-contained, nothing to install. The 3D views need a Direct3D 12 GPU
(shader model 6.6, resource binding tier 3).

## Usage

### First launch

1. Pick the game, then its folder (the one that contains the game's `.rpf` archives).
2. **GTA VI**: **Index › Build / update index** scans every archive once (a few minutes) and
   is cached, so later launches only need **Index › Load index**.
   **GTA V / RDR2**: point RageForge to the key material asked for, the archives then open directly.

### Explorer (`Ctrl+1`)

- The tree on the left lists **Categories** and **Archives**. Click a node to list its files.
- Type in the filter box to narrow the current folder; press `Enter` or **Search all** to
  search every archive by name.
- Double-click a file (or `Enter`) to open it in a viewer: models (left drag rotates, right
  drag pans, wheel zooms, double-click resets), textures, audio, text and shaders.
- Right-click files to export them, **Open in World**, **Copy name / path** and **Properties**.

### World (`Ctrl+2`)

- **Load whole map** streams the map: detail loads as you get closer.
- To open one place, search it, choose **Interiors** or **Map** in the filter, select it and
  press **Load selected**.
- Camera: left drag to look, right drag to pan, wheel to zoom, `WASD` / `ZQSD` to move,
  `E` / `Space` up, `C` down, `Shift` faster, `Ctrl` slower.
- **View** changes the time of day, weather, water and lighting.

### Peds (`Ctrl+3`, GTA VI)

- The list shows every character the index knows. Search by name, or filter **People** / **Animals**.
- Select one to assemble it. The **Character** tab on the right holds its outfit and export,
  its parts, animation clips and hair settings.
- Camera: left drag rotates, right drag pans, wheel zooms, double-click resets.

## CLI

```
rageforge index <gameRoot>                        Index every archive (cached)
rageforge search <gameRoot> <text> [n]            Search every archive by name
rageforge show <gameRoot> <name>                  Describe a model, textures, audio, video, place or text
rageforge export <gameRoot> <name> <outDir>       Export a model, or a character with its outfit
rageforge export-all <gameRoot> <filter> <outDir> Export matching files converted (GLB, PNG, WAV)
rageforge world <gameRoot> <out> [x y r]          GTA VI world layers as GeoJSON, JSONL and GLB
rageforge gtav <command> ...                      GTA V: keys, archives, find, extract, textures, models, maps, export, world-export
rageforge rdr2 <command> ...                      RDR2: keys, archives, find, extract, textures, models, maps, export, world-export
```

Run `rageforge` without arguments for the full list.

## Files, network and processes

RageForge opens game archives read-only and never writes to them. It writes only the following,
none of which contains game resources:

| What | Where | Content | Kept |
|---|---|---|---|
| Index cache | `%LOCALAPPDATA%\RageForge\index\` | per archive: offsets, sizes, kinds, categories, names found in resource data or generated, bounds, LOD links, table of contents entries; caches of derived lookups | until deleted |
| Exports | the folder you choose | the files or models you export | yours |
| Settings | `%LOCALAPPDATA%\RageForge\` (`lastfolder.txt`, `gtav_*.txt`, `rdr2_*.txt`, `theme.txt`, `library_gta6.json`) | game folders, paths of the key material and name list you chose, theme, library favourites and recents | until deleted |
| Caches | `%LOCALAPPDATA%\RageForge\thumbs\`, `shadercache\`, `status_snapshot.json` | library thumbnails, compiled renderer shaders, last status page figures | until deleted |
| Crash log (GUI) | `%LOCALAPPDATA%\RageForge\crash.log` | exception messages and stack traces, OS and app version; may contain file paths | until deleted |
| Benchmark and memory logs (opt-in) | the files named by the `RAGEFORGE_BENCH` and `RAGEFORGE_MEMLOG` environment variables | GPU name, frame times, load phases, draw and memory statistics | until deleted; only when a variable is set |

At startup the GUI also deletes temporary files left by earlier versions and by updates
(`%TEMP%\RageForge\*.bk2`, `%TEMP%\RageForge-update\` and the `*.old` files an update leaves next to the app).

**Network.** At startup the GUI sends one HTTPS request to
`https://api.github.com/repos/nullbrik/RageForge/releases/latest` (User-Agent `RageForge-Updater`)
to see whether a newer version exists. No game data, file names or user data are sent. When an
update exists, a green arrow appears: clicking it downloads `RageForge-gui-win-x64.zip` from that
GitHub release (only from `https://github.com/nullbrik/RageForge/releases/download/`) into
`%TEMP%\RageForge-update\`, replaces the app's files and restarts it. If that is not possible, the
release page opens in your browser instead. The CLI makes no network requests.

**Processes.** When you click the update button, the GUI starts a copy of itself from
`%TEMP%\RageForge-update\` (`--finish-update`) that waits for the app to close, copies the new files
over it and starts the updated app; it may start your default browser instead if updating is not possible. When a
supported GTA VI game executable is in the game folder, RageForge also starts a second copy of
itself (`--rpf9-cipher-host`) that loads that executable to read the RPF9 tables of contents; it
exits with the application.

## Build from source

Requires the .NET 10 SDK.

```
dotnet build RageForge.slnx -c Release
```

## Community

Questions, bug reports and findings: join the [Discord](https://discord.gg/4MGdMd2Jh9).

## Project scope

RageForge is independent and is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. It does not provide game files or encryption keys, or modify original game files. Use only lawfully accessible data.

See [LEGAL.md](LEGAL.md) for the project scope and legal framework, [CONTRIBUTING.md](CONTRIBUTING.md) for contribution rules, and [SECURITY.md](SECURITY.md) for security reporting.

## License

RageForge is licensed under the [GNU Lesser General Public License v3.0](LICENSE)
(LGPL-3.0-only). The LGPL supplements the [GNU GPL v3.0](COPYING), included as required.

## Status

For GTA VI, RageForge identifies resources through file carving. When the game executable of a
supported build is in the game folder, it also reads the encrypted RPF9 table of contents (TOC)
through that executable and adds the files only the TOC lists, encrypted ones included. The TOC
stores name hashes, not names; displayed names come from resource metadata or are generated.
GTA V and RDR2 archives are read through their own tables of contents with the key material you provide.
