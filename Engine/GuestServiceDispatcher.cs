namespace ARMY.Engine;

public sealed record GuestServiceResponse(ulong ReturnValue, ulong? Rflags = null);

public sealed class GuestServiceCall
{
    internal GuestServiceCall(GuestAddressSpace memory, GuestCpuContext cpu)
    {
        Memory = memory;
        Cpu = cpu;
    }

    public GuestAddressSpace Memory { get; }
    public GuestCpuContext Cpu { get; }

    /// <summary>
    /// Reads a Windows x64 integer/pointer argument. The first four arguments
    /// are in RCX, RDX, R8 and R9; argument five starts at RSP+0x28.
    /// </summary>
    public ulong GetArgument(int index)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));

        return index switch
        {
            0 => Cpu.Rcx,
            1 => Cpu.Rdx,
            2 => Cpu.R8,
            3 => Cpu.R9,
            _ => Memory.ReadUInt64(checked(Cpu.Rsp + 0x28UL + (ulong)(index - 4) * sizeof(ulong)))
        };
    }
}

public delegate GuestServiceResponse GuestServiceHandler(GuestServiceCall call);

/// <summary>
/// Dispatches explicitly registered ARMY-owned guest service entry points.
/// A service call follows the Windows x64 integer calling convention and
/// returns through the guest return address on the stack. No host DLL is loaded.
/// </summary>
public sealed class GuestServiceDispatcher
{
    private readonly Dictionary<ulong, GuestServiceHandler> _handlers = [];
    private readonly object _gate = new();

    public int RegisteredServiceCount
    {
        get { lock (_gate) return _handlers.Count; }
    }

    public bool Register(ulong guestEntryPoint, GuestServiceHandler handler)
    {
        if (guestEntryPoint == 0)
            throw new ArgumentOutOfRangeException(nameof(guestEntryPoint));
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
            return _handlers.TryAdd(guestEntryPoint, handler);
    }

    public bool Unregister(ulong guestEntryPoint)
    {
        lock (_gate)
            return _handlers.Remove(guestEntryPoint);
    }

    internal bool TryDispatch(
        GuestAddressSpace memory,
        GuestCpuContext context,
        out GuestCpuContext updatedContext,
        out string? error)
    {
        GuestServiceHandler? handler;
        lock (_gate)
        {
            if (!_handlers.TryGetValue(context.Rip, out handler))
            {
                updatedContext = context;
                error = null;
                return false;
            }
        }

        updatedContext = context;
        error = null;
        try
        {
            if (!memory.IsAccessible(context.Rip, 1, GuestMemoryAccess.Execute))
                throw new AccessViolationException("The guest service entry point is not executable.");

            var returnAddress = memory.ReadUInt64(context.Rsp);
            if (returnAddress != GuestThreadContext.ReturnSentinel &&
                !memory.IsAccessible(returnAddress, 1, GuestMemoryAccess.Execute))
                throw new AccessViolationException("The guest service return address is not executable.");

            var response = handler(new GuestServiceCall(memory, context));
            updatedContext = context with
            {
                Rax = response.ReturnValue,
                Rflags = response.Rflags ?? context.Rflags,
                Rip = returnAddress,
                Rsp = checked(context.Rsp + sizeof(ulong))
            };
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                   AccessViolationException or OverflowException or OutOfMemoryException)
        {
            error = "Guest service dispatch failed safely: " + ex.Message;
            return true;
        }
    }
}
