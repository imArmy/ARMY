<div align="center">

<img src="assets/army-banner.svg" alt="ARMY — GTA VI Companion" width="100%"/>

# ARMY — GTA VI Companion

**A clean, independent Windows hub for system diagnostics and compatibility research.**

[![Build](https://github.com/imArmy/ARMY/actions/workflows/build.yml/badge.svg)](https://github.com/imArmy/ARMY/actions/workflows/build.yml)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-6d42b8?logo=windows)](https://www.microsoft.com/windows)
[![.NET](https://img.shields.io/badge/.NET-8.0-512bd4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Language](https://img.shields.io/badge/languages-RU%20%7C%20EN-8b5cf6)](#features)
[![License](https://img.shields.io/badge/license-MIT-24202f)](LICENSE)

*Violet Night. Built for Windows. Made by the community.*

</div>

---

## What is ARMY?

ARMY is an independent desktop companion for people researching Windows system readiness and compatibility around **Grand Theft Auto VI**. It brings useful machine information, a focused interface, and project resources together in one lightweight control center.

ARMY is **not** a game, game launcher authorized by Rockstar, compatibility guarantee, or replacement for an official game installation. It does not contain GTA VI.

## Features

| Feature | Description |
| --- | --- |
| **System overview** | Reads Windows version, processor, graphics adapter, memory, and system architecture. |
| **Compatibility workspace** | Displays the detected hardware and OS information in one place. |
| **Six visual themes** | Violet Night, Cyber Blue, Sunset, Emerald, Light, and OLED Black. |
| **Two interface languages** | Russian and English. |
| **Local diagnostic log** | Stores basic app events in your local Windows profile. |
| **Borderless desktop UI** | A modern WPF window with a compact navigation sidebar. |

### Screenshots

The current preview uses a dark, violet-first visual language. Application screenshots will be added after the interface has been exercised on supported Windows systems.

## Download the Windows preview

The latest successful GitHub Actions run publishes a self-contained Windows x64 application:

1. Open **[Actions → Build ARMY for Windows](https://github.com/imArmy/ARMY/actions/workflows/build.yml)**.
2. Select the newest run with a green check mark.
3. Scroll to **Artifacts**.
4. Download **ARMY-Windows-x64** and extract the ZIP.
5. Run `ARMY.exe`.

**You do not need to install Python, Visual Studio, or the .NET runtime to run the published self-contained build.** Windows SmartScreen may show a warning because early preview builds are not code-signed. Only download builds from this repository and inspect them before running.

> The Actions artifact is an application executable, not an installer. A signed setup package is not available yet.

## System requirements

- Windows 10 or Windows 11, 64-bit.
- x64 processor.
- Internet connection only for opening external project links or downloading updates.
- No separate .NET runtime required for the self-contained published build.

## Build from source

ARMY uses **C#**, **WPF**, and **.NET 8**.

On a Windows development machine with the .NET 8 SDK:

```powershell
dotnet restore ARMY.csproj
dotnet run --project ARMY.csproj
dotnet publish ARMY.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

GitHub Actions also builds the Windows x64 artifact automatically when changes are pushed to `main`.

## Privacy

ARMY's current preview reads basic system information locally to display it in the application. It writes its diagnostic log to:

```
%LOCALAPPDATA%\ARMY\logs\army.log
```

The preview does not require a user account. Do not send diagnostic logs publicly without checking them for information you do not want to share.

## Intellectual property and trademarks

**All rights to Grand Theft Auto VI, the Grand Theft Auto series, Rockstar Games names and marks, and all associated game content belong to their respective owners, including Rockstar Games and Take-Two Interactive. ARMY does not own the rights to GTA VI or its content.**

ARMY is an independent fan/community software project. It is **not affiliated with, endorsed by, sponsored by, or officially connected to Rockstar Games, Rockstar North, or Take-Two Interactive**.

No GTA VI game files, copyrighted game assets, or Rockstar software are included or distributed by this repository. ARMY does not bypass DRM or other technical protections. GTA VI must be acquired through official, authorized channels. Third-party compatibility tools mentioned by the project remain the responsibility of their own developers and rights holders.

See **[LEGAL.md](LEGAL.md)** for the full notice.

## Project status

**Early preview — v0.1.0.** The interface and basic system diagnostics are implemented. The project is still being tested; compatibility integrations, update management, installer packaging, code signing, and in-app screenshot documentation are not yet available.

## Contributing

Issues, bug reports, and carefully documented contributions are welcome. Please do not submit copyrighted game files, leaked material, DRM circumvention code, or unverified executable downloads.

## License

The original ARMY source code is released under the MIT License. See [LICENSE](LICENSE). This license does not grant rights to Rockstar Games or other third-party intellectual property.
