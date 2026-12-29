namespace ARMY.Engine;

public enum RuntimeBackendStatus
{
    Ready,
    Experimental,
    Planned,
    Unavailable
}

public enum RuntimeRenderer
{
    Legacy,
    Native
}

public sealed record RuntimeBackendDescriptor(
    string Id,
    string DisplayName,
    RuntimeBackendStatus Status,
    bool IsThirdParty,
    string Attribution);

public sealed record RuntimeLaunchRequest(
    string GameExecutable,
    string ConsoleProfile,
    string RuntimeDirectory,
    RuntimeRenderer Renderer = RuntimeRenderer.Legacy);

public sealed record RuntimePreflightResult(
    bool IsReady,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// A backend-owned process specification. The host may add user/session
/// environment variables, but it does not know backend-specific CLI details.
/// </summary>
public sealed record RuntimeBackendLaunchSpec(
    string ExecutablePath,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments);

public interface IRuntimeBackend
{
    RuntimeBackendDescriptor Descriptor { get; }
    RuntimePreflightResult Inspect(RuntimeLaunchRequest request);
    RuntimeBackendLaunchSpec CreateLaunchSpec(RuntimeLaunchRequest request);
}

/// <summary>
/// Registry of launch backends. ARMY Native remains explicitly non-launchable
/// until its own compatibility and graphics implementations exist and pass tests.
/// </summary>
public sealed class RuntimeBackendRegistry
{
    private readonly IReadOnlyList<IRuntimeBackend> _backends;

    public RuntimeBackendRegistry(IEnumerable<IRuntimeBackend>? backends = null)
    {
        _backends = (backends ?? new IRuntimeBackend[]
        {
            new ArmyNativeBackend()
        }).ToArray();
    }

    public IReadOnlyList<IRuntimeBackend> Backends => _backends;

    public IRuntimeBackend? Find(string id) =>
        _backends.FirstOrDefault(backend =>
            string.Equals(backend.Descriptor.Id, id, StringComparison.OrdinalIgnoreCase));
}

public sealed class ArmyNativeBackend : IRuntimeBackend
{
    public RuntimeBackendDescriptor Descriptor { get; } = new(
        "army-native",
        "ARMY Native",
        RuntimeBackendStatus.Planned,
        IsThirdParty: false,
        Attribution: "Original ARMY project implementation");

    public RuntimePreflightResult Inspect(RuntimeLaunchRequest request) =>
        new(false, ["ARMY Native is under development and is not a launchable runtime yet."], []);

    public RuntimeBackendLaunchSpec CreateLaunchSpec(RuntimeLaunchRequest request) =>
        throw new NotSupportedException("ARMY Native is not implemented yet.");
}
