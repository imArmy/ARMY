<div align="center">

<img src="assets/army-banner.svg" alt="ARMY" width="100%"/>

# ARMY — Game Launcher

**A clean Windows hub for your game setup, runtime, shader preparation and saves.**

[![Build](https://github.com/imArmy/ARMY/actions/workflows/build.yml/badge.svg)](https://github.com/imArmy/ARMY/actions/workflows/build.yml)
[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-6d42b8?logo=windows)](https://www.microsoft.com/windows)
[![.NET](https://img.shields.io/badge/.NET-8-512bd4?logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/ARMY%20source-MIT-24202f)](LICENSE)

*Violet Night · Windows x64 · Independent experimental project*

</div>

> **An apology and clarification to Rockstar Games, Take-Two Interactive, and everyone who worked on Grand Theft Auto VI:** We sincerely apologize if this fan-made experiment causes confusion, concern, or gives the impression that we claim ownership of or official involvement with the game. ARMY is an independent, unofficial project created for experimental purposes and to explore software development and AI-assisted development workflows. It is not an official port, product, or release, and it is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive.

---

## Overview

ARMY is an experimental Windows launcher built around the project's own ARMY engine and tools. ARMY's own code handles the desktop interface, hardware and game-folder detection, profiles and settings, installation workflow, save workspace, backups and local diagnostics. A separate third-party compatibility runtime is used only for the compatibility tasks that the current project does not implement itself: translating/bridging supported Xbox Series game files for execution on Windows, starting that game build, and running the runtime's shader-preparation pipeline. ARMY coordinates these tasks and presents them in one interface; it does not create, contain, or replace the game itself.

Choose the folder containing the supported Xbox Series game files. ARMY searches for a known game entry point automatically, remembers the selected folder and configures the compatibility runtime. There is no manual EXE picker.

## Features

- **Folder-first setup:** select the game directory once in ARMY; the supported runtime is configured with that directory.
- **ARMY engine and launcher:** the project's own code provides the interface, hardware detection, game-folder and executable discovery, settings storage, profile selection, runtime setup orchestration, save management, backups and logs.
- **Compatibility backend:** the separate runtime is used for the Windows compatibility/translation layer, game-process launch and its supported shader preparation and shader streaming. These are backend functions, not ARMY-owned game-engine code.
- **Runtime setup:** when required, ARMY downloads the separate runtime from its official upstream release, verifies the published SHA-256 checksum, and installs it into ARMY's local data folder.
- **Shader preparation:** ARMY controls the workflow and selected profile; the actual offline shader-preparation operation is performed by the compatibility backend. Shaders not covered by pre-preparation may be compiled by that backend during gameplay.
- **System analysis:** detect processor, graphics adapter, dedicated video memory through DXGI, installed RAM and display resolution.
- **Save profiles:** create isolated profiles, select the active profile for the next launch, import a save file or a complete `data` / `7952987A` / `saves` folder, and create timestamped backups before replacing existing data. ARMY passes the selected profile's data root through the runtime's documented `LARP_DATA_DIR` override.
- **Local diagnostics:** write troubleshooting details to a local log.

## Compatibility and requirements

The current runtime integration targets **Vodka Continued 1.1.3 Stable**.

- Windows 10/11 x64.
- AVX2-capable processor.
- NVIDIA RTX graphics card with at least 8 GB of dedicated VRAM for the supported normal renderer. AMD support is experimental upstream.
- Your own legally obtained copy of the supported Xbox Series game files.
- Internet connection for the first runtime download.

The runtime is a compatibility layer for supported Xbox Series game files; it is not a native Rockstar PC release. Compatibility depends on the exact game build and the runtime's requirements. ARMY does not include game files, console firmware, proprietary Rockstar assets or a game licence.

## First launch

1. Download and run the latest successful **ARMY-Windows-x64** artifact from [GitHub Actions](https://github.com/imArmy/ARMY/actions/workflows/build.yml).
2. In ARMY, select the folder containing the unpacked supported game files. ARMY checks common entry-point names (`game_scarlett_master.exe`, `GTA6.exe`, `GTA6Game.exe`, `GTA6-Win64-Shipping.exe`, `PlayGTAVI.exe` and `game.exe`) automatically; the runtime may still require a specific supported game build.
3. Press **Install game environment** or **Play**. ARMY downloads the stable runtime from its official upstream release, checks the SHA-256 digest published with that release and installs it under `%LOCALAPPDATA%\ARMY\Runtime`.
4. ARMY runs the runtime's included, checksum-verifying component installer for Direct3D 12, replacement shaders, DLSS, Streamline, FSR and SDL3.
5. Press **Prepare shaders** to pre-translate shaders and warm the supported pipeline cache. Full preparation can take a while.
6. Press **Play**. ARMY locates a known game entry point automatically and launches it through the runtime CLI; no EXE picker is required. Detecting a different filename does not guarantee that the selected build is compatible with the runtime.

The runtime may still compile shaders the first time a particular effect or scene is needed. This is expected: offline preparation cannot guarantee that every possible in-game shader or pipeline has already been encountered.

## Shader preparation modes

ARMY chooses the runtime's documented shader mode from detected memory headroom: **Fast** below 16 GB RAM or 8 GB VRAM, **Balanced** for mid-range systems, and **Full** only at 32 GB RAM and 12 GB VRAM or more. It passes the same automatically selected console profile to both preparation and gameplay. For systems with up to 8.5 GB dedicated VRAM or 16 GB RAM, it chooses the lower-memory Series S profile; otherwise it chooses Series X. Keep the shader cache between launches and updates unless troubleshooting instructions say otherwise.

## Local data

ARMY stores its own configuration, runtime download, logs, and isolated save profiles under:

`%LOCALAPPDATA%\ARMY\`

The compatibility runtime is installed automatically in an ARMY-managed folder and uses a portable configuration there. Its setup and launch are managed from ARMY; the third-party component and its license remain disclosed in the legal notices. This keeps its game path, settings and shader cache separate from another existing runtime installation.

## Download

1. Open [Actions → Build ARMY for Windows](https://github.com/imArmy/ARMY/actions/workflows/build.yml).
2. Choose the newest run with a green check mark.
3. Download **ARMY-Windows-x64** from its Artifacts section.
4. Extract the archive and run `ARMY.exe`.

The artifact is a portable self-contained application, not an installer. No Python, IDE or separate .NET runtime is required. Preview builds are not code-signed and may display a Windows SmartScreen warning.

## Legal and third-party software

ARMY is independent and is not affiliated with, endorsed by or sponsored by Rockstar Games or Take-Two Interactive. Grand Theft Auto VI, Rockstar Games and related names and marks belong to their respective rights holders. ARMY does not own those rights and does not distribute game files or bypass DRM.

**What ARMY uses Vodka Continued for:** the current build uses this separate third-party runtime as a narrowly scoped compatibility backend. Its responsibilities are (1) the compatibility/translation layer needed to attempt execution of supported Xbox Series game files on Windows, (2) starting the supported game build, and (3) the runtime's shader preparation and in-game shader compilation pipeline. It is not the ARMY launcher, settings system, hardware detection, game-file discovery, save manager, backup system or user interface: those are implemented in ARMY's own code. We do not claim that the compatibility backend is our own engine, and we do not claim that ARMY independently implements the console-to-Windows compatibility layer. Vodka Continued is not developed, owned or maintained by ARMY and is not a Rockstar product. When setup is requested, ARMY downloads it from the official upstream release host and verifies the published SHA-256 checksum. The component remains separately licensed by its authors under **GPL-3.0-or-later**; its identity, source and license are disclosed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [LEGAL.md](LEGAL.md). ARMY's own source code remains separately licensed under MIT.

**Safety:** the runtime's maintainers warn about a fake download website impersonating the project. ARMY uses only the official release host and verifies the archive against the official SHA-256 file. Never download the runtime from unofficial mirrors.

## Project status

Preview build. Runtime download, checksum verification, graphics-component installation, automatic game-folder configuration, direct game launch and shader preparation are implemented in source and are being validated by GitHub Actions. A successful CI build verifies compilation, not full compatibility with every game installation or GPU.

## Contributing

Bug reports and code contributions are welcome. Never upload game files, proprietary assets, leaked content, or DRM-circumvention code.

## License

ARMY source code: MIT. Third-party components retain their own licenses.
