using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ARMY.Engine;

[Flags]
public enum GuestMemoryAccess
{
    None = 0,
    Read = 1,
    Write = 2,
    Execute = 4
}

public sealed record GuestMemoryRegionInfo(
    ulong BaseAddress,
    ulong Size,
    GuestMemoryAccess Access,
    string Name);

/// <summary>
/// A bounded, managed guest virtual-address-space model.
/// Addresses are guest virtual addresses, never host pointers.
/// Each allocation is isolated and access-checked before every operation.
/// This is a loader/ABI foundation, not a mapping of the host process memory.
/// </summary>
public sealed class GuestAddressSpace
{
    public const ulong PageSize = 4096;
    public const ulong DefaultBaseAddress = 0x0000_0000_0001_0000;
    public const ulong DefaultMaximumAddress = 0x0000_7FFF_FFFF_FFFF;
    public const ulong DefaultMaximumBytes = 256UL * 1024 * 1024;

    private sealed class Region
    {
        public required ulong BaseAddress { get; init; }
        public required ulong Size { get; init; }
        public required byte[] Data { get; init; }
        public required string Name { get; init; }
        public GuestMemoryAccess Access { get; set; }
        public ulong EndExclusive => BaseAddress + Size;
    }

    private readonly object _gate = new();
    private readonly List<Region> _regions = [];
    private readonly ulong _baseAddress;
    private readonly ulong _maximumAddress;
    private readonly ulong _maximumBytes;
    private ulong _allocatedBytes;

    public GuestAddressSpace(
        ulong baseAddress = DefaultBaseAddress,
        ulong maximumAddress = DefaultMaximumAddress,
        ulong maximumBytes = DefaultMaximumBytes)
    {
        if (baseAddress == 0 || maximumAddress <= baseAddress)
            throw new ArgumentOutOfRangeException(nameof(baseAddress));
        if (maximumBytes == 0 || maximumBytes > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(maximumBytes),
                "The managed address-space budget must fit in a positive Int32-sized allocation.");
        _baseAddress = AlignUp(baseAddress, PageSize);
        _maximumAddress = maximumAddress;
        _maximumBytes = maximumBytes;
        if (_baseAddress >= _maximumAddress)
            throw new ArgumentOutOfRangeException(nameof(baseAddress));
    }

    public ulong AllocatedBytes
    {
        get { lock (_gate) return _allocatedBytes; }
    }

    public IReadOnlyList<GuestMemoryRegionInfo> Regions
    {
        get
        {
            lock (_gate)
                return _regions.OrderBy(region => region.BaseAddress)
                    .Select(region => new GuestMemoryRegionInfo(
                        region.BaseAddress, region.Size, region.Access, region.Name))
                    .ToArray();
        }
    }

    public ulong Allocate(
        ulong size,
        GuestMemoryAccess access = GuestMemoryAccess.Read | GuestMemoryAccess.Write,
        string name = "guest-region",
        ulong? preferredAddress = null)
    {
        if (size == 0) throw new ArgumentOutOfRangeException(nameof(size));
        ValidateAccess(access);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A region name is required.", nameof(name));

        var alignedSize = AlignUp(size, PageSize);
        if (alignedSize > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(size), "A single managed region cannot exceed Int32.MaxValue bytes.");

        lock (_gate)
        {
            if (alignedSize > _maximumBytes - _allocatedBytes)
                throw new OutOfMemoryException("The guest address-space allocation budget has been reached.");

            var address = preferredAddress.HasValue
                ? AlignPreferredAddress(preferredAddress.Value)
                : FindFreeRange(alignedSize);

            if (address < _baseAddress || address > _maximumAddress ||
                alignedSize > _maximumAddress - address)
                throw new ArgumentOutOfRangeException(nameof(preferredAddress), "The requested guest address range is outside the configured address space.");

            if (Overlaps(address, alignedSize))
                throw new InvalidOperationException("The requested guest address range overlaps an existing region.");

            var region = new Region
            {
                BaseAddress = address,
                Size = alignedSize,
                Data = new byte[checked((int)alignedSize)],
                Access = access,
                Name = name
            };
            _regions.Add(region);
            _regions.Sort((left, right) => left.BaseAddress.CompareTo(right.BaseAddress));
            _allocatedBytes += alignedSize;
            return address;
        }
    }

    public bool Free(ulong baseAddress)
    {
        lock (_gate)
        {
            var index = _regions.FindIndex(region => region.BaseAddress == baseAddress);
            if (index < 0) return false;
            _allocatedBytes -= _regions[index].Size;
            _regions.RemoveAt(index);
            return true;
        }
    }

    public void Protect(ulong address, ulong size, GuestMemoryAccess access)
    {
        if (size == 0) throw new ArgumentOutOfRangeException(nameof(size));
        ValidateAccess(access);
        lock (_gate)
        {
            var region = FindContainingRegion(address, size);
            region.Access = access;
        }
    }

    public byte[] Read(ulong address, int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        lock (_gate)
        {
            var region = FindContainingRegion(address, (ulong)count);
            EnsureAccess(region, GuestMemoryAccess.Read);
            var offset = checked((int)(address - region.BaseAddress));
            var result = new byte[count];
            Buffer.BlockCopy(region.Data, offset, result, 0, count);
            return result;
        }
    }

    /// <summary>
    /// Fetches instruction bytes from a guest region that has Execute permission.
    /// Instruction fetch is checked independently from ordinary data reads.
    /// </summary>
    public byte[] ReadExecutable(ulong address, int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        lock (_gate)
        {
            var region = FindContainingRegion(address, (ulong)count);
            EnsureAccess(region, GuestMemoryAccess.Execute);
            var offset = checked((int)(address - region.BaseAddress));
            var result = new byte[count];
            Buffer.BlockCopy(region.Data, offset, result, 0, count);
            return result;
        }
    }

    /// <summary>Reads a little-endian 16-bit guest value after checking guest read permissions.</summary>
    public ushort ReadUInt16(ulong address) =>
        BinaryPrimitives.ReadUInt16LittleEndian(Read(address, sizeof(ushort)));

    /// <summary>Reads a little-endian 32-bit guest value after checking guest read permissions.</summary>
    public uint ReadUInt32(ulong address) =>
        BinaryPrimitives.ReadUInt32LittleEndian(Read(address, sizeof(uint)));

    /// <summary>Reads a little-endian 64-bit guest value after checking guest read permissions.</summary>
    public ulong ReadUInt64(ulong address) =>
        BinaryPrimitives.ReadUInt64LittleEndian(Read(address, sizeof(ulong)));

    /// <summary>Writes a little-endian 16-bit guest value after checking guest write permissions.</summary>
    public void WriteUInt16(ulong address, ushort value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        Write(address, bytes);
    }

    /// <summary>Writes a little-endian 32-bit guest value after checking guest write permissions.</summary>
    public void WriteUInt32(ulong address, uint value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        Write(address, bytes);
    }

    /// <summary>Writes a little-endian 64-bit guest value after checking guest write permissions.</summary>
    public void WriteUInt64(ulong address, ulong value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        Write(address, bytes);
    }

    /// <summary>
    /// Reads a bounded null-terminated UTF-8 string from guest memory.
    /// Throws if the terminator is absent or the bytes are invalid UTF-8.
    /// </summary>
    public string ReadNullTerminatedUtf8(ulong address, int maximumBytes)
    {
        if (maximumBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        var bytes = Read(address, maximumBytes);
        var terminator = Array.IndexOf(bytes, (byte)0);
        if (terminator < 0)
            throw new InvalidDataException("The guest UTF-8 string is not null-terminated within the configured limit.");

        try
        {
            return new UTF8Encoding(false, true).GetString(bytes, 0, terminator);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("The guest string contains invalid UTF-8 data.", ex);
        }
    }

    public void Write(ulong address, ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            var region = FindContainingRegion(address, (ulong)data.Length);
            EnsureAccess(region, GuestMemoryAccess.Write);
            var offset = checked((int)(address - region.BaseAddress));
            data.CopyTo(region.Data.AsSpan(offset, data.Length));
        }
    }

    public bool TryRead(ulong address, Span<byte> destination)
    {
        lock (_gate)
        {
            var region = TryFindContainingRegion(address, (ulong)destination.Length);
            if (region is null || !region.Access.HasFlag(GuestMemoryAccess.Read))
                return false;
            var offset = checked((int)(address - region.BaseAddress));
            region.Data.AsSpan(offset, destination.Length).CopyTo(destination);
            return true;
        }
    }

    public bool IsAccessible(ulong address, ulong size, GuestMemoryAccess requiredAccess)
    {
        if (size == 0 || requiredAccess == GuestMemoryAccess.None) return false;
        lock (_gate)
        {
            var region = TryFindContainingRegion(address, size);
            return region is not null && region.Access.HasFlag(requiredAccess);
        }
    }

    private Region FindContainingRegion(ulong address, ulong size) =>
        TryFindContainingRegion(address, size)
        ?? throw new AccessViolationException("The guest address range is unmapped or crosses a region boundary.");

    private Region? TryFindContainingRegion(ulong address, ulong size)
    {
        if (size == 0 || address > _maximumAddress || size > _maximumAddress - address)
            return null;

        var region = _regions.FirstOrDefault(candidate =>
            address >= candidate.BaseAddress && address < candidate.EndExclusive);
        if (region is null || size > region.EndExclusive - address)
            return null;
        return region;
    }

    private static void EnsureAccess(Region region, GuestMemoryAccess required)
    {
        if (!region.Access.HasFlag(required))
            throw new AccessViolationException(
                $"Guest memory region '{region.Name}' does not permit {required} access.");
    }

    private bool Overlaps(ulong address, ulong size)
    {
        var end = address + size;
        return _regions.Any(region => address < region.EndExclusive && region.BaseAddress < end);
    }

    private ulong FindFreeRange(ulong size)
    {
        var candidate = _baseAddress;
        foreach (var region in _regions.OrderBy(item => item.BaseAddress))
        {
            if (candidate <= region.BaseAddress && size <= region.BaseAddress - candidate)
                return candidate;
            if (candidate < region.EndExclusive)
                candidate = AlignUp(region.EndExclusive, PageSize);
        }

        if (candidate > _maximumAddress || size > _maximumAddress - candidate)
            throw new OutOfMemoryException("No free guest virtual-address range is available.");
        return candidate;
    }

    private ulong AlignPreferredAddress(ulong address)
    {
        if (address % PageSize != 0)
            throw new ArgumentException("A preferred guest address must be page-aligned.", nameof(address));
        return address;
    }

    private static ulong AlignUp(ulong value, ulong alignment)
    {
        var remainder = value % alignment;
        return remainder == 0 ? value : checked(value + alignment - remainder);
    }

    private static void ValidateAccess(GuestMemoryAccess access)
    {
        const GuestMemoryAccess known = GuestMemoryAccess.Read | GuestMemoryAccess.Write | GuestMemoryAccess.Execute;
        if ((access & ~known) != 0)
            throw new ArgumentOutOfRangeException(nameof(access));
        if (access.HasFlag(GuestMemoryAccess.Write) && access.HasFlag(GuestMemoryAccess.Execute))
            throw new ArgumentException("Writable and executable guest pages cannot be enabled together.", nameof(access));
    }
}
