using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ARMY.Engine;

public sealed record GuestExecutableInspection(
    bool IsRecognized,
    string Format,
    string? Machine,
    ushort? SectionCount,
    uint? EntryPointRva,
    ulong? ImageBase,
    IReadOnlyList<string> ImportedModules,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors)
{
    public uint? RelocationDirectoryRva { get; init; }
    public uint? RelocationDirectorySize { get; init; }
    public int RelocationEntryCount { get; init; }
    public IReadOnlyList<ushort> RelocationTypes { get; init; } = [];
}

/// <summary>
/// Read-only executable metadata inspector. It never loads or executes guest code.
/// The first implementation recognizes standard PE32/PE32+ images; console
/// containers and other executable formats must be identified separately.
/// </summary>
public sealed class GuestExecutableInspector
{
    private const uint PeSignature = 0x00004550;
    private const int MaximumSections = 96;
    private const int MaximumImports = 4096;
    private const int MaximumStringBytes = 4096;

    private sealed record Section(uint VirtualAddress, uint VirtualSize, uint RawPointer, uint RawSize);

    public GuestExecutableInspection Inspect(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Failure("No executable path was supplied.");

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < 64 || !TryReadUInt16(stream, 0, out var mz) || mz != 0x5A4D)
                return new(false, "Unknown", null, null, null, null, [], [],
                    ["The file does not contain a valid DOS MZ header."]);

            if (!TryReadUInt32(stream, 0x3C, out var peOffset) ||
                !TryReadUInt32(stream, peOffset, out var signature) || signature != PeSignature)
                return new(false, "MZ/unknown", null, null, null, null, [], [],
                    ["An MZ header exists, but a valid PE signature was not found. A console container or another format may be present."]);

            if (!TryReadUInt16(stream, peOffset + 4, out var machineValue) ||
                !TryReadUInt16(stream, peOffset + 6, out var sectionCount) ||
                !TryReadUInt16(stream, peOffset + 20, out var optionalHeaderSize))
                return Failure("The PE COFF header is truncated.");

            if (sectionCount == 0 || sectionCount > MaximumSections)
                return Failure("The PE section count is outside the supported inspection bounds.");

            var machine = machineValue switch
            {
                0x8664 => "AMD64",
                0x014C => "x86",
                0xAA64 => "ARM64",
                0xA641 => "ARM64EC",
                _ => $"Unknown (0x{machineValue:X4})"
            };

            var optionalOffset = (long)peOffset + 24;
            if (optionalHeaderSize < 2 || !TryReadUInt16(stream, optionalOffset, out var optionalMagic))
                return Failure("The PE optional header is missing or truncated.");

            var isPe32Plus = optionalMagic == 0x20B;
            if (!isPe32Plus && optionalMagic != 0x10B)
                return Failure($"Unsupported PE optional-header magic 0x{optionalMagic:X4}.");

            var minimumOptionalSize = isPe32Plus ? 112 : 96;
            if (optionalHeaderSize < minimumOptionalSize ||
                !TryReadUInt32(stream, optionalOffset + 16, out var entryPoint))
                return Failure("The PE optional header is too small or truncated.");

            ulong imageBase;
            if (isPe32Plus)
            {
                if (!TryReadUInt64(stream, optionalOffset + 24, out imageBase))
                    return Failure("The PE32+ image base is truncated.");
            }
            else
            {
                if (!TryReadUInt32(stream, optionalOffset + 28, out var imageBase32))
                    return Failure("The PE32 image base is truncated.");
                imageBase = imageBase32;
            }

            var directoryCountOffset = optionalOffset + (isPe32Plus ? 108 : 92);
            var directoryStart = optionalOffset + (isPe32Plus ? 112 : 96);
            if (!TryReadUInt32(stream, directoryCountOffset, out var directoryCount))
                return Failure("The PE data-directory count is truncated.");

            var sectionTableOffset = optionalOffset + optionalHeaderSize;
            var sections = new List<Section>(sectionCount);
            for (var index = 0; index < sectionCount; index++)
            {
                var offset = sectionTableOffset + index * 40L;
                if (!TryReadUInt32(stream, offset + 8, out var virtualSize) ||
                    !TryReadUInt32(stream, offset + 12, out var virtualAddress) ||
                    !TryReadUInt32(stream, offset + 16, out var rawSize) ||
                    !TryReadUInt32(stream, offset + 20, out var rawPointer))
                    return Failure("A PE section header is truncated.");
                sections.Add(new Section(virtualAddress, virtualSize, rawPointer, rawSize));
            }

            var warnings = new List<string>();
            var imports = new List<string>();
            if (directoryCount > 1 && TryReadUInt32(stream, directoryStart + 8, out var importRva) &&
                TryReadUInt32(stream, directoryStart + 12, out var importSize) &&
                importRva != 0 && importSize != 0)
            {
                if (!TryRvaToOffset(importRva, sections, stream.Length, out var importOffset))
                {
                    warnings.Add("The import directory RVA does not map to a valid file range.");
                }
                else
                {
                    var descriptorCount = Math.Min((long)MaximumImports, Math.Max(1L, importSize / 20));
                    for (var index = 0; index < descriptorCount; index++)
                    {
                        var descriptorOffset = importOffset + index * 20;
                        if (!TryReadUInt32(stream, descriptorOffset, out var originalThunk) ||
                            !TryReadUInt32(stream, descriptorOffset + 12, out var nameRva) ||
                            !TryReadUInt32(stream, descriptorOffset + 16, out var firstThunk))
                        {
                            warnings.Add("The import descriptor table is truncated.");
                            break;
                        }

                        if (originalThunk == 0 && nameRva == 0 && firstThunk == 0)
                            break;

                        if (!TryRvaToOffset(nameRva, sections, stream.Length, out var nameOffset) ||
                            !TryReadAsciiString(stream, nameOffset, out var moduleName))
                        {
                            warnings.Add("An import module name could not be read safely.");
                            continue;
                        }

                        if (!imports.Contains(moduleName, StringComparer.OrdinalIgnoreCase))
                            imports.Add(moduleName);
                    }
                }
            }

            uint? relocationRva = null;
            uint? relocationSize = null;
            var relocationEntryCount = 0;
            var relocationTypes = new List<ushort>();
            var relocationDirectoryOffset = directoryStart + 5L * 8;
            if (directoryCount > 5 &&
                relocationDirectoryOffset + 8 <= optionalOffset + optionalHeaderSize &&
                TryReadUInt32(stream, relocationDirectoryOffset, out var baseRelocationRva) &&
                TryReadUInt32(stream, relocationDirectoryOffset + 4, out var baseRelocationSize) &&
                baseRelocationRva != 0 && baseRelocationSize != 0)
            {
                relocationRva = baseRelocationRva;
                relocationSize = baseRelocationSize;
                if (!TryRvaRangeToOffset(baseRelocationRva, baseRelocationSize, sections, stream.Length, out var relocationOffset))
                {
                    warnings.Add("The base-relocation directory does not map to one valid raw file range.");
                }
                else
                {
                    long consumed = 0;
                    while (consumed < baseRelocationSize)
                    {
                        if (baseRelocationSize - consumed < 8 ||
                            !TryReadUInt32(stream, relocationOffset + consumed, out var pageRva) ||
                            !TryReadUInt32(stream, relocationOffset + consumed + 4, out var blockSize) ||
                            blockSize < 8 || (blockSize & 1) != 0 ||
                            blockSize > baseRelocationSize - consumed)
                        {
                            warnings.Add("The base-relocation block table is truncated or malformed.");
                            break;
                        }

                        var entryCount = (blockSize - 8) / 2;
                        if (entryCount > 65536 - relocationEntryCount)
                        {
                            warnings.Add("The base-relocation entry count exceeds the inspection limit.");
                            break;
                        }

                        for (uint entryIndex = 0; entryIndex < entryCount; entryIndex++)
                        {
                            var entryOffset = relocationOffset + consumed + 8 + entryIndex * 2L;
                            if (!TryReadUInt16(stream, entryOffset, out var entry))
                            {
                                warnings.Add("A base-relocation entry is truncated.");
                                consumed = baseRelocationSize;
                                break;
                            }

                            var type = (ushort)(entry >> 12);
                            var targetOffset = (uint)(entry & 0x0FFF);
                            if (type == 0) continue; // IMAGE_REL_BASED_ABSOLUTE padding.

                            relocationEntryCount++;
                            if (!relocationTypes.Contains(type)) relocationTypes.Add(type);

                            var targetRva64 = (ulong)pageRva + targetOffset;
                            var targetWidth = type == 10 ? 8u : type == 3 ? 4u : 1u;
                            if (targetRva64 > uint.MaxValue ||
                                !TryRvaRangeToOffset((uint)targetRva64, targetWidth, sections, stream.Length, out _))
                                warnings.Add("A base-relocation target lies outside a file-backed section.");

                            if (type != 10 && machineValue == 0x8664)
                                warnings.Add($"AMD64 image contains base-relocation type {type}; DIR64 (type 10) is expected for 64-bit pointers.");
                        }

                        consumed += blockSize;
                    }
                }
            }

            if (machineValue != 0x8664)
                warnings.Add("This image is not AMD64; the target CPU execution strategy must be confirmed before implementation.");
            if (imports.Count == 0)
                warnings.Add("No import modules were identified. This can be valid, or the image may use a different import mechanism.");
            if (relocationRva is null)
                warnings.Add("No base-relocation directory was identified; the image may require its preferred image base.");

            return new GuestExecutableInspection(true, isPe32Plus ? "PE32+" : "PE32", machine, sectionCount,
                entryPoint, imageBase, imports, warnings, [])
            {
                RelocationDirectoryRva = relocationRva,
                RelocationDirectorySize = relocationSize,
                RelocationEntryCount = relocationEntryCount,
                RelocationTypes = relocationTypes
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Failure("The executable could not be inspected: " + ex.Message);
        }
    }

    private static GuestExecutableInspection Failure(string error) =>
        new(false, "Invalid", null, null, null, null, [], [], [error]);

    private static bool TryRvaToOffset(uint rva, IReadOnlyList<Section> sections, long fileLength, out long offset)
    {
        foreach (var section in sections)
        {
            var span = Math.Max(section.VirtualSize, section.RawSize);
            if (rva < section.VirtualAddress || (ulong)rva >= (ulong)section.VirtualAddress + span)
                continue;

            var delta = (ulong)rva - section.VirtualAddress;
            if (delta >= section.RawSize)
                break;

            var candidate = (ulong)section.RawPointer + delta;
            if (candidate >= (ulong)fileLength)
                break;

            offset = (long)candidate;
            return true;
        }

        offset = 0;
        return false;
    }

    private static bool TryRvaRangeToOffset(
        uint rva, uint size, IReadOnlyList<Section> sections, long fileLength, out long offset)
    {
        offset = 0;
        if (size == 0) return false;

        foreach (var section in sections)
        {
            if (rva < section.VirtualAddress) continue;
            var delta = (ulong)rva - section.VirtualAddress;
            if (delta > section.RawSize || size > (ulong)section.RawSize - delta)
                continue;

            var candidate = (ulong)section.RawPointer + delta;
            if (candidate > (ulong)fileLength || size > (ulong)fileLength - candidate)
                return false;

            offset = (long)candidate;
            return true;
        }

        return false;
    }

    private static bool TryReadAsciiString(Stream stream, long offset, out string value)
    {
        value = string.Empty;
        if (offset < 0 || offset >= stream.Length)
            return false;

        var bytes = new List<byte>();
        stream.Position = offset;
        for (var index = 0; index < MaximumStringBytes && stream.Position < stream.Length; index++)
        {
            var next = stream.ReadByte();
            if (next < 0)
                return false;
            if (next == 0)
            {
                value = Encoding.ASCII.GetString(bytes.ToArray());
                return value.Length > 0;
            }
            if (next > 0x7F)
                return false;
            bytes.Add((byte)next);
        }
        return false;
    }

    private static bool TryReadUInt16(Stream stream, long offset, out ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        if (!TryRead(stream, offset, bytes)) { value = 0; return false; }
        value = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        return true;
    }

    private static bool TryReadUInt32(Stream stream, long offset, out uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        if (!TryRead(stream, offset, bytes)) { value = 0; return false; }
        value = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        return true;
    }

    private static bool TryReadUInt64(Stream stream, long offset, out ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        if (!TryRead(stream, offset, bytes)) { value = 0; return false; }
        value = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        return true;
    }

    private static bool TryRead(Stream stream, long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset > stream.Length - buffer.Length)
            return false;
        stream.Position = offset;
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = stream.Read(buffer[totalRead..]);
            if (read == 0) return false;
            totalRead += read;
        }
        return true;
    }
}
