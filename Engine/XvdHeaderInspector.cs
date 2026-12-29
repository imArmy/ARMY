using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ARMY.Engine;

public sealed record XvdHeaderInspection(
    bool IsRecognized,
    long FileLength,
    uint? VolumeFlags,
    uint? FormatVersion,
    long? CreationFileTime,
    ulong? VirtualDriveSize,
    string? ContentId,
    string? UserId,
    string? TopHashSha256,
    uint? XvdType,
    uint? ContentType,
    uint? EmbeddedXvdLength,
    uint? UserDataLength,
    uint? XvcDataLength,
    uint? DynamicHeaderLength,
    uint? BlockSize,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);

/// <summary>
/// Read-only parser for the public XVD header layout. It does not validate
/// Microsoft's RSA signature, decrypt content, parse XVC regions, or mount NTFS.
/// </summary>
public sealed class XvdHeaderInspector
{
    private const int SignatureLength = 0x200;
    private const int HeaderOffset = 0x200;
    private const int MinimumHeaderLength = 0xE00;
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("MSFT-XVD");

    public XvdHeaderInspection Inspect(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Failure(0, "No XVD file path was supplied.");

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < HeaderOffset + MinimumHeaderLength)
                return Failure(stream.Length, "The file is too small to contain the documented XVD header.");

            Span<byte> magic = stackalloc byte[8];
            if (!TryRead(stream, HeaderOffset, magic) || !magic.SequenceEqual(Magic))
                return Failure(stream.Length, "The MSFT-XVD magic was not found at offset 0x200.");

            if (!TryReadUInt32(stream, HeaderOffset + 0x08, out var volumeFlags) ||
                !TryReadUInt32(stream, HeaderOffset + 0x0C, out var formatVersion) ||
                !TryReadInt64(stream, HeaderOffset + 0x10, out var creationTime) ||
                !TryReadUInt64(stream, HeaderOffset + 0x18, out var driveSize) ||
                !TryReadBytes(stream, HeaderOffset + 0x20, 16, out var contentId) ||
                !TryReadBytes(stream, HeaderOffset + 0x30, 16, out var userId) ||
                !TryReadBytes(stream, HeaderOffset + 0x40, 32, out var topHash) ||
                !TryReadUInt32(stream, HeaderOffset + 0x80, out var xvdType) ||
                !TryReadUInt32(stream, HeaderOffset + 0x84, out var contentType) ||
                !TryReadUInt32(stream, HeaderOffset + 0x88, out var embeddedLength) ||
                !TryReadUInt32(stream, HeaderOffset + 0x8C, out var userDataLength) ||
                !TryReadUInt32(stream, HeaderOffset + 0x90, out var xvcDataLength) ||
                !TryReadUInt32(stream, HeaderOffset + 0x94, out var dynamicHeaderLength) ||
                !TryReadUInt32(stream, HeaderOffset + 0x98, out var blockSize))
                return Failure(stream.Length, "The XVD header is truncated.");

            var warnings = new List<string>();
            if (formatVersion == 0 || formatVersion > 16)
                warnings.Add("The format version is unusual; field interpretation should be verified against this package generation.");
            if (driveSize == 0)
                warnings.Add("The virtual drive size is zero.");
            if (driveSize > (ulong)stream.Length * 1024UL)
                warnings.Add("The virtual drive size is much larger than the container file; this may be normal for sparse/dynamic images.");
            if (blockSize != 0 && (blockSize & (blockSize - 1)) != 0)
                warnings.Add("The reported block size is not a power of two; do not use it for block arithmetic without format-specific validation.");

            long? safeCreationTime = creationTime >= 0 ? creationTime : null;
            return new XvdHeaderInspection(
                true, stream.Length, volumeFlags, formatVersion, safeCreationTime, driveSize,
                new Guid(contentId).ToString("D"), new Guid(userId).ToString("D"),
                Convert.ToHexString(topHash), xvdType, contentType, embeddedLength,
                userDataLength, xvcDataLength, dynamicHeaderLength, blockSize, warnings, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Failure(0, "The XVD file could not be inspected: " + ex.Message);
        }
    }

    private static XvdHeaderInspection Failure(long length, string error) =>
        new(false, length, null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, [], [error]);

    private static bool TryReadBytes(Stream stream, long offset, int count, out byte[] value)
    {
        value = new byte[count];
        return TryRead(stream, offset, value);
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

    private static bool TryReadInt64(Stream stream, long offset, out long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        if (!TryRead(stream, offset, bytes)) { value = 0; return false; }
        value = BinaryPrimitives.ReadInt64LittleEndian(bytes);
        return true;
    }

    private static bool TryRead(Stream stream, long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset > stream.Length - buffer.Length) return false;
        stream.Position = offset;
        var readTotal = 0;
        while (readTotal < buffer.Length)
        {
            var read = stream.Read(buffer[readTotal..]);
            if (read == 0) return false;
            readTotal += read;
        }
        return true;
    }
}
