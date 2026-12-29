using System.Buffers.Binary;
using System.Text;

namespace ARMY.Engine;

public sealed record GuestPeImport(string Module, string? Name, ushort? Ordinal, uint IatRva);
public sealed record GuestPeImportInspection(bool Success, IReadOnlyList<GuestPeImport> Imports, IReadOnlyList<string> Errors);

/// <summary>Reads AMD64 PE32+ import descriptors without loading DLLs or executing guest code.</summary>
public sealed class GuestPeImportInspector
{
    private const uint PeSignature = 0x00004550;
    private const ulong OrdinalFlag64 = 0x8000000000000000;
    private const int MaximumSections = 96;
    private const int MaximumModules = 4096;
    private const int MaximumImports = 65536;
    private const int MaximumNameBytes = 4096;
    private sealed record Section(uint Rva, uint VirtualSize, uint RawPointer, uint RawSize);

    public GuestPeImportInspection Inspect(ReadOnlyMemory<byte> file)
    {
        var data = file.Span;
        if (data.Length < 64 || U16(data, 0) != 0x5A4D)
            return Failure("The DOS MZ header is missing or truncated.");
        var peOffset = U32(data, 0x3C);
        if (!Fits(data.Length, peOffset, 24) || U32(data, (int)peOffset) != PeSignature)
            return Failure("The PE signature or COFF header is missing.");

        var coff = checked((int)peOffset + 4);
        var machine = U16(data, coff);
        var sectionCount = U16(data, coff + 2);
        var optionalSize = U16(data, coff + 16);
        var optional = coff + 20;
        if (machine != 0x8664 || sectionCount == 0 || sectionCount > MaximumSections)
            return Failure("Only bounded AMD64 PE images are supported.");
        if (optionalSize < 128 || !Fits(data.Length, (ulong)optional, optionalSize) ||
            U16(data, optional) != 0x20B)
            return Failure("The PE32+ optional header or import directory is truncated.");

        var sectionTable = (ulong)optional + optionalSize;
        if (!Fits(data.Length, sectionTable, (ulong)sectionCount * 40))
            return Failure("The PE section table is truncated.");
        var sections = new List<Section>(sectionCount);
        for (var index = 0; index < sectionCount; index++)
        {
            var offset = checked((int)(sectionTable + (ulong)index * 40));
            sections.Add(new Section(U32(data, offset + 12), U32(data, offset + 8),
                U32(data, offset + 20), U32(data, offset + 16)));
        }

        if (U32(data, optional + 108) <= 1)
            return new(true, [], []);
        var importRva = U32(data, optional + 120);
        var importSize = U32(data, optional + 124);
        if (importRva == 0 && importSize == 0) return new(true, [], []);
        if (importRva == 0 || importSize < 20 ||
            !TryRvaToOffset(importRva, importSize, data.Length, sections, out var descriptorOffset))
            return Failure("The import descriptor directory does not map to a valid file range.");

        var imports = new List<GuestPeImport>();
        var descriptorLimit = (int)Math.Min(MaximumModules, importSize / 20);
        var terminated = false;
        for (var descriptorIndex = 0; descriptorIndex < descriptorLimit; descriptorIndex++)
        {
            var descriptor = checked((int)descriptorOffset + descriptorIndex * 20);
            var originalThunk = U32(data, descriptor);
            var nameRva = U32(data, descriptor + 12);
            var firstThunk = U32(data, descriptor + 16);
            if (originalThunk == 0 && nameRva == 0 && firstThunk == 0)
            {
                terminated = true;
                break;
            }
            if (nameRva == 0 || firstThunk == 0 ||
                !TryRvaToOffset(nameRva, 1, data.Length, sections, out var moduleOffset) ||
                !TryReadAsciiZ(data, moduleOffset, out var moduleName))
                return Failure("An import descriptor has an invalid module name or IAT.");

            var lookupRva = originalThunk != 0 ? originalThunk : firstThunk;
            var thunkTerminated = false;
            for (var thunkIndex = 0; thunkIndex < MaximumImports && imports.Count < MaximumImports; thunkIndex++)
            {
                var thunkRva64 = (ulong)lookupRva + (ulong)thunkIndex * 8;
                var iatRva64 = (ulong)firstThunk + (ulong)thunkIndex * 8;
                if (thunkRva64 > uint.MaxValue || iatRva64 > uint.MaxValue ||
                    !TryRvaToOffset((uint)thunkRva64, 8, data.Length, sections, out var thunkOffset) ||
                    !TryRvaToOffset((uint)iatRva64, 8, data.Length, sections, out _))
                    return Failure("An import thunk or IAT slot lies outside file-backed image data.");

                var thunk = U64(data, thunkOffset);
                if (thunk == 0) { thunkTerminated = true; break; }
                if ((thunk & OrdinalFlag64) != 0)
                {
                    if ((thunk & 0x7FFF_FFFF_FFFF_0000UL) != 0)
                        return Failure("An ordinal import contains unsupported reserved bits.");
                    imports.Add(new(moduleName, null, (ushort)(thunk & 0xFFFF), (uint)iatRva64));
                }
                else
                {
                    if (thunk > uint.MaxValue ||
                        !TryRvaToOffset((uint)thunk, 3, data.Length, sections, out var nameOffset) ||
                        !TryReadAsciiZ(data, nameOffset + 2, out var functionName))
                        return Failure("An import-by-name entry is malformed or out of range.");
                    imports.Add(new(moduleName, functionName, null, (uint)iatRva64));
                }
            }
            if (!thunkTerminated)
                return Failure("An import thunk table is unterminated or exceeds the inspection limit.");
        }
        if (!terminated)
            return Failure("The import descriptor table is unterminated or exceeds the inspection limit.");
        return new(true, imports, []);
    }

    private static GuestPeImportInspection Failure(string error) => new(false, [], [error]);

    private static bool TryRvaToOffset(uint rva, uint size, int fileLength,
        IReadOnlyList<Section> sections, out long offset)
    {
        foreach (var section in sections)
        {
            if (rva < section.Rva) continue;
            var delta = (ulong)rva - section.Rva;
            if (delta > section.RawSize || size > (ulong)section.RawSize - delta) continue;
            var candidate = (ulong)section.RawPointer + delta;
            if (candidate > (ulong)fileLength || size > (ulong)fileLength - candidate) break;
            offset = (long)candidate;
            return true;
        }
        offset = 0;
        return false;
    }

    private static bool TryReadAsciiZ(ReadOnlySpan<byte> data, long offset, out string value)
    {
        value = string.Empty;
        if (offset < 0 || offset >= data.Length) return false;
        var start = checked((int)offset);
        var slice = data.Slice(start, Math.Min(MaximumNameBytes, data.Length - start));
        var end = slice.IndexOf((byte)0);
        if (end <= 0) return false;
        for (var index = 0; index < end; index++)
            if (slice[index] > 0x7F) return false;
        value = Encoding.ASCII.GetString(slice[..end]);
        return true;
    }

    private static bool Fits(int length, ulong offset, ulong size) =>
        offset <= (ulong)length && size <= (ulong)length - offset;
    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
    private static uint U32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
    private static ulong U64(ReadOnlySpan<byte> data, long offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(checked((int)offset), 8));
}
