using ARMY.Engine;

var result = NativeGpuInterop.RunSelfTest();
Console.WriteLine(result);
if (!result.Contains("рендер/readback OK", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Managed ARMY Native GPU interop smoke test failed.");
    return 1;
}

Console.WriteLine("Managed ARMY Native GPU interop smoke test passed.");
return 0;
