using System.IO;

namespace ARMY.Engine;

public sealed record GraphicsComponentDescriptor(
    string Id,
    string DisplayName,
    string RelativePath,
    bool RequiredForRuntime,
    string Purpose);

/// <summary>
/// Separates runtime-critical files from optional graphics integrations.
/// Optional libraries must never block the base runtime from being usable.
/// </summary>
public static class GraphicsComponentCatalog
{
    public static IReadOnlyList<GraphicsComponentDescriptor> All { get; } =
    [
        new("d3d12", "Direct3D 12 Agility SDK", Path.Combine("D3D12", "D3D12Core.dll"), true,
            "Core Direct3D 12 runtime."),
        new("dlss", "NVIDIA DLSS", Path.Combine("dlss", "nvngx_dlss.dll"), true,
            "NVIDIA upscaling integration; availability still depends on the game and GPU."),
        new("streamline", "NVIDIA Streamline", Path.Combine("streamline", "sl.interposer.dll"), false,
            "Optional NVIDIA feature integration."),
        new("mfg", "MFG Unlocker", Path.Combine("mfg", "MFGUnlocker.dll"), false,
            "Optional frame-generation compatibility helper."),
        new("fsr", "AMD FidelityFX", Path.Combine("fsr", "amd_fidelityfx_upscaler_dx12.dll"), false,
            "Optional AMD upscaling integration."),
        new("xess", "Intel XeSS", Path.Combine("xess", "libxess.dll"), false,
            "Optional Intel upscaling integration."),
        new("sdl3", "SDL3", "SDL3.dll", false,
            "Optional input and platform library.")
    ];

    public static IReadOnlyList<GraphicsComponentDescriptor> Required =>
        All.Where(component => component.RequiredForRuntime).ToArray();

    public static IReadOnlyList<GraphicsComponentDescriptor> Optional =>
        All.Where(component => !component.RequiredForRuntime).ToArray();
}
