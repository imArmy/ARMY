using System.Buffers.Binary;
using System.IO;

namespace ARMY.Engine;

public sealed record GuestMappedSection(
    string Name,
    ulong BaseAddress,
    ulong Size,
    GuestMemoryAccess Access);

public sealed class GuestMappedImage
{
    private readonly GuestAddressSpace _memory;
    private readonly IReadOnlyList<ulong> _allocations;
    private bool _unmapped;

    internal GuestMappedImage(
        GuestAddressSpace memory,
        ulong imageBase,
        ulong entryPoint,
        ulong imageSize,
        IReadOnlyList<ulong> allocations,
        IReadOnlyList<GuestMappedSection> sections)
    {
        _memory = memory;
        ImageBase = imageBase;
        EntryPoint = entryPoint;
        ImageSize = imageSize;
        _allocations = allocations;
        Sections = sections;
    }

    public bool IsMapped => !_unmapped;
    public ulong ImageBase { get; }
    public ulong EntryPoint { get; }
    public ulong ImageSize { get; }
    public IReadOnlyList<GuestMappedSection> Sections { get; }

    public bool Unmap()
    {
        if (_unmapped) return false;
        _unmapped = true;
        var success = true;
        foreach (var address in _allocations.Reverse())
            success &= _memory.Free(address);
        return success;
    }
}

public sealed record GuestPeMapResult(
    bool Success,
    GuestMappedImage? Image,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Limitations);

/// <summary>
/// Maps a bounded AMD64 PE32+ image into isolated guest memory.
/// Headers and sections are copied into guest-owned regions with W^X checks;
/// supported DIR64 base relocations are applied when a non-preferred base is
/// requested. Imports are not resolved here, TLS/load-config callbacks are not
/// run, and guest code is never executed.
/// </summary>
public sealed class GuestPeImageMapper
{
    public const int MaximumImageFileBytes = 256 * 1024 * 1024;
    private const ushort Amd64Machine = 0x8664;
    private const ushort Pe32PlusMagic = 0x20B;
    private const uint PeSignature = 0x00004550;
    private const uint SectionMemExecute = 0x20000000;
    private const uint SectionMemRead = 0x40000000;
    private const uint SectionMemWrite = 0x80000000;

    private sealed record Section(
        string Name,
        uint VirtualSize,
        uint VirtualAddress,
        uint RawSize,
        uint RawPointer,
        uint Characteristics);

    public GuestPeMapResult Map(string path, GuestAddressSpace memory, ulong? loadAddress = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Failure("No executable path was supplied.");
        ArgumentNullException.ThrowIfNull(memory);

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return Failure("The executable file does not exist.");
            if (info.Length < 64 || info.Length > MaximumImageFileBytes)
                return Failure("The executable file size is outside the supported bounds.");
            return Map(File.ReadAllBytes(path), memory, loadAddress);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Failure("The executable could not be read: " + ex.Message);
        }
    }

    public GuestPeMapResult Map(ReadOnlyMemory<byte> file, GuestAddressSpace memory, ulong? loadAddress = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (file.Length < 64 || file.Length > MaximumImageFileBytes)
            return Failure("The executable file size is outside the supported bounds.");

        var data = file.Span;
        if (U16(data, 0) != 0x5A4D)
            return Failure("The DOS MZ signature is missing.");

        var peOffset = U32(data, 0x3C);
        if (!Fits(data.Length, peOffset, 24) || U32(data, checked((int)peOffset)) != PeSignature)
            return Failure("The PE header is missing or truncated.");

        var coff = checked((int)peOffset + 4);
        var machine = U16(data, coff);
        var sectionCount = U16(data, coff + 2);
        var optionalSize = U16(data, coff + 16);
        if (machine != Amd64Machine)
            return Failure("Only AMD64 PE images are supported by this mapper.");
        if (sectionCount == 0 || sectionCount > 96)
            return Failure("The PE section count is outside the supported bounds.");

        var optional = coff + 20;
        if (optionalSize < 112 || !Fits(data.Length, (ulong)optional, optionalSize))
            return Failure("The PE32+ optional header is truncated.");
        if (U16(data, optional) != Pe32PlusMagic)
            return Failure("Only PE32+ images are supported.");

        var entryRva = U32(data, optional + 16);
        var imageBase = U64(data, optional + 24);
        var sectionAlignment = U32(data, optional + 32);
        var fileAlignment = U32(data, optional + 36);
        var sizeOfImage = U32(data, optional + 56);
        var sizeOfHeaders = U32(data, optional + 60);

        if (imageBase == 0 || imageBase % GuestAddressSpace.PageSize != 0)
            return Failure("The preferred image base must be non-zero and page-aligned.");
        if (sectionAlignment < GuestAddressSpace.PageSize ||
            sectionAlignment % GuestAddressSpace.PageSize != 0 ||
            (sectionAlignment & (sectionAlignment - 1)) != 0 ||
            fileAlignment < 512 || fileAlignment > 65536 ||
            fileAlignment > sectionAlignment ||
            (fileAlignment & (fileAlignment - 1)) != 0)
            return Failure("The PE section/file alignment is unsupported.");
        if (sizeOfImage == 0 || sizeOfImage > MaximumImageFileBytes ||
            sizeOfImage % sectionAlignment != 0)
            return Failure("The PE SizeOfImage is invalid or exceeds the mapper limit.");
        if (sizeOfHeaders == 0 || sizeOfHeaders > data.Length ||
            sizeOfHeaders > sizeOfImage || sizeOfHeaders % fileAlignment != 0)
            return Failure("The PE SizeOfHeaders value is invalid.");

        var sectionTable = (ulong)optional + optionalSize;
        var sectionTableBytes = (ulong)sectionCount * 40;
        if (!Fits(data.Length, sectionTable, sectionTableBytes) ||
            sectionTable + sectionTableBytes > sizeOfHeaders)
            return Failure("The PE section table is truncated or lies outside the headers.");

        var sections = new List<Section>(sectionCount);
        for (var i = 0; i < sectionCount; i++)
        {
            var offset = checked((int)(sectionTable + (ulong)i * 40));
            var nameBytes = data.Slice(offset, 8);
            var zero = nameBytes.IndexOf((byte)0);
            if (zero >= 0) nameBytes = nameBytes[..zero];
            var name = System.Text.Encoding.ASCII.GetString(nameBytes);
            var virtualSize = U32(data, offset + 8);
            var virtualAddress = U32(data, offset + 12);
            var rawSize = U32(data, offset + 16);
            var rawPointer = U32(data, offset + 20);
            var characteristics = U32(data, offset + 36);
            var mappedSize = Math.Max(virtualSize, rawSize);

            if (mappedSize == 0 || virtualAddress == 0 ||
                virtualAddress % sectionAlignment != 0 ||
                virtualAddress % GuestAddressSpace.PageSize != 0 ||
                (ulong)virtualAddress + mappedSize > sizeOfImage)
                return Failure($"Section '{name}' has an invalid virtual range.");
            if (rawSize > 0 && (!Fits(data.Length, rawPointer, rawSize) ||
                rawPointer < sizeOfHeaders ||
                rawPointer % fileAlignment != 0 || rawSize % fileAlignment != 0))
                return Failure($"Section '{name}' has an invalid raw file range.");
            if ((characteristics & SectionMemWrite) != 0 && (characteristics & SectionMemExecute) != 0)
                return Failure($"Section '{name}' requests writable+executable memory, which ARMY rejects (W^X).");

            sections.Add(new Section(name, virtualSize, virtualAddress, rawSize, rawPointer, characteristics));
        }

        var rawSections = sections.Where(s => s.RawSize > 0).OrderBy(s => s.RawPointer).ToArray();
        ulong previousRawEnd = sizeOfHeaders;
        foreach (var section in rawSections)
        {
            if (section.RawPointer < previousRawEnd)
                return Failure($"Section '{section.Name}' overlaps the PE headers or another raw section.");
            previousRawEnd = (ulong)section.RawPointer + section.RawSize;
        }

        var ordered = sections.OrderBy(s => s.VirtualAddress).ToArray();
        ulong previousEnd = AlignUp(sizeOfHeaders, GuestAddressSpace.PageSize);
        foreach (var section in ordered)
        {
            if (section.VirtualAddress < previousEnd)
                return Failure($"Section '{section.Name}' overlaps the headers or another page-rounded section.");
            previousEnd = (ulong)section.VirtualAddress +
                          AlignUp(Math.Max(section.VirtualSize, section.RawSize), GuestAddressSpace.PageSize);
            if (previousEnd > sizeOfImage)
                return Failure($"Section '{section.Name}' extends beyond SizeOfImage.");
        }

        if (entryRva == 0 || !sections.Any(s =>
                (s.Characteristics & SectionMemExecute) != 0 &&
                entryRva >= s.VirtualAddress &&
                (ulong)entryRva < (ulong)s.VirtualAddress + Math.Max(s.VirtualSize, s.RawSize)))
            return Failure("The PE entry point is not inside an executable section.");

        var actualBase = loadAddress ?? imageBase;
        if (actualBase == 0 || actualBase % GuestAddressSpace.PageSize != 0 ||
            actualBase > ulong.MaxValue - sizeOfImage)
            return Failure("The requested load base is not page-aligned or would overflow the guest address space.");

        byte[]? relocatedImage = null;
        if (actualBase != imageBase &&
            !TryCreateRelocatedImage(data, optional, optionalSize, sizeOfHeaders, sizeOfImage,
                imageBase, actualBase, sections, out relocatedImage, out var relocationError))
            return Failure(relocationError);

        ReadOnlySpan<byte> headerSource = relocatedImage is null
            ? data[..checked((int)sizeOfHeaders)]
            : relocatedImage.AsSpan(0, checked((int)sizeOfHeaders));

        var allocations = new List<ulong>();
        var mappedSections = new List<GuestMappedSection>();
        try
        {
            var headerAddress = memory.Allocate(sizeOfHeaders,
                GuestMemoryAccess.Read | GuestMemoryAccess.Write,
                "pe-headers", actualBase);
            allocations.Add(headerAddress);
            memory.Write(headerAddress, headerSource);
            memory.Protect(headerAddress, sizeOfHeaders, GuestMemoryAccess.Read);

            foreach (var section in ordered)
            {
                var mappedSize = Math.Max(section.VirtualSize, section.RawSize);
                var access = GuestMemoryAccess.None;
                if ((section.Characteristics & SectionMemRead) != 0) access |= GuestMemoryAccess.Read;
                if ((section.Characteristics & SectionMemWrite) != 0) access |= GuestMemoryAccess.Write;
                if ((section.Characteristics & SectionMemExecute) != 0) access |= GuestMemoryAccess.Execute;

                var address = checked(actualBase + section.VirtualAddress);
                var allocation = memory.Allocate(mappedSize,
                    GuestMemoryAccess.Read | GuestMemoryAccess.Write,
                    "pe-section:" + section.Name, address);
                allocations.Add(allocation);

                if (section.RawSize > 0)
                {
                    ReadOnlySpan<byte> sectionSource = relocatedImage is null
                        ? data.Slice(checked((int)section.RawPointer), checked((int)section.RawSize))
                        : relocatedImage.AsSpan(checked((int)section.VirtualAddress), checked((int)section.RawSize));
                    memory.Write(allocation, sectionSource);
                }

                memory.Protect(allocation, mappedSize, access);
                mappedSections.Add(new GuestMappedSection(
                    section.Name, allocation, AlignUp(mappedSize, GuestAddressSpace.PageSize), access));
            }

            var entryPoint = checked(actualBase + entryRva);
            var image = new GuestMappedImage(memory, actualBase, entryPoint,
                sizeOfImage, allocations.ToArray(), mappedSections.ToArray());
            return new GuestPeMapResult(true, image, [],
            [
                "Import address tables are not resolved.",
                "When mapping away from the preferred base, only AMD64 DIR64 base relocations are applied; other relocation types are rejected.",
                "TLS callbacks, load-config processing and loader notifications are not executed.",
                "Guest code is never executed by this mapper."
            ]);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException or AccessViolationException or OverflowException)
        {
            foreach (var address in allocations.AsEnumerable().Reverse())
                memory.Free(address);
            return Failure("The PE image could not be mapped safely: " + ex.Message);
        }
    }

    private static bool TryCreateRelocatedImage(
        ReadOnlySpan<byte> file,
        int optionalHeaderOffset,
        ushort optionalHeaderSize,
        uint sizeOfHeaders,
        uint sizeOfImage,
        ulong preferredBase,
        ulong actualBase,
        IReadOnlyList<Section> sections,
        out byte[]? image,
        out string error)
    {
        image = null;
        error = "The image cannot be relocated safely.";

        const int directoryCountOffset = 108;
        const int directoryStartOffset = 112;
        const int baseRelocationDirectoryIndex = 5;
        if (optionalHeaderSize < directoryStartOffset + (baseRelocationDirectoryIndex + 1) * 8 ||
            U32(file, optionalHeaderOffset + directoryCountOffset) <= baseRelocationDirectoryIndex)
        {
            error = "The image has no usable base-relocation directory and cannot be loaded away from its preferred base.";
            return false;
        }

        var directoryOffset = optionalHeaderOffset + directoryStartOffset + baseRelocationDirectoryIndex * 8;
        var relocationRva = U32(file, directoryOffset);
        var relocationSize = U32(file, directoryOffset + 4);
        if (relocationRva == 0 || relocationSize < 8 ||
            (ulong)relocationRva + relocationSize > sizeOfImage ||
            !IsMappedImageRange(relocationRva, relocationSize, sizeOfHeaders, sections))
        {
            error = "The base-relocation directory is missing or outside mapped image regions.";
            return false;
        }

        byte[] mapped;
        try
        {
            mapped = new byte[checked((int)sizeOfImage)];
        }
        catch (OutOfMemoryException)
        {
            error = "Insufficient host memory is available for the bounded relocation staging image.";
            return false;
        }

        file[..checked((int)sizeOfHeaders)].CopyTo(mapped);
        foreach (var section in sections)
        {
            if (section.RawSize == 0) continue;
            file.Slice(checked((int)section.RawPointer), checked((int)section.RawSize))
                .CopyTo(mapped.AsSpan(checked((int)section.VirtualAddress), checked((int)section.RawSize)));
        }

        var delta = unchecked(actualBase - preferredBase);
        ulong consumed = 0;
        var totalEntries = 0;
        while (consumed < relocationSize)
        {
            if (relocationSize - consumed < 8)
            {
                error = "The base-relocation directory ends with a truncated block header.";
                return false;
            }

            var blockOffset = checked((int)((ulong)relocationRva + consumed));
            var pageRva = U32(mapped, blockOffset);
            var blockSize = U32(mapped, blockOffset + 4);
            if (blockSize < 8 || (blockSize & 1) != 0 || blockSize > relocationSize - consumed)
            {
                error = "The base-relocation block has an invalid size.";
                return false;
            }

            var entryCount = (blockSize - 8) / 2;
            if (entryCount > 65536 - totalEntries)
            {
                error = "The base-relocation table exceeds the supported entry limit.";
                return false;
            }

            for (uint index = 0; index < entryCount; index++)
            {
                var entryOffset = blockOffset + 8 + checked((int)index * 2);
                var entry = U16(mapped, entryOffset);
                var type = (ushort)(entry >> 12);
                if (type == 0) continue; // IMAGE_REL_BASED_ABSOLUTE padding.
                if (type != 10)
                {
                    error = $"Unsupported AMD64 base-relocation type {type}; only DIR64 is supported.";
                    return false;
                }

                var targetRva64 = (ulong)pageRva + (uint)(entry & 0x0FFF);
                if (targetRva64 > uint.MaxValue ||
                    !IsMappedImageRange((uint)targetRva64, sizeof(ulong), sizeOfHeaders, sections))
                {
                    error = "A DIR64 relocation target lies outside mapped image regions.";
                    return false;
                }

                var targetOffset = checked((int)targetRva64);
                var original = U64(mapped, targetOffset);
                BinaryPrimitives.WriteUInt64LittleEndian(
                    mapped.AsSpan(targetOffset, sizeof(ulong)), unchecked(original + delta));
                totalEntries++;
            }

            consumed += blockSize;
        }

        if (totalEntries == 0)
        {
            error = "The relocation directory contains no applicable DIR64 entries.";
            return false;
        }

        image = mapped;
        error = string.Empty;
        return true;
    }

    private static bool IsMappedImageRange(
        uint rva, uint size, uint sizeOfHeaders, IReadOnlyList<Section> sections)
    {
        if (size == 0) return false;
        if (rva < sizeOfHeaders && size <= sizeOfHeaders - rva)
            return true;

        return sections.Any(section =>
        {
            var mappedSize = Math.Max(section.VirtualSize, section.RawSize);
            return rva >= section.VirtualAddress &&
                   (ulong)rva + size <= (ulong)section.VirtualAddress + mappedSize;
        });
    }

    private static GuestPeMapResult Failure(string error) => new(false, null, [error], []);

    private static bool Fits(int length, ulong offset, ulong count) =>
        offset <= (ulong)length && count <= (ulong)length - offset;

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));

    private static uint U32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));

    private static ulong U64(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(offset, 8));

    private static ulong AlignUp(ulong value, ulong alignment)
    {
        var remainder = value % alignment;
        return remainder == 0 ? value : checked(value + alignment - remainder);
    }
}
