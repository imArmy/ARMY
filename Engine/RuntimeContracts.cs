using System.IO;
using System.Diagnostics;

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

public sealed class VodkaContinuedBackend : IRuntimeBackend
{
    public RuntimeBackendDescriptor Descriptor { get; } = new(
        "vodka-continued",
        "ARMY Compatibility Runtime",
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
            errors.Add("The pinned stable compatibility backend does not expose a Native renderer switch.");

        if (string.IsNullOrWhiteSpace(request.RuntimeDirectory) || !Directory.Exists(request.RuntimeDirectory))
        {
            errors.Add("The compatibility runtime directory does not exist.");
        }
        else
        {
            var cli = Path.Combine(request.RuntimeDirectory, "vodka-continued.exe");
            var launcher = Path.Combine(request.RuntimeDirectory, "vodka-continued-launcher.exe");
            if (!File.Exists(cli))
                errors.Add("ARMY Compatibility Runtime command-line component is missing.");
            if (!File.Exists(launcher))
                errors.Add("ARMY Compatibility Runtime launcher component is missing.");
        }

        return new RuntimePreflightResult(errors.Count == 0, errors, warnings);
    }

    public RuntimeBackendLaunchSpec CreateLaunchSpec(RuntimeLaunchRequest request)
    {
        var check = Inspect(request);
        if (!check.IsReady)
            throw new InvalidOperationException(string.Join(Environment.NewLine, check.Errors));

        var runtimeDirectory = Path.GetFullPath(request.RuntimeDirectory);
        return new RuntimeBackendLaunchSpec(
            Path.Combine(runtimeDirectory, "vodka-continued.exe"),
            runtimeDirectory,
            new[]
            {
                "run",
                Path.GetFullPath(request.GameExecutable),
                "--execute",
                "--console",
                request.ConsoleProfile
            });
    }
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
            new VodkaContinuedBackend(),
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
