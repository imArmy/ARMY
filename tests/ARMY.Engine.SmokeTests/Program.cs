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
