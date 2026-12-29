ARMY — QUICK START GUIDE
=========================

WHAT IS INCLUDED
- ARMY.exe — portable Windows x64 launcher.
- ArmyNativeGpu.dll — ARMY's native graphics module (keep it beside ARMY.exe).
- README_RU.txt — Russian instructions.
- README_EN.txt — this English guide.
- LICENSES.txt — license and third-party software information.

INSTALLATION
1. Extract the entire archive into its own folder, for example C:\Games\ARMY.
2. Run ARMY.exe.
3. Windows SmartScreen may warn about an unsigned preview build. Only run the file if it was downloaded from the official ARMY repository and you trust the source. Do not disable your antivirus to run it.
4. On the ARMY home page, select the folder containing your legally obtained files for a supported game build.
5. Select “Install runtime”. An internet connection is required for the initial runtime download.
6. If needed, prepare shaders and select a save profile.
7. In “Camera & perspective”, choose your preferred mode and FOV, then save ARMY settings.
8. Select “Play”. In-game camera control is not connected yet; ARMY Native is still under development.

REQUIREMENTS AND LIMITATIONS
- Windows 10/11, 64-bit.
- Compatible Xbox Series game files obtained lawfully are required.
- ARMY Native GPU now performs a local Direct3D 12 check: device creation, a test render and pixel readback. This is a graphics foundation and diagnostic, not yet a full replacement for the compatibility runtime.
- Third-party runtime launching is disabled. ARMY Native does not yet implement the complete Xbox/Windows ABI and cannot launch GTA VI independently.
- Camera preferences are stored in ARMY settings. The engine now contains basic camera math (first-/third-person views, horizontal FOV, and an F7 input handler), but integration with the game's rendering pipeline is not implemented yet. These settings do not currently change GTA VI's camera.
- ARMY is not an official GTA VI PC port, is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive.
- ARMY does not contain game files and does not provide a game license.
- Compatibility and performance are not guaranteed. Having ARMY.exe does not mean that a particular game build will run.
- Installing graphics DLLs does not guarantee that a game/runtime supports DLSS, FSR, XeSS, or Frame Generation.
- No 30 FPS or other performance target is guaranteed.

IMPORTANT
- Do not delete ArmyNativeGpu.dll; ARMY uses it for its own Direct3D 12 diagnostics.
- Keep the README and LICENSES files; they contain instructions and third-party notices.
- Do not download the runtime from unknown websites or mirrors.
- Back up save data before importing or replacing it.
- The game-exit command may terminate the game without saving progress. Save in-game first.
- ARMY settings, logs, and runtime are normally stored under %LOCALAPPDATA%\ARMY\.
- Diagnostic log: %LOCALAPPDATA%\ARMY\logs\army.log.

SUPPORT AND SOURCE CODE
https://github.com/imArmy/ARMY
Builds:
https://github.com/imArmy/ARMY/actions/workflows/build.yml

ARMY is an independent experimental project. Use at your own risk.
