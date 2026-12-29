namespace ARMY.Engine;

public sealed record GuestCpuStepResult(
    bool Success,
    bool Returned,
    GuestCpuContext Context,
    int BytesExecuted,
    string? Error);

public enum GuestCpuRunStopReason
{
    Returned,
    InstructionLimitReached,
    Faulted
}

public sealed record GuestCpuRunResult(
    GuestCpuRunStopReason StopReason,
    GuestCpuContext Context,
    int InstructionsExecuted,
    string? Error)
{
    public bool Success => StopReason == GuestCpuRunStopReason.Returned;
}

/// <summary>
/// Deliberately small AMD64 interpreter foundation. It executes only NOP,
/// REX.W MOV reg,imm64, and RET; every other opcode fails closed.
/// This is not a complete x64 CPU and does not implement flags, SIMD,
/// exceptions, interrupts, or guest operating-system services.
/// </summary>
public sealed class GuestCpuInterpreter
{
    public const int MaximumRunInstructions = 1_000_000;

    /// <summary>
    /// Runs the currently supported instruction subset with a strict instruction
    /// budget. It stops on the guest thread return sentinel, the budget, or the
    /// first unsupported/faulting instruction; it never falls through into host code.
    /// </summary>
    public GuestCpuRunResult Run(GuestAddressSpace memory, GuestCpuContext initialContext, int maximumInstructions)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(initialContext);
        if (maximumInstructions < 1 || maximumInstructions > MaximumRunInstructions)
            throw new ArgumentOutOfRangeException(nameof(maximumInstructions),
                $"The instruction budget must be between 1 and {MaximumRunInstructions}.");

        var context = initialContext;
        for (var executed = 0; executed < maximumInstructions; executed++)
        {
            var step = Step(memory, context);
            if (!step.Success)
                return new(GuestCpuRunStopReason.Faulted, context, executed, step.Error);

            context = step.Context;
            if (step.Returned)
                return new(GuestCpuRunStopReason.Returned, context, executed + 1, null);
        }

        return new(GuestCpuRunStopReason.InstructionLimitReached, context,
            maximumInstructions, "The guest instruction budget was exhausted.");
    }

    public GuestCpuStepResult Step(GuestAddressSpace memory, GuestCpuContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var opcode = memory.ReadExecutable(context.Rip, 1)[0];
            if (opcode == 0x90)
                return Success(context with { Rip = checked(context.Rip + 1) }, 1);

            if (opcode is >= 0x48 and <= 0x4F)
            {
                var prefixAndOpcode = memory.ReadExecutable(context.Rip, 2);
                var rex = prefixAndOpcode[0];
                var movOpcode = prefixAndOpcode[1];
                if ((rex & 0x08) == 0 || movOpcode is < 0xB8 or > 0xBF)
                    return Unsupported(context, $"Unsupported AMD64 instruction prefix/opcode 0x{rex:X2} 0x{movOpcode:X2}.");

                var immediate = memory.ReadExecutable(checked(context.Rip + 2), sizeof(ulong));
                var value = BitConverter.ToUInt64(immediate, 0);
                var register = (movOpcode - 0xB8) | ((rex & 0x01) != 0 ? 8 : 0);
                var updated = SetRegister(context, register, value) with
                {
                    Rip = checked(context.Rip + 10)
                };
                return Success(updated, 10);
            }

            if (opcode == 0xC3)
            {
                var returnAddress = memory.ReadUInt64(context.Rsp);
                var nextStack = checked(context.Rsp + sizeof(ulong));
                if (returnAddress != GuestThreadContext.ReturnSentinel &&
                    !memory.IsAccessible(returnAddress, 1, GuestMemoryAccess.Execute))
                    return Unsupported(context, "RET target is not a mapped executable guest address.");

                var updated = context with { Rip = returnAddress, Rsp = nextStack };
                return new(true, returnAddress == GuestThreadContext.ReturnSentinel, updated, 1, null);
            }

            return Unsupported(context, $"Unsupported AMD64 opcode 0x{opcode:X2} at 0x{context.Rip:X}.");
        }
        catch (Exception ex) when (ex is AccessViolationException or ArgumentOutOfRangeException or OverflowException)
        {
            return Unsupported(context, "Guest instruction access failed: " + ex.Message);
        }
    }

    private static GuestCpuContext SetRegister(GuestCpuContext context, int register, ulong value) =>
        register switch
        {
            0 => context with { Rax = value },
            1 => context with { Rcx = value },
            2 => context with { Rdx = value },
            3 => context with { Rbx = value },
            4 => context with { Rsp = value },
            5 => context with { Rbp = value },
            6 => context with { Rsi = value },
            7 => context with { Rdi = value },
            8 => context with { R8 = value },
            9 => context with { R9 = value },
            10 => context with { R10 = value },
            11 => context with { R11 = value },
            12 => context with { R12 = value },
            13 => context with { R13 = value },
            14 => context with { R14 = value },
            15 => context with { R15 = value },
            _ => throw new ArgumentOutOfRangeException(nameof(register))
        };

    private static GuestCpuStepResult Success(GuestCpuContext context, int length) =>
        new(true, false, context, length, null);

    private static GuestCpuStepResult Unsupported(GuestCpuContext context, string error) =>
        new(false, false, context, 0, error);
}
