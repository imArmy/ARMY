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

ARMY is an experimental, independent desktop hub that keeps a selected game folder, a separately licensed compatibility runtime, shader preparation and a save workspace in one interface. It is a software-development experiment; it does not create, contain, or replace the game itself.

Choose the folder containing the supported Xbox Series game files. ARMY searches for a known game entry point automatically, remembers the selected folder and configures the compatibility runtime. There is no manual EXE picker.

## Features

- **Folder-first setup:** select the game directory once in ARMY; the supported runtime is configured with that directory.
- **Runtime setup:** download the selected stable runtime directly from its official release page, verify its published SHA-256 checksum, and extract it into ARMY's local data folder.
- **Shader preparation:** run the runtime's documented full offline shader-preparation command before starting the game.
- **Runtime shader streaming:** shaders not covered by pre-preparation are compiled by the runtime when gameplay needs them.
- **System analysis:** detect processor, graphics adapter, dedicated video memory through DXGI, installed RAM and display resolution.
- **Save workspace:** create a local ARMY save folder automatically, move it when needed, import files and back up same-name files before replacement.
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

ARMY stores its own configuration, runtime download, logs, and save workspace under:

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

**Why Vodka Continued may appear in ARMY's technical details:** Vodka Continued is a separate, third-party compatibility runtime used by the current experimental integration to attempt to run supported Xbox Series game files on Windows and to provide shader preparation. It was not created by the ARMY project, is not owned by ARMY, and is not a Rockstar product. When runtime setup is requested, ARMY downloads it from its upstream release host, verifies the published SHA-256 checksum, and manages its installation and launch from the ARMY interface. The runtime remains a distinct component licensed by its authors under **GPL-3.0-or-later**; its identity, source and license are disclosed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [LEGAL.md](LEGAL.md). It is not hidden or represented as ARMY-developed software. ARMY's own source code remains separately licensed under MIT.

**Safety:** the runtime's maintainers warn about a fake download website impersonating the project. ARMY uses only the official release host and verifies the archive against the official SHA-256 file. Never download the runtime from unofficial mirrors.

## Project status

Preview build. Runtime download, checksum verification, graphics-component installation, automatic game-folder configuration, direct game launch and shader preparation are implemented in source and are being validated by GitHub Actions. A successful CI build verifies compilation, not full compatibility with every game installation or GPU.

## Contributing

Bug reports and code contributions are welcome. Never upload game files, proprietary assets, leaked content, or DRM-circumvention code.

## License

ARMY source code: MIT. Third-party components retain their own licenses.
