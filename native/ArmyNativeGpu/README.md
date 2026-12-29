# ARMY Native GPU bootstrap

This module is the first original native component of ARMY Native. It creates a DXGI factory, enumerates hardware adapters and attempts to create a Direct3D 12 device. It exposes a versioned C ABI so the .NET host can consume diagnostics without depending on C++ object layout.

## Current scope

- Implemented: DXGI hardware-adapter enumeration.
- Implemented: Direct3D 12 device-creation probe at feature level 11_0.
- Implemented: JSON diagnostic report and stable C ABI version 1.
- Not implemented: command-list translation, guest GPU memory/resource emulation, shader translation, guest OS services, or game launch.

This is not yet a game compatibility runtime and must not be selected as a launch backend. The probe only confirms that the host can create a D3D12 device; it does not prove that a particular game can run.

## Build

Use Visual Studio 2022 C++ tools and CMake on Windows:

```powershell
cmake -S native/ArmyNativeGpu -B out/ArmyNativeGpu -A x64
cmake --build out/ArmyNativeGpu --config Release
```

The exported API is declared in `ArmyNativeGpu.h`. Call `ArmyNative_GetAbiVersion` before using `ArmyNative_ProbeD3D12`.
