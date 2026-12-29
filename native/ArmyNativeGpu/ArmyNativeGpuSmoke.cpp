#include "ArmyNativeGpu.h"

#include <cstdint>
#include <iostream>
#include <string>
#include <vector>

int main()
{
    if (ArmyNative_GetAbiVersion() != 1)
    {
        std::cerr << "Unexpected ARMY Native GPU ABI version.\n";
        return 1;
    }

    uint32_t required = 0;
    const int32_t sizingResult = ArmyNative_ProbeD3D12(nullptr, 0, &required);
    if (sizingResult != 1 || required < 3)
    {
        std::cerr << "The probe did not report the required output buffer size.\n";
        return 2;
    }

    std::vector<char> buffer(required);
    const int32_t probeResult = ArmyNative_ProbeD3D12(buffer.data(), static_cast<uint32_t>(buffer.size()), &required);
    if (probeResult != 0)
    {
        std::cerr << "The D3D12 probe failed its C ABI contract: " << probeResult << "\n";
        return 3;
    }

    const std::string report(buffer.data());
    if (report.find("\"apiVersion\":1") == std::string::npos ||
        report.find("\"direct3D12Available\":") == std::string::npos ||
        report.find("\"adapters\":[") == std::string::npos)
    {
        std::cerr << "The D3D12 probe returned malformed or incomplete JSON.\n";
        return 4;
    }

    ArmyNativeContext* context = nullptr;
    const int32_t contextResult = ArmyNative_CreateContext(0xFFFFFFFFu, &context);
    if (contextResult != 0 || !context)
    {
        std::cout << "D3D12 WARP device unavailable on this runner; native queue/resource runtime test skipped (HRESULT "
                  << contextResult << ").\n";
        std::cout << "ARMY Native GPU ABI smoke test passed.\n";
        return 0;
    }

    ArmyNativeBuffer* uploadBuffer = nullptr;
    const int32_t createBufferResult = ArmyNative_CreateBuffer(context, 4096, 1, &uploadBuffer);
    if (createBufferResult != 0 || !uploadBuffer)
    {
        ArmyNative_DestroyContext(context);
        std::cerr << "Could not create a D3D12 upload buffer: " << createBufferResult << "\n";
        return 5;
    }

    const uint32_t payload[] = { 0x41524D59u, 1u, 2u, 3u };
    const int32_t writeResult = ArmyNative_WriteUploadBuffer(uploadBuffer, payload, sizeof(payload));
    if (writeResult != 0)
    {
        ArmyNative_DestroyBuffer(uploadBuffer);
        ArmyNative_DestroyContext(context);
        std::cerr << "Could not map/write the D3D12 upload buffer: " << writeResult << "\n";
        return 6;
    }

    uint64_t completedFence = 0;
    const int32_t submitResult = ArmyNative_SubmitEmptyFrame(context, 10000, &completedFence);
    ArmyNative_DestroyBuffer(uploadBuffer);
    ArmyNative_DestroyContext(context);

    if (submitResult != 0 || completedFence == 0)
    {
        std::cerr << "D3D12 command queue/fence synchronization failed: " << submitResult << "\n";
        return 7;
    }

    std::cout << "ARMY Native GPU ABI, D3D12 upload buffer and queue/fence smoke tests passed.\n";
    return 0;
}
