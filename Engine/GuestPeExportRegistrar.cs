namespace ARMY.Engine;

public sealed record GuestPeExportRegistrationResult(
    bool Success,
    int RegisteredCount,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Limitations);

/// <summary>
/// Registers non-forwarded exports from an already mapped guest PE image.
/// Export targets must lie inside one of that image's mapped guest sections.
/// No host module is loaded and no host address is exposed.
/// </summary>
public sealed class GuestPeExportRegistrar
{
    public GuestPeExportRegistrationResult Register(
        GuestImportResolver resolver,
        string moduleName,
        GuestMappedImage image,
        GuestPeExportInspection inspection)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(inspection);

        if (string.IsNullOrWhiteSpace(moduleName))
            return Failure("A guest module name is required.");
        if (!inspection.Success)
            return Failure("The PE export inspection did not succeed.");
        if (!image.IsMapped)
            return Failure("The guest PE image has already been unmapped.");

        var exports = new List<GuestExport>();
        var limitations = new List<string>();
        foreach (var export in inspection.Exports)
        {
            if (export.IsForwarded)
            {
                limitations.Add($"Forwarded export ordinal {export.Ordinal} is not registered.");
                continue;
            }

            var target = checked(image.ImageBase + export.FunctionRva);
            var mapped = image.Sections.Any(section =>
                (section.Access & GuestMemoryAccess.Execute) != 0 &&
                target >= section.BaseAddress &&
                target < checked(section.BaseAddress + section.Size));
            if (!mapped)
                return Failure($"Export ordinal {export.Ordinal} does not point into an executable mapped guest section.");

            exports.Add(new GuestExport(
                string.IsNullOrEmpty(export.Name) ? null : export.Name,
                export.Ordinal,
                target));
        }

        if (exports.Count == 0)
            return new(false, 0,
                ["The PE image contains no directly registerable exports."],
                limitations);

        if (!resolver.RegisterModule(moduleName, exports))
            return new(false, 0,
                [$"Guest module '{moduleName}' is already registered."],
                limitations);

        return new(true, exports.Count, [], limitations);
    }

    private static GuestPeExportRegistrationResult Failure(string error) =>
        new(false, 0, [error], []);
}
