namespace ARMY.Engine;

[Flags]
public enum D3D12ResourceState : uint
{
    Common = 0,
    RenderTarget = 0x4,
    UnorderedAccess = 0x8,
    NonPixelShaderResource = 0x40,
    PixelShaderResource = 0x80,
    CopyDestination = 0x400,
    CopySource = 0x800,
    ShaderRead = NonPixelShaderResource | PixelShaderResource
}

public enum D3D12PlannedCommandKind
{
    CreateBuffer,
    DestroyResource,
    ResourceBarrier,
    CopyBuffer,
    Dispatch,
    Draw
}

public sealed record D3D12PlannedCommand(
    D3D12PlannedCommandKind Kind,
    uint Resource = 0,
    uint OtherResource = 0,
    ulong Offset = 0,
    ulong OtherOffset = 0,
    ulong Size = 0,
    D3D12ResourceState Before = D3D12ResourceState.Common,
    D3D12ResourceState After = D3D12ResourceState.Common,
    uint X = 0,
    uint Y = 0,
    uint Z = 0);

public sealed record D3D12TranslationResult(
    bool IsValid,
    IReadOnlyList<D3D12PlannedCommand> Commands,
    IReadOnlyList<string> Errors);

/// <summary>
/// Converts ARMY's already-normalized guest command model into a bounded D3D12
/// operation plan. This does not parse Xbox PM4 payloads or submit native commands.
/// </summary>
public sealed class D3D12GuestCommandTranslator
{
    public static bool TryMapResourceState(
        GuestGpuResourceState guestState,
        out D3D12ResourceState nativeState)
    {
        nativeState = guestState switch
        {
            GuestGpuResourceState.Common => D3D12ResourceState.Common,
            GuestGpuResourceState.CopySource => D3D12ResourceState.CopySource,
            GuestGpuResourceState.CopyDestination => D3D12ResourceState.CopyDestination,
            GuestGpuResourceState.ShaderRead => D3D12ResourceState.ShaderRead,
            GuestGpuResourceState.UnorderedAccess => D3D12ResourceState.UnorderedAccess,
            GuestGpuResourceState.RenderTarget => D3D12ResourceState.RenderTarget,
            _ => (D3D12ResourceState)uint.MaxValue
        };
        return nativeState != (D3D12ResourceState)uint.MaxValue;
    }

    public D3D12TranslationResult Translate(IEnumerable<GuestGpuCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var input = new List<GuestGpuCommand>();
        foreach (var command in commands)
        {
            if (input.Count >= GuestGpuCommandStream.MaximumCommands)
                return new(false, Array.Empty<D3D12PlannedCommand>(),
                    new[] { $"Command stream exceeds the {GuestGpuCommandStream.MaximumCommands} command limit." });
            input.Add(command);
        }

        var validation = new GuestGpuCommandStream().Validate(input);
        if (!validation.IsValid)
            return new(false, Array.Empty<D3D12PlannedCommand>(), validation.Errors);

        var output = new List<D3D12PlannedCommand>(input.Length);
        foreach (var command in input)
        {
            switch (command.Kind)
            {
                case GuestGpuCommandKind.CreateBuffer:
                    output.Add(new(D3D12PlannedCommandKind.CreateBuffer,
                        Resource: command.Resource, Size: command.Size));
                    break;
                case GuestGpuCommandKind.DestroyResource:
                    output.Add(new(D3D12PlannedCommandKind.DestroyResource,
                        Resource: command.Resource));
                    break;
                case GuestGpuCommandKind.Transition:
                    if (!TryMapResourceState(command.Before, out var before) ||
                        !TryMapResourceState(command.After, out var after))
                        return new(false, Array.Empty<D3D12PlannedCommand>(),
                            new[] { "A guest resource state has no D3D12 mapping." });
                    output.Add(new(D3D12PlannedCommandKind.ResourceBarrier,
                        Resource: command.Resource, Before: before, After: after));
                    break;
                case GuestGpuCommandKind.CopyBuffer:
                    output.Add(new(D3D12PlannedCommandKind.CopyBuffer,
                        Resource: command.Resource, OtherResource: command.OtherResource,
                        Offset: command.Offset, OtherOffset: command.OtherOffset, Size: command.Size));
                    break;
                case GuestGpuCommandKind.Dispatch:
                    output.Add(new(D3D12PlannedCommandKind.Dispatch,
                        Resource: command.Resource, X: command.X, Y: command.Y, Z: command.Z));
                    break;
                case GuestGpuCommandKind.Draw:
                    output.Add(new(D3D12PlannedCommandKind.Draw,
                        Resource: command.Resource, X: command.X, Y: command.Y));
                    break;
                default:
                    return new(false, Array.Empty<D3D12PlannedCommand>(),
                        new[] { $"Unsupported guest command kind: {command.Kind}." });
            }
        }

        return new(true, output, Array.Empty<string>());
    }
}
