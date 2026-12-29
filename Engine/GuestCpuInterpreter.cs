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
/// Deliberately small, fail-closed AMD64 interpreter foundation. It supports
/// a bounded subset of 32/64-bit MOV, selected integer ALU operations, limited
/// SIB/displacement/RIP-relative MOV and LEA, stack instructions, conditional
/// and unconditional branches, relative CALL, and RET. It is not a complete
/// x64 CPU or operating-system emulator; SIMD/FPU, exceptions, interrupts,
/// syscalls and most instruction encodings remain unsupported.
/// </summary>
public sealed class GuestCpuInterpreter
{
    public const int MaximumRunInstructions = 1_000_000;

    /// <summary>
    /// Runs the currently supported instruction subset with a strict instruction
    /// budget. It stops on the guest thread return sentinel, the budget, or the
    /// first unsupported/faulting instruction; it never falls through into host code.
    /// </summary>
    public GuestCpuRunResult Run(
        GuestAddressSpace memory,
        GuestCpuContext initialContext,
        int maximumInstructions,
        GuestServiceDispatcher? services = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(initialContext);
        if (maximumInstructions < 1 || maximumInstructions > MaximumRunInstructions)
            throw new ArgumentOutOfRangeException(nameof(maximumInstructions),
                $"The instruction budget must be between 1 and {MaximumRunInstructions}.");

        var context = initialContext;
        for (var executed = 0; executed < maximumInstructions; executed++)
        {
            var step = Step(memory, context, services);
            if (!step.Success)
                return new(GuestCpuRunStopReason.Faulted, context, executed, step.Error);

            context = step.Context;
            if (step.Returned)
                return new(GuestCpuRunStopReason.Returned, context, executed + 1, null);
        }

        return new(GuestCpuRunStopReason.InstructionLimitReached, context,
            maximumInstructions, "The guest instruction budget was exhausted.");
    }

    public GuestCpuStepResult Step(
        GuestAddressSpace memory,
        GuestCpuContext context,
        GuestServiceDispatcher? services = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            if (services is not null &&
                services.TryDispatch(memory, context, out var serviceContext, out var serviceError))
                return serviceError is null
                    ? new GuestCpuStepResult(true,
                        serviceContext.Rip == GuestThreadContext.ReturnSentinel,
                        serviceContext, 0, null)
                    : Unsupported(context, serviceError);

            var opcode = memory.ReadExecutable(context.Rip, 1)[0];
            if (opcode == 0x90)
                return Success(context with { Rip = checked(context.Rip + 1) }, 1);

            if (opcode is >= 0x70 and <= 0x7F)
            {
                var displacement = unchecked((sbyte)memory.ReadExecutable(checked(context.Rip + 1), 1)[0]);
                var take = EvaluateCondition((byte)(opcode & 0x0F), context.Rflags);
                var nextRip = checked(context.Rip + 2);
                var target = take ? AddRelative(nextRip, displacement) : nextRip;
                if (take && !memory.IsAccessible(target, 1, GuestMemoryAccess.Execute))
                    return Unsupported(context, "Conditional branch target is not a mapped executable guest address.");
                return Success(context with { Rip = target }, 2);
            }

            if (opcode == 0xEB)
            {
                var displacement = unchecked((sbyte)memory.ReadExecutable(checked(context.Rip + 1), 1)[0]);
                var target = AddRelative(checked(context.Rip + 2), displacement);
                if (!memory.IsAccessible(target, 1, GuestMemoryAccess.Execute))
                    return Unsupported(context, "JMP target is not a mapped executable guest address.");
                return Success(context with { Rip = target }, 2);
            }

            if (opcode is 0xE8 or 0xE9)
            {
                var displacementBytes = memory.ReadExecutable(checked(context.Rip + 1), sizeof(int));
                var displacement = BitConverter.ToInt32(displacementBytes, 0);
                var nextRip = checked(context.Rip + 5);
                var target = AddRelative(nextRip, displacement);
                if (!memory.IsAccessible(target, 1, GuestMemoryAccess.Execute))
                    return Unsupported(context, "Relative branch target is not a mapped executable guest address.");
                if (opcode == 0xE9)
                    return Success(context with { Rip = target }, 5);

                var nextStack = checked(context.Rsp - sizeof(ulong));
                memory.WriteUInt64(nextStack, nextRip);
                return Success(context with { Rip = target, Rsp = nextStack }, 5);
            }

            if (opcode == 0x0F)
            {
                var second = memory.ReadExecutable(checked(context.Rip + 1), 1)[0];
                if (second is >= 0x80 and <= 0x8F)
                {
                    var displacement = BitConverter.ToInt32(memory.ReadExecutable(checked(context.Rip + 2), sizeof(int)), 0);
                    var nextRip = checked(context.Rip + 6);
                    var take = EvaluateCondition((byte)(second & 0x0F), context.Rflags);
                    var target = take ? AddRelative(nextRip, displacement) : nextRip;
                    if (take && !memory.IsAccessible(target, 1, GuestMemoryAccess.Execute))
                        return Unsupported(context, "Conditional branch target is not a mapped executable guest address.");
                    return Success(context with { Rip = target }, 6);
                }
                return Unsupported(context, $"Unsupported AMD64 two-byte opcode 0x0F 0x{second:X2}.");
            }

            if (opcode is >= 0x50 and <= 0x5F)
                return ExecuteStackRegister(memory, context, opcode, 0, 1);

            if (IsSupported32BitOpcode(opcode))
                return Execute32BitInstruction(memory, context, opcode, 0);

            if (opcode is 0x68 or 0x6A)
            {
                var immediate = opcode == 0x6A
                    ? unchecked((ulong)(long)(sbyte)memory.ReadExecutable(checked(context.Rip + 1), 1)[0])
                    : unchecked((ulong)(long)BitConverter.ToInt32(memory.ReadExecutable(checked(context.Rip + 1), sizeof(int)), 0));
                var instructionLength = opcode == 0x6A ? 2 : 5;
                var nextStack = checked(context.Rsp - sizeof(ulong));
                memory.WriteUInt64(nextStack, immediate);
                return Success(context with
                {
                    Rsp = nextStack,
                    Rip = checked(context.Rip + (ulong)instructionLength)
                }, instructionLength);
            }

            if (opcode == 0xC9)
            {
                var restoredRbp = memory.ReadUInt64(context.Rbp);
                var updated = context with
                {
                    Rsp = checked(context.Rbp + sizeof(ulong)),
                    Rbp = restoredRbp,
                    Rip = checked(context.Rip + 1)
                };
                return Success(updated, 1);
            }

            if (opcode == 0xFF)
                return ExecuteIndirectControl(memory, context, 0, 0);

            if (opcode is >= 0x40 and <= 0x4F)
            {
                var prefixAndOpcode = memory.ReadExecutable(context.Rip, 2);
                var rex = prefixAndOpcode[0];
                var operation = prefixAndOpcode[1];
                if (operation == 0xFF)
                    return ExecuteIndirectControl(memory, context, rex, 1);
                if (operation is >= 0x50 and <= 0x5F)
                    return ExecuteStackRegister(memory, context, operation, rex, 2);

                if ((rex & 0x08) == 0)
                {
                    if (IsSupported32BitOpcode(operation))
                        return Execute32BitInstruction(memory, context, operation, rex);
                    return Unsupported(context, $"Unsupported AMD64 instruction prefix/opcode 0x{rex:X2} 0x{operation:X2}.");
                }

                if (operation is >= 0xB8 and <= 0xBF)
                {
                    var immediate = memory.ReadExecutable(checked(context.Rip + 2), sizeof(ulong));
                    var value = BitConverter.ToUInt64(immediate, 0);
                    var register = (operation - 0xB8) | ((rex & 0x01) != 0 ? 8 : 0);
                    var updated = SetRegister(context, register, value) with
                    {
                        Rip = checked(context.Rip + 10)
                    };
                    return Success(updated, 10);
                }

                if (operation is 0x89 or 0x8B or 0x8D or 0x01 or 0x03 or 0x09 or 0x0B or 0x21 or 0x23 or 0x29 or 0x2B or 0x31 or 0x33 or 0x39 or 0x3B or 0x85)
                {
                    var instruction = memory.ReadExecutable(context.Rip, 3);
                    var modRm = instruction[2];
                    var reg = ((modRm >> 3) & 7) | ((rex & 0x04) != 0 ? 8 : 0);
                    var rm = (modRm & 7) | ((rex & 0x01) != 0 ? 8 : 0);

                    if ((modRm >> 6) != 3)
                    {
                        if (operation is 0x89 or 0x8B or 0x8D)
                        {
                            var effective = DecodeEffectiveAddress(memory, context, rex, modRm);
                            var updatedMemory = context with { Rip = checked(context.Rip + (ulong)effective.InstructionLength) };
                            if (operation == 0x89)
                                memory.WriteUInt64(effective.Address, GetRegister(context, reg));
                            else if (operation == 0x8B)
                                updatedMemory = SetRegister(updatedMemory, reg, memory.ReadUInt64(effective.Address));
                            else
                                updatedMemory = SetRegister(updatedMemory, reg, effective.Address);
                            return Success(updatedMemory, effective.InstructionLength);
                        }

                        if (IsSupported64BitMemoryAlu(operation))
                            return Execute64BitMemoryAlu(memory, context, rex, operation, modRm);

                        return Unsupported(context, "This AMD64 memory-operand instruction is not supported yet.");
                    }

                    if (operation == 0x8D)
                        return Unsupported(context, "LEA requires a memory addressing form.");

                    var left = GetRegister(context, operation is 0x03 or 0x0B or 0x23 or 0x2B or 0x33 or 0x3B ? reg : rm);
                    var right = GetRegister(context, operation is 0x03 or 0x0B or 0x23 or 0x2B or 0x33 or 0x3B ? rm : reg);
                    var updated = context with { Rip = checked(context.Rip + 3) };

                    switch (operation)
                    {
                        case 0x89:
                            updated = SetRegister(updated, rm, GetRegister(context, reg));
                            break;
                        case 0x8B:
                            updated = SetRegister(updated, reg, GetRegister(context, rm));
                            break;
                        case 0x01:
                        case 0x03:
                        {
                            var result = unchecked(left + right);
                            updated = SetRegister(updated, operation == 0x01 ? rm : reg, result);
                            updated = updated with { Rflags = AddFlags(left, right, result, context.Rflags) };
                            break;
                        }
                        case 0x09:
                        case 0x0B:
                        {
                            var result = left | right;
                            updated = SetRegister(updated, operation == 0x09 ? rm : reg, result);
                            updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                            break;
                        }
                        case 0x21:
                        case 0x23:
                        {
                            var result = left & right;
                            updated = SetRegister(updated, operation == 0x21 ? rm : reg, result);
                            updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                            break;
                        }
                        case 0x29:
                        case 0x2B:
                        {
                            var result = unchecked(left - right);
                            updated = SetRegister(updated, operation == 0x29 ? rm : reg, result);
                            updated = updated with { Rflags = SubtractFlags(left, right, result, context.Rflags) };
                            break;
                        }
                        case 0x31:
                        case 0x33:
                        {
                            var result = left ^ right;
                            updated = SetRegister(updated, operation == 0x31 ? rm : reg, result);
                            updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                            break;
                        }
                        case 0x39:
                        case 0x3B:
                            updated = updated with { Rflags = SubtractFlags(left, right, unchecked(left - right), context.Rflags) };
                            break;
                        case 0x85:
                            updated = updated with { Rflags = LogicFlags(left & right, context.Rflags) };
                            break;
                    }
                    return Success(updated, 3);
                }

                if (operation is 0x81 or 0x83)
                {
                    var header = memory.ReadExecutable(context.Rip, 3);
                    var modRm = header[2];
                    if ((modRm >> 6) != 3)
                        return Execute64BitImmediateMemoryAlu(memory, context, rex, operation, modRm);

                    var extension = (modRm >> 3) & 7;
                    var destination = (modRm & 7) | ((rex & 0x01) != 0 ? 8 : 0);
                    var immediateSize = operation == 0x83 ? 1 : sizeof(int);
                    var immediateBytes = memory.ReadExecutable(checked(context.Rip + 3), immediateSize);
                    var immediate = operation == 0x83
                        ? unchecked((ulong)(long)(sbyte)immediateBytes[0])
                        : unchecked((ulong)(long)BitConverter.ToInt32(immediateBytes, 0));
                    var left = GetRegister(context, destination);
                    var updated = context with { Rip = checked(context.Rip + (ulong)(3 + immediateSize)) };
                    ulong result;

                    switch (extension)
                    {
                        case 0:
                            result = unchecked(left + immediate);
                            updated = SetRegister(updated, destination, result) with { Rflags = AddFlags(left, immediate, result, context.Rflags) };
                            break;
                        case 1:
                            result = left | immediate;
                            updated = SetRegister(updated, destination, result) with { Rflags = LogicFlags(result, context.Rflags) };
                            break;
                        case 4:
                            result = left & immediate;
                            updated = SetRegister(updated, destination, result) with { Rflags = LogicFlags(result, context.Rflags) };
                            break;
                        case 5:
                            result = unchecked(left - immediate);
                            updated = SetRegister(updated, destination, result) with { Rflags = SubtractFlags(left, immediate, result, context.Rflags) };
                            break;
                        case 6:
                            result = left ^ immediate;
                            updated = SetRegister(updated, destination, result) with { Rflags = LogicFlags(result, context.Rflags) };
                            break;
                        case 7:
                            result = unchecked(left - immediate);
                            updated = updated with { Rflags = SubtractFlags(left, immediate, result, context.Rflags) };
                            break;
                        default:
                            return Unsupported(context, $"Unsupported AMD64 immediate arithmetic extension /{extension}.");
                    }
                    return Success(updated, 3 + immediateSize);
                }

                if (operation == 0xC7)
                {
                    var instruction = memory.ReadExecutable(context.Rip, 7);
                    var modRm = instruction[2];
                    if ((modRm >> 6) != 3 || ((modRm >> 3) & 7) != 0)
                        return Unsupported(context, "Only register-only MOV r64, sign-extended imm32 is supported.");
                    var register = (modRm & 7) | ((rex & 0x01) != 0 ? 8 : 0);
                    var value = unchecked((ulong)(long)BitConverter.ToInt32(instruction, 3));
                    var updated = SetRegister(context, register, value) with { Rip = checked(context.Rip + 7) };
                    return Success(updated, 7);
                }

                return Unsupported(context, $"Unsupported AMD64 REX.W opcode 0x{operation:X2}.");
            }

            if (opcode is 0xC2 or 0xC3)
            {
                var extraStackBytes = opcode == 0xC2
                    ? (ulong)BitConverter.ToUInt16(memory.ReadExecutable(checked(context.Rip + 1), sizeof(ushort)), 0)
                    : 0UL;
                var returnAddress = memory.ReadUInt64(context.Rsp);
                var nextStack = checked(context.Rsp + sizeof(ulong) + extraStackBytes);
                if (returnAddress != GuestThreadContext.ReturnSentinel &&
                    !memory.IsAccessible(returnAddress, 1, GuestMemoryAccess.Execute))
                    return Unsupported(context, "RET target is not a mapped executable guest address.");

                var updated = context with { Rip = returnAddress, Rsp = nextStack };
                return new(true, returnAddress == GuestThreadContext.ReturnSentinel, updated, opcode == 0xC2 ? 3 : 1, null);
            }

            return Unsupported(context, $"Unsupported AMD64 opcode 0x{opcode:X2} at 0x{context.Rip:X}.");
        }
        catch (Exception ex) when (ex is AccessViolationException or ArgumentOutOfRangeException or OverflowException)
        {
            return Unsupported(context, "Guest instruction access failed: " + ex.Message);
        }
    }

    private static bool IsSupported32BitMemoryAlu(byte opcode) =>
        opcode is 0x01 or 0x03 or 0x09 or 0x0B or 0x21 or 0x23 or
            0x29 or 0x2B or 0x31 or 0x33 or 0x39 or 0x3B or 0x85;

    private static GuestCpuStepResult Execute32BitMemoryAlu(
        GuestAddressSpace memory, GuestCpuContext context, byte rex, byte opcode, byte modRm)
    {
        var effective = DecodeEffectiveAddress(memory, context, rex, modRm);
        var memoryValue = memory.ReadUInt32(effective.Address);
        var register = ((modRm >> 3) & 7) | ((rex & 0x04) != 0 ? 8 : 0);
        var registerValue = (uint)GetRegister(context, register);
        var registerIsLeft = opcode is 0x03 or 0x0B or 0x23 or 0x2B or 0x33 or 0x3B;
        var left = registerIsLeft ? registerValue : memoryValue;
        var right = registerIsLeft ? memoryValue : registerValue;
        var updated = context with { Rip = checked(context.Rip + (ulong)effective.InstructionLength) };
        uint result;

        switch (opcode)
        {
            case 0x01:
            case 0x03:
                result = unchecked(left + right);
                if (opcode == 0x01) memory.WriteUInt32(effective.Address, result);
                else updated = SetRegister32(updated, register, result);
                updated = updated with { Rflags = AddFlags32(left, right, result, context.Rflags) };
                break;
            case 0x09:
            case 0x0B:
                result = left | right;
                if (opcode == 0x09) memory.WriteUInt32(effective.Address, result);
                else updated = SetRegister32(updated, register, result);
                updated = updated with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            case 0x21:
            case 0x23:
                result = left & right;
                if (opcode == 0x21) memory.WriteUInt32(effective.Address, result);
                else updated = SetRegister32(updated, register, result);
                updated = updated with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            case 0x29:
            case 0x2B:
                result = unchecked(left - right);
                if (opcode == 0x29) memory.WriteUInt32(effective.Address, result);
                else updated = SetRegister32(updated, register, result);
                updated = updated with { Rflags = SubtractFlags32(left, right, result, context.Rflags) };
                break;
            case 0x31:
            case 0x33:
                result = left ^ right;
                if (opcode == 0x31) memory.WriteUInt32(effective.Address, result);
                else updated = SetRegister32(updated, register, result);
                updated = updated with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            case 0x39:
            case 0x3B:
                updated = updated with { Rflags = SubtractFlags32(left, right, unchecked(left - right), context.Rflags) };
                break;
            case 0x85:
                updated = updated with { Rflags = LogicFlags32(left & right, context.Rflags) };
                break;
            default:
                return Unsupported(context, $"Unsupported 32-bit memory ALU opcode 0x{opcode:X2}.");
        }

        return Success(updated, effective.InstructionLength);
    }

    private static GuestCpuStepResult Execute32BitImmediateMemoryAlu(
        GuestAddressSpace memory, GuestCpuContext context, byte rex, byte opcode, byte modRm)
    {
        var effective = DecodeEffectiveAddress(memory, context, rex, modRm);
        var extension = (modRm >> 3) & 7;
        var immediateSize = opcode == 0x83 ? 1 : sizeof(uint);
        var immediateBytes = memory.ReadExecutable(
            checked(context.Rip + (ulong)effective.InstructionLength), immediateSize);
        var immediate = opcode == 0x83
            ? unchecked((uint)(int)(sbyte)immediateBytes[0])
            : BitConverter.ToUInt32(immediateBytes, 0);
        var left = memory.ReadUInt32(effective.Address);
        var nextLength = effective.InstructionLength + immediateSize;
        var updated = context with { Rip = checked(context.Rip + (ulong)nextLength) };
        uint result;

        switch (extension)
        {
            case 0:
                result = unchecked(left + immediate);
                memory.WriteUInt32(effective.Address, result);
                updated = updated with { Rflags = AddFlags32(left, immediate, result, context.Rflags) };
                break;
            case 1:
                result = left | immediate;
                memory.WriteUInt32(effective.Address, result);
                updated = updated with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            case 4:
                result = left & immediate;
                memory.WriteUInt32(effective.Address, result);
                updated = updated with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            case 5:
                result = unchecked(left - immediate);
                memory.WriteUInt32(effective.Address, result);
                updated = updated with { Rflags = SubtractFlags32(left, immediate, result, context.Rflags) };
                break;
            case 6:
                result = left ^ immediate;
                memory.WriteUInt32(effective.Address, result);
                updated = updated with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            case 7:
                result = unchecked(left - immediate);
                updated = updated with { Rflags = SubtractFlags32(left, immediate, result, context.Rflags) };
                break;
            default:
                return Unsupported(context, $"Unsupported 32-bit immediate memory ALU extension /{extension}.");
        }

        return Success(updated, nextLength);
    }

    private static bool IsSupported64BitMemoryAlu(byte opcode) =>
        opcode is 0x01 or 0x03 or 0x09 or 0x0B or 0x21 or 0x23 or
            0x29 or 0x2B or 0x31 or 0x33 or 0x39 or 0x3B or 0x85;

    private static GuestCpuStepResult Execute64BitMemoryAlu(
        GuestAddressSpace memory, GuestCpuContext context, byte rex, byte opcode, byte modRm)
    {
        var effective = DecodeEffectiveAddress(memory, context, rex, modRm);
        var memoryValue = memory.ReadUInt64(effective.Address);
        var register = ((modRm >> 3) & 7) | ((rex & 0x04) != 0 ? 8 : 0);
        var registerValue = GetRegister(context, register);
        var registerIsLeft = opcode is 0x03 or 0x0B or 0x23 or 0x2B or 0x33 or 0x3B;
        var left = registerIsLeft ? registerValue : memoryValue;
        var right = registerIsLeft ? memoryValue : registerValue;
        var updated = context with { Rip = checked(context.Rip + (ulong)effective.InstructionLength) };
        ulong result;

        switch (opcode)
        {
            case 0x01:
            case 0x03:
                result = unchecked(left + right);
                if (opcode == 0x01) memory.WriteUInt64(effective.Address, result);
                else updated = SetRegister(updated, register, result);
                updated = updated with { Rflags = AddFlags(left, right, result, context.Rflags) };
                break;
            case 0x09:
            case 0x0B:
                result = left | right;
                if (opcode == 0x09) memory.WriteUInt64(effective.Address, result);
                else updated = SetRegister(updated, register, result);
                updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                break;
            case 0x21:
            case 0x23:
                result = left & right;
                if (opcode == 0x21) memory.WriteUInt64(effective.Address, result);
                else updated = SetRegister(updated, register, result);
                updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                break;
            case 0x29:
            case 0x2B:
                result = unchecked(left - right);
                if (opcode == 0x29) memory.WriteUInt64(effective.Address, result);
                else updated = SetRegister(updated, register, result);
                updated = updated with { Rflags = SubtractFlags(left, right, result, context.Rflags) };
                break;
            case 0x31:
            case 0x33:
                result = left ^ right;
                if (opcode == 0x31) memory.WriteUInt64(effective.Address, result);
                else updated = SetRegister(updated, register, result);
                updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                break;
            case 0x39:
            case 0x3B:
                updated = updated with { Rflags = SubtractFlags(left, right, unchecked(left - right), context.Rflags) };
                break;
            case 0x85:
                updated = updated with { Rflags = LogicFlags(left & right, context.Rflags) };
                break;
            default:
                return Unsupported(context, $"Unsupported AMD64 memory ALU opcode 0x{opcode:X2}.");
        }

        return Success(updated, effective.InstructionLength);
    }

    private static GuestCpuStepResult Execute64BitImmediateMemoryAlu(
        GuestAddressSpace memory, GuestCpuContext context, byte rex, byte opcode, byte modRm)
    {
        var effective = DecodeEffectiveAddress(memory, context, rex, modRm);
        var extension = (modRm >> 3) & 7;
        var immediateSize = opcode == 0x83 ? 1 : sizeof(int);
        var immediateBytes = memory.ReadExecutable(
            checked(context.Rip + (ulong)effective.InstructionLength), immediateSize);
        var immediate = opcode == 0x83
            ? unchecked((ulong)(long)(sbyte)immediateBytes[0])
            : unchecked((ulong)(long)BitConverter.ToInt32(immediateBytes, 0));
        var left = memory.ReadUInt64(effective.Address);
        var nextLength = effective.InstructionLength + immediateSize;
        var updated = context with { Rip = checked(context.Rip + (ulong)nextLength) };
        ulong result;

        switch (extension)
        {
            case 0:
                result = unchecked(left + immediate);
                memory.WriteUInt64(effective.Address, result);
                updated = updated with { Rflags = AddFlags(left, immediate, result, context.Rflags) };
                break;
            case 1:
                result = left | immediate;
                memory.WriteUInt64(effective.Address, result);
                updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                break;
            case 4:
                result = left & immediate;
                memory.WriteUInt64(effective.Address, result);
                updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                break;
            case 5:
                result = unchecked(left - immediate);
                memory.WriteUInt64(effective.Address, result);
                updated = updated with { Rflags = SubtractFlags(left, immediate, result, context.Rflags) };
                break;
            case 6:
                result = left ^ immediate;
                memory.WriteUInt64(effective.Address, result);
                updated = updated with { Rflags = LogicFlags(result, context.Rflags) };
                break;
            case 7:
                result = unchecked(left - immediate);
                updated = updated with { Rflags = SubtractFlags(left, immediate, result, context.Rflags) };
                break;
            default:
                return Unsupported(context, $"Unsupported AMD64 immediate memory ALU extension /{extension}.");
        }

        return Success(updated, nextLength);
    }

    private static GuestCpuStepResult ExecuteIndirectControl(
        GuestAddressSpace memory, GuestCpuContext context, byte rex, int prefixLength)
    {
        var modRm = memory.ReadExecutable(checked(context.Rip + (ulong)prefixLength + 1), 1)[0];
        var extension = (modRm >> 3) & 7;
        if (extension is not (2 or 4 or 6))
            return Unsupported(context, $"Unsupported AMD64 FF group extension /{extension}.");

        var mode = modRm >> 6;
        var rm = (modRm & 7) | ((rex & 0x01) != 0 ? 8 : 0);
        var instructionLength = prefixLength + 2;
        ulong operand;
        if (mode == 3)
        {
            operand = GetRegister(context, rm);
        }
        else
        {
            var effective = DecodeEffectiveAddress(memory, context, rex, modRm);
            instructionLength = effective.InstructionLength;
            operand = memory.ReadUInt64(effective.Address);
        }

        var nextRip = checked(context.Rip + (ulong)instructionLength);
        if (extension == 6)
        {
            var nextStack = checked(context.Rsp - sizeof(ulong));
            memory.WriteUInt64(nextStack, operand);
            return Success(context with { Rsp = nextStack, Rip = nextRip }, instructionLength);
        }

        if (!memory.IsAccessible(operand, 1, GuestMemoryAccess.Execute))
            return Unsupported(context, "Indirect branch target is not a mapped executable guest address.");

        if (extension == 4)
            return Success(context with { Rip = operand }, instructionLength);

        var callStack = checked(context.Rsp - sizeof(ulong));
        memory.WriteUInt64(callStack, nextRip);
        return Success(context with { Rip = operand, Rsp = callStack }, instructionLength);
    }

    private static bool IsSupported32BitOpcode(byte opcode) =>
        opcode is >= 0xB8 and <= 0xBF or
        0x89 or 0x8B or 0x8D or 0x01 or 0x03 or 0x09 or 0x0B or
        0x21 or 0x23 or 0x29 or 0x2B or 0x31 or 0x33 or 0x39 or 0x3B or 0x85 or
        0x81 or 0x83 or 0xC7;

    private static GuestCpuStepResult Execute32BitInstruction(
        GuestAddressSpace memory, GuestCpuContext context, byte opcode, byte rex)
    {
        if (opcode is >= 0xB8 and <= 0xBF)
        {
            var value = BitConverter.ToUInt32(memory.ReadExecutable(checked(context.Rip + (rex == 0 ? 1UL : 2UL)), sizeof(uint)), 0);
            var register = (opcode - 0xB8) | ((rex & 0x01) != 0 ? 8 : 0);
            var length = rex == 0 ? 5 : 6;
            return Success(SetRegister32(context, register, value) with { Rip = checked(context.Rip + (ulong)length) }, length);
        }

        if (opcode is 0x81 or 0x83)
        {
            var modRm = memory.ReadExecutable(checked(context.Rip + (rex == 0 ? 1UL : 2UL)), 1)[0];
            if ((modRm >> 6) != 3)
                return Execute32BitImmediateMemoryAlu(memory, context, rex, opcode, modRm);
            var extension = (modRm >> 3) & 7;
            var destination = (modRm & 7) | ((rex & 0x01) != 0 ? 8 : 0);
            var immediateSize = opcode == 0x83 ? 1 : sizeof(uint);
            var immediateOffset = (ulong)(rex == 0 ? 2 : 3);
            var bytes = memory.ReadExecutable(checked(context.Rip + immediateOffset), immediateSize);
            var immediate = opcode == 0x83
                ? unchecked((uint)(int)(sbyte)bytes[0])
                : BitConverter.ToUInt32(bytes, 0);
            var immediateLeft = (uint)GetRegister(context, destination);
            var nextLength = (rex == 0 ? 2 : 3) + immediateSize;
            var updated = context with { Rip = checked(context.Rip + (ulong)nextLength) };
            uint result;
            switch (extension)
            {
                case 0:
                    result = unchecked(immediateLeft + immediate);
                    updated = SetRegister32(updated, destination, result) with { Rflags = AddFlags32(immediateLeft, immediate, result, context.Rflags) };
                    break;
                case 1:
                    result = immediateLeft | immediate;
                    updated = SetRegister32(updated, destination, result) with { Rflags = LogicFlags32(result, context.Rflags) };
                    break;
                case 4:
                    result = immediateLeft & immediate;
                    updated = SetRegister32(updated, destination, result) with { Rflags = LogicFlags32(result, context.Rflags) };
                    break;
                case 5:
                    result = unchecked(immediateLeft - immediate);
                    updated = SetRegister32(updated, destination, result) with { Rflags = SubtractFlags32(immediateLeft, immediate, result, context.Rflags) };
                    break;
                case 6:
                    result = immediateLeft ^ immediate;
                    updated = SetRegister32(updated, destination, result) with { Rflags = LogicFlags32(result, context.Rflags) };
                    break;
                case 7:
                    result = unchecked(immediateLeft - immediate);
                    updated = updated with { Rflags = SubtractFlags32(immediateLeft, immediate, result, context.Rflags) };
                    break;
                default:
                    return Unsupported(context, $"Unsupported 32-bit immediate arithmetic extension /{extension}.");
            }
            return Success(updated, nextLength);
        }

        if (opcode == 0xC7)
        {
            var modRm = memory.ReadExecutable(checked(context.Rip + (rex == 0 ? 1UL : 2UL)), 1)[0];
            if ((modRm >> 6) != 3 || ((modRm >> 3) & 7) != 0)
                return Unsupported(context, "Only register-only MOV r32, imm32 is supported.");
            var register = (modRm & 7) | ((rex & 0x01) != 0 ? 8 : 0);
            var immediateOffset = (ulong)(rex == 0 ? 2 : 3);
            var value = BitConverter.ToUInt32(memory.ReadExecutable(checked(context.Rip + immediateOffset), sizeof(uint)), 0);
            var length = rex == 0 ? 6 : 7;
            return Success(SetRegister32(context, register, value) with { Rip = checked(context.Rip + (ulong)length) }, length);
        }

        var modRmOffset = rex == 0 ? 1UL : 2UL;
        var modRmByte = memory.ReadExecutable(checked(context.Rip + modRmOffset), 1)[0];
        var reg = ((modRmByte >> 3) & 7) | ((rex & 0x04) != 0 ? 8 : 0);
        var rm = (modRmByte & 7) | ((rex & 0x01) != 0 ? 8 : 0);
        var mod = modRmByte >> 6;
        if (mod != 3)
        {
            if (opcode is 0x89 or 0x8B or 0x8D)
            {
                var effective = DecodeEffectiveAddress(memory, context, rex, modRmByte);
                var updatedMemory = context with { Rip = checked(context.Rip + (ulong)effective.InstructionLength) };
                if (opcode == 0x89)
                    memory.WriteUInt32(effective.Address, (uint)GetRegister(context, reg));
                else if (opcode == 0x8B)
                    updatedMemory = SetRegister32(updatedMemory, reg, memory.ReadUInt32(effective.Address));
                else
                    updatedMemory = SetRegister32(updatedMemory, reg, unchecked((uint)effective.Address));
                return Success(updatedMemory, effective.InstructionLength);
            }

            if (IsSupported32BitMemoryAlu(opcode))
                return Execute32BitMemoryAlu(memory, context, rex, opcode, modRmByte);

            return Unsupported(context, "This 32-bit AMD64 memory-operand instruction is not supported yet.");
        }

        if (opcode == 0x8D)
            return Unsupported(context, "LEA requires a memory addressing form.");

        var left = (uint)GetRegister(context, opcode is 0x03 or 0x0B or 0x23 or 0x2B or 0x33 or 0x3B ? reg : rm);
        var right = (uint)GetRegister(context, opcode is 0x03 or 0x0B or 0x23 or 0x2B or 0x33 or 0x3B ? rm : reg);
        var lengthRegister = (rex == 0 ? 2 : 3);
        var updatedRegister = context with { Rip = checked(context.Rip + (ulong)lengthRegister) };
        switch (opcode)
        {
            case 0x89:
                updatedRegister = SetRegister32(updatedRegister, rm, (uint)GetRegister(context, reg));
                break;
            case 0x8B:
                updatedRegister = SetRegister32(updatedRegister, reg, (uint)GetRegister(context, rm));
                break;
            case 0x01:
            case 0x03:
            {
                var result = unchecked(left + right);
                updatedRegister = SetRegister32(updatedRegister, opcode == 0x01 ? rm : reg, result) with { Rflags = AddFlags32(left, right, result, context.Rflags) };
                break;
            }
            case 0x09:
            case 0x0B:
            {
                var result = left | right;
                updatedRegister = SetRegister32(updatedRegister, opcode == 0x09 ? rm : reg, result) with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            }
            case 0x21:
            case 0x23:
            {
                var result = left & right;
                updatedRegister = SetRegister32(updatedRegister, opcode == 0x21 ? rm : reg, result) with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            }
            case 0x29:
            case 0x2B:
            {
                var result = unchecked(left - right);
                updatedRegister = SetRegister32(updatedRegister, opcode == 0x29 ? rm : reg, result) with { Rflags = SubtractFlags32(left, right, result, context.Rflags) };
                break;
            }
            case 0x31:
            case 0x33:
            {
                var result = left ^ right;
                updatedRegister = SetRegister32(updatedRegister, opcode == 0x31 ? rm : reg, result) with { Rflags = LogicFlags32(result, context.Rflags) };
                break;
            }
            case 0x39:
            case 0x3B:
                updatedRegister = updatedRegister with { Rflags = SubtractFlags32(left, right, unchecked(left - right), context.Rflags) };
                break;
            case 0x85:
                updatedRegister = updatedRegister with { Rflags = LogicFlags32(left & right, context.Rflags) };
                break;
        }
        return Success(updatedRegister, lengthRegister);
    }

    private static GuestCpuContext SetRegister32(GuestCpuContext context, int register, uint value) =>
        SetRegister(context, register, value);

    private static ulong LogicFlags32(uint result, ulong previousFlags)
    {
        var flags = result == 0 ? ZeroFlag : 0;
        if ((result & 0x80000000u) != 0) flags |= SignFlag;
        if ((System.Numerics.BitOperations.PopCount((byte)result) & 1) == 0) flags |= ParityFlag;
        return (previousFlags & ~ArithmeticFlagsMask) | flags;
    }

    private static ulong AddFlags32(uint left, uint right, uint result, ulong previousFlags)
    {
        var flags = LogicFlags32(result, previousFlags);
        if (result < left) flags |= CarryFlag;
        if (((left ^ result) & (right ^ result) & 0x80000000u) != 0) flags |= OverflowFlag;
        if (((left ^ right ^ result) & 0x10u) != 0) flags |= AuxiliaryCarryFlag;
        return flags;
    }

    private static ulong SubtractFlags32(uint left, uint right, uint result, ulong previousFlags)
    {
        var flags = LogicFlags32(result, previousFlags);
        if (left < right) flags |= CarryFlag;
        if (((left ^ right) & (left ^ result) & 0x80000000u) != 0) flags |= OverflowFlag;
        if (((left ^ right ^ result) & 0x10u) != 0) flags |= AuxiliaryCarryFlag;
        return flags;
    }

    private readonly record struct GuestEffectiveAddress(ulong Address, int InstructionLength);

    private static GuestEffectiveAddress DecodeEffectiveAddress(
        GuestAddressSpace memory, GuestCpuContext context, byte rex, byte modRm)
    {
        var mode = modRm >> 6;
        if (mode == 3)
            throw new InvalidOperationException("Register mode has no effective memory address.");

        var cursor = rex == 0 ? 2 : 3; // opcode + ModRM, optionally preceded by REX
        var rm = modRm & 7;
        var hasBase = true;
        var ripRelative = false;
        ulong baseValue = 0;
        ulong indexValue = 0;
        var scale = 1;

        if (rm == 4)
        {
            var sib = memory.ReadExecutable(checked(context.Rip + (ulong)cursor), 1)[0];
            cursor++;
            scale = 1 << (sib >> 6);
            var index = (sib >> 3) & 7;
            var baseRegister = sib & 7;
            if (index != 4 || (rex & 0x02) != 0)
            {
                var extendedIndex = index | ((rex & 0x02) != 0 ? 8 : 0);
                indexValue = checked(GetRegister(context, extendedIndex) * (ulong)scale);
            }

            if (mode == 0 && baseRegister == 5)
                hasBase = false;
            else
                baseValue = GetRegister(context, baseRegister | ((rex & 0x01) != 0 ? 8 : 0));
        }
        else if (mode == 0 && rm == 5)
        {
            hasBase = false;
            ripRelative = true;
        }
        else
        {
            baseValue = GetRegister(context, rm | ((rex & 0x01) != 0 ? 8 : 0));
        }

        var displacementSize = mode == 1 ? 1 : mode == 2 || !hasBase ? sizeof(int) : 0;
        long displacement = 0;
        if (displacementSize == 1)
            displacement = unchecked((sbyte)memory.ReadExecutable(checked(context.Rip + (ulong)cursor), 1)[0]);
        else if (displacementSize == sizeof(int))
            displacement = BitConverter.ToInt32(memory.ReadExecutable(checked(context.Rip + (ulong)cursor), sizeof(int)), 0);
        cursor += displacementSize;

        var address = hasBase ? baseValue : 0UL;
        if (ripRelative)
            address = checked(context.Rip + (ulong)cursor);
        address = checked(address + indexValue);
        address = displacement >= 0
            ? checked(address + (ulong)displacement)
            : checked(address - (ulong)(-displacement));

        return new GuestEffectiveAddress(address, cursor);
    }

    private const ulong CarryFlag = 1UL << 0;
    private const ulong ParityFlag = 1UL << 2;
    private const ulong AuxiliaryCarryFlag = 1UL << 4;
    private const ulong ZeroFlag = 1UL << 6;
    private const ulong SignFlag = 1UL << 7;
    private const ulong SignFlag64 = 1UL << 63;
    private const ulong OverflowFlag = 1UL << 11;
    private const ulong ArithmeticFlagsMask = CarryFlag | ParityFlag | AuxiliaryCarryFlag | ZeroFlag | SignFlag | OverflowFlag;

    private static bool EvaluateCondition(byte condition, ulong flags)
    {
        var carry = (flags & CarryFlag) != 0;
        var parity = (flags & ParityFlag) != 0;
        var zero = (flags & ZeroFlag) != 0;
        var sign = (flags & SignFlag) != 0;
        var overflow = (flags & OverflowFlag) != 0;

        return condition switch
        {
            0x0 => overflow,
            0x1 => !overflow,
            0x2 => carry,
            0x3 => !carry,
            0x4 => zero,
            0x5 => !zero,
            0x6 => carry || zero,
            0x7 => !carry && !zero,
            0x8 => sign,
            0x9 => !sign,
            0xA => parity,
            0xB => !parity,
            0xC => sign != overflow,
            0xD => sign == overflow,
            0xE => zero || sign != overflow,
            0xF => !zero && sign == overflow,
            _ => false
        };
    }

    private static bool IsZero(ulong flags) => (flags & ZeroFlag) != 0;

    private static ulong AddRelative(ulong nextRip, int displacement) =>
        displacement >= 0
            ? checked(nextRip + (uint)displacement)
            : checked(nextRip - (uint)(-(long)displacement));

    private static ulong LogicFlags(ulong result, ulong previousFlags)
    {
        var flags = result == 0 ? ZeroFlag : 0;
        if ((result & SignFlag64) != 0) flags |= SignFlag;
        if ((System.Numerics.BitOperations.PopCount((byte)result) & 1) == 0) flags |= ParityFlag;
        return (previousFlags & ~ArithmeticFlagsMask) | flags;
    }

    private static ulong AddFlags(ulong left, ulong right, ulong result, ulong previousFlags)
    {
        var flags = LogicFlags(result, previousFlags);
        if (result < left) flags |= CarryFlag;
        if (((left ^ result) & (right ^ result) & SignFlag64) != 0) flags |= OverflowFlag;
        if (((left ^ right ^ result) & 0x10) != 0) flags |= AuxiliaryCarryFlag;
        return flags;
    }

    private static ulong SubtractFlags(ulong left, ulong right, ulong result, ulong previousFlags)
    {
        var flags = LogicFlags(result, previousFlags);
        if (left < right) flags |= CarryFlag;
        if (((left ^ right) & (left ^ result) & SignFlag64) != 0) flags |= OverflowFlag;
        if (((left ^ right ^ result) & 0x10) != 0) flags |= AuxiliaryCarryFlag;
        return flags;
    }

    private static GuestCpuStepResult ExecuteStackRegister(
        GuestAddressSpace memory, GuestCpuContext context, byte opcode, byte rex, int instructionLength)
    {
        var register = (opcode & 7) | ((rex & 0x01) != 0 ? 8 : 0);
        var isPush = opcode <= 0x57;
        if (isPush)
        {
            var value = GetRegister(context, register);
            var nextStack = checked(context.Rsp - sizeof(ulong));
            memory.WriteUInt64(nextStack, value);
            return Success(context with
            {
                Rsp = nextStack,
                Rip = checked(context.Rip + (ulong)instructionLength)
            }, instructionLength);
        }

        var popped = memory.ReadUInt64(context.Rsp);
        var advancedStack = checked(context.Rsp + sizeof(ulong));
        var updated = context with
        {
            Rsp = advancedStack,
            Rip = checked(context.Rip + (ulong)instructionLength)
        };
        // POP RSP loads the popped value after consuming the old stack slot.
        updated = SetRegister(updated, register, popped);
        return Success(updated, instructionLength);
    }

    private static ulong GetRegister(GuestCpuContext context, int register) =>
        register switch
        {
            0 => context.Rax,
            1 => context.Rcx,
            2 => context.Rdx,
            3 => context.Rbx,
            4 => context.Rsp,
            5 => context.Rbp,
            6 => context.Rsi,
            7 => context.Rdi,
            8 => context.R8,
            9 => context.R9,
            10 => context.R10,
            11 => context.R11,
            12 => context.R12,
            13 => context.R13,
            14 => context.R14,
            15 => context.R15,
            _ => throw new ArgumentOutOfRangeException(nameof(register))
        };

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
