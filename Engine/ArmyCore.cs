using System.IO;

namespace ARMY.Engine;

/// <summary>
/// A verified game installation entry point discovered inside the user-selected
/// installation directory. The inspector never launches arbitrary executables.
/// </summary>
public sealed record GameInstallationInspection(
    string? InstallationDirectory,
    string? ExecutablePath,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => ExecutablePath is not null && Errors.Count == 0;
}

public sealed class GameInstallationInspector
{
    private static readonly string[] KnownExecutables =
    [
        "game_scarlett_master.exe",
        "GTA6.exe",
        "GTA6Game.exe",
        "GTA6-Win64-Shipping.exe",
        "PlayGTAVI.exe",
        "game.exe"
    ];

    public GameInstallationInspection Inspect(string? selectedDirectory)
    {
        if (string.IsNullOrWhiteSpace(selectedDirectory))
            return new(null, null, ["No game installation directory was selected."]);

        if (!Directory.Exists(selectedDirectory))
            return new(selectedDirectory, null, ["The selected game directory does not exist."]);

        try
        {
            var root = Path.GetFullPath(selectedDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            foreach (var name in KnownExecutables)
            {
                var direct = Path.Combine(root, name);
                if (File.Exists(direct))
                    return new(root, Path.GetFullPath(direct), []);
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                MaxRecursionDepth = 12
            };

            foreach (var name in KnownExecutables)
            {
                var match = Directory.EnumerateFiles(root, name, options)
                    .OrderBy(path => path.Count(ch => ch == Path.DirectorySeparatorChar || ch == Path.AltDirectorySeparatorChar))
                    .FirstOrDefault();

                if (match is null) continue;
                var fullPath = Path.GetFullPath(match);
                var prefix = root + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return new(root, fullPath, []);
            }

            return new(root, null,
            [
                "No supported game entry point was found. ARMY checked only known game executable names."
            ]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(selectedDirectory, null, ["The game directory could not be inspected: " + ex.Message]);
        }
    }

    public static string? FindExecutable(string selectedDirectory) =>
        new GameInstallationInspector().Inspect(selectedDirectory).ExecutablePath;
}

/// <summary>
/// A launch plan created by ARMY Core after installation and backend preflight.
/// The launcher UI should execute this plan rather than construct runtime
/// command lines inside a click handler.
/// </summary>
public sealed record RuntimeLaunchPlan(
    string GameExecutable,
    string GameDirectory,
    RuntimeBackendDescriptor Backend,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<string> Warnings);

public sealed class ArmyCore
{
    private readonly GameInstallationInspector _installations = new();
    private readonly RuntimeBackendRegistry _backends = new();

    public IReadOnlyList<RuntimeBackendDescriptor> Backends =>
        _backends.Backends.Select(backend => backend.Descriptor).ToArray();

    public GameInstallationInspection InspectInstallation(string? selectedDirectory) =>
        _installations.Inspect(selectedDirectory);

    public RuntimeLaunchPlan CreateLaunchPlan(
        string selectedDirectory,
        string consoleProfile,
        string backendId = "vodka-continued")
    {
        var installation = _installations.Inspect(selectedDirectory);
        if (!installation.IsValid || installation.ExecutablePath is null)
            throw new InvalidDataException(string.Join(Environment.NewLine, installation.Errors));

        var backend = _backends.Find(backendId)
            ?? throw new InvalidOperationException("The requested runtime backend is not registered: " + backendId);

        if (backend.Descriptor.Status is RuntimeBackendStatus.Planned or RuntimeBackendStatus.Unavailable)
            throw new NotSupportedException(backend.Descriptor.DisplayName + " is not available for launching games yet.");

        var request = new RuntimeLaunchRequest(
            installation.ExecutablePath,
            consoleProfile,
            RuntimeRenderer.Legacy);

        var preflight = backend.Inspect(request);
        if (!preflight.IsReady)
            throw new InvalidOperationException(string.Join(Environment.NewLine, preflight.Errors));

        return new RuntimeLaunchPlan(
            installation.ExecutablePath,
            Path.GetDirectoryName(installation.ExecutablePath)!,
            backend.Descriptor,
            backend.BuildArguments(request),
            preflight.Warnings);
    }
}
