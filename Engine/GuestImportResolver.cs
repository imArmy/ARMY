using System.IO;

namespace ARMY.Engine;

/// <summary>A guest import requested by a PE image.</summary>
public sealed record GuestImportRequest(string Module, string? Name, ushort? Ordinal);

/// <summary>A guest export address supplied by an ARMY platform-service module.</summary>
public sealed record GuestExport(string? Name, ushort Ordinal, ulong Address);

/// <summary>
/// Explicit guest-module export registry. It never loads host DLLs or calls
/// operating-system LoadLibrary/GetProcAddress; addresses must be registered
/// by an ARMY-owned guest module implementation.
/// </summary>
public sealed class GuestImportResolver
{
    private sealed record ModuleExports(
        IReadOnlyDictionary<string, ulong> ByName,
        IReadOnlyDictionary<ushort, ulong> ByOrdinal);

    private readonly Dictionary<string, ModuleExports> _modules =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public int RegisteredModuleCount
    {
        get { lock (_gate) return _modules.Count; }
    }

    public bool RegisterModule(string moduleName, IEnumerable<GuestExport> exports)
    {
        if (string.IsNullOrWhiteSpace(moduleName))
            throw new ArgumentException("A guest module name is required.", nameof(moduleName));
        ArgumentNullException.ThrowIfNull(exports);

        var byName = new Dictionary<string, ulong>(StringComparer.Ordinal);
        var byOrdinal = new Dictionary<ushort, ulong>();
        foreach (var export in exports)
        {
            if (export.Address == 0)
                throw new ArgumentException("Guest export addresses must be non-zero.", nameof(exports));
            if (!string.IsNullOrWhiteSpace(export.Name) &&
                !byName.TryAdd(export.Name, export.Address))
                throw new ArgumentException("Named guest exports must be unique.", nameof(exports));
            if (!byOrdinal.TryAdd(export.Ordinal, export.Address))
                throw new ArgumentException("Guest export ordinals must be unique.", nameof(exports));
        }

        lock (_gate)
            return _modules.TryAdd(NormalizeModuleName(moduleName),
                new ModuleExports(byName, byOrdinal));
    }

    public bool UnregisterModule(string moduleName)
    {
        if (string.IsNullOrWhiteSpace(moduleName))
            return false;
        lock (_gate)
            return _modules.Remove(NormalizeModuleName(moduleName));
    }

    public bool TryResolve(GuestImportRequest request, out ulong address)
    {
        ArgumentNullException.ThrowIfNull(request);
        address = 0;
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(request.Module) ||
                !_modules.TryGetValue(NormalizeModuleName(request.Module), out var exports))
                return false;

            if (request.Name is not null)
                return exports.ByName.TryGetValue(request.Name, out address);
            if (request.Ordinal is ushort ordinal)
                return exports.ByOrdinal.TryGetValue(ordinal, out address);
            return false;
        }
    }

    /// <summary>
    /// Resolves the complete request set atomically. On the first unresolved
    /// import it returns false and an empty result; no partial IAT is exposed.
    /// </summary>
    public bool TryResolveAll(
        IReadOnlyList<GuestImportRequest> requests,
        out IReadOnlyList<ulong> addresses,
        out GuestImportRequest? unresolved)
    {
        ArgumentNullException.ThrowIfNull(requests);
        lock (_gate)
        {
            var resolved = new ulong[requests.Count];
            for (var index = 0; index < requests.Count; index++)
            {
                if (TryResolve(requests[index], out resolved[index]))
                    continue;
                addresses = [];
                unresolved = requests[index];
                return false;
            }

            addresses = resolved;
            unresolved = null;
            return true;
        }
    }

    private static string NormalizeModuleName(string name)
    {
        var normalized = name.Trim();
        // PE imports may target .dll modules or Xbox kernel images such as
        // xboxkrnl.exe. Preserve an explicit extension instead of turning
        // xboxkrnl.exe into the invalid xboxkrnl.exe.dll.
        return Path.HasExtension(normalized) ? normalized : normalized + ".dll";
    }
}
