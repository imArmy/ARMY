using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ARMY.Engine;

public sealed record D3D12GuestExecutionResult(
    bool IsSuccess,
    IReadOnlyList<ulong> CopyChecksums,
    IReadOnlyList<string> Errors);

/// <summary>
/// Executes the supported buffer subset of a validated D3D12 translation plan.
/// Dispatch and draw remain explicitly unsupported until their guest pipeline
/// state and shader bindings are represented by the command model.
/// </summary>
public static class D3D12GuestCommandExecutor
{
    private const string LibraryName = "ArmyNativeGpu.dll";

    [DllImport(LibraryName, EntryPoint = "ArmyNative_CreateBuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CreateBuffer(IntPtr context, ulong sizeBytes, uint heapType, out IntPtr buffer);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_WriteDefaultBuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern int WriteDefaultBuffer(IntPtr context, IntPtr destination, IntPtr data, ulong sizeBytes, uint timeoutMs);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_TransitionBuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern int TransitionBuffer(IntPtr context, IntPtr buffer, uint beforeState, uint afterState, uint timeoutMs);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_CopyBufferRegionAndReadback", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CopyBufferRegionAndReadback(
        IntPtr context, IntPtr source, IntPtr destination,
        ulong sourceOffset, ulong destinationOffset, ulong sizeBytes,
        uint timeoutMs, out ulong checksum);

    [DllImport(LibraryName, EntryPoint = "ArmyNative_DestroyBuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern void DestroyBuffer(IntPtr buffer);

    /// <summary>
    /// Checks upload payloads against the resources declared by a translated plan.
    /// This runs before native allocations so malformed input cannot leave partial GPU state.
    /// </summary>
    public static IReadOnlyList<string> ValidateInitialData(
        D3D12TranslationResult plan,
        IReadOnlyDictionary<uint, byte[]>? initialData)
    {
        if (plan is null || !plan.IsValid || plan.Commands is null)
            return new[] { "A valid translated command plan with a command list is required." };
        if (initialData is null || initialData.Count == 0)
            return Array.Empty<string>();

        var capacities = new Dictionary<uint, List<ulong>>();
        foreach (var command in plan.Commands)
        {
            if (command is null)
                return new[] { "The translated command plan contains a null command." };
            if (command.Kind != D3D12PlannedCommandKind.CreateBuffer)
                continue;
            if (!capacities.TryGetValue(command.Resource, out var resourceCapacities))
                capacities.Add(command.Resource, resourceCapacities = new List<ulong>());
            resourceCapacities.Add(command.Size);
        }

        var errors = new List<string>();
        foreach (var entry in initialData)
        {
            if (!capacities.TryGetValue(entry.Key, out var resourceCapacities))
            {
                errors.Add($"Initial data references resource {entry.Key}, which is never created by the command plan.");
                continue;
            }

            if (entry.Value is null)
            {
                errors.Add($"Initial data for resource {entry.Key} is null.");
                continue;
            }

            foreach (var capacity in resourceCapacities)
            {
                if ((ulong)entry.Value.Length > capacity)
                    errors.Add($"Initial data for resource {entry.Key} is {entry.Value.Length} bytes, exceeding a {capacity}-byte allocation.");
            }
        }

        return errors;
    }

    /// <summary>
    /// Re-validates a public translation plan at the native boundary. Callers can
    /// construct plan records themselves, so the executor must not trust IsValid alone.
    /// </summary>
    public static IReadOnlyList<string> ValidatePlan(D3D12TranslationResult plan)
    {
        if (plan is null || !plan.IsValid || plan.Commands is null)
            return new[] { "A valid translated command plan with a command list is required." };

        var guestCommands = new List<GuestGpuCommand>(plan.Commands.Count);
        foreach (var command in plan.Commands)
        {
            if (command is null)
                return new[] { "The translated command plan contains a null command." };

            switch (command.Kind)
            {
                case D3D12PlannedCommandKind.CreateBuffer:
                    guestCommands.Add(new(GuestGpuCommandKind.CreateBuffer,
                        Resource: command.Resource, Size: command.Size));
                    break;
                case D3D12PlannedCommandKind.DestroyResource:
                    guestCommands.Add(new(GuestGpuCommandKind.DestroyResource,
                        Resource: command.Resource));
                    break;
                case D3D12PlannedCommandKind.ResourceBarrier:
                    if (!TryMapGuestState(command.Before, out var before) ||
                        !TryMapGuestState(command.After, out var after))
                        return new[] { "A D3D12 barrier contains a state not supported by the guest command model." };
                    guestCommands.Add(new(GuestGpuCommandKind.Transition,
                        Resource: command.Resource, Before: before, After: after));
                    break;
                case D3D12PlannedCommandKind.CopyBuffer:
                    guestCommands.Add(new(GuestGpuCommandKind.CopyBuffer,
                        Resource: command.Resource, OtherResource: command.OtherResource,
                        Offset: command.Offset, OtherOffset: command.OtherOffset, Size: command.Size));
                    break;
                case D3D12PlannedCommandKind.Dispatch:
                    guestCommands.Add(new(GuestGpuCommandKind.Dispatch,
                        Resource: command.Resource, X: command.X, Y: command.Y, Z: command.Z));
                    break;
                case D3D12PlannedCommandKind.Draw:
                    guestCommands.Add(new(GuestGpuCommandKind.Draw,
                        Resource: command.Resource, X: command.X, Y: command.Y));
                    break;
                default:
                    return new[] { $"Unsupported native plan command kind: {command.Kind}." };
            }
        }

        var validation = new GuestGpuCommandStream().Validate(guestCommands);
        return validation.IsValid ? Array.Empty<string>() : validation.Errors;
    }

    private static bool TryMapGuestState(D3D12ResourceState state, out GuestGpuResourceState guestState)
    {
        guestState = state switch
        {
            D3D12ResourceState.Common => GuestGpuResourceState.Common,
            D3D12ResourceState.CopySource => GuestGpuResourceState.CopySource,
            D3D12ResourceState.CopyDestination => GuestGpuResourceState.CopyDestination,
            D3D12ResourceState.ShaderRead => GuestGpuResourceState.ShaderRead,
            D3D12ResourceState.UnorderedAccess => GuestGpuResourceState.UnorderedAccess,
            D3D12ResourceState.RenderTarget => GuestGpuResourceState.RenderTarget,
            _ => (GuestGpuResourceState)(-1)
        };
        return Enum.IsDefined(guestState);
    }

    public static D3D12GuestExecutionResult Execute(
        IntPtr context,
        D3D12TranslationResult plan,
        IReadOnlyDictionary<uint, byte[]>? initialData = null,
        uint timeoutMs = 5000)
    {
        if (context == IntPtr.Zero)
            return Failure("A valid native D3D12 context is required.");
        if (plan is null || !plan.IsValid || plan.Commands is null)
            return Failure("Only a valid translated command plan with a command list can be executed.");
        if (plan.Commands.Count > GuestGpuCommandStream.MaximumCommands)
            return Failure("The translated command plan exceeds the command limit.");

        var planErrors = ValidatePlan(plan);
        if (planErrors.Count > 0)
            return new(false, Array.Empty<ulong>(), planErrors);

        var uploadErrors = ValidateInitialData(plan, initialData);
        if (uploadErrors.Count > 0)
            return new(false, Array.Empty<ulong>(), uploadErrors);

        var buffers = new Dictionary<uint, IntPtr>();
        var checksums = new List<ulong>();
        try
        {
            foreach (var command in plan.Commands)
            {
                int result;
                switch (command.Kind)
                {
                    case D3D12PlannedCommandKind.CreateBuffer:
                        result = CreateBuffer(context, command.Size, 0, out var created);
                        if (result != 0 || created == IntPtr.Zero)
                            return Failure($"D3D12 buffer creation failed (HRESULT 0x{unchecked((uint)result):X8}).", checksums);
                        buffers.Add(command.Resource, created);

                        if (initialData is not null &&
                            initialData.TryGetValue(command.Resource, out var bytes) &&
                            bytes.Length > 0)
                        {
                            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                            try
                            {
                                result = WriteDefaultBuffer(context, created,
                                    pin.AddrOfPinnedObject(), (ulong)bytes.Length, timeoutMs);
                            }
                            finally
                            {
                                pin.Free();
                            }
                            if (result != 0)
                                return Failure($"D3D12 buffer upload failed for resource {command.Resource} (HRESULT 0x{unchecked((uint)result):X8}).", checksums);
                        }
                        break;

                    case D3D12PlannedCommandKind.ResourceBarrier:
                        if (!buffers.TryGetValue(command.Resource, out var barrierBuffer))
                            return Failure($"Resource {command.Resource} is not alive at its barrier.", checksums);
                        result = TransitionBuffer(context, barrierBuffer,
                            (uint)command.Before, (uint)command.After, timeoutMs);
                        if (result != 0)
                            return Failure($"D3D12 resource transition failed for resource {command.Resource} (HRESULT 0x{unchecked((uint)result):X8}).", checksums);
                        break;

                    case D3D12PlannedCommandKind.CopyBuffer:
                        if (!buffers.TryGetValue(command.Resource, out var source) ||
                            !buffers.TryGetValue(command.OtherResource, out var destination))
                            return Failure("A buffer copy references a resource that is not alive.", checksums);
                        result = CopyBufferRegionAndReadback(context, source, destination,
                            command.Offset, command.OtherOffset, command.Size, timeoutMs, out ulong checksum);
                        if (result != 0)
                            return Failure($"D3D12 buffer copy failed (HRESULT 0x{unchecked((uint)result):X8}).", checksums);
                        checksums.Add(checksum);
                        break;

                    case D3D12PlannedCommandKind.DestroyResource:
                        if (!buffers.Remove(command.Resource, out var removed))
                            return Failure($"Resource {command.Resource} was already destroyed or never created.", checksums);
                        DestroyBuffer(removed);
                        break;

                    case D3D12PlannedCommandKind.Dispatch:
                        return Failure("Dispatch execution is not wired to guest shader/pipeline bindings yet.", checksums);

                    case D3D12PlannedCommandKind.Draw:
                        return Failure("Draw execution is not wired to guest vertex/pipeline state yet.", checksums);

                    default:
                        return Failure($"Unsupported translated command kind: {command.Kind}.", checksums);
                }
            }

            return new(true, checksums, Array.Empty<string>());
        }
        catch (Exception ex)
        {
            return Failure("Native D3D12 command execution failed: " + ex.Message, checksums);
        }
        finally
        {
            foreach (var buffer in buffers.Values)
            {
                try { DestroyBuffer(buffer); } catch { }
            }
        }
    }

    private static D3D12GuestExecutionResult Failure(string error, IReadOnlyList<ulong>? checksums = null) =>
        new(false, checksums ?? Array.Empty<ulong>(), new[] { error });
}
