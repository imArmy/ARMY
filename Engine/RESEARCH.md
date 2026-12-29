# Vodka Continued technical review

## Findings

The current ARMY integration pins Vodka Continued 1.1.3 Stable. The upstream 1.1.3 release describes its Native renderer as experimental and disabled by default. The release notes also document shader preparation before the first Native launch and state that Radeon Native support was disabled in that release because of GPU hangs.

Vodka Continued 1.1.4 Beta 3 is a pre-release, not a stable replacement. It makes Native the default for new RTX installations, but its own release notes say that Native can use about 0.4 GB more VRAM than Legacy and that 8 GB cards may be better served by Legacy. Its published performance comparison was performed on one RTX 4070 SUPER system; AMD, Intel and 8 GB cards were not tested.

**ARMY decision:** keep the pinned 1.1.3 Stable / Legacy path as the safe default for the current 8 GB RTX 5060 Ti system. Research and test Native separately. Do not silently switch the user's working runtime to a beta.

## Subsystems to study

| Upstream area | Responsibility | ARMY direction |
| --- | --- | --- |
| apps/larp | CLI, runtime entry points and launch flow | Keep the external backend behind an ARMY interface first |
| crates/larp-hle | High-level emulation and game/OS services | Audit boundaries and dependencies before any port |
| crates/larp-gpu | GPU host, draw work, pipelines, resource handling and shader replacement | Long-term graphics subsystem candidate; very high-risk area |
| crates/larp-shader | Shader translation, IR and code emission | Isolate and test independently; preserve upstream notices if code is reused |
| crates/larp-ultrawide | Display aspect and ultrawide support | Optional display subsystem |
| shaders/replace | Replacement shader sources and related metadata | Treat as versioned data paired with the matching runtime |

## Important engineering constraints

1. A launcher/backend adapter is not itself a compatibility engine. The hard work is GPU command translation, resource lifetime, shader translation and OS/game service behavior.
2. A shader cache or precompile pass does not prove that every in-game pipeline is ready; the game can still compile shaders dynamically.
3. DLSS, FSR, XeSS and frame generation are integrations, not universal switches. A library being installed does not guarantee that the current game build or GPU can use it.
4. Any comparison must use the same game build, scene, resolution, quality settings and driver. Record native FPS, 1% lows, VRAM, system RAM and crash logs.
5. The current ARMY project is a .NET 8 WPF launcher. A future low-level renderer will likely need a separate native/Rust or C++ component and a stable IPC/ABI boundary; it should not be hidden inside UI event handlers.

## Source and licensing

Vodka Continued is a separately maintained project and its release is explicitly marked as GPL-3.0-or-later. ARMY must keep third-party attribution and license notices. If source code is reused or modified, the corresponding source and GPL obligations must be respected. The initial ARMY Engine contracts in this repository are original interface definitions and do not claim to implement the upstream renderer.
