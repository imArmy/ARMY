ARMY — QUICK START GUIDE
=========================

WHAT IS INCLUDED
- ARMY.exe — portable Windows x64 launcher.
- ArmyNativeGpu.dll — ARMY's own native graphics module. Keep it beside ARMY.exe.
- README_RU.txt and README_EN.txt — user guides.
- LICENSES.txt — license and component provenance information.

INSTALLATION
1. Extract the entire archive into its own folder, for example C:\Games\ARMY.
2. Run ARMY.exe.
3. Windows SmartScreen may warn about an unsigned preview build. Only run it if it came from the official ARMY repository. Do not disable your antivirus.
4. Open the diagnostics section and review the available launcher settings.

IMPORTANT: CURRENT STATUS
- ARMY Native is an original engine under development.
- No third-party game runtime is included, downloaded, or launched by the current build.
- The current version does not launch GTA VI and is not a finished PC port.
- ARMY Native GPU can create a Direct3D 12 device, manage test GPU buffers, run built-in compute/graphics/texture diagnostics, and read results back.
- These tests use built-in test shaders and data. They are not GTA VI rendering.
- The guest CPU, loader, GPU command model and PM4 parser are limited experimental subsystems. A complete Xbox/Windows ABI, game services and game renderer are not implemented.
- Camera preferences are saved, but in-game GTA VI camera control is not connected.
- DLSS, FSR, XeSS, Frame Generation and any specific FPS target are not guaranteed.

SYSTEM REQUIREMENTS
- Windows 10/11, 64-bit.
- Direct3D 12-compatible graphics adapter for hardware GPU tests.

IMPORTANT
- Do not delete ArmyNativeGpu.dll; ARMY uses it for its own Direct3D 12 diagnostics.
- Extract the full archive instead of running the EXE from inside the ZIP.
- Do not disable antivirus or download unknown DLL files.
- ARMY does not contain game files or provide a game license.
- ARMY settings and logs are stored under %LOCALAPPDATA%\ARMY\.

SOURCE AND BUILDS
https://github.com/imArmy/ARMY
https://github.com/imArmy/ARMY/actions

ARMY is an independent experimental project. Game compatibility and game launch are not implemented yet.
