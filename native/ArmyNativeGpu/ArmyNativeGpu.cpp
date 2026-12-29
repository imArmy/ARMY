#define ARMY_NATIVE_GPU_EXPORTS
#include "ArmyNativeGpu.h"

#include <windows.h>
#include <dxgi1_6.h>
#include <d3d12.h>
#include <d3dcompiler.h>
#include <wrl/client.h>

#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <new>
#include <string>
#include <utility>
#include <vector>
#include <cmath>

#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "d3d12.lib")
#pragma comment(lib, "d3dcompiler.lib")

using Microsoft::WRL::ComPtr;

struct ArmyNativePendingGpuObjects
{
    uint64_t fenceValue = 0;
    ComPtr<ID3D12Resource> renderTarget;
    ComPtr<ID3D12Resource> readback;
    ComPtr<ID3D12DescriptorHeap> rtvHeap;
    ComPtr<ID3D12Resource> uploadBuffer;
    ComPtr<ID3D12Resource> defaultBuffer;
    ComPtr<ID3D12DescriptorHeap> shaderDescriptorHeap;
    ComPtr<ID3D12RootSignature> rootSignature;
    ComPtr<ID3D12PipelineState> pipelineState;
    ComPtr<ID3D12Resource> retainedSourceBuffer;
    ComPtr<ID3D12Resource> retainedDestinationBuffer;
};

struct ArmyNativeContext
{
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;
    ComPtr<ID3D12Fence> fence;
    ComPtr<ID3D12CommandAllocator> allocator;
    ComPtr<ID3D12GraphicsCommandList> commandList;
    HANDLE fenceEvent = nullptr;
    uint64_t nextFenceValue = 1;
    std::vector<ArmyNativePendingGpuObjects> pendingGpuObjects;
    std::mutex submissionMutex;
};

struct ArmyNativeBuffer
{
    ComPtr<ID3D12Resource> resource;
    uint64_t sizeBytes = 0;
    uint32_t heapType = 0;
    D3D12_RESOURCE_STATES state = D3D12_RESOURCE_STATE_COMMON;
};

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

    HRESULT CreateContextInternal(uint32_t adapterIndex, ArmyNativeContext** output)
    {
        if (!output) return E_POINTER;
        *output = nullptr;

        ComPtr<IDXGIFactory6> factory;
        HRESULT hr = CreateDXGIFactory2(0, IID_PPV_ARGS(&factory));
        if (FAILED(hr)) return hr;

        ComPtr<ID3D12Device> device;
        if (adapterIndex == UINT32_MAX)
        {
            ComPtr<IDXGIAdapter> warpAdapter;
            hr = factory->EnumWarpAdapter(IID_PPV_ARGS(&warpAdapter));
            if (FAILED(hr)) return hr;
            hr = D3D12CreateDevice(warpAdapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device));
            if (FAILED(hr)) return hr;
        }
        else
        {
            uint32_t hardwareIndex = 0;
            bool found = false;
            for (UINT index = 0; index < 32; ++index)
            {
                ComPtr<IDXGIAdapter1> adapter;
                hr = factory->EnumAdapterByGpuPreference(
                    index, DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, IID_PPV_ARGS(&adapter));
                if (hr == DXGI_ERROR_NOT_FOUND) break;
                if (FAILED(hr)) continue;

                DXGI_ADAPTER_DESC1 description{};
                if (FAILED(adapter->GetDesc1(&description)) ||
                    (description.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0)
                    continue;

                if (hardwareIndex++ != adapterIndex) continue;
                hr = D3D12CreateDevice(adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device));
                if (FAILED(hr)) return hr;
                found = true;
                break;
            }
            if (!found) return DXGI_ERROR_NOT_FOUND;
        }

        auto context = new (std::nothrow) ArmyNativeContext();
        if (!context) return E_OUTOFMEMORY;
        context->device = device;

        D3D12_COMMAND_QUEUE_DESC queueDescription{};
        queueDescription.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
        queueDescription.Priority = D3D12_COMMAND_QUEUE_PRIORITY_NORMAL;
        queueDescription.Flags = D3D12_COMMAND_QUEUE_FLAG_NONE;
        queueDescription.NodeMask = 0;

        hr = context->device->CreateCommandQueue(&queueDescription, IID_PPV_ARGS(&context->queue));
        if (SUCCEEDED(hr))
            hr = context->device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&context->fence));
        if (SUCCEEDED(hr))
            hr = context->device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&context->allocator));
        if (SUCCEEDED(hr))
            hr = context->device->CreateCommandList(
                0, D3D12_COMMAND_LIST_TYPE_DIRECT, context->allocator.Get(), nullptr,
                IID_PPV_ARGS(&context->commandList));
        if (SUCCEEDED(hr))
            hr = context->commandList->Close();
        if (SUCCEEDED(hr))
        {
            context->fenceEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);
            if (!context->fenceEvent) hr = HRESULT_FROM_WIN32(GetLastError());
        }

        if (FAILED(hr))
        {
            if (context->fenceEvent) CloseHandle(context->fenceEvent);
            delete context;
            return hr;
        }

        *output = context;
        return S_OK;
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

int32_t ArmyNative_CreateContext(uint32_t adapterIndex, ArmyNativeContext** context)
{
    try { return static_cast<int32_t>(CreateContextInternal(adapterIndex, context)); }
    catch (...) { if (context) *context = nullptr; return static_cast<int32_t>(E_OUTOFMEMORY); }
}

void ArmyNative_DestroyContext(ArmyNativeContext* context)
{
    if (!context) return;
    if (context->queue && context->fence && context->fenceEvent)
    {
        const uint64_t flushValue = context->nextFenceValue++;
        if (SUCCEEDED(context->queue->Signal(context->fence.Get(), flushValue)) &&
            ResetEvent(context->fenceEvent) &&
            SUCCEEDED(context->fence->SetEventOnCompletion(flushValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
    }
    context->pendingGpuObjects.clear();
    if (context->fenceEvent) CloseHandle(context->fenceEvent);
    delete context;
}

int32_t ArmyNative_CreateBuffer(ArmyNativeContext* context, uint64_t sizeBytes, uint32_t heapType, ArmyNativeBuffer** buffer)
{
    if (!context || !buffer || sizeBytes == 0 || sizeBytes > static_cast<uint64_t>(UINT64_MAX / 2))
        return static_cast<int32_t>(E_INVALIDARG);
    *buffer = nullptr;

    D3D12_HEAP_TYPE nativeHeapType;
    D3D12_RESOURCE_STATES initialState;
    switch (heapType)
    {
    case 0: nativeHeapType = D3D12_HEAP_TYPE_DEFAULT; initialState = D3D12_RESOURCE_STATE_COMMON; break;
    case 1: nativeHeapType = D3D12_HEAP_TYPE_UPLOAD; initialState = D3D12_RESOURCE_STATE_GENERIC_READ; break;
    case 2: nativeHeapType = D3D12_HEAP_TYPE_READBACK; initialState = D3D12_RESOURCE_STATE_COPY_DEST; break;
    default: return static_cast<int32_t>(E_INVALIDARG);
    }

    D3D12_HEAP_PROPERTIES heapProperties{};
    heapProperties.Type = nativeHeapType;
    heapProperties.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    heapProperties.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    heapProperties.CreationNodeMask = 1;
    heapProperties.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC description{};
    description.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    description.Alignment = 0;
    description.Width = sizeBytes;
    description.Height = 1;
    description.DepthOrArraySize = 1;
    description.MipLevels = 1;
    description.Format = DXGI_FORMAT_UNKNOWN;
    description.SampleDesc.Count = 1;
    description.SampleDesc.Quality = 0;
    description.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    description.Flags = D3D12_RESOURCE_FLAG_NONE;

    auto result = new (std::nothrow) ArmyNativeBuffer();
    if (!result) return static_cast<int32_t>(E_OUTOFMEMORY);
    const HRESULT hr = context->device->CreateCommittedResource(
        &heapProperties, D3D12_HEAP_FLAG_NONE, &description, initialState,
        nullptr, IID_PPV_ARGS(&result->resource));
    if (FAILED(hr)) { delete result; return static_cast<int32_t>(hr); }

    result->sizeBytes = sizeBytes;
    result->heapType = heapType;
    result->state = initialState;
    *buffer = result;
    return 0;
}

int32_t ArmyNative_WriteUploadBuffer(ArmyNativeBuffer* buffer, const void* data, uint64_t sizeBytes)
{
    if (!buffer || !buffer->resource || !data || buffer->heapType != 1 ||
        sizeBytes == 0 || sizeBytes > buffer->sizeBytes)
        return static_cast<int32_t>(E_INVALIDARG);

    D3D12_RANGE readRange{0, 0};
    void* mapped = nullptr;
    HRESULT hr = buffer->resource->Map(0, &readRange, &mapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    std::memcpy(mapped, data, static_cast<size_t>(sizeBytes));
    D3D12_RANGE writtenRange{0, static_cast<SIZE_T>(sizeBytes)};
    buffer->resource->Unmap(0, &writtenRange);
    return 0;
}

void ArmyNative_DestroyBuffer(ArmyNativeBuffer* buffer)
{
    delete buffer;
}

int32_t ArmyNative_CopyBufferRegionAndReadback(
    ArmyNativeContext* context,
    ArmyNativeBuffer* source,
    ArmyNativeBuffer* destination,
    uint64_t sourceOffset,
    uint64_t destinationOffset,
    uint64_t sizeBytes,
    uint32_t timeoutMs,
    uint64_t* checksum)
{
    if (!context || !source || !destination || !checksum ||
        source == destination || !source->resource || !destination->resource ||
        (source->heapType != 0 && source->heapType != 1) ||
        destination->heapType != 0 || sizeBytes == 0 ||
        sourceOffset > source->sizeBytes || sizeBytes > source->sizeBytes - sourceOffset ||
        destinationOffset > destination->sizeBytes || sizeBytes > destination->sizeBytes - destinationOffset ||
        sizeBytes > static_cast<uint64_t>(SIZE_MAX))
        return static_cast<int32_t>(E_INVALIDARG);
    *checksum = 0;

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    const uint64_t previous = context->fence->GetCompletedValue();
    if (previous == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [previous](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= previous; }),
        context->pendingGpuObjects.end());

    D3D12_HEAP_PROPERTIES readbackHeap{};
    readbackHeap.Type = D3D12_HEAP_TYPE_READBACK;
    readbackHeap.CreationNodeMask = 1;
    readbackHeap.VisibleNodeMask = 1;
    D3D12_RESOURCE_DESC readbackDesc{};
    readbackDesc.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    readbackDesc.Width = sizeBytes;
    readbackDesc.Height = 1;
    readbackDesc.DepthOrArraySize = 1;
    readbackDesc.MipLevels = 1;
    readbackDesc.Format = DXGI_FORMAT_UNKNOWN;
    readbackDesc.SampleDesc.Count = 1;
    readbackDesc.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    ComPtr<ID3D12Resource> readback;
    HRESULT hr = context->device->CreateCommittedResource(
        &readbackHeap, D3D12_HEAP_FLAG_NONE, &readbackDesc,
        D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readback));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), nullptr);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    const auto transition = [context](ID3D12Resource* resource,
        D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after)
    {
        if (before == after) return;
        D3D12_RESOURCE_BARRIER barrier{};
        barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition.pResource = resource;
        barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        barrier.Transition.StateBefore = before;
        barrier.Transition.StateAfter = after;
        context->commandList->ResourceBarrier(1, &barrier);
    };

    const D3D12_RESOURCE_STATES sourceOriginal = source->state;
    const D3D12_RESOURCE_STATES destinationOriginal = destination->state;
    if (source->heapType == 0)
        transition(source->resource.Get(), sourceOriginal, D3D12_RESOURCE_STATE_COPY_SOURCE);
    transition(destination->resource.Get(), destinationOriginal, D3D12_RESOURCE_STATE_COPY_DEST);
    context->commandList->CopyBufferRegion(destination->resource.Get(), destinationOffset,
        source->resource.Get(), sourceOffset, sizeBytes);
    transition(destination->resource.Get(), D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_COPY_SOURCE);
    context->commandList->CopyBufferRegion(readback.Get(), 0, destination->resource.Get(), destinationOffset, sizeBytes);
    transition(destination->resource.Get(), D3D12_RESOURCE_STATE_COPY_SOURCE, destinationOriginal);
    if (source->heapType == 0)
        transition(source->resource.Get(), D3D12_RESOURCE_STATE_COPY_SOURCE, sourceOriginal);

    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* lists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, lists);
    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    ArmyNativePendingGpuObjects pending{};
    pending.fenceValue = fenceValue;
    pending.readback = readback;
    pending.retainedSourceBuffer = source->resource;
    pending.retainedDestinationBuffer = destination->resource;
    context->pendingGpuObjects.push_back(std::move(pending));

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    D3D12_RANGE readRange{ 0, static_cast<SIZE_T>(sizeBytes) };
    void* mapped = nullptr;
    hr = readback->Map(0, &readRange, &mapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    const auto* bytes = static_cast<const uint8_t*>(mapped);
    uint64_t hash = 14695981039346656037ull;
    for (uint64_t index = 0; index < sizeBytes; ++index)
    {
        hash ^= bytes[static_cast<size_t>(index)];
        hash *= 1099511628211ull;
    }
    D3D12_RANGE noWrite{ 0, 0 };
    readback->Unmap(0, &noWrite);
    *checksum = hash;
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());
    return 0;
}


int32_t ArmyNative_WriteDefaultBuffer(
    ArmyNativeContext* context,
    ArmyNativeBuffer* destination,
    const void* data,
    uint64_t sizeBytes,
    uint32_t timeoutMs)
{
    if (!context || !destination || !destination->resource || !data ||
        destination->heapType != 0 || sizeBytes == 0 ||
        sizeBytes > destination->sizeBytes || sizeBytes > static_cast<uint64_t>(SIZE_MAX))
        return static_cast<int32_t>(E_INVALIDARG);

    D3D12_HEAP_PROPERTIES uploadHeap{};
    uploadHeap.Type = D3D12_HEAP_TYPE_UPLOAD;
    uploadHeap.CreationNodeMask = 1;
    uploadHeap.VisibleNodeMask = 1;
    D3D12_RESOURCE_DESC uploadDesc{};
    uploadDesc.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    uploadDesc.Width = sizeBytes;
    uploadDesc.Height = 1;
    uploadDesc.DepthOrArraySize = 1;
    uploadDesc.MipLevels = 1;
    uploadDesc.Format = DXGI_FORMAT_UNKNOWN;
    uploadDesc.SampleDesc.Count = 1;
    uploadDesc.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;

    ComPtr<ID3D12Resource> upload;
    HRESULT hr = context->device->CreateCommittedResource(
        &uploadHeap, D3D12_HEAP_FLAG_NONE, &uploadDesc,
        D3D12_RESOURCE_STATE_GENERIC_READ, nullptr, IID_PPV_ARGS(&upload));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_RANGE noRead{ 0, 0 };
    void* mapped = nullptr;
    hr = upload->Map(0, &noRead, &mapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    std::memcpy(mapped, data, static_cast<size_t>(sizeBytes));
    D3D12_RANGE written{ 0, static_cast<SIZE_T>(sizeBytes) };
    upload->Unmap(0, &written);

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    const uint64_t completedBefore = context->fence->GetCompletedValue();
    if (completedBefore == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completedBefore](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completedBefore; }),
        context->pendingGpuObjects.end());

    hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), nullptr);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    const D3D12_RESOURCE_STATES originalState = destination->state;
    if (originalState != D3D12_RESOURCE_STATE_COPY_DEST)
    {
        D3D12_RESOURCE_BARRIER barrier{};
        barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition.pResource = destination->resource.Get();
        barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        barrier.Transition.StateBefore = originalState;
        barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_DEST;
        context->commandList->ResourceBarrier(1, &barrier);
    }
    context->commandList->CopyBufferRegion(destination->resource.Get(), 0, upload.Get(), 0, sizeBytes);
    if (originalState != D3D12_RESOURCE_STATE_COPY_DEST)
    {
        D3D12_RESOURCE_BARRIER barrier{};
        barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition.pResource = destination->resource.Get();
        barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
        barrier.Transition.StateAfter = originalState;
        context->commandList->ResourceBarrier(1, &barrier);
    }

    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* lists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, lists);
    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    try
    {
        ArmyNativePendingGpuObjects pending{};
        pending.fenceValue = fenceValue;
        pending.uploadBuffer = upload;
        pending.defaultBuffer = destination->resource;
        context->pendingGpuObjects.push_back(std::move(pending));
    }
    catch (...)
    {
        if (SUCCEEDED(context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
        return static_cast<int32_t>(E_OUTOFMEMORY);
    }

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());
    return 0;
}

int32_t ArmyNative_TransitionBuffer(
    ArmyNativeContext* context,
    ArmyNativeBuffer* buffer,
    uint32_t beforeState,
    uint32_t afterState,
    uint32_t timeoutMs)
{
    if (!context || !buffer || !buffer->resource || buffer->heapType != 0)
        return static_cast<int32_t>(E_INVALIDARG);
    const auto isSupported = [](uint32_t state)
    {
        return state == D3D12_RESOURCE_STATE_COMMON ||
            state == D3D12_RESOURCE_STATE_COPY_SOURCE ||
            state == D3D12_RESOURCE_STATE_COPY_DEST ||
            state == D3D12_RESOURCE_STATE_UNORDERED_ACCESS ||
            state == D3D12_RESOURCE_STATE_RENDER_TARGET ||
            state == D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE ||
            state == D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE ||
            state == (D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
    };
    if (!isSupported(beforeState) || !isSupported(afterState))
        return static_cast<int32_t>(E_INVALIDARG);

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    if (buffer->state != static_cast<D3D12_RESOURCE_STATES>(beforeState))
        return static_cast<int32_t>(E_INVALIDARG);
    if (beforeState == afterState) return 0;

    const uint64_t completedBefore = context->fence->GetCompletedValue();
    if (completedBefore == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completedBefore](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completedBefore; }),
        context->pendingGpuObjects.end());

    HRESULT hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), nullptr);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition.pResource = buffer->resource.Get();
    barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    barrier.Transition.StateBefore = static_cast<D3D12_RESOURCE_STATES>(beforeState);
    barrier.Transition.StateAfter = static_cast<D3D12_RESOURCE_STATES>(afterState);
    context->commandList->ResourceBarrier(1, &barrier);
    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* lists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, lists);
    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    buffer->state = static_cast<D3D12_RESOURCE_STATES>(afterState);

    try
    {
        ArmyNativePendingGpuObjects pending{};
        pending.fenceValue = fenceValue;
        pending.defaultBuffer = buffer->resource;
        context->pendingGpuObjects.push_back(std::move(pending));
    }
    catch (...)
    {
        if (SUCCEEDED(context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
        return static_cast<int32_t>(E_OUTOFMEMORY);
    }

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());
    return 0;
}

int32_t ArmyNative_SubmitEmptyFrame(ArmyNativeContext* context, uint32_t timeoutMs, uint64_t* completedFenceValue)
{
    if (!context || !completedFenceValue) return static_cast<int32_t>(E_INVALIDARG);
    *completedFenceValue = 0;

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    HRESULT hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), nullptr);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    ID3D12CommandList* commandLists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, commandLists);

    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    if (context->fence->GetCompletedValue() < fenceValue)
    {
        // A previous timed-out wait may have signaled this auto-reset event later.
        // Reset before registering the new fence target to avoid a stale wake-up.
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT) return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    *completedFenceValue = context->fence->GetCompletedValue();
    if (*completedFenceValue == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    return 0;
}


int32_t ArmyNative_RenderClearAndReadback(
    ArmyNativeContext* context,
    uint32_t width,
    uint32_t height,
    float red,
    float green,
    float blue,
    float alpha,
    uint32_t timeoutMs,
    uint32_t* firstPixelRgba)
{
    if (!context || !firstPixelRgba || width == 0 || height == 0 ||
        width > 16384 || height > 16384 ||
        !std::isfinite(red) || !std::isfinite(green) || !std::isfinite(blue) || !std::isfinite(alpha) ||
        red < 0.0f || red > 1.0f || green < 0.0f || green > 1.0f ||
        blue < 0.0f || blue > 1.0f || alpha < 0.0f || alpha > 1.0f)
        return static_cast<int32_t>(E_INVALIDARG);
    *firstPixelRgba = 0;

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    const uint64_t previouslyCompleted = context->fence->GetCompletedValue();
    if (previouslyCompleted == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [previouslyCompleted](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= previouslyCompleted; }),
        context->pendingGpuObjects.end());

    const uint64_t rowBytes = static_cast<uint64_t>(width) * 4u;
    const uint64_t rowPitch = (rowBytes + D3D12_TEXTURE_DATA_PITCH_ALIGNMENT - 1u) &
        ~(static_cast<uint64_t>(D3D12_TEXTURE_DATA_PITCH_ALIGNMENT) - 1u);
    const uint64_t readbackBytes = rowPitch * height;

    D3D12_HEAP_PROPERTIES defaultHeap{};
    defaultHeap.Type = D3D12_HEAP_TYPE_DEFAULT;
    defaultHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    defaultHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    defaultHeap.CreationNodeMask = 1;
    defaultHeap.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC textureDescription{};
    textureDescription.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    textureDescription.Alignment = 0;
    textureDescription.Width = width;
    textureDescription.Height = height;
    textureDescription.DepthOrArraySize = 1;
    textureDescription.MipLevels = 1;
    textureDescription.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    textureDescription.SampleDesc.Count = 1;
    textureDescription.SampleDesc.Quality = 0;
    textureDescription.Layout = D3D12_TEXTURE_LAYOUT_UNKNOWN;
    textureDescription.Flags = D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;

    const float clearColor[4] = { red, green, blue, alpha };
    D3D12_CLEAR_VALUE optimizedClear{};
    optimizedClear.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    std::copy(clearColor, clearColor + 4, optimizedClear.Color);

    ComPtr<ID3D12Resource> renderTarget;
    HRESULT hr = context->device->CreateCommittedResource(
        &defaultHeap, D3D12_HEAP_FLAG_NONE, &textureDescription,
        D3D12_RESOURCE_STATE_COMMON, &optimizedClear, IID_PPV_ARGS(&renderTarget));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_DESCRIPTOR_HEAP_DESC rtvHeapDescription{};
    rtvHeapDescription.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV;
    rtvHeapDescription.NumDescriptors = 1;
    rtvHeapDescription.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_NONE;
    rtvHeapDescription.NodeMask = 0;

    ComPtr<ID3D12DescriptorHeap> rtvHeap;
    hr = context->device->CreateDescriptorHeap(&rtvHeapDescription, IID_PPV_ARGS(&rtvHeap));
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    const D3D12_CPU_DESCRIPTOR_HANDLE rtvHandle = rtvHeap->GetCPUDescriptorHandleForHeapStart();
    context->device->CreateRenderTargetView(renderTarget.Get(), nullptr, rtvHandle);

    D3D12_HEAP_PROPERTIES readbackHeap{};
    readbackHeap.Type = D3D12_HEAP_TYPE_READBACK;
    readbackHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    readbackHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    readbackHeap.CreationNodeMask = 1;
    readbackHeap.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC readbackDescription{};
    readbackDescription.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    readbackDescription.Width = readbackBytes;
    readbackDescription.Height = 1;
    readbackDescription.DepthOrArraySize = 1;
    readbackDescription.MipLevels = 1;
    readbackDescription.Format = DXGI_FORMAT_UNKNOWN;
    readbackDescription.SampleDesc.Count = 1;
    readbackDescription.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;

    ComPtr<ID3D12Resource> readback;
    hr = context->device->CreateCommittedResource(
        &readbackHeap, D3D12_HEAP_FLAG_NONE, &readbackDescription,
        D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readback));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), nullptr);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Flags = D3D12_RESOURCE_BARRIER_FLAG_NONE;
    barrier.Transition.pResource = renderTarget.Get();
    barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_COMMON;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_RENDER_TARGET;
    context->commandList->ResourceBarrier(1, &barrier);
    context->commandList->ClearRenderTargetView(rtvHandle, clearColor, 0, nullptr);

    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_RENDER_TARGET;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
    context->commandList->ResourceBarrier(1, &barrier);

    D3D12_TEXTURE_COPY_LOCATION sourceLocation{};
    sourceLocation.pResource = renderTarget.Get();
    sourceLocation.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    sourceLocation.SubresourceIndex = 0;

    D3D12_TEXTURE_COPY_LOCATION destinationLocation{};
    destinationLocation.pResource = readback.Get();
    destinationLocation.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
    destinationLocation.PlacedFootprint.Offset = 0;
    destinationLocation.PlacedFootprint.Footprint.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    destinationLocation.PlacedFootprint.Footprint.Width = width;
    destinationLocation.PlacedFootprint.Footprint.Height = height;
    destinationLocation.PlacedFootprint.Footprint.Depth = 1;
    destinationLocation.PlacedFootprint.Footprint.RowPitch = static_cast<UINT>(rowPitch);
    context->commandList->CopyTextureRegion(&destinationLocation, 0, 0, 0, &sourceLocation, nullptr);

    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* commandLists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, commandLists);

    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    // Keep every object referenced by the submitted command list alive even if the
    // caller's bounded wait times out. They are released after a later fence completes.
    try
    {
        context->pendingGpuObjects.push_back({ fenceValue, renderTarget, readback, rtvHeap });
    }
    catch (...)
    {
        if (SUCCEEDED(context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
        return static_cast<int32_t>(E_OUTOFMEMORY);
    }

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());

    D3D12_RANGE readRange{ 0, static_cast<SIZE_T>(readbackBytes) };
    void* mapped = nullptr;
    hr = readback->Map(0, &readRange, &mapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    const auto* pixel = static_cast<const uint8_t*>(mapped);
    *firstPixelRgba = static_cast<uint32_t>(pixel[0]) |
        (static_cast<uint32_t>(pixel[1]) << 8) |
        (static_cast<uint32_t>(pixel[2]) << 16) |
        (static_cast<uint32_t>(pixel[3]) << 24);
    D3D12_RANGE writtenRange{ 0, 0 };
    readback->Unmap(0, &writtenRange);

    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());
    return 0;
}


int32_t ArmyNative_CopyBufferAndReadback(
    ArmyNativeContext* context,
    const void* sourceData,
    uint64_t sizeBytes,
    uint32_t timeoutMs,
    uint64_t* checksum)
{
    constexpr uint64_t MaxTransferBytes = 64ull * 1024ull * 1024ull;
    if (!context || !sourceData || !checksum || sizeBytes == 0 || sizeBytes > MaxTransferBytes)
        return static_cast<int32_t>(E_INVALIDARG);
    *checksum = 0;

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    const uint64_t previouslyCompleted = context->fence->GetCompletedValue();
    if (previouslyCompleted == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [previouslyCompleted](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= previouslyCompleted; }),
        context->pendingGpuObjects.end());

    D3D12_RESOURCE_DESC description{};
    description.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    description.Width = sizeBytes;
    description.Height = 1;
    description.DepthOrArraySize = 1;
    description.MipLevels = 1;
    description.Format = DXGI_FORMAT_UNKNOWN;
    description.SampleDesc.Count = 1;
    description.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;

    const auto makeHeap = [](D3D12_HEAP_TYPE type)
    {
        D3D12_HEAP_PROPERTIES properties{};
        properties.Type = type;
        properties.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
        properties.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
        properties.CreationNodeMask = 1;
        properties.VisibleNodeMask = 1;
        return properties;
    };

    const auto defaultHeap = makeHeap(D3D12_HEAP_TYPE_DEFAULT);
    const auto uploadHeap = makeHeap(D3D12_HEAP_TYPE_UPLOAD);
    const auto readbackHeap = makeHeap(D3D12_HEAP_TYPE_READBACK);

    ComPtr<ID3D12Resource> gpuBuffer;
    HRESULT hr = context->device->CreateCommittedResource(
        &defaultHeap, D3D12_HEAP_FLAG_NONE, &description,
        D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&gpuBuffer));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    ComPtr<ID3D12Resource> uploadBuffer;
    hr = context->device->CreateCommittedResource(
        &uploadHeap, D3D12_HEAP_FLAG_NONE, &description,
        D3D12_RESOURCE_STATE_GENERIC_READ, nullptr, IID_PPV_ARGS(&uploadBuffer));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    ComPtr<ID3D12Resource> readbackBuffer;
    hr = context->device->CreateCommittedResource(
        &readbackHeap, D3D12_HEAP_FLAG_NONE, &description,
        D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readbackBuffer));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_RANGE noRead{ 0, 0 };
    void* mappedUpload = nullptr;
    hr = uploadBuffer->Map(0, &noRead, &mappedUpload);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    std::memcpy(mappedUpload, sourceData, static_cast<size_t>(sizeBytes));
    D3D12_RANGE writtenRange{ 0, static_cast<SIZE_T>(sizeBytes) };
    uploadBuffer->Unmap(0, &writtenRange);

    hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), nullptr);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Flags = D3D12_RESOURCE_BARRIER_FLAG_NONE;
    barrier.Transition.pResource = gpuBuffer.Get();
    barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_COMMON;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_DEST;
    context->commandList->ResourceBarrier(1, &barrier);
    context->commandList->CopyBufferRegion(gpuBuffer.Get(), 0, uploadBuffer.Get(), 0, sizeBytes);

    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
    context->commandList->ResourceBarrier(1, &barrier);
    context->commandList->CopyBufferRegion(readbackBuffer.Get(), 0, gpuBuffer.Get(), 0, sizeBytes);

    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* commandLists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, commandLists);

    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    // Keep resources alive if the caller's bounded wait times out.
    try
    {
        context->pendingGpuObjects.push_back(
            { fenceValue, nullptr, readbackBuffer, nullptr, uploadBuffer, gpuBuffer });
    }
    catch (...)
    {
        if (SUCCEEDED(context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
        return static_cast<int32_t>(E_OUTOFMEMORY);
    }

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());

    D3D12_RANGE readRange{ 0, static_cast<SIZE_T>(sizeBytes) };
    void* mappedReadback = nullptr;
    hr = readbackBuffer->Map(0, &readRange, &mappedReadback);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    const auto* actual = static_cast<const uint8_t*>(mappedReadback);
    const auto* expected = static_cast<const uint8_t*>(sourceData);
    uint64_t hash = 14695981039346656037ull;
    bool matches = true;
    for (uint64_t index = 0; index < sizeBytes; ++index)
    {
        if (actual[index] != expected[index]) matches = false;
        hash ^= actual[index];
        hash *= 1099511628211ull;
    }
    D3D12_RANGE noWrite{ 0, 0 };
    readbackBuffer->Unmap(0, &noWrite);

    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());

    if (!matches) return static_cast<int32_t>(E_FAIL);
    *checksum = hash;
    return 0;
}


int32_t ArmyNative_RunComputeShaderAndReadback(
    ArmyNativeContext* context,
    uint32_t elementCount,
    uint32_t timeoutMs,
    uint64_t* checksum)
{
    constexpr uint32_t MaxElements = 1024u * 1024u;
    if (!context || !checksum || elementCount == 0 || elementCount > MaxElements || (elementCount % 64u) != 0)
        return static_cast<int32_t>(E_INVALIDARG);
    *checksum = 0;

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    const uint64_t previouslyCompleted = context->fence->GetCompletedValue();
    if (previouslyCompleted == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [previouslyCompleted](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= previouslyCompleted; }),
        context->pendingGpuObjects.end());

    static constexpr char shaderSource[] = R"(
RWStructuredBuffer<uint> Output : register(u0);
[numthreads(64, 1, 1)]
void main(uint3 dispatchThreadID : SV_DispatchThreadID)
{
    uint index = dispatchThreadID.x;
    Output[index] = index * 3u + 7u;
}
)";

    ComPtr<ID3DBlob> shader;
    ComPtr<ID3DBlob> compilerErrors;
    HRESULT hr = D3DCompile(
        shaderSource, sizeof(shaderSource) - 1, "ArmyNativeCompute.hlsl",
        nullptr, nullptr, "main", "cs_5_1",
        D3DCOMPILE_ENABLE_STRICTNESS, 0, &shader, &compilerErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_DESCRIPTOR_RANGE descriptorRange{};
    descriptorRange.RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_UAV;
    descriptorRange.NumDescriptors = 1;
    descriptorRange.BaseShaderRegister = 0;
    descriptorRange.RegisterSpace = 0;
    descriptorRange.OffsetInDescriptorsFromTableStart = D3D12_DESCRIPTOR_RANGE_OFFSET_APPEND;

    D3D12_ROOT_PARAMETER rootParameter{};
    rootParameter.ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
    rootParameter.DescriptorTable.NumDescriptorRanges = 1;
    rootParameter.DescriptorTable.pDescriptorRanges = &descriptorRange;
    rootParameter.ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;

    D3D12_ROOT_SIGNATURE_DESC rootDescription{};
    rootDescription.NumParameters = 1;
    rootDescription.pParameters = &rootParameter;
    rootDescription.NumStaticSamplers = 0;
    rootDescription.pStaticSamplers = nullptr;
    rootDescription.Flags = D3D12_ROOT_SIGNATURE_FLAG_NONE;

    ComPtr<ID3DBlob> serializedRoot;
    ComPtr<ID3DBlob> rootErrors;
    hr = D3D12SerializeRootSignature(
        &rootDescription, D3D_ROOT_SIGNATURE_VERSION_1, &serializedRoot, &rootErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    ComPtr<ID3D12RootSignature> rootSignature;
    hr = context->device->CreateRootSignature(
        0, serializedRoot->GetBufferPointer(), serializedRoot->GetBufferSize(),
        IID_PPV_ARGS(&rootSignature));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_COMPUTE_PIPELINE_STATE_DESC pipelineDescription{};
    pipelineDescription.pRootSignature = rootSignature.Get();
    pipelineDescription.CS.pShaderBytecode = shader->GetBufferPointer();
    pipelineDescription.CS.BytecodeLength = shader->GetBufferSize();
    pipelineDescription.NodeMask = 0;
    pipelineDescription.Flags = D3D12_PIPELINE_STATE_FLAG_NONE;

    ComPtr<ID3D12PipelineState> pipelineState;
    hr = context->device->CreateComputePipelineState(&pipelineDescription, IID_PPV_ARGS(&pipelineState));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_DESCRIPTOR_HEAP_DESC descriptorHeapDescription{};
    descriptorHeapDescription.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
    descriptorHeapDescription.NumDescriptors = 1;
    descriptorHeapDescription.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
    descriptorHeapDescription.NodeMask = 0;

    ComPtr<ID3D12DescriptorHeap> descriptorHeap;
    hr = context->device->CreateDescriptorHeap(&descriptorHeapDescription, IID_PPV_ARGS(&descriptorHeap));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    const uint64_t bufferBytes = static_cast<uint64_t>(elementCount) * sizeof(uint32_t);
    D3D12_RESOURCE_DESC gpuDescription{};
    gpuDescription.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    gpuDescription.Width = bufferBytes;
    gpuDescription.Height = 1;
    gpuDescription.DepthOrArraySize = 1;
    gpuDescription.MipLevels = 1;
    gpuDescription.Format = DXGI_FORMAT_UNKNOWN;
    gpuDescription.SampleDesc.Count = 1;
    gpuDescription.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    gpuDescription.Flags = D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;

    D3D12_HEAP_PROPERTIES defaultHeap{};
    defaultHeap.Type = D3D12_HEAP_TYPE_DEFAULT;
    defaultHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    defaultHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    defaultHeap.CreationNodeMask = 1;
    defaultHeap.VisibleNodeMask = 1;

    ComPtr<ID3D12Resource> gpuBuffer;
    hr = context->device->CreateCommittedResource(
        &defaultHeap, D3D12_HEAP_FLAG_NONE, &gpuDescription,
        D3D12_RESOURCE_STATE_UNORDERED_ACCESS, nullptr, IID_PPV_ARGS(&gpuBuffer));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_UNORDERED_ACCESS_VIEW_DESC uavDescription{};
    uavDescription.Format = DXGI_FORMAT_UNKNOWN;
    uavDescription.ViewDimension = D3D12_UAV_DIMENSION_BUFFER;
    uavDescription.Buffer.FirstElement = 0;
    uavDescription.Buffer.NumElements = elementCount;
    uavDescription.Buffer.StructureByteStride = sizeof(uint32_t);
    uavDescription.Buffer.CounterOffsetInBytes = 0;
    uavDescription.Buffer.Flags = D3D12_BUFFER_UAV_FLAG_NONE;
    context->device->CreateUnorderedAccessView(
        gpuBuffer.Get(), nullptr, &uavDescription, descriptorHeap->GetCPUDescriptorHandleForHeapStart());

    D3D12_RESOURCE_DESC readbackDescription = gpuDescription;
    readbackDescription.Flags = D3D12_RESOURCE_FLAG_NONE;
    D3D12_HEAP_PROPERTIES readbackHeap{};
    readbackHeap.Type = D3D12_HEAP_TYPE_READBACK;
    readbackHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    readbackHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    readbackHeap.CreationNodeMask = 1;
    readbackHeap.VisibleNodeMask = 1;

    ComPtr<ID3D12Resource> readbackBuffer;
    hr = context->device->CreateCommittedResource(
        &readbackHeap, D3D12_HEAP_FLAG_NONE, &readbackDescription,
        D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readbackBuffer));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), pipelineState.Get());
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    context->commandList->SetComputeRootSignature(rootSignature.Get());
    ID3D12DescriptorHeap* descriptorHeaps[] = { descriptorHeap.Get() };
    context->commandList->SetDescriptorHeaps(1, descriptorHeaps);
    context->commandList->SetComputeRootDescriptorTable(
        0, descriptorHeap->GetGPUDescriptorHandleForHeapStart());
    context->commandList->Dispatch(elementCount / 64u, 1, 1);

    D3D12_RESOURCE_BARRIER uavBarrier{};
    uavBarrier.Type = D3D12_RESOURCE_BARRIER_TYPE_UAV;
    uavBarrier.UAV.pResource = gpuBuffer.Get();
    context->commandList->ResourceBarrier(1, &uavBarrier);

    D3D12_RESOURCE_BARRIER transition{};
    transition.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    transition.Transition.pResource = gpuBuffer.Get();
    transition.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    transition.Transition.StateBefore = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
    transition.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
    context->commandList->ResourceBarrier(1, &transition);
    context->commandList->CopyBufferRegion(readbackBuffer.Get(), 0, gpuBuffer.Get(), 0, bufferBytes);

    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* commandLists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, commandLists);

    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    try
    {
        ArmyNativePendingGpuObjects pending{};
        pending.fenceValue = fenceValue;
        pending.readback = readbackBuffer;
        pending.defaultBuffer = gpuBuffer;
        pending.shaderDescriptorHeap = descriptorHeap;
        pending.rootSignature = rootSignature;
        pending.pipelineState = pipelineState;
        context->pendingGpuObjects.push_back(std::move(pending));
    }
    catch (...)
    {
        if (SUCCEEDED(context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
        return static_cast<int32_t>(E_OUTOFMEMORY);
    }

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());

    D3D12_RANGE readRange{ 0, static_cast<SIZE_T>(bufferBytes) };
    void* mapped = nullptr;
    hr = readbackBuffer->Map(0, &readRange, &mapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    const auto* actual = static_cast<const uint8_t*>(mapped);
    uint64_t hash = 14695981039346656037ull;
    bool matches = true;
    for (uint32_t index = 0; index < elementCount; ++index)
    {
        uint32_t value = 0;
        std::memcpy(&value, actual + static_cast<size_t>(index) * sizeof(uint32_t), sizeof(value));
        const uint32_t expected = index * 3u + 7u;
        if (value != expected) matches = false;
    }
    for (uint64_t index = 0; index < bufferBytes; ++index)
    {
        hash ^= actual[index];
        hash *= 1099511628211ull;
    }

    D3D12_RANGE noWrite{ 0, 0 };
    readbackBuffer->Unmap(0, &noWrite);
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());

    if (!matches) return static_cast<int32_t>(E_FAIL);
    *checksum = hash;
    return 0;
}


int32_t ArmyNative_RenderTriangleAndReadback(
    ArmyNativeContext* context,
    uint32_t width,
    uint32_t height,
    uint32_t timeoutMs,
    uint32_t* centerPixelRgba,
    uint32_t* cornerPixelRgba)
{
    if (!context || !centerPixelRgba || !cornerPixelRgba ||
        width < 8 || height < 8 || width > 4096 || height > 4096)
        return static_cast<int32_t>(E_INVALIDARG);
    *centerPixelRgba = 0;
    *cornerPixelRgba = 0;

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    const uint64_t previouslyCompleted = context->fence->GetCompletedValue();
    if (previouslyCompleted == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [previouslyCompleted](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= previouslyCompleted; }),
        context->pendingGpuObjects.end());

    static constexpr char vertexShaderSource[] = R"(
struct VertexOutput
{
    float4 position : SV_Position;
};
VertexOutput main(uint vertexId : SV_VertexID)
{
    static const float2 positions[3] =
    {
        float2(-0.80f, -0.75f),
        float2( 0.00f,  0.85f),
        float2( 0.80f, -0.75f)
    };
    VertexOutput output;
    output.position = float4(positions[vertexId], 0.0f, 1.0f);
    return output;
}
)";
    static constexpr char pixelShaderSource[] = R"(
float4 main() : SV_Target0
{
    return float4(0.95f, 0.20f, 0.08f, 1.0f);
}
)";

    ComPtr<ID3DBlob> vertexShader;
    ComPtr<ID3DBlob> pixelShader;
    ComPtr<ID3DBlob> compilerErrors;
    HRESULT hr = D3DCompile(
        vertexShaderSource, sizeof(vertexShaderSource) - 1, "ArmyNativeTriangleVS.hlsl",
        nullptr, nullptr, "main", "vs_5_1", D3DCOMPILE_ENABLE_STRICTNESS, 0,
        &vertexShader, &compilerErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    compilerErrors.Reset();
    hr = D3DCompile(
        pixelShaderSource, sizeof(pixelShaderSource) - 1, "ArmyNativeTrianglePS.hlsl",
        nullptr, nullptr, "main", "ps_5_1", D3DCOMPILE_ENABLE_STRICTNESS, 0,
        &pixelShader, &compilerErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_ROOT_SIGNATURE_DESC rootDescription{};
    rootDescription.NumParameters = 0;
    rootDescription.pParameters = nullptr;
    rootDescription.NumStaticSamplers = 0;
    rootDescription.pStaticSamplers = nullptr;
    rootDescription.Flags = D3D12_ROOT_SIGNATURE_FLAG_NONE;

    ComPtr<ID3DBlob> serializedRoot;
    ComPtr<ID3DBlob> rootErrors;
    hr = D3D12SerializeRootSignature(
        &rootDescription, D3D_ROOT_SIGNATURE_VERSION_1, &serializedRoot, &rootErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    ComPtr<ID3D12RootSignature> rootSignature;
    hr = context->device->CreateRootSignature(
        0, serializedRoot->GetBufferPointer(), serializedRoot->GetBufferSize(),
        IID_PPV_ARGS(&rootSignature));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_GRAPHICS_PIPELINE_STATE_DESC pipelineDescription{};
    pipelineDescription.pRootSignature = rootSignature.Get();
    pipelineDescription.VS = { vertexShader->GetBufferPointer(), vertexShader->GetBufferSize() };
    pipelineDescription.PS = { pixelShader->GetBufferPointer(), pixelShader->GetBufferSize() };
    pipelineDescription.BlendState.AlphaToCoverageEnable = FALSE;
    pipelineDescription.BlendState.IndependentBlendEnable = FALSE;
    const D3D12_RENDER_TARGET_BLEND_DESC defaultBlend =
    {
        FALSE, FALSE,
        D3D12_BLEND_ONE, D3D12_BLEND_ZERO, D3D12_BLEND_OP_ADD,
        D3D12_BLEND_ONE, D3D12_BLEND_ZERO, D3D12_BLEND_OP_ADD,
        D3D12_LOGIC_OP_NOOP,
        D3D12_COLOR_WRITE_ENABLE_ALL
    };
    for (auto& target : pipelineDescription.BlendState.RenderTarget)
        target = defaultBlend;
    pipelineDescription.SampleMask = UINT_MAX;
    pipelineDescription.RasterizerState.FillMode = D3D12_FILL_MODE_SOLID;
    pipelineDescription.RasterizerState.CullMode = D3D12_CULL_MODE_NONE;
    pipelineDescription.RasterizerState.FrontCounterClockwise = FALSE;
    pipelineDescription.RasterizerState.DepthBias = D3D12_DEFAULT_DEPTH_BIAS;
    pipelineDescription.RasterizerState.DepthBiasClamp = D3D12_DEFAULT_DEPTH_BIAS_CLAMP;
    pipelineDescription.RasterizerState.SlopeScaledDepthBias = D3D12_DEFAULT_SLOPE_SCALED_DEPTH_BIAS;
    pipelineDescription.RasterizerState.DepthClipEnable = TRUE;
    pipelineDescription.RasterizerState.MultisampleEnable = FALSE;
    pipelineDescription.RasterizerState.AntialiasedLineEnable = FALSE;
    pipelineDescription.RasterizerState.ForcedSampleCount = 0;
    pipelineDescription.RasterizerState.ConservativeRaster = D3D12_CONSERVATIVE_RASTERIZATION_MODE_OFF;
    pipelineDescription.DepthStencilState.DepthEnable = FALSE;
    pipelineDescription.DepthStencilState.DepthWriteMask = D3D12_DEPTH_WRITE_MASK_ZERO;
    pipelineDescription.DepthStencilState.DepthFunc = D3D12_COMPARISON_FUNC_ALWAYS;
    pipelineDescription.DepthStencilState.StencilEnable = FALSE;
    pipelineDescription.InputLayout = { nullptr, 0 };
    pipelineDescription.IBStripCutValue = D3D12_INDEX_BUFFER_STRIP_CUT_VALUE_DISABLED;
    pipelineDescription.PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
    pipelineDescription.NumRenderTargets = 1;
    pipelineDescription.RTVFormats[0] = DXGI_FORMAT_R8G8B8A8_UNORM;
    pipelineDescription.DSVFormat = DXGI_FORMAT_UNKNOWN;
    pipelineDescription.SampleDesc.Count = 1;
    pipelineDescription.SampleDesc.Quality = 0;
    pipelineDescription.NodeMask = 0;
    pipelineDescription.CachedPSO = { nullptr, 0 };
    pipelineDescription.Flags = D3D12_PIPELINE_STATE_FLAG_NONE;

    ComPtr<ID3D12PipelineState> pipelineState;
    hr = context->device->CreateGraphicsPipelineState(&pipelineDescription, IID_PPV_ARGS(&pipelineState));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    const uint64_t rowBytes = static_cast<uint64_t>(width) * 4u;
    const uint64_t rowPitch = (rowBytes + D3D12_TEXTURE_DATA_PITCH_ALIGNMENT - 1u) &
        ~(static_cast<uint64_t>(D3D12_TEXTURE_DATA_PITCH_ALIGNMENT) - 1u);
    const uint64_t readbackBytes = rowPitch * height;

    D3D12_HEAP_PROPERTIES defaultHeap{};
    defaultHeap.Type = D3D12_HEAP_TYPE_DEFAULT;
    defaultHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    defaultHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    defaultHeap.CreationNodeMask = 1;
    defaultHeap.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC textureDescription{};
    textureDescription.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    textureDescription.Width = width;
    textureDescription.Height = height;
    textureDescription.DepthOrArraySize = 1;
    textureDescription.MipLevels = 1;
    textureDescription.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    textureDescription.SampleDesc.Count = 1;
    textureDescription.Layout = D3D12_TEXTURE_LAYOUT_UNKNOWN;
    textureDescription.Flags = D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;

    const float clearColor[4] = { 0.04f, 0.08f, 0.16f, 1.0f };
    D3D12_CLEAR_VALUE optimizedClear{};
    optimizedClear.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    std::copy(clearColor, clearColor + 4, optimizedClear.Color);

    ComPtr<ID3D12Resource> renderTarget;
    hr = context->device->CreateCommittedResource(
        &defaultHeap, D3D12_HEAP_FLAG_NONE, &textureDescription,
        D3D12_RESOURCE_STATE_COMMON, &optimizedClear, IID_PPV_ARGS(&renderTarget));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_DESCRIPTOR_HEAP_DESC rtvDescription{};
    rtvDescription.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV;
    rtvDescription.NumDescriptors = 1;
    rtvDescription.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_NONE;
    ComPtr<ID3D12DescriptorHeap> rtvHeap;
    hr = context->device->CreateDescriptorHeap(&rtvDescription, IID_PPV_ARGS(&rtvHeap));
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    const auto rtvHandle = rtvHeap->GetCPUDescriptorHandleForHeapStart();
    context->device->CreateRenderTargetView(renderTarget.Get(), nullptr, rtvHandle);

    D3D12_HEAP_PROPERTIES readbackHeap{};
    readbackHeap.Type = D3D12_HEAP_TYPE_READBACK;
    readbackHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    readbackHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    readbackHeap.CreationNodeMask = 1;
    readbackHeap.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC readbackDescription{};
    readbackDescription.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    readbackDescription.Width = readbackBytes;
    readbackDescription.Height = 1;
    readbackDescription.DepthOrArraySize = 1;
    readbackDescription.MipLevels = 1;
    readbackDescription.SampleDesc.Count = 1;
    readbackDescription.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;

    ComPtr<ID3D12Resource> readback;
    hr = context->device->CreateCommittedResource(
        &readbackHeap, D3D12_HEAP_FLAG_NONE, &readbackDescription,
        D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readback));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), pipelineState.Get());
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition.pResource = renderTarget.Get();
    barrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_COMMON;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_RENDER_TARGET;
    context->commandList->ResourceBarrier(1, &barrier);

    context->commandList->OMSetRenderTargets(1, &rtvHandle, FALSE, nullptr);
    context->commandList->ClearRenderTargetView(rtvHandle, clearColor, 0, nullptr);

    D3D12_VIEWPORT viewport{};
    viewport.TopLeftX = 0.0f;
    viewport.TopLeftY = 0.0f;
    viewport.Width = static_cast<float>(width);
    viewport.Height = static_cast<float>(height);
    viewport.MinDepth = 0.0f;
    viewport.MaxDepth = 1.0f;
    D3D12_RECT scissor{ 0, 0, static_cast<LONG>(width), static_cast<LONG>(height) };
    context->commandList->RSSetViewports(1, &viewport);
    context->commandList->RSSetScissorRects(1, &scissor);
    context->commandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    context->commandList->DrawInstanced(3, 1, 0, 0);

    barrier.Transition.StateBefore = D3D12_RESOURCE_STATE_RENDER_TARGET;
    barrier.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
    context->commandList->ResourceBarrier(1, &barrier);

    D3D12_TEXTURE_COPY_LOCATION sourceLocation{};
    sourceLocation.pResource = renderTarget.Get();
    sourceLocation.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    sourceLocation.SubresourceIndex = 0;
    D3D12_TEXTURE_COPY_LOCATION destinationLocation{};
    destinationLocation.pResource = readback.Get();
    destinationLocation.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
    destinationLocation.PlacedFootprint.Footprint.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    destinationLocation.PlacedFootprint.Footprint.Width = width;
    destinationLocation.PlacedFootprint.Footprint.Height = height;
    destinationLocation.PlacedFootprint.Footprint.Depth = 1;
    destinationLocation.PlacedFootprint.Footprint.RowPitch = static_cast<UINT>(rowPitch);
    context->commandList->CopyTextureRegion(&destinationLocation, 0, 0, 0, &sourceLocation, nullptr);

    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* commandLists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, commandLists);

    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    try
    {
        ArmyNativePendingGpuObjects pending{};
        pending.fenceValue = fenceValue;
        pending.renderTarget = renderTarget;
        pending.readback = readback;
        pending.rtvHeap = rtvHeap;
        pending.rootSignature = rootSignature;
        pending.pipelineState = pipelineState;
        context->pendingGpuObjects.push_back(std::move(pending));
    }
    catch (...)
    {
        if (SUCCEEDED(context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
        return static_cast<int32_t>(E_OUTOFMEMORY);
    }

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());

    D3D12_RANGE readRange{ 0, static_cast<SIZE_T>(readbackBytes) };
    void* mapped = nullptr;
    hr = readback->Map(0, &readRange, &mapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    const auto* pixels = static_cast<const uint8_t*>(mapped);
    const auto readPixel = [pixels, rowPitch](uint32_t x, uint32_t y) -> uint32_t
    {
        const auto* value = pixels + static_cast<size_t>(y) * static_cast<size_t>(rowPitch) + static_cast<size_t>(x) * 4u;
        return static_cast<uint32_t>(value[0]) |
            (static_cast<uint32_t>(value[1]) << 8) |
            (static_cast<uint32_t>(value[2]) << 16) |
            (static_cast<uint32_t>(value[3]) << 24);
    };
    *centerPixelRgba = readPixel(width / 2u, height / 2u);
    *cornerPixelRgba = readPixel(0, 0);
    D3D12_RANGE noWrite{ 0, 0 };
    readback->Unmap(0, &noWrite);

    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());
    return 0;
}


int32_t ArmyNative_RenderTextureAndReadback(
    ArmyNativeContext* context,
    const uint8_t* rgbaPixels,
    uint32_t textureWidth,
    uint32_t textureHeight,
    uint32_t targetWidth,
    uint32_t targetHeight,
    uint32_t timeoutMs,
    uint32_t quadrantPixelsRgba[4])
{
    if (!context || !rgbaPixels || !quadrantPixelsRgba ||
        textureWidth == 0 || textureHeight == 0 ||
        textureWidth > 2048 || textureHeight > 2048 ||
        targetWidth < 8 || targetHeight < 8 ||
        targetWidth > 4096 || targetHeight > 4096)
        return static_cast<int32_t>(E_INVALIDARG);
    std::fill(quadrantPixelsRgba, quadrantPixelsRgba + 4, 0u);

    const uint64_t sourceRowBytes = static_cast<uint64_t>(textureWidth) * 4u;
    const uint64_t uploadRowPitch = (sourceRowBytes + D3D12_TEXTURE_DATA_PITCH_ALIGNMENT - 1u) &
        ~(static_cast<uint64_t>(D3D12_TEXTURE_DATA_PITCH_ALIGNMENT) - 1u);
    const uint64_t uploadBytes = uploadRowPitch * textureHeight;
    if (uploadBytes > 64ull * 1024ull * 1024ull)
        return static_cast<int32_t>(E_INVALIDARG);

    const uint64_t targetRowBytes = static_cast<uint64_t>(targetWidth) * 4u;
    const uint64_t readbackRowPitch = (targetRowBytes + D3D12_TEXTURE_DATA_PITCH_ALIGNMENT - 1u) &
        ~(static_cast<uint64_t>(D3D12_TEXTURE_DATA_PITCH_ALIGNMENT) - 1u);
    const uint64_t readbackBytes = readbackRowPitch * targetHeight;

    std::lock_guard<std::mutex> guard(context->submissionMutex);
    const uint64_t previouslyCompleted = context->fence->GetCompletedValue();
    if (previouslyCompleted == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());
    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [previouslyCompleted](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= previouslyCompleted; }),
        context->pendingGpuObjects.end());

    static constexpr char vertexShaderSource[] = R"(
struct VertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
};
VertexOutput main(uint vertexId : SV_VertexID)
{
    static const float2 positions[3] =
    {
        float2(-1.0f, -1.0f),
        float2(-1.0f,  3.0f),
        float2( 3.0f, -1.0f)
    };
    static const float2 texCoords[3] =
    {
        float2(0.0f,  1.0f),
        float2(0.0f, -1.0f),
        float2(2.0f,  1.0f)
    };
    VertexOutput output;
    output.position = float4(positions[vertexId], 0.0f, 1.0f);
    output.uv = texCoords[vertexId];
    return output;
}
)";
    static constexpr char pixelShaderSource[] = R"(
Texture2D sourceTexture : register(t0);
SamplerState pointSampler : register(s0);
float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target0
{
    return sourceTexture.Sample(pointSampler, uv);
}
)";

    ComPtr<ID3DBlob> vertexShader;
    ComPtr<ID3DBlob> pixelShader;
    ComPtr<ID3DBlob> compilerErrors;
    HRESULT hr = D3DCompile(
        vertexShaderSource, sizeof(vertexShaderSource) - 1, "ArmyNativeTextureVS.hlsl",
        nullptr, nullptr, "main", "vs_5_1", D3DCOMPILE_ENABLE_STRICTNESS, 0,
        &vertexShader, &compilerErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    compilerErrors.Reset();
    hr = D3DCompile(
        pixelShaderSource, sizeof(pixelShaderSource) - 1, "ArmyNativeTexturePS.hlsl",
        nullptr, nullptr, "main", "ps_5_1", D3DCOMPILE_ENABLE_STRICTNESS, 0,
        &pixelShader, &compilerErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_DESCRIPTOR_RANGE srvRange{};
    srvRange.RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_SRV;
    srvRange.NumDescriptors = 1;
    srvRange.BaseShaderRegister = 0;
    srvRange.RegisterSpace = 0;
    srvRange.OffsetInDescriptorsFromTableStart = D3D12_DESCRIPTOR_RANGE_OFFSET_APPEND;

    D3D12_ROOT_PARAMETER rootParameter{};
    rootParameter.ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
    rootParameter.DescriptorTable.NumDescriptorRanges = 1;
    rootParameter.DescriptorTable.pDescriptorRanges = &srvRange;
    rootParameter.ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;

    D3D12_STATIC_SAMPLER_DESC staticSampler{};
    staticSampler.Filter = D3D12_FILTER_MIN_MAG_MIP_POINT;
    staticSampler.AddressU = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
    staticSampler.AddressV = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
    staticSampler.AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
    staticSampler.MipLODBias = 0.0f;
    staticSampler.MaxAnisotropy = 1;
    staticSampler.ComparisonFunc = D3D12_COMPARISON_FUNC_ALWAYS;
    staticSampler.BorderColor = D3D12_STATIC_BORDER_COLOR_TRANSPARENT_BLACK;
    staticSampler.MinLOD = 0.0f;
    staticSampler.MaxLOD = D3D12_FLOAT32_MAX;
    staticSampler.ShaderRegister = 0;
    staticSampler.RegisterSpace = 0;
    staticSampler.ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;

    D3D12_ROOT_SIGNATURE_DESC rootDescription{};
    rootDescription.NumParameters = 1;
    rootDescription.pParameters = &rootParameter;
    rootDescription.NumStaticSamplers = 1;
    rootDescription.pStaticSamplers = &staticSampler;
    rootDescription.Flags = D3D12_ROOT_SIGNATURE_FLAG_NONE;

    ComPtr<ID3DBlob> serializedRoot;
    ComPtr<ID3DBlob> rootErrors;
    hr = D3D12SerializeRootSignature(
        &rootDescription, D3D_ROOT_SIGNATURE_VERSION_1, &serializedRoot, &rootErrors);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    ComPtr<ID3D12RootSignature> rootSignature;
    hr = context->device->CreateRootSignature(
        0, serializedRoot->GetBufferPointer(), serializedRoot->GetBufferSize(),
        IID_PPV_ARGS(&rootSignature));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_GRAPHICS_PIPELINE_STATE_DESC pipelineDescription{};
    pipelineDescription.pRootSignature = rootSignature.Get();
    pipelineDescription.VS = { vertexShader->GetBufferPointer(), vertexShader->GetBufferSize() };
    pipelineDescription.PS = { pixelShader->GetBufferPointer(), pixelShader->GetBufferSize() };
    pipelineDescription.BlendState.AlphaToCoverageEnable = FALSE;
    pipelineDescription.BlendState.IndependentBlendEnable = FALSE;
    const D3D12_RENDER_TARGET_BLEND_DESC defaultBlend =
    {
        FALSE, FALSE,
        D3D12_BLEND_ONE, D3D12_BLEND_ZERO, D3D12_BLEND_OP_ADD,
        D3D12_BLEND_ONE, D3D12_BLEND_ZERO, D3D12_BLEND_OP_ADD,
        D3D12_LOGIC_OP_NOOP,
        D3D12_COLOR_WRITE_ENABLE_ALL
    };
    for (auto& target : pipelineDescription.BlendState.RenderTarget)
        target = defaultBlend;
    pipelineDescription.SampleMask = UINT_MAX;
    pipelineDescription.RasterizerState.FillMode = D3D12_FILL_MODE_SOLID;
    pipelineDescription.RasterizerState.CullMode = D3D12_CULL_MODE_NONE;
    pipelineDescription.RasterizerState.FrontCounterClockwise = FALSE;
    pipelineDescription.RasterizerState.DepthBias = D3D12_DEFAULT_DEPTH_BIAS;
    pipelineDescription.RasterizerState.DepthBiasClamp = D3D12_DEFAULT_DEPTH_BIAS_CLAMP;
    pipelineDescription.RasterizerState.SlopeScaledDepthBias = D3D12_DEFAULT_SLOPE_SCALED_DEPTH_BIAS;
    pipelineDescription.RasterizerState.DepthClipEnable = TRUE;
    pipelineDescription.RasterizerState.MultisampleEnable = FALSE;
    pipelineDescription.RasterizerState.AntialiasedLineEnable = FALSE;
    pipelineDescription.RasterizerState.ForcedSampleCount = 0;
    pipelineDescription.RasterizerState.ConservativeRaster = D3D12_CONSERVATIVE_RASTERIZATION_MODE_OFF;
    pipelineDescription.DepthStencilState.DepthEnable = FALSE;
    pipelineDescription.DepthStencilState.DepthWriteMask = D3D12_DEPTH_WRITE_MASK_ZERO;
    pipelineDescription.DepthStencilState.DepthFunc = D3D12_COMPARISON_FUNC_ALWAYS;
    pipelineDescription.DepthStencilState.StencilEnable = FALSE;
    pipelineDescription.InputLayout = { nullptr, 0 };
    pipelineDescription.PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
    pipelineDescription.NumRenderTargets = 1;
    pipelineDescription.RTVFormats[0] = DXGI_FORMAT_R8G8B8A8_UNORM;
    pipelineDescription.SampleDesc.Count = 1;

    ComPtr<ID3D12PipelineState> pipelineState;
    hr = context->device->CreateGraphicsPipelineState(&pipelineDescription, IID_PPV_ARGS(&pipelineState));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_HEAP_PROPERTIES defaultHeap{};
    defaultHeap.Type = D3D12_HEAP_TYPE_DEFAULT;
    defaultHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    defaultHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    defaultHeap.CreationNodeMask = 1;
    defaultHeap.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC textureDescription{};
    textureDescription.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    textureDescription.Width = textureWidth;
    textureDescription.Height = textureHeight;
    textureDescription.DepthOrArraySize = 1;
    textureDescription.MipLevels = 1;
    textureDescription.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    textureDescription.SampleDesc.Count = 1;
    textureDescription.Layout = D3D12_TEXTURE_LAYOUT_UNKNOWN;
    textureDescription.Flags = D3D12_RESOURCE_FLAG_NONE;

    ComPtr<ID3D12Resource> texture;
    hr = context->device->CreateCommittedResource(
        &defaultHeap, D3D12_HEAP_FLAG_NONE, &textureDescription,
        D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&texture));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_HEAP_PROPERTIES uploadHeap{};
    uploadHeap.Type = D3D12_HEAP_TYPE_UPLOAD;
    uploadHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    uploadHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    uploadHeap.CreationNodeMask = 1;
    uploadHeap.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC uploadDescription{};
    uploadDescription.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    uploadDescription.Width = uploadBytes;
    uploadDescription.Height = 1;
    uploadDescription.DepthOrArraySize = 1;
    uploadDescription.MipLevels = 1;
    uploadDescription.SampleDesc.Count = 1;
    uploadDescription.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;

    ComPtr<ID3D12Resource> uploadBuffer;
    hr = context->device->CreateCommittedResource(
        &uploadHeap, D3D12_HEAP_FLAG_NONE, &uploadDescription,
        D3D12_RESOURCE_STATE_GENERIC_READ, nullptr, IID_PPV_ARGS(&uploadBuffer));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_RANGE noRead{ 0, 0 };
    void* uploadMapped = nullptr;
    hr = uploadBuffer->Map(0, &noRead, &uploadMapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    for (uint32_t row = 0; row < textureHeight; ++row)
    {
        auto* destination = static_cast<uint8_t*>(uploadMapped) + static_cast<size_t>(row) * static_cast<size_t>(uploadRowPitch);
        const auto* source = rgbaPixels + static_cast<size_t>(row) * static_cast<size_t>(sourceRowBytes);
        std::memcpy(destination, source, static_cast<size_t>(sourceRowBytes));
    }
    D3D12_RANGE uploadWritten{ 0, static_cast<SIZE_T>(uploadBytes) };
    uploadBuffer->Unmap(0, &uploadWritten);

    D3D12_DESCRIPTOR_HEAP_DESC srvHeapDescription{};
    srvHeapDescription.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
    srvHeapDescription.NumDescriptors = 1;
    srvHeapDescription.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
    ComPtr<ID3D12DescriptorHeap> srvHeap;
    hr = context->device->CreateDescriptorHeap(&srvHeapDescription, IID_PPV_ARGS(&srvHeap));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_SHADER_RESOURCE_VIEW_DESC srvDescription{};
    srvDescription.Shader4ComponentMapping = D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING;
    srvDescription.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    srvDescription.ViewDimension = D3D12_SRV_DIMENSION_TEXTURE2D;
    srvDescription.Texture2D.MostDetailedMip = 0;
    srvDescription.Texture2D.MipLevels = 1;
    srvDescription.Texture2D.PlaneSlice = 0;
    srvDescription.Texture2D.ResourceMinLODClamp = 0.0f;
    context->device->CreateShaderResourceView(
        texture.Get(), &srvDescription, srvHeap->GetCPUDescriptorHandleForHeapStart());

    D3D12_RESOURCE_DESC targetDescription = textureDescription;
    targetDescription.Width = targetWidth;
    targetDescription.Height = targetHeight;
    targetDescription.Flags = D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;
    const float clearColor[4] = { 0.0f, 0.0f, 0.0f, 1.0f };
    D3D12_CLEAR_VALUE optimizedClear{};
    optimizedClear.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    std::copy(clearColor, clearColor + 4, optimizedClear.Color);

    ComPtr<ID3D12Resource> renderTarget;
    hr = context->device->CreateCommittedResource(
        &defaultHeap, D3D12_HEAP_FLAG_NONE, &targetDescription,
        D3D12_RESOURCE_STATE_COMMON, &optimizedClear, IID_PPV_ARGS(&renderTarget));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_DESCRIPTOR_HEAP_DESC rtvHeapDescription{};
    rtvHeapDescription.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV;
    rtvHeapDescription.NumDescriptors = 1;
    rtvHeapDescription.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_NONE;
    ComPtr<ID3D12DescriptorHeap> rtvHeap;
    hr = context->device->CreateDescriptorHeap(&rtvHeapDescription, IID_PPV_ARGS(&rtvHeap));
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    const auto rtvHandle = rtvHeap->GetCPUDescriptorHandleForHeapStart();
    context->device->CreateRenderTargetView(renderTarget.Get(), nullptr, rtvHandle);

    D3D12_HEAP_PROPERTIES readbackHeap{};
    readbackHeap.Type = D3D12_HEAP_TYPE_READBACK;
    readbackHeap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
    readbackHeap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
    readbackHeap.CreationNodeMask = 1;
    readbackHeap.VisibleNodeMask = 1;

    D3D12_RESOURCE_DESC readbackDescription{};
    readbackDescription.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    readbackDescription.Width = readbackBytes;
    readbackDescription.Height = 1;
    readbackDescription.DepthOrArraySize = 1;
    readbackDescription.MipLevels = 1;
    readbackDescription.SampleDesc.Count = 1;
    readbackDescription.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;

    ComPtr<ID3D12Resource> readback;
    hr = context->device->CreateCommittedResource(
        &readbackHeap, D3D12_HEAP_FLAG_NONE, &readbackDescription,
        D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readback));
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    hr = context->allocator->Reset();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    hr = context->commandList->Reset(context->allocator.Get(), pipelineState.Get());
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    D3D12_TEXTURE_COPY_LOCATION uploadLocation{};
    uploadLocation.pResource = uploadBuffer.Get();
    uploadLocation.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
    uploadLocation.PlacedFootprint.Footprint.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    uploadLocation.PlacedFootprint.Footprint.Width = textureWidth;
    uploadLocation.PlacedFootprint.Footprint.Height = textureHeight;
    uploadLocation.PlacedFootprint.Footprint.Depth = 1;
    uploadLocation.PlacedFootprint.Footprint.RowPitch = static_cast<UINT>(uploadRowPitch);
    D3D12_TEXTURE_COPY_LOCATION textureLocation{};
    textureLocation.pResource = texture.Get();
    textureLocation.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    textureLocation.SubresourceIndex = 0;
    context->commandList->CopyTextureRegion(&textureLocation, 0, 0, 0, &uploadLocation, nullptr);

    D3D12_RESOURCE_BARRIER textureBarrier{};
    textureBarrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    textureBarrier.Transition.pResource = texture.Get();
    textureBarrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    textureBarrier.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
    textureBarrier.Transition.StateAfter = D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    context->commandList->ResourceBarrier(1, &textureBarrier);

    D3D12_RESOURCE_BARRIER targetBarrier{};
    targetBarrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    targetBarrier.Transition.pResource = renderTarget.Get();
    targetBarrier.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    targetBarrier.Transition.StateBefore = D3D12_RESOURCE_STATE_COMMON;
    targetBarrier.Transition.StateAfter = D3D12_RESOURCE_STATE_RENDER_TARGET;
    context->commandList->ResourceBarrier(1, &targetBarrier);

    context->commandList->OMSetRenderTargets(1, &rtvHandle, FALSE, nullptr);
    context->commandList->ClearRenderTargetView(rtvHandle, clearColor, 0, nullptr);
    D3D12_VIEWPORT viewport{ 0.0f, 0.0f, static_cast<float>(targetWidth), static_cast<float>(targetHeight), 0.0f, 1.0f };
    D3D12_RECT scissor{ 0, 0, static_cast<LONG>(targetWidth), static_cast<LONG>(targetHeight) };
    context->commandList->RSSetViewports(1, &viewport);
    context->commandList->RSSetScissorRects(1, &scissor);
    context->commandList->SetGraphicsRootSignature(rootSignature.Get());
    ID3D12DescriptorHeap* descriptorHeaps[] = { srvHeap.Get() };
    context->commandList->SetDescriptorHeaps(1, descriptorHeaps);
    context->commandList->SetGraphicsRootDescriptorTable(
        0, srvHeap->GetGPUDescriptorHandleForHeapStart());
    context->commandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    context->commandList->DrawInstanced(3, 1, 0, 0);

    targetBarrier.Transition.StateBefore = D3D12_RESOURCE_STATE_RENDER_TARGET;
    targetBarrier.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
    context->commandList->ResourceBarrier(1, &targetBarrier);

    D3D12_TEXTURE_COPY_LOCATION targetLocation{};
    targetLocation.pResource = renderTarget.Get();
    targetLocation.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    targetLocation.SubresourceIndex = 0;
    D3D12_TEXTURE_COPY_LOCATION readbackLocation{};
    readbackLocation.pResource = readback.Get();
    readbackLocation.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
    readbackLocation.PlacedFootprint.Footprint.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    readbackLocation.PlacedFootprint.Footprint.Width = targetWidth;
    readbackLocation.PlacedFootprint.Footprint.Height = targetHeight;
    readbackLocation.PlacedFootprint.Footprint.Depth = 1;
    readbackLocation.PlacedFootprint.Footprint.RowPitch = static_cast<UINT>(readbackRowPitch);
    context->commandList->CopyTextureRegion(&readbackLocation, 0, 0, 0, &targetLocation, nullptr);

    hr = context->commandList->Close();
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    ID3D12CommandList* commandLists[] = { context->commandList.Get() };
    context->queue->ExecuteCommandLists(1, commandLists);

    const uint64_t fenceValue = context->nextFenceValue++;
    hr = context->queue->Signal(context->fence.Get(), fenceValue);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    try
    {
        ArmyNativePendingGpuObjects pending{};
        pending.fenceValue = fenceValue;
        pending.renderTarget = renderTarget;
        pending.readback = readback;
        pending.rtvHeap = rtvHeap;
        pending.uploadBuffer = uploadBuffer;
        pending.defaultBuffer = texture;
        pending.shaderDescriptorHeap = srvHeap;
        pending.rootSignature = rootSignature;
        pending.pipelineState = pipelineState;
        context->pendingGpuObjects.push_back(std::move(pending));
    }
    catch (...)
    {
        if (SUCCEEDED(context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent)))
            WaitForSingleObject(context->fenceEvent, INFINITE);
        return static_cast<int32_t>(E_OUTOFMEMORY);
    }

    if (context->fence->GetCompletedValue() < fenceValue)
    {
        if (!ResetEvent(context->fenceEvent))
            return static_cast<int32_t>(HRESULT_FROM_WIN32(GetLastError()));
        hr = context->fence->SetEventOnCompletion(fenceValue, context->fenceEvent);
        if (FAILED(hr)) return static_cast<int32_t>(hr);
        const DWORD waitResult = WaitForSingleObject(context->fenceEvent, timeoutMs);
        if (waitResult == WAIT_TIMEOUT)
            return static_cast<int32_t>(HRESULT_FROM_WIN32(WAIT_TIMEOUT));
        if (waitResult != WAIT_OBJECT_0)
        {
            const DWORD error = GetLastError();
            return static_cast<int32_t>(error ? HRESULT_FROM_WIN32(error) : E_FAIL);
        }
    }

    const uint64_t completed = context->fence->GetCompletedValue();
    if (completed == UINT64_MAX)
        return static_cast<int32_t>(context->device->GetDeviceRemovedReason());

    D3D12_RANGE readRange{ 0, static_cast<SIZE_T>(readbackBytes) };
    void* mapped = nullptr;
    hr = readback->Map(0, &readRange, &mapped);
    if (FAILED(hr)) return static_cast<int32_t>(hr);
    const auto* pixels = static_cast<const uint8_t*>(mapped);
    const uint32_t sampleX[2] = { targetWidth / 4u, (targetWidth * 3u) / 4u };
    const uint32_t sampleY[2] = { targetHeight / 4u, (targetHeight * 3u) / 4u };
    for (uint32_t y = 0; y < 2; ++y)
    {
        for (uint32_t x = 0; x < 2; ++x)
        {
            const auto* value = pixels +
                static_cast<size_t>(sampleY[y]) * static_cast<size_t>(readbackRowPitch) +
                static_cast<size_t>(sampleX[x]) * 4u;
            quadrantPixelsRgba[y * 2u + x] =
                static_cast<uint32_t>(value[0]) |
                (static_cast<uint32_t>(value[1]) << 8) |
                (static_cast<uint32_t>(value[2]) << 16) |
                (static_cast<uint32_t>(value[3]) << 24);
        }
    }
    D3D12_RANGE noWrite{ 0, 0 };
    readback->Unmap(0, &noWrite);

    context->pendingGpuObjects.erase(
        std::remove_if(context->pendingGpuObjects.begin(), context->pendingGpuObjects.end(),
            [completed](const ArmyNativePendingGpuObjects& item) { return item.fenceValue <= completed; }),
        context->pendingGpuObjects.end());
    return 0;
}
