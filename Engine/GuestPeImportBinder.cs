namespace ARMY.Engine;

public sealed record GuestPeImportBindResult(
    bool Success,
    int BoundCount,
    IReadOnlyList<string> Errors);

public sealed record GuestPeImportPipelineResult(
    bool Success,
    int InspectedImportCount,
    int BoundCount,
    IReadOnlyList<string> Errors);

/// <summary>
/// Writes a fully resolved AMD64 IAT into an already mapped guest image.
/// Only ARMY-registered guest exports are accepted; host DLL loading is never used.
/// </summary>
public sealed class GuestPeImportBinder
{
    public GuestPeImportPipelineResult InspectAndBind(
        ReadOnlyMemory<byte> peFile,
        GuestAddressSpace memory,
        ulong imageBase,
        GuestImportResolver resolver)
    {
        var inspection = new GuestPeImportInspector().Inspect(peFile);
        if (!inspection.Success)
            return new(false, 0, 0, inspection.Errors);
        var binding = Bind(memory, imageBase, inspection.Imports, resolver);
        return new(binding.Success, inspection.Imports.Count, binding.BoundCount, binding.Errors);
    }

    public GuestPeImportBindResult Bind(
        GuestAddressSpace memory,
        ulong imageBase,
        IReadOnlyList<GuestPeImport> imports,
        GuestImportResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(imports);
        ArgumentNullException.ThrowIfNull(resolver);
        if (imageBase == 0)
            return Failure("The guest image base is invalid.");

        var requests = imports.Select(item =>
            new GuestImportRequest(item.Module, item.Name, item.Ordinal)).ToArray();
        if (!resolver.TryResolveAll(requests, out var targets, out var unresolved))
            return Failure($"No ARMY guest service is registered for {unresolved?.Module}!{unresolved?.Name ?? ("#" + unresolved?.Ordinal)}.");

        foreach (var target in targets)
        {
            if (target == 0 ||
                (!memory.IsAccessible(target, 1, GuestMemoryAccess.Read) &&
                 !memory.IsAccessible(target, 1, GuestMemoryAccess.Execute)))
                return Failure($"Resolved guest export address 0x{target:X} is not a mapped guest data or code address.");
        }

        var regions = memory.Regions;
        var writes = new List<(ulong Address, ulong Value, ulong Previous, GuestMemoryRegionInfo Region)>(imports.Count);
        var occupiedSlots = new HashSet<ulong>();
        for (var index = 0; index < imports.Count; index++)
        {
            var rva = imports[index].IatRva;
            if (rva > ulong.MaxValue - imageBase)
                return Failure("An IAT address overflows the guest address space.");
            var address = imageBase + rva;
            if (!occupiedSlots.Add(address))
                return Failure("The import table contains duplicate IAT slot addresses.");

            var region = regions.FirstOrDefault(candidate =>
                address >= candidate.BaseAddress &&
                address - candidate.BaseAddress <= candidate.Size &&
                sizeof(ulong) <= candidate.Size - (address - candidate.BaseAddress));
            if (region is null)
                return Failure($"IAT slot 0x{address:X} is not inside one mapped guest memory region.");
            if (region.Access.HasFlag(GuestMemoryAccess.Execute) ||
                !region.Access.HasFlag(GuestMemoryAccess.Read))
                return Failure($"IAT slot 0x{address:X} is not in readable, non-executable data memory.");

            try
            {
                writes.Add((address, targets[index], memory.ReadUInt64(address), region));
            }
            catch (Exception ex) when (ex is AccessViolationException or ArgumentOutOfRangeException)
            {
                return Failure($"IAT slot 0x{address:X} cannot be read safely: {ex.Message}");
            }
        }

        var changedRegions = new Dictionary<ulong, GuestMemoryRegionInfo>();
        var written = 0;
        try
        {
            foreach (var region in writes.Select(item => item.Region).DistinctBy(item => item.BaseAddress))
            {
                memory.Protect(region.BaseAddress, region.Size, region.Access | GuestMemoryAccess.Write);
                changedRegions.Add(region.BaseAddress, region);
            }

            foreach (var item in writes)
            {
                memory.WriteUInt64(item.Address, item.Value);
                written++;
            }

            return new(true, written, []);
        }
        catch (Exception ex) when (ex is AccessViolationException or ArgumentException or InvalidOperationException)
        {
            for (var index = written - 1; index >= 0; index--)
            {
                try { memory.WriteUInt64(writes[index].Address, writes[index].Previous); }
                catch { /* Preserve the original failure; cleanup below still runs. */ }
            }
            return Failure("The IAT could not be written atomically: " + ex.Message);
        }
        finally
        {
            foreach (var region in changedRegions.Values)
            {
                try { memory.Protect(region.BaseAddress, region.Size, region.Access); }
                catch { /* Do not hide the binding result with a secondary protection error. */ }
            }
        }
    }

    private static GuestPeImportBindResult Failure(string error) => new(false, 0, [error]);
}
