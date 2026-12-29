using ARMY.Engine;

var checks = new List<(string Name, Action Run)>
{
    ("Reject missing game directory", () =>
    {
        var result = new GameInstallationInspector().Inspect(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert(!result.IsValid, "A missing directory must not be a valid installation.");
    }),
    ("Find a supported executable in a nested folder", () =>
    {
        using var temp = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "Content", "Binaries", "Win64"));
        File.WriteAllText(Path.Combine(temp.Path, "random-updater.exe"), "not a game");
        var expected = Path.Combine(temp.Path, "Content", "Binaries", "Win64", "GTA6.exe");
        File.WriteAllText(expected, "test");
        var result = new GameInstallationInspector().Inspect(temp.Path);
        Assert(result.IsValid, "The known nested game executable should be found.");
        Assert(string.Equals(Path.GetFullPath(expected), result.ExecutablePath, StringComparison.OrdinalIgnoreCase),
            "The inspector returned an unexpected executable.");
    }),
    ("Ignore arbitrary executable names", () =>
    {
        using var temp = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "setup.exe"), "not a game");
        var result = new GameInstallationInspector().Inspect(temp.Path);
        Assert(!result.IsValid, "An arbitrary EXE must not be accepted as the game.");
    }),
    ("Build a backend-owned compatibility launch plan", () =>
    {
        using var temp = new TemporaryDirectory();
        var gameDirectory = Path.Combine(temp.Path, "Game");
        var runtimeDirectory = Path.Combine(temp.Path, "Runtime");
        Directory.CreateDirectory(gameDirectory);
        Directory.CreateDirectory(runtimeDirectory);
        File.WriteAllText(Path.Combine(gameDirectory, "GTA6.exe"), "game");
        File.WriteAllText(Path.Combine(runtimeDirectory, "vodka-continued.exe"), "runtime");
        File.WriteAllText(Path.Combine(runtimeDirectory, "vodka-continued-launcher.exe"), "launcher");

        var plan = new ArmyCore().CreateLaunchPlan(gameDirectory, "series-s", runtimeDirectory);
        Assert(plan.Backend.Id == "vodka-continued", "Unexpected backend selected.");
        Assert(plan.RuntimeExecutable == Path.Combine(runtimeDirectory, "vodka-continued.exe"),
            "The backend did not own the runtime executable path.");
        Assert(plan.Arguments.SequenceEqual(new[]
        {
            "run", Path.Combine(gameDirectory, "GTA6.exe"), "--execute", "--console", "series-s"
        }), "The backend returned an unexpected CLI argument list.");
    }),
    ("Reject missing runtime files during preflight", () =>
    {
        using var temp = new TemporaryDirectory();
        var gameDirectory = Path.Combine(temp.Path, "Game");
        var runtimeDirectory = Path.Combine(temp.Path, "Runtime");
        Directory.CreateDirectory(gameDirectory);
        Directory.CreateDirectory(runtimeDirectory);
        File.WriteAllText(Path.Combine(gameDirectory, "GTA6.exe"), "game");
        var threw = false;
        try { _ = new ArmyCore().CreateLaunchPlan(gameDirectory, "series-s", runtimeDirectory); }
        catch (InvalidOperationException ex) { threw = ex.Message.Contains("runtime", StringComparison.OrdinalIgnoreCase); }
        Assert(threw, "Missing runtime executables must block launch-plan creation.");
    }),
    ("Keep ARMY Native non-launchable until implemented", () =>
    {
        using var temp = new TemporaryDirectory();
        var gameDirectory = Path.Combine(temp.Path, "Game");
        var runtimeDirectory = Path.Combine(temp.Path, "Runtime");
        Directory.CreateDirectory(gameDirectory);
        Directory.CreateDirectory(runtimeDirectory);
        File.WriteAllText(Path.Combine(gameDirectory, "GTA6.exe"), "game");
        var threw = false;
        try { _ = new ArmyCore().CreateLaunchPlan(gameDirectory, "series-s", runtimeDirectory, "army-native"); }
        catch (NotSupportedException) { threw = true; }
        Assert(threw, "ARMY Native must not be exposed as a working runtime.");
    }),
    ("Validate guest GPU resource lifetime and command ordering", () =>
    {
        var stream = new GuestGpuCommandStream();
        var result = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: 4096),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 2, Size: 4096),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 1, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopySource),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 2, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopyDestination),
            new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 1, OtherResource: 2, Size: 1024),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 1),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 2)
        });
        Assert(result.IsValid && result.CommandsValidated == 7,
            "A correctly ordered create/transition/copy/destroy stream should validate.");
    }),
    ("Reject invalid guest GPU handles, states and out-of-bounds copies", () =>
    {
        var stream = new GuestGpuCommandStream();
        var result = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 7, Size: 64),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 99, Size: 8),
            new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 7, OtherResource: 99, Offset: 60, Size: 16),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 123)
        });
        Assert(!result.IsValid && result.Errors.Count >= 3,
            "Invalid handles, wrong states and out-of-range operations must be rejected.");
    }),
    ("Reject zero-sized and oversized guest GPU allocations", () =>
    {
        var stream = new GuestGpuCommandStream();
        var result = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: 0),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 2, Size: GuestGpuCommandStream.MaximumBufferBytes + 1)
        });
        Assert(!result.IsValid && result.Errors.Count == 2,
            "Zero-sized and oversized guest allocations must be rejected.");
    })
,
    ("Decode PM4 Type-2 and Type-3 packet framing", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var words = new uint[] { 0x80000000, 0xC0011500, 0x00000001, 0x00000002 };
        var result = decoder.Decode(words);
        Assert(result.IsValid && result.Packets.Count == 2, "Valid Type-2 and Type-3 packets should decode.");
        Assert(result.Packets[1].Type == Pm4PacketType.Type3 &&
               result.Packets[1].Opcode == 0x15 && result.Packets[1].Payload.Count == 2,
            "Type-3 opcode and payload length were decoded incorrectly.");
    }),
    ("Reject truncated and reserved PM4 packets", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var truncated = decoder.Decode(new uint[] { 0xC0021500, 0x00000001 });
        var reserved = decoder.Decode(new uint[] { 0x40000000 });
        Assert(!truncated.IsValid && truncated.Errors.Count == 1, "Truncated packets must be rejected.");
        Assert(!reserved.IsValid && reserved.Errors.Count == 1, "Reserved Type-1 packets must be rejected.");
    }),
    ("Reject oversized PM4 streams", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var words = new uint[AmdPm4PacketDecoder.MaximumStreamDwords + 1];
        var result = decoder.Decode(words);
        Assert(!result.IsValid && result.Errors.Count == 1, "Oversized packet streams must be rejected.");
    })
,
    ("Classify known PM4 opcodes without guessing unknown packets", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var result = decoder.Decode(new uint[] { 0xC0011500, 0x00000001 });
        Assert(result.IsValid && result.Packets.Count == 1, "The dispatch packet should decode.");
        Assert(result.Packets[0].KnownOpcode?.Name == "DISPATCH_DIRECT" &&
               result.Packets[0].KnownOpcode?.Class == Pm4OpcodeClass.Dispatch,
            "Known dispatch opcode metadata was not attached.");
        Assert(!AmdPm4PacketDecoder.TryGetOpcodeInfo(0xFE, out _),
            "Unknown opcode IDs must remain unclassified.");
    }),
    ("Reject Type-2 packets with non-zero reserved bits", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var result = decoder.Decode(new uint[] { 0x80000001 });
        Assert(!result.IsValid && result.Errors.Count == 1,
            "Type-2 reserved header bits must be zero.");
    })
,
    ("Translate validated guest resources and copies into D3D12 plans", () =>
    {
        var translator = new D3D12GuestCommandTranslator();
        var result = translator.Translate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: 256),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 2, Size: 256),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 1, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopySource),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 2, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopyDestination),
            new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 1, OtherResource: 2, Offset: 16, OtherOffset: 32, Size: 64),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 1),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 2)
        });
        Assert(result.IsValid && result.Commands.Count == 7, "A valid guest stream should produce a D3D12 plan.");
        Assert(result.Commands[2].Kind == D3D12PlannedCommandKind.ResourceBarrier &&
               result.Commands[2].After == D3D12ResourceState.CopySource,
            "The CopySource transition was not mapped to D3D12.");
        Assert(result.Commands[4].Kind == D3D12PlannedCommandKind.CopyBuffer &&
               result.Commands[4].Offset == 16 && result.Commands[4].OtherOffset == 32 &&
               result.Commands[4].Size == 64,
            "Copy offsets and size were not preserved.");
    }),
    ("Map shader read to both D3D12 shader stages", () =>
    {
        Assert(D3D12GuestCommandTranslator.TryMapResourceState(
            GuestGpuResourceState.ShaderRead, out var state),
            "ShaderRead should have a D3D12 state mapping.");
        Assert(state == (D3D12ResourceState.PixelShaderResource | D3D12ResourceState.NonPixelShaderResource),
            "ShaderRead must include pixel and non-pixel shader resource states.");
    }),
    ("Reject invalid guest streams before D3D12 translation", () =>
    {
        var translator = new D3D12GuestCommandTranslator();
        var result = translator.Translate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 404, OtherResource: 405, Size: 4)
        });
        Assert(!result.IsValid && result.Commands.Count == 0 && result.Errors.Count > 0,
            "Invalid handles must not produce a native command plan.");
    })
};

var failures = new List<string>();
foreach (var check in checks)
{
    try
    {
        check.Run();
        Console.WriteLine("[PASS] " + check.Name);
    }
    catch (Exception ex)
    {
        failures.Add(check.Name + ": " + ex.Message);
        Console.WriteLine("[FAIL] " + check.Name + " — " + ex.Message);
    }
}

Console.WriteLine($"ARMY Core smoke tests: {checks.Count - failures.Count}/{checks.Count} passed.");
if (failures.Count > 0) Environment.ExitCode = 1;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "army-core-test-" + Guid.NewGuid().ToString("N"));
    public TemporaryDirectory() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        try { if (Directory.Exists(Path)) Directory.Delete(Path, true); }
        catch { }
    }
}
