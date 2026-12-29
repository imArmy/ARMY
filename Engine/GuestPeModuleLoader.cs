using System.Linq;
using System.Threading;

namespace ARMY.Engine;

public sealed record GuestPeModuleLoadResult(
    bool Success,
    GuestLoadedPeModule? Module,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Limitations);

/// <summary>
/// Owns the lifetime of a mapped guest PE module and its export registrations.
/// Unloading removes resolver entries before releasing the guest image.
/// </summary>
public sealed class GuestLoadedPeModule : IDisposable
{
    private readonly GuestImportResolver _resolver;
    private GuestModuleReferenceLease? _dependencyLease;
    private int _unloaded;

    internal GuestLoadedPeModule(
        string moduleName,
        GuestMappedImage image,
        GuestImportResolver resolver,
        GuestModuleReferenceLease dependencyLease)
    {
        ModuleName = moduleName;
        Image = image;
        _resolver = resolver;
        _dependencyLease = dependencyLease;
    }

    public string ModuleName { get; }
    public GuestMappedImage Image { get; }
    public bool IsLoaded => Volatile.Read(ref _unloaded) == 0 && Image.IsMapped;

    public bool Unload()
    {
        if (Interlocked.Exchange(ref _unloaded, 1) != 0)
            return false;

        if (!_resolver.TryUnregisterModuleAnd(
                ModuleName, () => !Image.IsMapped || Image.Unmap()))
        {
            Volatile.Write(ref _unloaded, 0);
            return false;
        }

        Interlocked.Exchange(ref _dependencyLease, null)?.Dispose();
        return true;
    }

    public void Dispose() => Unload();
}

/// <summary>
/// Maps a guest PE, inspects its exports and registers those exports as guest
/// addresses. On any failure, the partial image is released and no module
/// registration is retained.
/// </summary>
public sealed class GuestPeModuleLoader
{
    private readonly GuestPeImageMapper _mapper;
    private readonly GuestPeExportInspector _inspector;
    private readonly GuestPeExportRegistrar _registrar;
    private readonly GuestPeImportBinder _importBinder;

    public GuestPeModuleLoader(
        GuestPeImageMapper? mapper = null,
        GuestPeExportInspector? inspector = null,
        GuestPeExportRegistrar? registrar = null,
        GuestPeImportBinder? importBinder = null)
    {
        _mapper = mapper ?? new GuestPeImageMapper();
        _inspector = inspector ?? new GuestPeExportInspector();
        _registrar = registrar ?? new GuestPeExportRegistrar();
        _importBinder = importBinder ?? new GuestPeImportBinder();
    }

    public GuestPeModuleLoadResult Load(
        ReadOnlyMemory<byte> peFile,
        GuestAddressSpace memory,
        GuestImportResolver resolver,
        string moduleName,
        ulong? loadAddress = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(resolver);
        if (string.IsNullOrWhiteSpace(moduleName))
            return Failure("A guest module name is required.");

        var mapping = _mapper.Map(peFile, memory, loadAddress);
        if (!mapping.Success || mapping.Image is null)
            return new(false, null, mapping.Errors, mapping.Limitations);

        var image = mapping.Image;
        var registrationAdded = false;
        GuestModuleReferenceLease? dependencyLease = null;
        try
        {
            var inspection = _inspector.Inspect(peFile);
            if (!inspection.Success)
            {
                image.Unmap();
                return new(false, null, inspection.Errors,
                    mapping.Limitations.Concat(inspection.Limitations).ToArray());
            }

            var registration = _registrar.Register(resolver, moduleName, image, inspection);
            if (!registration.Success)
            {
                image.Unmap();
                return new(false, null, registration.Errors,
                    mapping.Limitations.Concat(inspection.Limitations)
                        .Concat(registration.Limitations).ToArray());
            }
            registrationAdded = true;

            var importInspection = new GuestPeImportInspector().Inspect(peFile);
            if (!importInspection.Success)
            {
                resolver.UnregisterModule(moduleName);
                registrationAdded = false;
                image.Unmap();
                return new(false, null, importInspection.Errors,
                    mapping.Limitations.Concat(inspection.Limitations)
                        .Concat(registration.Limitations).ToArray());
            }

            var imports = _importBinder.Bind(memory, image.ImageBase, importInspection.Imports, resolver);
            if (!imports.Success)
            {
                resolver.UnregisterModule(moduleName);
                registrationAdded = false;
                image.Unmap();
                return new(false, null, imports.Errors,
                    mapping.Limitations.Concat(inspection.Limitations)
                        .Concat(registration.Limitations).ToArray());
            }

            if (!resolver.TryAcquireModuleReferences(importInspection.Imports.Select(item => item.Module)
                    .Where(name => !string.Equals(
                        GuestImportResolver.NormalizeModuleName(name),
                        GuestImportResolver.NormalizeModuleName(moduleName),
                        StringComparison.OrdinalIgnoreCase)), out dependencyLease) ||
                dependencyLease is null)
            {
                resolver.UnregisterModule(moduleName);
                registrationAdded = false;
                image.Unmap();
                return Failure("A guest import dependency was unloaded while the module was being linked.");
            }

            var loadedModule = new GuestLoadedPeModule(moduleName, image, resolver, dependencyLease);
            dependencyLease = null;
            return new(true,
                loadedModule,
                [],
                mapping.Limitations.Concat(inspection.Limitations)
                    .Concat(registration.Limitations)
                    .Append("Module entry points, DllMain, TLS callbacks and dependency loading are not executed by this loader.")
                    .ToArray());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                   OutOfMemoryException or AccessViolationException or OverflowException)
        {
            dependencyLease?.Dispose();
            if (registrationAdded)
                resolver.UnregisterModule(moduleName);
            image.Unmap();
            return Failure("Guest PE module loading failed safely: " + ex.Message);
        }
    }

    private static GuestPeModuleLoadResult Failure(string error) =>
        new(false, null, [error], []);
}
