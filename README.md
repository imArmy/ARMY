<div align="center">

<img src="assets/army-banner.svg" alt="ARMY — GTA VI Launcher" width="100%"/>

# ARMY — GTA VI Launcher

**A premium Windows launcher and save manager for your GTA VI setup.**

[![Build](https://github.com/imArmy/ARMY/actions/workflows/build.yml/badge.svg)](https://github.com/imArmy/ARMY/actions/workflows/build.yml)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-6d42b8?logo=windows)](https://www.microsoft.com/windows)
[![.NET](https://img.shields.io/badge/.NET-8.0-512bd4?logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-MIT-24202f)](LICENSE)

*Violet Night • Independent community project • Windows x64*

</div>

---

## What is ARMY?

ARMY is a community-made desktop launcher designed to bring your GTA VI setup, game start, and save files together in one place. Select the installed game folder; ARMY searches it for a likely game executable and launches the detected file from ARMY, use ARMY's automatically created save workspace from the first launch, optionally change its location, and manage backups and imported files without digging through Windows folders.

ARMY does not provide the game itself. You must own and install a legitimate copy through an authorized source, and use only game files already present on your PC.

## Features

| Feature | What it does |
| --- | --- |
| **Game path selection** | Select the game's installation folder; ARMY searches for a likely GTA executable and remembers the folder. |
| **Launch from ARMY** | Starts the selected executable using its game directory as the working folder. |
| **Default save workspace** | ARMY automatically creates `%LOCALAPPDATA%\\ARMY\\Saves` on first launch. You can change this path whenever you want. |
| **Import / replace saves** | Import a save file. If a same-named file exists, ARMY backs it up first. |
| **Local settings** | Stores selected paths in your Windows user profile. |
| **Diagnostic log** | Keeps a local log to help troubleshoot launcher issues. |
| **System analysis** | Detects CPU, GPU, RAM, and display resolution locally, then suggests a conservative general gaming profile. |\n| **Premium interface** | Borderless dark UI with a violet ARMY identity. |

## Planned development

- Verified game/runtime compatibility detection.
- Shader preparation and compilation only when the selected supported runtime exposes a documented workflow.
- Save-game browser with metadata and restore points.
- Multiple profiles and quick backup/restore.\n- Game-specific performance recommendations after verified PC requirements and compatibility data become available.
- Russian and English interface, six selectable themes.
- Signed installer and in-app updates.

Planned features are not represented as available until implemented and tested. Shader compilation is not currently performed by this preview.

## Download

The latest successful GitHub Actions run publishes a self-contained Windows x64 preview:

1. Open [Actions → Build ARMY for Windows](https://github.com/imArmy/ARMY/actions/workflows/build.yml).
2. Open the newest run with a green check mark.
3. Find **Artifacts** at the bottom of the run.
4. Download and extract **ARMY-Windows-x64**.
5. Run **ARMY.exe**.

No Python, Visual Studio, or separate .NET runtime is required to run the published self-contained build.

> This is a portable application artifact, not an installer. Early preview builds may trigger Windows SmartScreen because they are not code-signed. Download only from this official repository.

## How to use

1. Install GTA VI from an authorized source.
2. Open ARMY and select the main folder where the game is installed. ARMY searches inside it for a likely GTA executable.
3. Press **Play** to start the selected executable.
4. Open **Saves**. ARMY has already created its own save workspace; use **Change path** if you want to move it elsewhere.
5. To import a save, select its file. If a same-named file already exists, ARMY creates a timestamped backup before replacing it.

**Important:** Save formats and locations depend on the game version and launch environment. Choose the correct save directory and use compatible save files. Close the game before replacing saves. The default ARMY workspace is not automatically linked to the game's real save directory; set the correct game save location yourself if you want to replace in-game saves.

## System requirements

- Windows 10 or Windows 11, 64-bit.
- x64 processor.
- A legitimate, installed game copy and its required official launcher/runtime.
- No separate .NET runtime required for the self-contained build.

## Build from source

ARMY uses C#, WPF, and .NET 8.

~~~powershell
dotnet restore ARMY.csproj
dotnet run --project ARMY.csproj
dotnet publish ARMY.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
~~~

GitHub Actions builds the Windows x64 artifact on every push to **main**.

## System recommendations\n\nARMY reads hardware details from Windows locally (processor, graphics adapter, installed RAM, and primary display resolution). It uses these values to suggest a general starting profile. The analysis does not change Windows, drivers, game files, or graphics settings. Recommendations are not GTA VI-specific or a compatibility guarantee until an official PC version, requirements, and supported graphics options can be verified.\n\n## Local data and privacy

ARMY stores its settings, logs, and save backups under:

**%LOCALAPPDATA%\ARMY\**

Selected game and save paths are stored locally in settings.json. ARMY creates its default save workspace at `%LOCALAPPDATA%\\ARMY\\Saves`. The current preview does not require an ARMY account.

## Intellectual property, trademarks, and disclaimer

Grand Theft Auto VI, Grand Theft Auto, Rockstar Games, and all related names, logos, characters, artwork, software, and other game content are owned by their respective rights holders, including Rockstar Games and Take-Two Interactive. **ARMY does not own any rights to GTA VI or its intellectual property.**

ARMY is an independent, unofficial community project. It is not affiliated with, endorsed by, sponsored by, or approved by Rockstar Games, Rockstar North, or Take-Two Interactive.

No GTA VI game files or proprietary Rockstar assets are included with or distributed by ARMY. ARMY is a launcher/management utility; it does not grant access to the game, provide a game license, bypass DRM, or circumvent platform protections. Users are responsible for obtaining the game legally and complying with applicable terms and laws.

Any optional third-party components or compatibility tools remain the property of their respective authors and are subject to their own licenses and terms. Their names and trademarks are used only where necessary for identification and compatibility information. ARMY's branding and interface remain independent.

See [LEGAL.md](LEGAL.md) for additional information.

## Project status

**Preview v0.2.0.** The current build can select and remember the game installation folder, search it for a likely GTA executable, launch the detected file, and create a default save workspace automatically (with an option to change its path), open that workspace, and import a save file with a backup of an overwritten same-named file. It does not yet verify that the selected executable is GTA VI, discover saves automatically, compile shaders, integrate a compatibility runtime, or guarantee that a given game setup will work.

## Contributing

Bug reports and carefully documented contributions are welcome. Do not upload game files, leaked assets, copyrighted content, DRM circumvention code, or unverified executable downloads.

## License

Original ARMY source code is released under the MIT License. This does not grant rights to any third-party names, trademarks, game content, or software.
