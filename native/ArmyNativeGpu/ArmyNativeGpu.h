#pragma once
#include <stdint.h>

#ifdef ARMY_NATIVE_GPU_EXPORTS
#define ARMY_NATIVE_GPU_API extern "C" __declspec(dllexport)
#else
#define ARMY_NATIVE_GPU_API extern "C" __declspec(dllimport)
#endif

// Opaque native objects. Their layout is private to the DLL.
typedef struct ArmyNativeContext ArmyNativeContext;
typedef struct ArmyNativeBuffer ArmyNativeBuffer;

// ABI version 1. Probe returns 1 when the output buffer is too small,
// 0 on success, and a negative value on an API/initialization error.
ARMY_NATIVE_GPU_API uint32_t ArmyNative_GetAbiVersion(void);
ARMY_NATIVE_GPU_API int32_t ArmyNative_ProbeD3D12(char* jsonBuffer, uint32_t capacity, uint32_t* requiredBytes);

// adapterIndex selects a hardware adapter from DXGI high-performance order.
// Use UINT32_MAX to request the WARP software adapter (useful for diagnostics/tests).
// Functions return 0 on success or a failing HRESULT as int32_t.
ARMY_NATIVE_GPU_API int32_t ArmyNative_CreateContext(uint32_t adapterIndex, ArmyNativeContext** context);
ARMY_NATIVE_GPU_API void ArmyNative_DestroyContext(ArmyNativeContext* context);

// heapType: 0 = DEFAULT (GPU local), 1 = UPLOAD (CPU writable), 2 = READBACK (CPU readable).
ARMY_NATIVE_GPU_API int32_t ArmyNative_CreateBuffer(ArmyNativeContext* context, uint64_t sizeBytes, uint32_t heapType, ArmyNativeBuffer** buffer);
ARMY_NATIVE_GPU_API int32_t ArmyNative_WriteUploadBuffer(ArmyNativeBuffer* buffer, const void* data, uint64_t sizeBytes);
ARMY_NATIVE_GPU_API void ArmyNative_DestroyBuffer(ArmyNativeBuffer* buffer);

// Submits an empty DIRECT command list and waits for its fence.
// This validates queue submission and GPU synchronization; it is not game command translation.
ARMY_NATIVE_GPU_API int32_t ArmyNative_SubmitEmptyFrame(ArmyNativeContext* context, uint32_t timeoutMs, uint64_t* completedFenceValue);

// Creates an off-screen RGBA8 render target, clears it, copies it to a readback
// buffer and returns the first pixel packed as 0xAABBGGRR. This validates
// resource transitions, RTV descriptors, clear commands, copies and readback.
ARMY_NATIVE_GPU_API int32_t ArmyNative_RenderClearAndReadback(
    ArmyNativeContext* context,
    uint32_t width,
    uint32_t height,
    float red,
    float green,
    float blue,
    float alpha,
    uint32_t timeoutMs,
    uint32_t* firstPixelRgba);

// Uploads CPU data, copies it through a DEFAULT-heap GPU buffer, copies it to a
// READBACK buffer, waits for completion and verifies the returned bytes.
// checksum is FNV-1a 64-bit over the bytes read back from the GPU.
ARMY_NATIVE_GPU_API int32_t ArmyNative_CopyBufferAndReadback(
    ArmyNativeContext* context,
    const void* sourceData,
    uint64_t sizeBytes,
    uint32_t timeoutMs,
    uint64_t* checksum);

// Copies a validated range between caller-owned GPU buffers, reads the destination
// range back and returns its FNV-1a checksum. Source must be UPLOAD or DEFAULT;
// destination must be DEFAULT. The operation is synchronous unless it times out.
ARMY_NATIVE_GPU_API int32_t ArmyNative_CopyBufferRegionAndReadback(
    ArmyNativeContext* context,
    ArmyNativeBuffer* source,
    ArmyNativeBuffer* destination,
    uint64_t sourceOffset,
    uint64_t destinationOffset,
    uint64_t sizeBytes,
    uint32_t timeoutMs,
    uint64_t* checksum);

// Writes CPU data into an existing DEFAULT buffer through a temporary UPLOAD resource.
// The destination returns to its tracked resource state after the copy completes.
ARMY_NATIVE_GPU_API int32_t ArmyNative_WriteDefaultBuffer(
    ArmyNativeContext* context,
    ArmyNativeBuffer* destination,
    const void* data,
    uint64_t sizeBytes,
    uint32_t timeoutMs);

// Submits a tracked D3D12 transition for a DEFAULT buffer.
// States use the D3D12_RESOURCE_STATE_* numeric values.
ARMY_NATIVE_GPU_API int32_t ArmyNative_TransitionBuffer(
    ArmyNativeContext* context,
    ArmyNativeBuffer* buffer,
    uint32_t beforeState,
    uint32_t afterState,
    uint32_t timeoutMs);

// Compiles and dispatches ARMY's built-in deterministic compute shader.
// The shader writes (elementIndex * 3 + 7) into a UAV buffer; the function
// copies the result to READBACK memory, verifies every value and returns FNV-1a.
ARMY_NATIVE_GPU_API int32_t ArmyNative_RunComputeShaderAndReadback(
    ArmyNativeContext* context,
    uint32_t elementCount,
    uint32_t timeoutMs,
    uint64_t* checksum);

// Draws an indexed-by-SV_VertexID triangle with native vertex/pixel shaders into
// an off-screen RGBA8 target. Returns the center pixel and top-left clear pixel
// as 0xAABBGGRR after GPU readback.
ARMY_NATIVE_GPU_API int32_t ArmyNative_RenderTriangleAndReadback(
    ArmyNativeContext* context,
    uint32_t width,
    uint32_t height,
    uint32_t timeoutMs,
    uint32_t* centerPixelRgba,
    uint32_t* cornerPixelRgba);

// Uploads an RGBA8 texture, samples it with a point-filtered pixel shader and
// renders to an off-screen target. Output order: top-left, top-right,
// bottom-left, bottom-right quadrant samples, each packed as 0xAABBGGRR.
ARMY_NATIVE_GPU_API int32_t ArmyNative_RenderTextureAndReadback(
    ArmyNativeContext* context,
    const uint8_t* rgbaPixels,
    uint32_t textureWidth,
    uint32_t textureHeight,
    uint32_t targetWidth,
    uint32_t targetHeight,
    uint32_t timeoutMs,
    uint32_t quadrantPixelsRgba[4]);
