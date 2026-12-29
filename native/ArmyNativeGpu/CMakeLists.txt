cmake_minimum_required(VERSION 3.21)
project(ArmyNativeGpu LANGUAGES CXX)

add_library(ArmyNativeGpu SHARED ArmyNativeGpu.cpp ArmyNativeGpu.h)
target_compile_features(ArmyNativeGpu PRIVATE cxx_std_17)
target_compile_definitions(ArmyNativeGpu PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_link_libraries(ArmyNativeGpu PRIVATE d3d12 dxgi d3dcompiler)
set_target_properties(ArmyNativeGpu PROPERTIES
    OUTPUT_NAME "ArmyNativeGpu"
    CXX_VISIBILITY_PRESET hidden
    VISIBILITY_INLINES_HIDDEN YES
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

add_executable(ArmyNativeGpuSmoke ArmyNativeGpuSmoke.cpp)
target_compile_features(ArmyNativeGpuSmoke PRIVATE cxx_std_17)
target_compile_definitions(ArmyNativeGpuSmoke PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_link_libraries(ArmyNativeGpuSmoke PRIVATE ArmyNativeGpu)
set_property(TARGET ArmyNativeGpuSmoke PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

enable_testing()
add_test(NAME ArmyNativeGpu.AbiSmoke COMMAND ArmyNativeGpuSmoke)
