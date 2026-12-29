using System.IO;

namespace ARMY.Engine;

public sealed record GameInstallationInspection(
    string? InstallationDirectory,
    string? ExecutablePath,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => ExecutablePath is not null && Errors.Count == 0;
}

/// <summary>
/// Finds only known game entry-point names. A root such as C:\ is preserved
/// correctly, reparse points are skipped, and the directory tree is traversed once.
/// </summary>
public sealed class GameInstallationInspector
{
    private static readonly IReadOnlyDictionary<string, int> ExecutablePriority =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["game_scarlett_master.exe"] = 0,
            ["GTA6.exe"] = 1,
            ["GTA6Game.exe"] = 2,
            ["GTA6-Win64-Shipping.exe"] = 3,
            ["PlayGTAVI.exe"] = 4,
            ["game.exe"] = 5
        };

    public GameInstallationInspection Inspect(string? selectedDirectory)
    {
        if (string.IsNullOrWhiteSpace(selectedDirectory))
            return new(null, null, ["No game installation directory was selected."]);

        if (!Directory.Exists(selectedDirectory))
            return new(selectedDirectory, null, ["The selected game directory does not exist."]);

        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selectedDirectory));
            foreach (var name in ExecutablePriority.Keys.OrderBy(name => ExecutablePriority[name]))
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
                MaxRecursionDepth = 12,
                MatchCasing = MatchCasing.CaseInsensitive
            };

            var match = Directory.EnumerateFiles(root, "*.exe", options)
                .Where(path => ExecutablePriority.ContainsKey(Path.GetFileName(path)))
                .OrderBy(path => ExecutablePriority[Path.GetFileName(path)])
                .ThenBy(path => path.Count(ch => ch == Path.DirectorySeparatorChar || ch == Path.AltDirectorySeparatorChar))
                .FirstOrDefault();

            if (match is null)
                return new(root, null,
                ["No supported game entry point was found. ARMY checked only known game executable names."]);

            return new(root, Path.GetFullPath(match), []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(selectedDirectory, null, ["The game directory could not be inspected: " + ex.Message]);
        }
    }

    public static string? FindExecutable(string selectedDirectory) =>
        new GameInstallationInspector().Inspect(selectedDirectory).ExecutablePath;
}

public sealed record RuntimeLaunchPlan(
    string GameExecutable,
    string GameDirectory,
    RuntimeBackendDescriptor Backend,
    string RuntimeExecutable,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<string> Warnings);

public sealed class ArmyCore
{
    private readonly GameInstallationInspector _installations = new();
    private readonly RuntimeBackendRegistry _backends;

    public ArmyCore(RuntimeBackendRegistry? backends = null) =>
        _backends = backends ?? new RuntimeBackendRegistry();

    public IReadOnlyList<RuntimeBackendDescriptor> Backends =>
        _backends.Backends.Select(backend => backend.Descriptor).ToArray();

    public GameInstallationInspection InspectInstallation(string? selectedDirectory) =>
        _installations.Inspect(selectedDirectory);

    public RuntimeLaunchPlan CreateLaunchPlan(
        string selectedDirectory,
        string consoleProfile,
        string runtimeDirectory,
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
            runtimeDirectory,
            RuntimeRenderer.Legacy);

        var preflight = backend.Inspect(request);
        if (!preflight.IsReady)
            throw new InvalidOperationException(string.Join(Environment.NewLine, preflight.Errors));

        var launch = backend.CreateLaunchSpec(request);
        return new RuntimeLaunchPlan(
            installation.ExecutablePath,
            Path.GetDirectoryName(installation.ExecutablePath)!,
            backend.Descriptor,
            launch.ExecutablePath,
            launch.WorkingDirectory,
            launch.Arguments,
            preflight.Warnings);
    }
}
