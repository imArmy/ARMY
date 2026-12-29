namespace ARMY.Engine;

/// <summary>Guest-visible resource states understood by the ARMY command validator.</summary>
public enum GuestGpuResourceState
{
    Common,
    CopySource,
    CopyDestination,
    ShaderRead,
    UnorderedAccess,
    RenderTarget
}

public enum GuestGpuCommandKind
{
    CreateBuffer,
    DestroyResource,
    Transition,
    CopyBuffer,
    Dispatch,
    Draw
}

/// <summary>
/// A deliberately small, versionable guest GPU command. It contains no native pointers;
/// handles are process-local IDs and every range is validated before a backend sees it.
/// </summary>
public sealed record GuestGpuCommand(
    GuestGpuCommandKind Kind,
    uint Resource = 0,
    uint OtherResource = 0,
    ulong Offset = 0,
    ulong OtherOffset = 0,
    ulong Size = 0,
    GuestGpuResourceState Before = GuestGpuResourceState.Common,
    GuestGpuResourceState After = GuestGpuResourceState.Common,
    uint X = 0,
    uint Y = 0,
    uint Z = 0);

public sealed record GuestGpuValidationResult(
    bool IsValid,
    int CommandsValidated,
    IReadOnlyList<string> Errors);

/// <summary>
/// Validates guest resource lifetime, state transitions and command bounds before
/// translation to D3D12. This is a protocol/validation layer, not an Xbox command
/// processor and it does not submit these commands to the GPU.
/// </summary>
public sealed class GuestGpuCommandStream
{
    public const int MaximumCommands = 1_000_000;
    public const ulong MaximumBufferBytes = 256UL * 1024 * 1024;
    public const ulong MaximumTotalBufferBytes = 512UL * 1024 * 1024;
    public const int MaximumResources = 65_536;
    public const uint MaximumDispatchDimension = 65_535;

    private sealed class Resource
    {
        public ulong Size { get; init; }
        public GuestGpuResourceState State { get; set; }
    }

    public GuestGpuValidationResult Validate(IEnumerable<GuestGpuCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var resources = new Dictionary<uint, Resource>();
        var errors = new List<string>();
        var count = 0;
        ulong totalBufferBytes = 0;

        foreach (var command in commands)
        {
            if (++count > MaximumCommands)
            {
                errors.Add($"Command stream exceeds the {MaximumCommands} command limit.");
                break;
            }

            if (command is null)
            {
                errors.Add($"Command {count}: command entry is null.");
                continue;
            }

            switch (command.Kind)
            {
                case GuestGpuCommandKind.CreateBuffer:
                    if (command.Resource == 0)
                        errors.Add($"Command {count}: resource handle 0 is reserved.");
                    else if (resources.ContainsKey(command.Resource))
                        errors.Add($"Command {count}: resource {command.Resource} already exists.");
                    else if (command.Size == 0 || command.Size > MaximumBufferBytes)
                        errors.Add($"Command {count}: buffer size must be between 1 and {MaximumBufferBytes} bytes.");
                    else if (resources.Count >= MaximumResources)
                        errors.Add($"Command {count}: resource count exceeds the {MaximumResources} resource limit.");
                    else if (command.Size > MaximumTotalBufferBytes - totalBufferBytes)
                        errors.Add($"Command {count}: total guest buffer allocation exceeds {MaximumTotalBufferBytes} bytes.");
                    else
                    {
                        resources.Add(command.Resource, new Resource { Size = command.Size, State = GuestGpuResourceState.Common });
                        totalBufferBytes += command.Size;
                    }
                    break;

                case GuestGpuCommandKind.DestroyResource:
                    if (!resources.Remove(command.Resource, out var destroyedResource))
                        errors.Add($"Command {count}: resource {command.Resource} does not exist.");
                    else
                        totalBufferBytes -= destroyedResource.Size;
                    break;

                case GuestGpuCommandKind.Transition:
                    if (!resources.TryGetValue(command.Resource, out var transitionResource))
                        errors.Add($"Command {count}: transition references missing resource {command.Resource}.");
                    else if (transitionResource.State != command.Before)
                        errors.Add($"Command {count}: resource {command.Resource} is {transitionResource.State}, not {command.Before}.");
                    else if (!Enum.IsDefined(command.After))
                        errors.Add($"Command {count}: invalid target resource state.");
                    else
                        transitionResource.State = command.After;
                    break;

                case GuestGpuCommandKind.CopyBuffer:
                    if (!resources.TryGetValue(command.Resource, out var source))
                        errors.Add($"Command {count}: copy source {command.Resource} does not exist.");
                    if (!resources.TryGetValue(command.OtherResource, out var destination))
                        errors.Add($"Command {count}: copy destination {command.OtherResource} does not exist.");
                    if (source is not null && destination is not null)
                    {
                        if (source.State != GuestGpuResourceState.CopySource)
                            errors.Add($"Command {count}: copy source is not in CopySource state.");
                        if (destination.State != GuestGpuResourceState.CopyDestination)
                            errors.Add($"Command {count}: copy destination is not in CopyDestination state.");
                        if (command.Size == 0 ||
                            command.Offset > source.Size || command.Size > source.Size - command.Offset ||
                            command.OtherOffset > destination.Size || command.Size > destination.Size - command.OtherOffset)
                            errors.Add($"Command {count}: copy range is empty or outside a resource boundary.");
                    }
                    break;

                case GuestGpuCommandKind.Dispatch:
                    if (command.X == 0 || command.Y == 0 || command.Z == 0 ||
                        command.X > MaximumDispatchDimension || command.Y > MaximumDispatchDimension ||
                        command.Z > MaximumDispatchDimension)
                        errors.Add($"Command {count}: dispatch dimensions must be in the range 1..{MaximumDispatchDimension}.");
                    if (command.Resource != 0 &&
                        (!resources.TryGetValue(command.Resource, out var dispatchResource) ||
                         dispatchResource.State != GuestGpuResourceState.UnorderedAccess))
                        errors.Add($"Command {count}: dispatch resource must exist in UnorderedAccess state.");
                    break;

                case GuestGpuCommandKind.Draw:
                    if (!resources.TryGetValue(command.Resource, out var renderTarget) ||
                        renderTarget.State != GuestGpuResourceState.RenderTarget)
                        errors.Add($"Command {count}: draw target must exist in RenderTarget state.");
                    if (command.X == 0 || command.Y == 0)
                        errors.Add($"Command {count}: draw vertex and instance counts must be non-zero.");
                    break;

                default:
                    errors.Add($"Command {count}: unsupported command kind {command.Kind}.");
                    break;
            }
        }

        return new GuestGpuValidationResult(errors.Count == 0, count, errors);
    }
}
