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

    std::cout << "ARMY Native GPU ABI smoke test passed.\n";
    return 0;
}
