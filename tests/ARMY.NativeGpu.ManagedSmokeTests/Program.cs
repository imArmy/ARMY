using ARMY.Engine;

var result = NativeGpuInterop.RunSelfTest();
Console.WriteLine(result);
if (!result.Contains("GPU buffer roundtrip OK", StringComparison.OrdinalIgnoreCase) ||
    !result.Contains("buffer region copy OK", StringComparison.OrdinalIgnoreCase) ||
    !result.Contains("guest command execution OK", StringComparison.OrdinalIgnoreCase) ||
    !result.Contains("compute shader OK", StringComparison.OrdinalIgnoreCase) ||
    !result.Contains("vertex/pixel pipeline OK", StringComparison.OrdinalIgnoreCase) ||
    !result.Contains("texture upload/sampling OK", StringComparison.OrdinalIgnoreCase) ||
    !result.Contains("рендер/readback OK", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Managed ARMY Native GPU interop smoke test failed.");
    return 1;
}

Console.WriteLine("Managed ARMY Native GPU interop smoke test passed.");
return 0;
