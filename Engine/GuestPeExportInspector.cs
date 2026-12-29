using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ARMY.Engine;

public sealed record GuestPeExport(
    string Name,
    ushort Ordinal,
    uint FunctionRva,
    bool IsForwarded);

public sealed record GuestPeExportInspection(
    bool Success,
    uint OrdinalBase,
    IReadOnlyList<GuestPeExport> Exports,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Limitations);

/// <summary>
/// Read-only bounded AMD64 PE32+ export-table inspector. It parses exports
/// from the file image and never loads host modules or executes guest code.
/// Forwarded exports are reported but deliberately not resolved.
/// </summary>
public sealed class GuestPeExportInspector
{
    private const ushort Amd64Machine = 0x8664;
    private const ushort Pe32PlusMagic = 0x20B;
    private const uint PeSignature = 0x00004550;
    private const int MaximumSections = 96;
    private const int MaximumExports = 65536;
    private const int MaximumNameBytes = 4096;

    private sealed record Section(uint VirtualAddress, uint VirtualSize, uint RawPointer, uint RawSize);

    public GuestPeExportInspection Inspect(ReadOnlyMemory<byte> peFile)
    {
        try
        {
            var data = peFile.Span;
            if (data.Length < 64 || U16(data, 0) != 0x5A4D)
                return Failure("The DOS MZ header is missing or truncated.");

            var peOffset = U32(data, 0x3C);
            if (!Fits(data.Length, peOffset, 24) || U32(data, checked((int)peOffset)) != PeSignature)
                return Failure("The PE signature or COFF header is missing.");

            var coff = checked((int)peOffset + 4);
            var machine = U16(data, coff);
            var sectionCount = U16(data, coff + 2);
            var optionalSize = U16(data, coff + 16);
            if (machine != Amd64Machine)
                return Failure("Only AMD64 PE images are supported.");
            if (sectionCount == 0 || sectionCount > MaximumSections)
                return Failure("The PE section count is outside the supported bounds.");

            var optional = coff + 20;
            if (optionalSize < 120 || !Fits(data.Length, (ulong)optional, optionalSize) ||
                U16(data, optional) != Pe32PlusMagic)
                return Failure("The PE32+ optional header is missing or truncated.");

            var sizeOfHeaders = U32(data, optional + 60);
            var directoryCount = U32(data, optional + 108);
            if (sizeOfHeaders == 0 || sizeOfHeaders > data.Length ||
                directoryCount == 0 || optionalSize < 112 + 8)
                return Failure("The PE headers or data-directory table are invalid.");

            var exportRva = U32(data, optional + 112);
            var exportSize = U32(data, optional + 116);
            if (exportRva == 0 || exportSize < 40)
                return new(true, 0, [], [],
                    ["The image has no export directory."]);

            var sectionTable = (ulong)optional + optionalSize;
            if (!Fits(data.Length, sectionTable, (ulong)sectionCount * 40))
                return Failure("The PE section table is truncated.");

            var sections = new List<Section>(sectionCount);
            for (var index = 0; index < sectionCount; index++)
            {
                var offset = checked((int)(sectionTable + (ulong)index * 40));
                var virtualSize = U32(data, offset + 8);
                var virtualAddress = U32(data, offset + 12);
                var rawSize = U32(data, offset + 16);
                var rawPointer = U32(data, offset + 20);
                if (rawSize > 0 && !Fits(data.Length, rawPointer, rawSize))
                    return Failure("A PE section has a raw range outside the file.");
                sections.Add(new Section(virtualAddress, virtualSize, rawPointer, rawSize));
            }

            if (exportSize > 16 * 1024 * 1024 ||
                !TryMapRva(data, exportRva, exportSize, sizeOfHeaders, sections, out var exportOffset))
                return Failure("The export directory RVA/size cannot be mapped within the configured bounds.");

            var directory = data.Slice(exportOffset, 40);
            var ordinalBase = U32(directory, 16);
            var functionCount = U32(directory, 20);
            var nameCount = U32(directory, 24);
            var functionsRva = U32(directory, 28);
            var namesRva = U32(directory, 32);
            var ordinalsRva = U32(directory, 36);

            if (functionCount > MaximumExports || nameCount > functionCount ||
                nameCount > MaximumExports || (ulong)ordinalBase + functionCount > (ulong)ushort.MaxValue + 1)
                return Failure("The export table count or ordinal range exceeds the configured limit.");
            if (functionCount == 0)
                return new(true, ordinalBase, [], [],
                    ["The export directory contains no functions."]);

            if (!TryMapRva(data, functionsRva, checked(functionCount * 4), sizeOfHeaders, sections, out var functionsOffset))
                return Failure("The export address table is truncated or unmapped.");
            if (nameCount > 0 &&
                (!TryMapRva(data, namesRva, checked(nameCount * 4), sizeOfHeaders, sections, out _) ||
                 !TryMapRva(data, ordinalsRva, checked(nameCount * 2), sizeOfHeaders, sections, out _)))
                return Failure("The export name or ordinal table is truncated or unmapped.");

            var names = new Dictionary<uint, string>();
            if (nameCount > 0)
            {
                TryMapRva(data, namesRva, checked(nameCount * 4), sizeOfHeaders, sections, out var namesOffset);
                TryMapRva(data, ordinalsRva, checked(nameCount * 2), sizeOfHeaders, sections, out var ordinalsOffset);
                for (uint index = 0; index < nameCount; index++)
                {
                    var nameRva = U32(data, checked(namesOffset + (int)(index * 4)));
                    var functionIndex = U16(data, checked(ordinalsOffset + (int)(index * 2)));
                    if (functionIndex >= functionCount || names.ContainsKey(functionIndex))
                        return Failure("The export name table contains an invalid or duplicate ordinal index.");
                    if (!TryReadAsciiZ(data, nameRva, sizeOfHeaders, sections, out var name))
                        return Failure("An exported function name is invalid or unterminated.");
                    names.Add(functionIndex, name);
                }
            }

            var exports = new List<GuestPeExport>(checked((int)functionCount));
            for (uint index = 0; index < functionCount; index++)
            {
                var functionRva = U32(data, checked(functionsOffset + (int)(index * 4)));
                if (functionRva == 0)
                    continue;

                var forwarded = functionRva >= exportRva &&
                                (ulong)functionRva < (ulong)exportRva + exportSize;
                if (forwarded)
                {
                    if (!TryReadAsciiZ(data, functionRva, sizeOfHeaders, sections, out var forwarder))
                        return Failure("A forwarded export string is not readable or null-terminated.");
                    if ((ulong)functionRva + (uint)forwarder.Length + 1 > (ulong)exportRva + exportSize)
                        return Failure("A forwarded export string extends beyond the export directory.");
                    if (!IsValidForwarder(forwarder))
                        return Failure("A forwarded export string does not contain a valid module.symbol target.");
                }
                else if (!IsMappedRva(functionRva, 1, sizeOfHeaders, sections))
                {
                    return Failure("An exported function RVA points outside mapped PE sections.");
                }

                if ((ulong)ordinalBase + index > ushort.MaxValue)
                    return Failure("The export ordinal range exceeds the supported 16-bit bounds.");
                var ordinal = checked((ushort)(ordinalBase + index));
                exports.Add(new GuestPeExport(
                    names.TryGetValue(index, out var name) ? name : string.Empty,
                    ordinal, functionRva, forwarded));
            }

            return new(true, ordinalBase, exports, [],
            [
                "Forwarded exports are identified but not followed.",
                "This inspector does not validate executable section permissions or create guest export addresses.",
                "Only bounded standard AMD64 PE32+ export tables are supported."
            ]);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                   OverflowException or IndexOutOfRangeException or IOException)
        {
            return Failure("The PE export directory could not be inspected safely: " + ex.Message);
        }
    }

    private static bool TryReadAsciiZ(
        ReadOnlySpan<byte> data, uint rva, uint sizeOfHeaders,
        IReadOnlyList<Section> sections, out string value)
    {
        value = string.Empty;
        if (!TryMapRva(data, rva, 1, sizeOfHeaders, sections, out var offset))
            return false;

        var availableInRegion = 0;
        if (rva < sizeOfHeaders)
        {
            availableInRegion = checked((int)Math.Min((uint)(data.Length - offset), sizeOfHeaders - rva));
        }
        else
        {
            foreach (var section in sections)
            {
                if (rva < section.VirtualAddress) continue;
                var delta = (ulong)rva - section.VirtualAddress;
                if (delta >= section.RawSize) continue;
                availableInRegion = checked((int)Math.Min(
                    (ulong)(data.Length - offset), (ulong)section.RawSize - delta));
                break;
            }
        }
        var available = Math.Min(MaximumNameBytes, availableInRegion);
        if (available <= 0) return false;
        var end = data.Slice(offset, available).IndexOf((byte)0);
        if (end <= 0)
            return false;
        var bytes = data.Slice(offset, end);
        foreach (var item in bytes)
            if (item > 0x7F)
                return false;
        value = Encoding.ASCII.GetString(bytes);
        return true;
    }

    private static bool IsValidForwarder(string value)
    {
        var separator = value.LastIndexOf('.');
        if (separator <= 0 || separator == value.Length - 1)
            return false;
        foreach (var character in value)
            if (char.IsWhiteSpace(character) || character < 0x21 || character > 0x7E)
                return false;
        return true;
    }

    private static bool IsMappedRva(
        uint rva, uint size, uint sizeOfHeaders, IReadOnlyList<Section> sections)
    {
        if (size == 0) return false;
        if (rva < sizeOfHeaders)
            return (ulong)rva + size <= sizeOfHeaders;
        return sections.Any(section =>
        {
            var extent = Math.Max(section.VirtualSize, section.RawSize);
            return rva >= section.VirtualAddress &&
                   (ulong)rva + size <= (ulong)section.VirtualAddress + extent;
        });
    }

    private static bool TryMapRva(
        ReadOnlySpan<byte> data, uint rva, uint size, uint sizeOfHeaders,
        IReadOnlyList<Section> sections, out int offset)
    {
        offset = 0;
        if (size == 0) return false;
        if (rva < sizeOfHeaders)
        {
            if ((ulong)rva + size > sizeOfHeaders || (ulong)rva + size > (ulong)data.Length)
                return false;
            offset = checked((int)rva);
            return true;
        }

        foreach (var section in sections)
        {
            var virtualExtent = Math.Max(section.VirtualSize, section.RawSize);
            if (rva < section.VirtualAddress ||
                (ulong)rva + size > (ulong)section.VirtualAddress + virtualExtent)
                continue;

            var delta = (ulong)rva - section.VirtualAddress;
            if (delta + size > section.RawSize)
                return false;
            var raw = (ulong)section.RawPointer + delta;
            if (raw + size > (ulong)data.Length)
                return false;
            offset = checked((int)raw);
            return true;
        }
        return false;
    }

    private static bool Fits(int length, ulong offset, ulong size) =>
        offset <= (ulong)length && size <= (ulong)length - offset;

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));

    private static uint U32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));

    private static GuestPeExportInspection Failure(string error) =>
        new(false, 0, [], [error], []);
}
