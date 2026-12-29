# ARMY Native GPU bootstrap

This module is the first original native component of ARMY Native. It creates a DXGI factory, enumerates hardware adapters and initializes a Direct3D 12 device. It exposes a versioned C ABI so the .NET host can consume diagnostics without depending on C++ object layout.

## Implemented

- DXGI hardware-adapter enumeration and Direct3D 12 capability probe.
- D3D12 device/context creation for a selected hardware adapter or WARP.
- A DIRECT command queue, command allocator, graphics command list and fence.
- Empty command-list submission with fence signaling and bounded CPU wait.
- Committed buffer-resource allocation on DEFAULT, UPLOAD and READBACK heaps.
- CPU mapping and writes for UPLOAD buffers.
- End-to-end GPU buffer roundtrip: upload heap → DEFAULT GPU resource → READBACK heap, with resource barriers, queue/fence synchronization, byte-for-byte verification and FNV-1a checksum.
- Runtime HLSL compute shader compilation, root signature and compute PSO creation, UAV descriptor/resource setup, dispatch, UAV/transition barriers, readback and per-element verification.
- Off-screen RGBA8 render target creation, RTV descriptor allocation, resource-state barriers, clear command, texture-to-readback copy and CPU pixel verification.
- Native graphics pipeline: runtime HLSL vertex/pixel shader compilation, root signature, graphics PSO, triangle-list rasterization, viewport/scissor setup, RTV output and GPU readback of both the triangle center and untouched background.
- RGBA8 texture upload through an aligned UPLOAD-heap footprint, copy into a DEFAULT-heap texture, SRV descriptor creation, point-clamp static sampler, Pixel Shader texture sampling, and four-quadrant GPU readback verification.
- Opaque C ABI handles, HRESULT-based errors and an ABI smoke test.
- Windows CI configuration/build/test integration.

## Current limits

This is a native host-GPU foundation, not a game compatibility runtime. The module can execute an off-screen clear, a built-in shader-driven triangle and a simple RGBA8 texture-sampling pass. It does not yet translate guest graphics commands, track guest resource state, implement swapchain/presentation, support game-specific texture formats/mips/compression, translate guest shaders, emulate guest OS services, or launch a game. It must not be selected as a game launch backend.

The WARP test is skipped when the Windows runner does not expose a usable D3D12 WARP device; the ABI and native module build are still tested.

## C ABI overview

- `ArmyNative_CreateContext(adapterIndex, &context)`: create a D3D12 device and DIRECT queue. Use `0xFFFFFFFF` for WARP.
- `ArmyNative_CreateBuffer(context, size, heapType, &buffer)`: heap type 0 DEFAULT, 1 UPLOAD, 2 READBACK.
- `ArmyNative_WriteUploadBuffer(buffer, data, size)`: map and write an UPLOAD buffer.
- `ArmyNative_SubmitEmptyFrame(context, timeoutMs, &completedFence)`: submit an empty command list and wait for its fence.
- `ArmyNative_RenderClearAndReadback(...)`: execute an off-screen RGBA8 clear, copy it to a readback buffer and return the first pixel for validation.
- `ArmyNative_RenderTriangleAndReadback(...)`: compile built-in vertex/pixel shaders, create a graphics PSO, rasterize a triangle to an off-screen RGBA8 target and return center/background pixels for validation.
- `ArmyNative_RenderTextureAndReadback(...)`: upload tightly packed RGBA8 pixels, create an SRV, sample the texture in a pixel shader and return four quadrant pixels from an off-screen target.
- `ArmyNative_CopyBufferAndReadback(...)`: copy up to 64 MiB from CPU memory through a DEFAULT-heap GPU buffer to a READBACK buffer, verify every byte and return an FNV-1a checksum.
- `ArmyNative_RunComputeShaderAndReadback(...)`: compile and dispatch a built-in `cs_5_1` shader over a bounded UAV buffer, read back its results and verify the deterministic output.
- Destroy functions release opaque handles.

All functions return 0 on success or a failing HRESULT represented as `int32_t`.

## Build

Use Visual Studio 2022 C++ tools and CMake on Windows:

```powershell
cmake -S native/ArmyNativeGpu -B out/ArmyNativeGpu -A x64
cmake --build out/ArmyNativeGpu --config Release
ctest --test-dir out/ArmyNativeGpu -C Release --output-on-failure
```
