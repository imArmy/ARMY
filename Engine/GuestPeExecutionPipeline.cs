namespace ARMY.Engine;

public sealed record GuestPeExecutionResult(
    bool Success,
    ulong? ImageBase,
    GuestCpuRunResult? Execution,
    bool CleanupSucceeded,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Limitations);

/// <summary>
/// Connects the bounded PE mapper, explicit guest import binder, Windows x64
/// thread bootstrap and fail-closed CPU interpreter into one disposable run.
/// This executes only the interpreter's tiny supported instruction subset.
/// </summary>
public sealed class GuestPeExecutionPipeline
{
    private readonly GuestPeImageMapper _mapper;
    private readonly GuestPeImportBinder _importBinder;
    private readonly GuestCpuInterpreter _interpreter;

    public GuestPeExecutionPipeline(
        GuestPeImageMapper? mapper = null,
        GuestPeImportBinder? importBinder = null,
        GuestCpuInterpreter? interpreter = null)
    {
        _mapper = mapper ?? new GuestPeImageMapper();
        _importBinder = importBinder ?? new GuestPeImportBinder();
        _interpreter = interpreter ?? new GuestCpuInterpreter();
    }

    public GuestPeExecutionResult Execute(
        ReadOnlyMemory<byte> peFile,
        GuestAddressSpace memory,
        GuestImportResolver resolver,
        IReadOnlyList<ulong>? integerArguments = null,
        int maximumInstructions = 100_000,
        ulong? loadAddress = null,
        int stackSize = GuestThreadContext.DefaultStackSize,
        GuestServiceDispatcher? services = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(resolver);

        var baselineAllocatedBytes = memory.AllocatedBytes;
        var mapping = _mapper.Map(peFile, memory, loadAddress);
        if (!mapping.Success || mapping.Image is null)
            return new(false, null, null, memory.AllocatedBytes == baselineAllocatedBytes,
                mapping.Errors, mapping.Limitations);

        var image = mapping.Image;
        GuestCpuRunResult? execution = null;
        var errors = new List<string>();
        var cleanupSucceeded = false;
        GuestModuleReferenceLease? dependencyLease = null;
        try
        {
            var importInspection = new GuestPeImportInspector().Inspect(peFile);
            if (!importInspection.Success)
            {
                errors.AddRange(importInspection.Errors);
            }
            else
            {
                var imports = _importBinder.Bind(memory, image.ImageBase, importInspection.Imports, resolver);
                if (!imports.Success)
                {
                    errors.AddRange(imports.Errors);
                }
                else if (!resolver.TryAcquireModuleReferences(
                             importInspection.Imports.Select(item => item.Module), out dependencyLease) ||
                         dependencyLease is null)
                {
                    errors.Add("A guest import dependency was unloaded while the image was being linked.");
                }
                else
                {
                    using (var thread = GuestThreadContext.Create(
                               memory, image.EntryPoint, integerArguments, stackSize))
                    {
                        execution = _interpreter.Run(memory, thread.Cpu, maximumInstructions, services);
                    }

                    if (!execution.Success && execution.Error is not null)
                        errors.Add(execution.Error);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                   OutOfMemoryException or AccessViolationException or OverflowException)
        {
            errors.Add("Guest PE execution setup failed safely: " + ex.Message);
        }
        finally
        {
            var imageReleased = image.Unmap();
            cleanupSucceeded = imageReleased && memory.AllocatedBytes == baselineAllocatedBytes;
            if (imageReleased)
                dependencyLease?.Dispose();
        }

        return new(execution?.Success == true, image.ImageBase, execution,
            cleanupSucceeded, errors, mapping.Limitations);
    }
}
