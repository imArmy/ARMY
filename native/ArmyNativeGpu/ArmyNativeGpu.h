#pragma once
#include <stdint.h>

#ifdef ARMY_NATIVE_GPU_EXPORTS
#define ARMY_NATIVE_GPU_API extern "C" __declspec(dllexport)
#else
#define ARMY_NATIVE_GPU_API extern "C" __declspec(dllimport)
#endif

// Stable C ABI. Returns 1 when the supplied buffer is too small,
// 0 on success, and a negative value on an API/initialization error.
ARMY_NATIVE_GPU_API uint32_t ArmyNative_GetAbiVersion(void);
ARMY_NATIVE_GPU_API int32_t ArmyNative_ProbeD3D12(char* jsonBuffer, uint32_t capacity, uint32_t* requiredBytes);
