using System.Linq;
using System.Threading;

namespace ARMY.Engine;

public sealed record GuestServiceExportDefinition(
    string Name,
    ushort Ordinal,
    GuestServiceHandler Handler);

public sealed record GuestServiceModuleLoadResult(
    bool Success,
    GuestServiceModule? Module,
    IReadOnlyList<string> Errors);

/// <summary>
/// Publishes ARMY-owned service handlers as executable guest entry points and
/// registers their names/ordinals with the guest import resolver. The mapped
/// entry stubs contain UD2 and are executed only through GuestServiceDispatcher.
/// </summary>
public sealed class GuestServiceModule : IDisposable
{
    private readonly GuestAddressSpace _memory;
    private readonly GuestImportResolver _resolver;
    private readonly GuestServiceDispatcher _dispatcher;
    private readonly ulong[] _entryPoints;
    private readonly GuestServiceHandler[] _handlers;
    private int _unloaded;

    private GuestServiceModule(
        string moduleName,
        GuestAddressSpace memory,
        GuestImportResolver resolver,
        GuestServiceDispatcher dispatcher,
        ulong allocationBase,
        ulong[] entryPoints,
        GuestServiceHandler[] handlers)
    {
        ModuleName = moduleName;
        _memory = memory;
        _resolver = resolver;
        _dispatcher = dispatcher;
        AllocationBase = allocationBase;
        _entryPoints = entryPoints;
        _handlers = handlers;
    }

    public string ModuleName { get; }
    public ulong AllocationBase { get; }
    public bool IsLoaded => Volatile.Read(ref _unloaded) == 0 &&
                            _memory.IsAccessible(AllocationBase, 1, GuestMemoryAccess.Execute);

    public static GuestServiceModuleLoadResult Load(
        GuestAddressSpace memory,
        GuestImportResolver resolver,
        GuestServiceDispatcher dispatcher,
        string moduleName,
        IReadOnlyList<GuestServiceExportDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(definitions);

        if (string.IsNullOrWhiteSpace(moduleName))
            return Failure("A guest service module name is required.");
        if (definitions.Count == 0 || definitions.Count > (int)(GuestAddressSpace.PageSize / 16))
            return Failure("The guest service module must contain between 1 and 256 service exports.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        var ordinals = new HashSet<ushort>();
        foreach (var definition in definitions)
        {
            if (string.IsNullOrWhiteSpace(definition.Name) ||
                definition.Handler is null ||
                !names.Add(definition.Name) ||
                !ordinals.Add(definition.Ordinal))
                return Failure("Guest service names and ordinals must be non-empty and unique.");
        }

        ulong allocationBase = 0;
        var registeredEntries = new List<ulong>();
        var moduleRegistered = false;
        try
        {
            allocationBase = memory.Allocate(GuestAddressSpace.PageSize,
                GuestMemoryAccess.Read | GuestMemoryAccess.Write,
                "guest-service-module:" + moduleName);

            var code = new byte[GuestAddressSpace.PageSize];
            var exports = new List<GuestExport>(definitions.Count);
            var entryPoints = new ulong[definitions.Count];
            for (var index = 0; index < definitions.Count; index++)
            {
                var offset = index * 16;
                code[offset] = 0x0F;
                code[offset + 1] = 0x0B; // UD2: must be intercepted by the dispatcher.
                var entryPoint = checked(allocationBase + (ulong)offset);
                entryPoints[index] = entryPoint;
                exports.Add(new GuestExport(definitions[index].Name,
                    definitions[index].Ordinal, entryPoint));
            }

            memory.Write(allocationBase, code);
            memory.Protect(allocationBase, GuestAddressSpace.PageSize,
                GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

            for (var index = 0; index < definitions.Count; index++)
            {
                if (!dispatcher.Register(entryPoints[index], definitions[index].Handler))
                {
                    Rollback();
                    return Failure($"Guest service entry point 0x{entryPoints[index]:X} is already registered.");
                }
                registeredEntries.Add(entryPoints[index]);
            }

            var module = new GuestServiceModule(moduleName, memory, resolver, dispatcher,
                allocationBase, entryPoints, definitions.Select(item => item.Handler).ToArray());
            var success = new GuestServiceModuleLoadResult(true, module, []);
            if (!resolver.RegisterModule(moduleName, exports))
            {
                Rollback();
                return Failure($"Guest service module '{moduleName}' is already registered.");
            }
            moduleRegistered = true;
            return success;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                   OutOfMemoryException or AccessViolationException or OverflowException)
        {
            Rollback();
            return Failure("Guest service module creation failed safely: " + ex.Message);
        }

        void Rollback()
        {
            if (moduleRegistered)
            {
                resolver.TryUnregisterModuleAnd(moduleName, () =>
                {
                    foreach (var entryPoint in registeredEntries)
                        dispatcher.Unregister(entryPoint);
                    return allocationBase == 0 || memory.Free(allocationBase);
                });
                return;
            }

            foreach (var entryPoint in registeredEntries)
                dispatcher.Unregister(entryPoint);
            if (allocationBase != 0)
                memory.Free(allocationBase);
        }
    }

    public bool Unload()
    {
        if (Interlocked.Exchange(ref _unloaded, 1) != 0)
            return false;

        if (!_resolver.TryUnregisterModuleAnd(ModuleName, () =>
            {
                foreach (var entryPoint in _entryPoints)
                    _dispatcher.Unregister(entryPoint);

                if (_memory.Free(AllocationBase))
                    return true;

                // If memory release fails, restore dispatch entries so the
                // still-registered module does not expose dead service slots.
                for (var index = 0; index < _entryPoints.Length; index++)
                    _dispatcher.Register(_entryPoints[index], _handlers[index]);
                return false;
            }))
        {
            Volatile.Write(ref _unloaded, 0);
            return false;
        }

        return true;
    }

    public void Dispose() => Unload();

    private static GuestServiceModuleLoadResult Failure(string error) =>
        new(false, null, [error]);
}
