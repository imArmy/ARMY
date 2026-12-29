#define ARMY_NATIVE_GPU_EXPORTS
#include "ArmyNativeGpu.h"

#include <windows.h>
#include <dxgi1_6.h>
#include <d3d12.h>
#include <wrl/client.h>

#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <string>
#include <vector>

#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "d3d12.lib")

using Microsoft::WRL::ComPtr;

namespace
{
    std::string ToUtf8(const wchar_t* value)
    {
        if (!value || !*value) return {};
        const int length = WideCharToMultiByte(CP_UTF8, 0, value, -1, nullptr, 0, nullptr, nullptr);
        if (length <= 1) return {};
        std::string result(static_cast<size_t>(length), '\0');
        WideCharToMultiByte(CP_UTF8, 0, value, -1, result.data(), length, nullptr, nullptr);
        result.pop_back();
        return result;
    }

    std::string JsonEscape(const std::string& value)
    {
        std::string result;
        result.reserve(value.size() + 8);
        for (const unsigned char ch : value)
        {
            switch (ch)
            {
            case '"': result += "\\\""; break;
            case '\\': result += "\\\\"; break;
            case '\n': result += "\\n"; break;
            case '\r': result += "\\r"; break;
            case '\t': result += "\\t"; break;
            default:
                if (ch >= 0x20) result += static_cast<char>(ch);
                break;
            }
        }
        return result;
    }

    std::string HResultText(HRESULT value)
    {
        char buffer[16]{};
        std::snprintf(buffer, sizeof(buffer), "0x%08X", static_cast<unsigned int>(value));
        return buffer;
    }

    std::string BuildReport()
    {
        ComPtr<IDXGIFactory6> factory;
        const HRESULT factoryResult = CreateDXGIFactory2(0, IID_PPV_ARGS(&factory));
        if (FAILED(factoryResult))
            return "{\"apiVersion\":1,\"direct3D12Available\":false,\"error\":\"CreateDXGIFactory2 " + HResultText(factoryResult) + "\",\"adapters\":[]}";

        std::string json = "{\"apiVersion\":1,\"direct3D12Available\":false,\"adapters\":[";
        bool first = true;
        for (UINT index = 0; index < 16; ++index)
        {
            ComPtr<IDXGIAdapter1> adapter;
            const HRESULT enumResult = factory->EnumAdapterByGpuPreference(
                index, DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, IID_PPV_ARGS(&adapter));
            if (enumResult == DXGI_ERROR_NOT_FOUND) break;
            if (FAILED(enumResult)) continue;

            DXGI_ADAPTER_DESC1 description{};
            if (FAILED(adapter->GetDesc1(&description))) continue;
            if ((description.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0) continue;

            ComPtr<ID3D12Device> device;
            const HRESULT deviceResult = D3D12CreateDevice(
                adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device));

            if (!first) json += ",";
            first = false;
            json += "{\"name\":\"" + JsonEscape(ToUtf8(description.Description)) + "\",";
            json += "\"vendorId\":" + std::to_string(description.VendorId) + ",";
            json += "\"deviceId\":" + std::to_string(description.DeviceId) + ",";
            json += "\"dedicatedVideoMemoryBytes\":" + std::to_string(description.DedicatedVideoMemory) + ",";
            json += "\"d3d12DeviceCreated\":" + std::string(SUCCEEDED(deviceResult) ? "true" : "false");
            if (FAILED(deviceResult))
                json += ",\"deviceError\":\"" + HResultText(deviceResult) + "\"";
            json += "}";

            if (SUCCEEDED(deviceResult))
            if (SUCCEEDED(deviceResult))
            {
                const std::string unavailable = "\"direct3D12Available\":false";
                const auto marker = json.find(unavailable);
                if (marker != std::string::npos)
                    json.replace(marker, unavailable.size(), "\"direct3D12Available\":true");
            }
        }

        json += "]}";
        return json;
    }
}

uint32_t ArmyNative_GetAbiVersion(void)
{
    return 1;
}

int32_t ArmyNative_ProbeD3D12(char* jsonBuffer, uint32_t capacity, uint32_t* requiredBytes)
{
    if (!requiredBytes) return -2;
    try
    {
        const std::string report = BuildReport();
        *requiredBytes = static_cast<uint32_t>(report.size() + 1);
        if (!jsonBuffer || capacity < *requiredBytes) return 1;
        std::copy(report.begin(), report.end(), jsonBuffer);
        jsonBuffer[report.size()] = '\0';
        return 0;
    }
    catch (...)
    {
        *requiredBytes = 0;
        return -3;
    }
}
