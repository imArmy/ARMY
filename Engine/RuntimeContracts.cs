using System.IO;

namespace ARMY.Engine;

/// <summary>
/// Describes which runtime implementation ARMY may use. A planned backend is
/// deliberately distinguishable from a backend that can actually launch a game.
/// </summary>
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
    RuntimeRenderer Renderer = RuntimeRenderer.Legacy);

public sealed record RuntimePreflightResult(
    bool IsReady,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// The stable boundary between the ARMY launcher and any compatibility runtime.
/// Backends must not claim support until their preflight checks pass.
/// </summary>
public interface IRuntimeBackend
{
    RuntimeBackendDescriptor Descriptor { get; }

    RuntimePreflightResult Inspect(RuntimeLaunchRequest request);

    IReadOnlyList<string> BuildArguments(RuntimeLaunchRequest request);
}

/// <summary>
/// Current adapter for the separately attributed Vodka Continued CLI.
/// This builds arguments only; process lifetime and environment remain owned
/// by the ARMY host until the adapter is integrated into the launch workflow.
/// </summary>
public sealed class VodkaContinuedBackend : IRuntimeBackend
{
    public RuntimeBackendDescriptor Descriptor { get; } = new(
        "vodka-continued",
        "Vodka Continued",
        RuntimeBackendStatus.Ready,
        IsThirdParty: true,
        Attribution: "Vodka Continued contributors; GPL-3.0-or-later");

    public RuntimePreflightResult Inspect(RuntimeLaunchRequest request)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(request.GameExecutable) || !File.Exists(request.GameExecutable))
            errors.Add("The selected game executable does not exist.");

        if (request.ConsoleProfile is not ("series-s" or "series-x"))
            errors.Add("The console profile must be series-s or series-x.");

        if (request.Renderer != RuntimeRenderer.Legacy)
            errors.Add("The selected stable Vodka Continued adapter does not expose a Native renderer switch.");

        return new RuntimePreflightResult(errors.Count == 0, errors, warnings);
    }

    public IReadOnlyList<string> BuildArguments(RuntimeLaunchRequest request)
    {
        var check = Inspect(request);
        if (!check.IsReady)
            throw new InvalidOperationException(string.Join(Environment.NewLine, check.Errors));

        return new[]
        {
            "run",
            Path.GetFullPath(request.GameExecutable),
            "--execute",
            "--console",
            request.ConsoleProfile
        };
    }
}

/// <summary>
/// Registry for runtime backends. ARMY Native is intentionally not registered
/// as launchable until its compatibility implementation exists and is tested.
/// </summary>
public sealed class RuntimeBackendRegistry
{
    private readonly IReadOnlyList<IRuntimeBackend> _backends;

    public RuntimeBackendRegistry(IEnumerable<IRuntimeBackend>? backends = null)
    {
        _backends = (backends ?? new IRuntimeBackend[] { new VodkaContinuedBackend(), new ArmyNativeBackend() }).ToArray();
    }

    public IReadOnlyList<IRuntimeBackend> Backends => _backends;

    public IRuntimeBackend? Find(string id) =>
        _backends.FirstOrDefault(backend =>
            string.Equals(backend.Descriptor.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Placeholder for the original ARMY compatibility runtime. It is intentionally
/// non-launchable until the native graphics and system-service layers exist.
/// </summary>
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

    public IReadOnlyList<string> BuildArguments(RuntimeLaunchRequest request) =>
        throw new NotSupportedException("ARMY Native is not implemented yet.");
}
