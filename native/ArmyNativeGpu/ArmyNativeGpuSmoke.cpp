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
    if (submitResult != 0 || completedFence == 0)
    {
        ArmyNative_DestroyBuffer(uploadBuffer);
        ArmyNative_DestroyContext(context);
        std::cerr << "D3D12 command queue/fence synchronization failed: " << submitResult << "\n";
        return 7;
    }

    std::vector<uint8_t> transferPayload(256u * 1024u);
    for (size_t index = 0; index < transferPayload.size(); ++index)
        transferPayload[index] = static_cast<uint8_t>((index * 37u + (index >> 8) + 0x5Au) & 0xFFu);

    uint64_t expectedChecksum = 14695981039346656037ull;
    for (const uint8_t value : transferPayload)
    {
        expectedChecksum ^= value;
        expectedChecksum *= 1099511628211ull;
    }

    uint64_t actualChecksum = 0;
    const int32_t transferResult = ArmyNative_CopyBufferAndReadback(
        context, transferPayload.data(), transferPayload.size(), 10000, &actualChecksum);
    if (transferResult != 0 || actualChecksum != expectedChecksum)
    {
        ArmyNative_DestroyBuffer(uploadBuffer);
        ArmyNative_DestroyContext(context);
        std::cerr << "D3D12 GPU buffer upload/copy/readback failed: " << transferResult
                  << " checksum " << std::hex << actualChecksum << " expected " << expectedChecksum << "\n";
        return 8;
    }

    constexpr uint32_t computeElementCount = 1024;
    uint64_t expectedComputeChecksum = 14695981039346656037ull;
    for (uint32_t index = 0; index < computeElementCount; ++index)
    {
        const uint32_t value = index * 3u + 7u;
        for (uint32_t shift = 0; shift < 32; shift += 8)
        {
            expectedComputeChecksum ^= static_cast<uint8_t>((value >> shift) & 0xFFu);
            expectedComputeChecksum *= 1099511628211ull;
        }
    }

    uint64_t actualComputeChecksum = 0;
    const int32_t computeResult = ArmyNative_RunComputeShaderAndReadback(
        context, computeElementCount, 10000, &actualComputeChecksum);
    if (computeResult != 0 || actualComputeChecksum != expectedComputeChecksum)
    {
        ArmyNative_DestroyBuffer(uploadBuffer);
        ArmyNative_DestroyContext(context);
        std::cerr << "D3D12 compute shader dispatch/readback failed: " << computeResult
                  << " checksum " << std::hex << actualComputeChecksum
                  << " expected " << expectedComputeChecksum << "\n";
        return 9;
    }

    uint32_t firstPixel = 0;
    const int32_t renderResult = ArmyNative_RenderClearAndReadback(
        context, 64, 64, 0.25f, 0.5f, 0.75f, 1.0f, 10000, &firstPixel);
    if (renderResult != 0)
    {
        ArmyNative_DestroyBuffer(uploadBuffer);
        ArmyNative_DestroyContext(context);
        std::cerr << "D3D12 off-screen clear/copy/readback failed: " << renderResult << "\n";
        return 10;
    }

    uint32_t triangleCenter = 0;
    uint32_t triangleCorner = 0;
    const int32_t triangleResult = ArmyNative_RenderTriangleAndReadback(
        context, 128, 128, 10000, &triangleCenter, &triangleCorner);
    if (triangleResult != 0)
    {
        ArmyNative_DestroyBuffer(uploadBuffer);
        ArmyNative_DestroyContext(context);
        std::cerr << "D3D12 vertex/pixel shader triangle render failed: " << triangleResult << "\n";
        return 11;
    }

    const uint8_t triangleRed = static_cast<uint8_t>(triangleCenter & 0xFFu);
    const uint8_t triangleGreen = static_cast<uint8_t>((triangleCenter >> 8) & 0xFFu);
    const uint8_t triangleBlue = static_cast<uint8_t>((triangleCenter >> 16) & 0xFFu);
    const uint8_t triangleAlpha = static_cast<uint8_t>((triangleCenter >> 24) & 0xFFu);
    const uint8_t cornerRed = static_cast<uint8_t>(triangleCorner & 0xFFu);
    const uint8_t cornerGreen = static_cast<uint8_t>((triangleCorner >> 8) & 0xFFu);
    const uint8_t cornerBlue = static_cast<uint8_t>((triangleCorner >> 16) & 0xFFu);
    if (triangleRed < 240 || triangleGreen < 48 || triangleGreen > 54 ||
        triangleBlue < 18 || triangleBlue > 23 || triangleAlpha < 254 ||
        cornerRed < 9 || cornerRed > 11 || cornerGreen < 19 || cornerGreen > 21 ||
        cornerBlue < 39 || cornerBlue > 42)
    {
        std::cerr << "D3D12 triangle pixels do not match shader/clear colors. center=0x"
                  << std::hex << triangleCenter << " corner=0x" << triangleCorner << "\n";
        return 12;
    }

    std::cout << "Triangle pixel verification passed: center=0x" << std::hex
              << triangleCenter << " corner=0x" << triangleCorner << "\n";

    const uint8_t testTextureRgba[16] =
    {
        255, 0, 0, 255,   0, 255, 0, 255,
        0, 0, 255, 255,   255, 255, 0, 255
    };
    uint32_t textureQuadrants[4]{};
    const int32_t textureResult = ArmyNative_RenderTextureAndReadback(
        context, testTextureRgba, 2, 2, 64, 64, 10000, textureQuadrants);
    ArmyNative_DestroyBuffer(uploadBuffer);
    ArmyNative_DestroyContext(context);
    if (textureResult != 0)
    {
        std::cerr << "D3D12 texture upload/sampling/readback failed: " << textureResult << "\n";
        return 13;
    }

    const uint32_t expectedTextureQuadrants[4] =
    {
        0xFF0000FFu, 0xFF00FF00u, 0xFFFF0000u, 0xFF00FFFFu
    };
    for (uint32_t index = 0; index < 4; ++index)
    {
        if (textureQuadrants[index] != expectedTextureQuadrants[index])
        {
            std::cerr << "D3D12 texture sample mismatch at quadrant " << index
                      << ": got 0x" << std::hex << textureQuadrants[index]
                      << " expected 0x" << expectedTextureQuadrants[index] << "\n";
            return 14;
        }
    }
    std::cout << "Texture SRV sampling verified: TL/TR/BL/BR RGBA8 pixels match.\n";

    const uint8_t red = static_cast<uint8_t>(firstPixel & 0xFFu);
    const uint8_t green = static_cast<uint8_t>((firstPixel >> 8) & 0xFFu);
    const uint8_t blue = static_cast<uint8_t>((firstPixel >> 16) & 0xFFu);
    const uint8_t alpha = static_cast<uint8_t>((firstPixel >> 24) & 0xFFu);
    if (red < 63 || red > 65 || green < 127 || green > 129 ||
        blue < 190 || blue > 193 || alpha < 254)
    {
        std::cerr << "D3D12 readback pixel did not match the requested clear color: 0x"
                  << std::hex << firstPixel << "\n";
        return 15;
    }

    std::cout << "ARMY Native GPU ABI, buffer transfer, compute shader, vertex/pixel graphics pipeline, texture upload/sampling, rasterization and readback tests passed.\n";
    return 0;
}
