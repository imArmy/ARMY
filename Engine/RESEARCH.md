# ARMY Native — engineering notes

This document tracks the engineering boundaries of the in-house ARMY Native implementation. It describes current code, not promises of compatibility.

## Current implementation

- The Windows launcher and Core expose a backend contract. The only registered backend is ARMY Native, which deliberately refuses game launch until the required subsystems are complete.
- The native C++ GPU module creates DXGI/D3D12 devices and queues, allocates host GPU buffers, uploads data, performs resource transitions and bounded buffer copies, and reads results back with fence synchronization.
- Automated native diagnostics compile and execute built-in HLSL compute and graphics shaders, render a test triangle, upload/sample a simple RGBA8 texture, and validate readback.
- Managed guest-command validation checks resource handles and lifetimes, state transitions, copy bounds, dispatch dimensions and draw/target constraints.
- The PM4 parser currently validates bounded Type-0, Type-2 and Type-3 packet framing. It does not interpret the target console's packet semantics.
- Experimental guest foundations include AMD64 PE32+ inspection/mapping, import/export inspection, a bounded guest-memory model, a fail-closed subset interpreter and a controlled guest-service dispatch extension point.

## Not implemented

- A verified parser/loader for the target game container and all of its modules.
- A complete AMD64 instruction set, SIMD/FPU, exceptions, interrupts, thread scheduling and the required platform ABI.
- The Xbox system services actually required by the game.
- Full guest GPU packet semantics, guest virtual-memory mapping, resource descriptors and pipeline state.
- Guest shader translation, real game Draw/Dispatch execution, swapchain/presentation and game-frame rendering.
- Integrated keyboard/mouse/gamepad input, audio and storage services.
- End-to-end game launch and compatibility.

## GPU implementation boundary

The built-in compute shader, triangle and texture-sampling paths are diagnostic workloads owned by ARMY. They validate that the host D3D12 device can execute known test commands. They do not execute guest shader bytecode and must not be described as a game renderer.

The managed command translator can represent and validate command categories such as buffer operations, Draw and Dispatch. Translation coverage and validation tests do not by themselves mean the native backend can execute guest Draw/Dispatch. Guest shader modules, descriptor heaps, root-signature mapping, vertex/index streams, render-target bindings and pipeline-state translation are still required.

## Engineering priorities

1. Confirm the exact container and executable formats of a legally obtained target build using read-only inspection.
2. Expand the loader and guest memory model against synthetic fixtures and verified format evidence.
3. Implement only platform services whose interfaces and behavior are established by evidence.
4. Define guest GPU resources, descriptors, states and command semantics before adding execution.
5. Build shader translation and pipeline creation with deterministic conformance tests.
6. Add presentation, input, audio and storage integration.
7. Keep the game-launch gate closed until an end-to-end test demonstrates a real supported path.

## Accuracy rules

- A successful CI build is not proof of game compatibility.
- A D3D12 device is not a game renderer.
- A built-in test triangle is not a translated guest draw call.
- A packet-framing parser is not a console command processor.
- A partial PE mapper/interpreter is not a complete console loader or CPU.
- Never report FPS, DLSS, upscaling or game launch as working without reproducible end-to-end tests.
