using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ARMY.Engine;

/// <summary>
/// Thin managed boundary to the original ARMY Native GPU module.
/// The native DLL is shipped beside ARMY.exe; this wrapper only runs a tiny
/// off-screen diagnostic and never takes ownership of the game's renderer.
/// </summary>
public static class NativeGpuInterop
{
    private const string LibraryName = "ArmyNativeGpu.dll";
    private const uint WarpAdapter = 0xFFFFFFFFu;

    [DllImport(LibraryName, EntryPoint = "ArmyNative_GetAbiVersion", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint GetAbiVersion();

    [DllImport(LibraryName, EntryPoint = "ArmyNative_CreateContext", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CreateContext(uint adapterIndex, out IntPtr context);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_DestroyContext", CallingConvention = CallingConvention.Cdecl)]
    private static extern void DestroyContext(IntPtr context);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_RenderClearAndReadback", CallingConvention = CallingConvention.Cdecl)]
    private static extern int RenderClearAndReadback(
        IntPtr context,
        uint width,
        uint height,
        float red,
        float green,
        float blue,
        float alpha,
        uint timeoutMs,
        out uint firstPixelRgba);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_CopyBufferAndReadback", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CopyBufferAndReadback(
        IntPtr context,
        IntPtr sourceData,
        ulong sizeBytes,
        uint timeoutMs,
        out ulong checksum);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_CreateBuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CreateBuffer(IntPtr context, ulong sizeBytes, uint heapType, out IntPtr buffer);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_WriteUploadBuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern int WriteUploadBuffer(IntPtr buffer, IntPtr data, ulong sizeBytes);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_DestroyBuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern void DestroyBuffer(IntPtr buffer);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_CopyBufferRegionAndReadback", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CopyBufferRegionAndReadback(
        IntPtr context, IntPtr source, IntPtr destination,
        ulong sourceOffset, ulong destinationOffset, ulong sizeBytes,
        uint timeoutMs, out ulong checksum);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_RunComputeShaderAndReadback", CallingConvention = CallingConvention.Cdecl)]
    private static extern int RunComputeShaderAndReadback(
        IntPtr context,
        uint elementCount,
        uint timeoutMs,
        out ulong checksum);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_RenderTriangleAndReadback", CallingConvention = CallingConvention.Cdecl)]
    private static extern int RenderTriangleAndReadback(
        IntPtr context,
        uint width,
        uint height,
        uint timeoutMs,
        out uint centerPixelRgba,
        out uint cornerPixelRgba);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_RenderTextureAndReadback", CallingConvention = CallingConvention.Cdecl)]
    private static extern int RenderTextureAndReadback(
        IntPtr context,
        IntPtr rgbaPixels,
        uint textureWidth,
        uint textureHeight,
        uint targetWidth,
        uint targetHeight,
        uint timeoutMs,
        IntPtr quadrantPixelsRgba);

    /// <summary>
    /// Uses the first high-performance DXGI hardware adapter, creates a D3D12
    /// context, clears a tiny off-screen texture and verifies the pixel readback.
    /// Returns a user-readable diagnostic; failure does not block the launcher.
    /// </summary>
    public static string RunSelfTest()
    {
        IntPtr context = IntPtr.Zero;
        try
        {
            if (GetAbiVersion() != 1)
                return "несовместимая версия нативного модуля";

            string adapterMode = "аппаратный GPU";
            int result = CreateContext(0, out context);
            if (result != 0 || context == IntPtr.Zero)
            {
                result = CreateContext(WarpAdapter, out context);
                adapterMode = "программный WARP fallback";
            }
            if (result != 0 || context == IntPtr.Zero)
                return $"D3D12 недоступен (HRESULT 0x{unchecked((uint)result):X8})";

            result = RenderClearAndReadback(context, 16, 16, 0.25f, 0.5f, 0.75f, 1.0f, 5000, out uint pixel);
            if (result != 0)
                return $"рендер-тест не пройден (HRESULT 0x{unchecked((uint)result):X8})";

            byte[] transferPayload = new byte[64 * 1024];
            for (int index = 0; index < transferPayload.Length; index++)
                transferPayload[index] = (byte)((index * 37 + (index >> 8) + 0x5A) & 0xFF);

            ulong expectedChecksum = 14695981039346656037UL;
            foreach (byte value in transferPayload)
            {
                expectedChecksum ^= value;
                expectedChecksum *= 1099511628211UL;
            }

            var pinned = GCHandle.Alloc(transferPayload, GCHandleType.Pinned);
            try
            {
                result = CopyBufferAndReadback(context, pinned.AddrOfPinnedObject(),
                    (ulong)transferPayload.Length, 5000, out ulong actualChecksum);
                if (result != 0)
                    return $"GPU buffer roundtrip не пройден (HRESULT 0x{unchecked((uint)result):X8})";
                if (actualChecksum != expectedChecksum)
                    return $"GPU buffer roundtrip: checksum не совпал ({actualChecksum:X16})";
            }
            finally
            {
                pinned.Free();
            }

            IntPtr uploadBuffer = IntPtr.Zero;
            IntPtr defaultBuffer = IntPtr.Zero;
            try
            {
                result = CreateBuffer(context, 4096, 1, out uploadBuffer);
                if (result != 0) return $"GPU upload buffer creation failed (HRESULT 0x{unchecked((uint)result):X8})";
                result = CreateBuffer(context, 4096, 0, out defaultBuffer);
                if (result != 0) return $"GPU default buffer creation failed (HRESULT 0x{unchecked((uint)result):X8})";

                byte[] regionPayload = new byte[4096];
                for (int index = 0; index < regionPayload.Length; index++)
                    regionPayload[index] = (byte)((index * 19 + 0x31) & 0xFF);
                var regionPin = GCHandle.Alloc(regionPayload, GCHandleType.Pinned);
                try
                {
                    result = WriteUploadBuffer(uploadBuffer, regionPin.AddrOfPinnedObject(), (ulong)regionPayload.Length);
                    if (result != 0) return $"GPU upload buffer write failed (HRESULT 0x{unchecked((uint)result):X8})";
                }
                finally
                {
                    regionPin.Free();
                }

                const int sourceOffset = 128;
                const int destinationOffset = 256;
                const int regionSize = 512;
                ulong expectedRegionChecksum = 14695981039346656037UL;
                for (int index = sourceOffset; index < sourceOffset + regionSize; index++)
                {
                    expectedRegionChecksum ^= regionPayload[index];
                    expectedRegionChecksum *= 1099511628211UL;
                }
                result = CopyBufferRegionAndReadback(context, uploadBuffer, defaultBuffer,
                    sourceOffset, destinationOffset, regionSize, 5000, out ulong actualRegionChecksum);
                if (result != 0)
                    return $"GPU buffer region copy failed (HRESULT 0x{unchecked((uint)result):X8})";
                if (actualRegionChecksum != expectedRegionChecksum)
                    return $"GPU buffer region copy checksum mismatch ({actualRegionChecksum:X16})";
            }
            finally
            {
                if (defaultBuffer != IntPtr.Zero) DestroyBuffer(defaultBuffer);
                if (uploadBuffer != IntPtr.Zero) DestroyBuffer(uploadBuffer);
            }

            const uint computeElementCount = 1024;
            ulong expectedComputeChecksum = 14695981039346656037UL;
            for (uint index = 0; index < computeElementCount; index++)
            {
                uint value = index * 3u + 7u;
                for (int shift = 0; shift < 32; shift += 8)
                {
                    expectedComputeChecksum ^= (byte)((value >> shift) & 0xFF);
                    expectedComputeChecksum *= 1099511628211UL;
                }
            }

            result = RunComputeShaderAndReadback(context, computeElementCount, 5000, out ulong actualComputeChecksum);
            if (result != 0)
                return $"compute shader dispatch не пройден (HRESULT 0x{unchecked((uint)result):X8})";
            if (actualComputeChecksum != expectedComputeChecksum)
                return $"compute shader checksum не совпал ({actualComputeChecksum:X16})";

            result = RenderTriangleAndReadback(context, 128, 128, 5000,
                out uint triangleCenter, out uint triangleCorner);
            if (result != 0)
                return $"vertex/pixel graphics pipeline не пройден (HRESULT 0x{unchecked((uint)result):X8})";

            byte triangleRed = (byte)(triangleCenter & 0xFF);
            byte triangleGreen = (byte)((triangleCenter >> 8) & 0xFF);
            byte triangleBlue = (byte)((triangleCenter >> 16) & 0xFF);
            byte triangleAlpha = (byte)((triangleCenter >> 24) & 0xFF);
            byte cornerRed = (byte)(triangleCorner & 0xFF);
            byte cornerGreen = (byte)((triangleCorner >> 8) & 0xFF);
            byte cornerBlue = (byte)((triangleCorner >> 16) & 0xFF);
            if (triangleRed < 240 || triangleGreen is < 48 or > 54 ||
                triangleBlue is < 18 or > 23 || triangleAlpha < 254 ||
                cornerRed is < 9 or > 11 || cornerGreen is < 19 or > 21 ||
                cornerBlue is < 39 or > 42)
                return $"vertex/pixel graphics pipeline: pixel verification failed (center 0x{triangleCenter:X8}, corner 0x{triangleCorner:X8})";

            byte[] testTextureRgba =
            {
                255, 0, 0, 255,   0, 255, 0, 255,
                0, 0, 255, 255,   255, 255, 0, 255
            };
            uint[] textureQuadrants = new uint[4];
            var textureInputPin = GCHandle.Alloc(testTextureRgba, GCHandleType.Pinned);
            var textureOutputPin = GCHandle.Alloc(textureQuadrants, GCHandleType.Pinned);
            try
            {
                result = RenderTextureAndReadback(context, textureInputPin.AddrOfPinnedObject(),
                    2, 2, 64, 64, 5000, textureOutputPin.AddrOfPinnedObject());
                if (result != 0)
                    return $"texture upload/sampling не пройден (HRESULT 0x{unchecked((uint)result):X8})";
            }
            finally
            {
                textureOutputPin.Free();
                textureInputPin.Free();
            }

            uint[] expectedTextureQuadrants =
            {
                0xFF0000FFu, 0xFF00FF00u, 0xFFFF0000u, 0xFF00FFFFu
            };
            for (int index = 0; index < expectedTextureQuadrants.Length; index++)
            {
                if (textureQuadrants[index] != expectedTextureQuadrants[index])
                    return $"texture sampling: quadrant {index} mismatch (0x{textureQuadrants[index]:X8})";
            }

            var guestCommands = new[]
            {
                new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 101, Size: 4096),
                new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 102, Size: 4096),
                new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 101, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopySource),
                new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 102, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopyDestination),
                new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 101, OtherResource: 102,
                    Offset: 128, OtherOffset: 256, Size: 512),
                new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 101),
                new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 102)
            };
            var translation = new D3D12GuestCommandTranslator().Translate(guestCommands);
            if (!translation.IsValid)
                return "guest GPU command translation failed: " + string.Join("; ", translation.Errors);

            byte[] guestSource = new byte[4096];
            for (int index = 0; index < guestSource.Length; index++)
                guestSource[index] = (byte)((index * 23 + 0x47) & 0xFF);
            ulong expectedGuestChecksum = 14695981039346656037UL;
            for (int index = 128; index < 128 + 512; index++)
            {
                expectedGuestChecksum ^= guestSource[index];
                expectedGuestChecksum *= 1099511628211UL;
            }

            var execution = D3D12GuestCommandExecutor.Execute(context, translation,
                new Dictionary<uint, byte[]> { [101] = guestSource }, 5000);
            if (!execution.IsSuccess)
                return "guest GPU command execution failed: " + string.Join("; ", execution.Errors);
            if (execution.CopyChecksums.Count != 1 || execution.CopyChecksums[0] != expectedGuestChecksum)
                return "guest GPU command execution readback checksum mismatch";

            byte red = (byte)(pixel & 0xFF);
            byte green = (byte)((pixel >> 8) & 0xFF);
            byte blue = (byte)((pixel >> 16) & 0xFF);
            byte alpha = (byte)((pixel >> 24) & 0xFF);
            if (red is < 63 or > 65 || green is < 127 or > 129 ||
                blue is < 190 or > 193 || alpha < 254)
                return $"неверный результат readback (RGBA {red},{green},{blue},{alpha})";

            return $"D3D12 готов · {adapterMode} · GPU buffer roundtrip OK · buffer region copy OK · guest command execution OK · compute shader OK · vertex/pixel pipeline OK · texture upload/sampling OK · рендер/readback OK · RGBA {red},{green},{blue},{alpha}";
        }
        catch (DllNotFoundException)
        {
            return "ArmyNativeGpu.dll не найден рядом с ARMY.exe";
        }
        catch (BadImageFormatException)
        {
            return "разрядность нативного модуля не совпадает с ARMY";
        }
        catch (EntryPointNotFoundException)
        {
            return "в нативном модуле отсутствует необходимая функция";
        }
        catch (Exception ex)
        {
            return "ошибка нативной диагностики: " + ex.Message;
        }
        finally
        {
            if (context != IntPtr.Zero)
            {
                try { DestroyContext(context); } catch { }
            }
        }
    }
}
