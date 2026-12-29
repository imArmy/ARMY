namespace ARMY.Engine;

/// <summary>
/// AMD64 integer register state for a guest thread.
/// This is architectural state only; it does not execute instructions.
/// </summary>
public sealed record GuestCpuContext
{
    public ulong Rip { get; init; }
    public ulong Rsp { get; init; }
    public ulong Rflags { get; init; } = 0x202;
    public ulong Rax { get; init; }
    public ulong Rbx { get; init; }
    public ulong Rcx { get; init; }
    public ulong Rdx { get; init; }
    public ulong Rsi { get; init; }
    public ulong Rdi { get; init; }
    public ulong Rbp { get; init; }
    public ulong R8 { get; init; }
    public ulong R9 { get; init; }
    public ulong R10 { get; init; }
    public ulong R11 { get; init; }
    public ulong R12 { get; init; }
    public ulong R13 { get; init; }
    public ulong R14 { get; init; }
    public ulong R15 { get; init; }
}

/// <summary>
/// Owns a guest thread's initial CPU state and its private guest stack.
/// The stack follows the Windows x64 integer argument convention:
/// RCX, RDX, R8, R9, 32-byte shadow space, then stack arguments.
/// The return address is a reserved sentinel for a future guest executor.
/// </summary>
public sealed class GuestThreadContext : IDisposable
{
    public const ulong ReturnSentinel = 0x0000_7FFF_FFFF_FFF0;
    public const int DefaultStackSize = 1024 * 1024;
    public const int MaximumStackSize = 16 * 1024 * 1024;
    public const int MaximumIntegerArguments = 64;
    private const int ShadowSpaceSize = 32;
    private const int StackArgumentOffset = 8 + ShadowSpaceSize;

    private readonly GuestAddressSpace _memory;
    private bool _disposed;

    private GuestThreadContext(GuestAddressSpace memory, ulong stackBase, ulong stackSize, GuestCpuContext cpu)
    {
        _memory = memory;
        StackBase = stackBase;
        StackSize = stackSize;
        Cpu = cpu;
    }

    public ulong StackBase { get; }
    public ulong StackSize { get; }
    public GuestCpuContext Cpu { get; }

    public static GuestThreadContext Create(
        GuestAddressSpace memory,
        ulong entryPoint,
        IReadOnlyList<ulong>? integerArguments = null,
        int stackSize = DefaultStackSize)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (!memory.IsAccessible(entryPoint, 1, GuestMemoryAccess.Execute))
            throw new InvalidOperationException("The guest entry point is not mapped with execute permission.");
        if (stackSize < (int)GuestAddressSpace.PageSize || stackSize > MaximumStackSize)
            throw new ArgumentOutOfRangeException(nameof(stackSize), "The guest stack size is outside the supported bounds.");

        var arguments = integerArguments ?? Array.Empty<ulong>();
        if (arguments.Count > MaximumIntegerArguments)
            throw new ArgumentOutOfRangeException(nameof(integerArguments), "Too many integer arguments were supplied.");

        var stackBase = memory.Allocate(
            (ulong)stackSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write,
            "guest-thread-stack");

        try
        {
            var stackTop = checked(stackBase + (ulong)stackSize);
            var stackArgumentBytes = checked((ulong)Math.Max(0, arguments.Count - 4) * sizeof(ulong));
            var frameBytes = checked((((ulong)StackArgumentOffset + stackArgumentBytes + 15UL) & ~15UL) + sizeof(ulong));
            // Keep the entire entry frame below the stack top and preserve the
            // Windows x64 entry invariant: RSP is 8 mod 16.
            if (frameBytes > (ulong)stackSize)
                throw new InvalidOperationException("The guest stack does not have enough room for the initial arguments.");
            var rsp = checked((stackTop & ~0xFUL) - frameBytes);
            var requiredEnd = checked(rsp + (ulong)StackArgumentOffset + stackArgumentBytes);
            if (requiredEnd > stackTop)
                throw new InvalidOperationException("The guest stack does not have enough room for the initial arguments.");

            memory.WriteUInt64(rsp, ReturnSentinel);
            memory.Write(rsp + sizeof(ulong), new byte[ShadowSpaceSize]);

            for (var index = 4; index < arguments.Count; index++)
            {
                var address = checked(rsp + (ulong)StackArgumentOffset + (ulong)(index - 4) * sizeof(ulong));
                memory.WriteUInt64(address, arguments[index]);
            }

            var cpu = new GuestCpuContext
            {
                Rip = entryPoint,
                Rsp = rsp,
                Rflags = 0x202,
                Rcx = arguments.Count > 0 ? arguments[0] : 0,
                Rdx = arguments.Count > 1 ? arguments[1] : 0,
                R8 = arguments.Count > 2 ? arguments[2] : 0,
                R9 = arguments.Count > 3 ? arguments[3] : 0
            };

            return new GuestThreadContext(memory, stackBase, (ulong)stackSize, cpu);
        }
        catch
        {
            memory.Free(stackBase);
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _memory.Free(StackBase);
    }
}
