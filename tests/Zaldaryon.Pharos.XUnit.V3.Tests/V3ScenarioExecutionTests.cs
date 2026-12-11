using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Xunit;
using Xunit.v3;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.XUnit.V3.Execution;

namespace Zaldaryon.Pharos.XUnit.V3.Tests;

public abstract class SampleV3SmokeTest : ModSmokeTest
{
}

public class V3ScenarioExecutionTests
{
    [Fact]
    [Sandbox(SandboxMode.Report)]
    public void RetryAttemptsUseIndependentSandboxEventSnapshots()
    {
        MethodInfo method = typeof(V3ScenarioExecutionTests).GetMethod(nameof(RetryAttemptsUseIndependentSandboxEventSnapshots))!;
        ScenarioTestInfo retryInfo = new("sandbox retry", typeof(V3ScenarioExecutionTests), method.Name, method);
        Sandbox firstSandbox = new("sandbox retry", SandboxMode.Report, []);
        firstSandbox.Check("testmod", "file write", "/outside/a");
        firstSandbox.Check("testmod", "file write", "/outside/b");

        Assert.Same(firstSandbox, ScenarioTestRunnerV3.CreateAttemptSandbox(retryInfo, 1, firstSandbox));
        Sandbox retrySandbox = ScenarioTestRunnerV3.CreateAttemptSandbox(retryInfo, 2, firstSandbox);
        PharosAssert.SandboxClean(retrySandbox, "testmod");
        retrySandbox.Check("testmod", "file write", "/outside/b");

        ScenarioAttemptEntry first = new(1, "body", "Failed", 1, null, [])
        {
            SandboxEvents = firstSandbox.Events,
        };
        ScenarioAttemptEntry retry = new(2, "body", "Passed", 1, null, [])
        {
            SandboxEvents = retrySandbox.Events,
        };

        Assert.NotSame(firstSandbox, retrySandbox);
        Assert.Equal(new[] { "/outside/a", "/outside/b" }, first.SandboxEvents!.Select(item => item.Target));
        Assert.Equal(new[] { "/outside/b" }, retry.SandboxEvents!.Select(item => item.Target));
        Assert.Equal(new[] { "/outside/a", "/outside/b" }, ScenarioTestRunnerV3.AggregateSandboxEvents([first, retry]).Select(item => item.Target));
    }

    [Fact]
    public async Task ScenarioRunner_RecordsSandboxEventsInTheirOwnRetryAttempts()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-sandbox-retry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxRetryScenario).FullName}.{nameof(SandboxRetryScenario.RecordsScopedEvents)}",
                manifestDirectory);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Passed", root.GetProperty("finalOutcome").GetString());
            Assert.True(root.GetProperty("flaky").GetBoolean());
            JsonElement attempts = root.GetProperty("attemptHistory");
            Assert.Equal(2, attempts.GetArrayLength());
            Assert.Equal(new[] { "/outside/a", "/outside/b" }, attempts[0].GetProperty("sandboxEvents").EnumerateArray()
                .Select(item => item.GetProperty("target").GetString()));
            Assert.Equal(new[] { "/outside/b" }, attempts[1].GetProperty("sandboxEvents").EnumerateArray()
                .Select(item => item.GetProperty("target").GetString()));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_RecordsSandboxEventsWhenRetryConstructorThrows()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-sandbox-constructor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxRetryConstructorFailureScenario).FullName}.{nameof(SandboxRetryConstructorFailureScenario.RecordsScopedEvents)}",
                manifestDirectory);
            Assert.True(exitCode != 0, "The child scenario should fail in its retry constructor. " + output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Failed", root.GetProperty("finalOutcome").GetString());
            JsonElement attempts = root.GetProperty("attemptHistory");
            Assert.Equal(2, attempts.GetArrayLength());
            Assert.Equal("body", attempts[0].GetProperty("phase").GetString());
            Assert.Equal("setup", attempts[1].GetProperty("phase").GetString());
            Assert.Equal("Failed", attempts[1].GetProperty("outcome").GetString());
            Assert.Equal(new[] { "/outside/constructor" }, attempts[1].GetProperty("sandboxEvents").EnumerateArray()
                .Select(item => item.GetProperty("target").GetString()));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_InitializesAndDisposesAsyncRetryInstancesInsideTheirSandbox()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-sandbox-lifetime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxRetryAsyncLifetimeScenario).FullName}.{nameof(SandboxRetryAsyncLifetimeScenario.RecordsScopedEvents)}",
                manifestDirectory);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement attempts = manifest.RootElement.GetProperty("attemptHistory");
            Assert.Equal(2, attempts.GetArrayLength());
            Assert.Equal(new[] { "/outside/async-initialize", "/outside/async-body", "/outside/async-dispose" },
                attempts[1].GetProperty("sandboxEvents").EnumerateArray().Select(item => item.GetProperty("target").GetString()));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunnerDisposesSyncRetryInstancesInsideTheirSandbox()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-sandbox-dispose-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxRetryDisposableScenario).FullName}.{nameof(SandboxRetryDisposableScenario.RecordsScopedEvents)}",
                manifestDirectory);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement attempts = manifest.RootElement.GetProperty("attemptHistory");
            Assert.Equal(2, attempts.GetArrayLength());
            Assert.Equal(new[] { "/outside/sync-body", "/outside/sync-dispose" },
                attempts[1].GetProperty("sandboxEvents").EnumerateArray().Select(item => item.GetProperty("target").GetString()));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunnerDoesNotRetryAfterRetryInstanceTeardownFails()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-sandbox-teardown-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxRetryTeardownFailureScenario).FullName}.{nameof(SandboxRetryTeardownFailureScenario.RecordsScopedEvents)}",
                manifestDirectory);
            Assert.True(exitCode != 0, "The child scenario should fail during retry teardown. " + output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Failed", root.GetProperty("finalOutcome").GetString());
            JsonElement attempts = root.GetProperty("attemptHistory");
            Assert.Equal(2, attempts.GetArrayLength());
            Assert.Equal("body", attempts[0].GetProperty("phase").GetString());
            Assert.Equal("teardown", attempts[1].GetProperty("phase").GetString());
            Assert.Equal("Failed", attempts[1].GetProperty("outcome").GetString());
            Assert.Equal(new[] { "/outside/teardown-failure" }, attempts[1].GetProperty("sandboxEvents").EnumerateArray()
                .Select(item => item.GetProperty("target").GetString()));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_RecordsExplicitGateSkips()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-explicit-skip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxExplicitSkipScenario).FullName}.{nameof(SandboxExplicitSkipScenario.ShouldNotRun)}",
                manifestDirectory, runPharosExplicit: false);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Skipped", root.GetProperty("finalOutcome").GetString());
            JsonElement attempt = Assert.Single(root.GetProperty("attemptHistory").EnumerateArray());
            Assert.Equal("Skipped", attempt.GetProperty("outcome").GetString());
            Assert.False(attempt.TryGetProperty("failure", out _));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_RecordsDynamicSkips()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-dynamic-skip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxDynamicSkipScenario).FullName}.{nameof(SandboxDynamicSkipScenario.ShouldSkip)}",
                manifestDirectory);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Skipped", root.GetProperty("finalOutcome").GetString());
            JsonElement attempt = Assert.Single(root.GetProperty("attemptHistory").EnumerateArray());
            Assert.Equal("Skipped", attempt.GetProperty("outcome").GetString());
            Assert.False(attempt.TryGetProperty("failure", out _));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_RecordsFirstInstanceDisposalFailureAsTeardown()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-first-teardown-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxFirstInstanceTeardownFailureScenario).FullName}.{nameof(SandboxFirstInstanceTeardownFailureScenario.PassesBody)}",
                manifestDirectory);
            Assert.True(exitCode != 0, "The child scenario should fail during first-instance disposal. " + output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Failed", root.GetProperty("finalOutcome").GetString());
            JsonElement attempt = Assert.Single(root.GetProperty("attemptHistory").EnumerateArray());
            Assert.Equal("teardown", attempt.GetProperty("phase").GetString());
            Assert.Equal("Failed", attempt.GetProperty("outcome").GetString());
            Assert.Contains("First instance disposal fails intentionally", attempt.GetProperty("failure").GetString());
            Assert.Equal(new[] { "/outside/first-instance-body", "/outside/first-instance-dispose" }, attempt.GetProperty("sandboxEvents").EnumerateArray()
                .Select(item => item.GetProperty("target").GetString()));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_RecordsDisposalSkipFromFirstInstance()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-first-teardown-skip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxFirstInstanceTeardownSkipScenario).FullName}.{nameof(SandboxFirstInstanceTeardownSkipScenario.PassesBody)}",
                manifestDirectory);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Skipped", root.GetProperty("finalOutcome").GetString());
            JsonElement attempt = Assert.Single(root.GetProperty("attemptHistory").EnumerateArray());
            Assert.Equal("teardown", attempt.GetProperty("phase").GetString());
            Assert.Equal("Skipped", attempt.GetProperty("outcome").GetString());
            Assert.False(attempt.TryGetProperty("failure", out _));
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_FailsWhenRetrySkipTeardownAlsoFails()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-retry-skip-teardown-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(SandboxRetrySkipTeardownFailureScenario).FullName}.{nameof(SandboxRetrySkipTeardownFailureScenario.RecordsScopedEvents)}",
                manifestDirectory);
            Assert.True(exitCode != 0, "The child scenario should fail after skip teardown fails. " + output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal("Failed", root.GetProperty("finalOutcome").GetString());
            JsonElement attempts = root.GetProperty("attemptHistory");
            Assert.Equal(2, attempts.GetArrayLength());
            Assert.Equal("Failed", attempts[0].GetProperty("outcome").GetString());
            Assert.Equal("teardown", attempts[1].GetProperty("phase").GetString());
            Assert.Equal("Failed", attempts[1].GetProperty("outcome").GetString());
            Assert.Contains("Retry instance disposal fails after skip", attempts[1].GetProperty("failure").GetString());
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_WritesTheLastAttemptsMetricsAndTheConfiguration()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-metrics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(MetricsRetryScenario).FullName}.{nameof(MetricsRetryScenario.RecordsMetrics)}",
                manifestDirectory);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;
            Assert.Equal(2, root.GetProperty("metrics").GetProperty("attempt").GetProperty("value").GetDouble());
            Assert.Equal("on", root.GetProperty("configuration").GetProperty("variant").GetString());
            Assert.Equal("2", root.GetProperty("configuration").GetProperty("attempt").GetString());
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ScenarioRunner_NamesAnInheritedScenarioAfterTheClassThatRunsIt()
    {
        string manifestDirectory = Path.Combine(Path.GetTempPath(), "pharos-v3-inherited-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manifestDirectory);
        try
        {
            (int exitCode, string output) = await RunIsolatedScenario(
                $"{typeof(InheritedRetryScenario).FullName}.{nameof(InheritedRetryScenario.PassesOnTheSecondAttempt)}",
                manifestDirectory);
            Assert.True(exitCode == 0, output);

            string manifestPath = Assert.Single(Directory.GetFiles(manifestDirectory, "*.json"));
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            Assert.Equal($"{typeof(InheritedRetryScenario).FullName}.{nameof(InheritedRetryScenario.PassesOnTheSecondAttempt)}",
                manifest.RootElement.GetProperty("fullyQualifiedName").GetString());
        }
        finally
        {
            Directory.Delete(manifestDirectory, recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunIsolatedScenario(
        string testFilter,
        string manifestDirectory,
        bool runPharosExplicit = true)
    {
        string executable = Path.Combine(AppContext.BaseDirectory,
            OperatingSystem.IsWindows() ? "Zaldaryon.Pharos.XUnit.V3.Tests.exe" : "Zaldaryon.Pharos.XUnit.V3.Tests");
        if (!File.Exists(executable)) throw new FileNotFoundException("Could not find the xUnit v3 test runner.", executable);
        ProcessStartInfo start = new(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-method");
        start.ArgumentList.Add(testFilter);
        start.ArgumentList.Add("-explicit");
        start.ArgumentList.Add("on");
        start.ArgumentList.Add("-noLogo");
        start.Environment[ScenarioAttemptManifestWriter.DirectoryVariable] = manifestDirectory;
        start.Environment[ScenarioGate.RunExplicitVariable] = runPharosExplicit ? "1" : "0";
        using Process child = Process.Start(start) ?? throw new InvalidOperationException("Could not start the isolated xUnit v3 scenario.");
        Task<string> standardOutput = child.StandardOutput.ReadToEndAsync();
        Task<string> standardError = child.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
        try
        {
            await child.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            throw new TimeoutException("The isolated xUnit v3 scenario did not finish within two minutes.");
        }

        return (child.ExitCode, (await standardOutput) + (await standardError));
    }

    [Fact]
    public void ModSmokeTest_InheritsFromModSmokeTestBase()
    {
        Assert.True(typeof(ModSmokeTestBase).IsAssignableFrom(typeof(SampleV3SmokeTest)));
        var method = typeof(SampleV3SmokeTest).GetMethod("ModBootsJoinsAndPlays");
        Assert.NotNull(method);
        var attr = method.GetCustomAttributes(typeof(ClientServerScenarioAttribute), inherit: true);
        Assert.NotEmpty(attr);
    }

    [Fact]
    public void NativeSkip_TriggersSkipException()
    {
        var ex = Record.Exception(() => Assert.Skip("Test skip reason"));
        Assert.NotNull(ex);
        Assert.Equal("SkipException", ex.GetType().Name);
        Assert.Equal("Test skip reason", ex.Message);
    }

    [Fact]
    public void TestContext_AllowsAttachments()
    {
        Assert.NotNull(TestContext.Current);
        TestContext.Current.AddAttachment("test-note.txt", "Sample note content");
        Assert.True(TestContext.Current!.Attachments?.ContainsKey("test-note.txt") == true);
    }

    [GameVersionFact("0.0.1")]
    public void GameVersionFact_SkipsOnUnmatchedVersion()
    {
        Assert.Fail("This test should be skipped by GameVersionGate.");
    }
}

public sealed class SandboxExplicitSkipScenario
{
    [ServerScenario(Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void ShouldNotRun() => Assert.Fail("The explicit gate did not skip the scenario.");
}

public sealed class SandboxDynamicSkipScenario
{
    [ServerScenario(Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void ShouldSkip() => PharosAssert.Skip("Skip requested by the scenario body.");
}

public sealed class SandboxFirstInstanceTeardownFailureScenario : Xunit.IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/first-instance-dispose");
        throw new InvalidOperationException("First instance disposal fails intentionally.");
    }

    [ServerScenario(Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void PassesBody() => ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/first-instance-body");
}

public sealed class SandboxFirstInstanceTeardownSkipScenario : Xunit.IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => throw new ScenarioSkipException("First instance disposal requested a skip.");

    [ServerScenario(Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void PassesBody() => ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/first-instance-skip-body");
}

public sealed class SandboxRetrySkipTeardownFailureScenario : Xunit.IAsyncLifetime
{
    private static int s_constructions;
    private static int s_attempts;
    private readonly int _instanceNumber = Interlocked.Increment(ref s_constructions);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        if (_instanceNumber != 2) return ValueTask.CompletedTask;

        ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/retry-skip-dispose");
        throw new InvalidOperationException("Retry instance disposal fails after skip.");
    }

    [ServerScenario(Attempts = 3, Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void RecordsScopedEvents()
    {
        if (Interlocked.Increment(ref s_attempts) == 1)
            throw new InvalidOperationException("First retry attempt fails intentionally.");

        PharosAssert.Skip("Second retry attempt skips intentionally.");
    }
}

public abstract class InheritedRetryScenarioBase
{
    private static int s_attempts;

    [ServerScenario(Attempts = 2, Explicit = true)]
    public void PassesOnTheSecondAttempt()
    {
        Assert.Equal(typeof(InheritedRetryScenario), ScenarioTestInfo.Current!.TestClass);
        if (Interlocked.Increment(ref s_attempts) == 1) throw new InvalidOperationException("First retry attempt fails intentionally.");
    }
}

public sealed class InheritedRetryScenario : InheritedRetryScenarioBase;

public sealed class MetricsRetryScenario : Xunit.IAsyncLifetime
{
    private static int s_attempts;

    // As a scenario base does when it resolves a variant while it boots.
    public ValueTask InitializeAsync()
    {
        ScenarioAttemptState.Current?.SetConfiguration(new Dictionary<string, string> { ["variant"] = "on" });
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [ServerScenario(Attempts = 2, Explicit = true)]
    public void RecordsMetrics()
    {
        int attempt = Interlocked.Increment(ref s_attempts);
        ScenarioAttemptState state = ScenarioAttemptState.Current!;
        state.SetMetrics(new Dictionary<string, MetricSummary>
        {
            ["attempt"] = new() { Unit = "count", Direction = "neutral", Clock = "exact", Value = attempt },
        });
        state.SetConfiguration(new Dictionary<string, string> { ["attempt"] = attempt.ToString() });
        if (attempt == 1) throw new InvalidOperationException("First retry attempt fails intentionally.");
    }
}

public sealed class SandboxRetryScenario
{
    private static int s_attempts;

    [ServerScenario(Attempts = 2, Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void RecordsScopedEvents()
    {
        int attempt = Interlocked.Increment(ref s_attempts);
        Sandbox sandbox = ScenarioTestInfo.Current?.Sandbox
            ?? throw new InvalidOperationException("The xUnit v3 sandbox was not assigned before the scenario body.");
        if (attempt == 2) PharosAssert.SandboxClean(sandbox, "retrytestmod");

        if (attempt == 1)
        {
            sandbox.Check("retrytestmod", "file write", "/outside/a");
            sandbox.Check("retrytestmod", "file write", "/outside/b");
            throw new InvalidOperationException("First retry attempt fails intentionally.");
        }

        sandbox.Check("retrytestmod", "file write", "/outside/b");
    }
}

public sealed class SandboxRetryConstructorFailureScenario
{
    private static int s_constructions;

    public SandboxRetryConstructorFailureScenario()
    {
        if (Interlocked.Increment(ref s_constructions) != 2) return;

        Sandbox sandbox = ScenarioTestInfo.Current?.Sandbox
            ?? throw new InvalidOperationException("The retry constructor did not receive its attempt sandbox.");
        sandbox.Check("retrytestmod", "file write", "/outside/constructor");
        throw new InvalidOperationException("Retry constructor fails intentionally.");
    }

    [ServerScenario(Attempts = 2, Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void RecordsScopedEvents()
    {
        ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/first-attempt");
        throw new InvalidOperationException("First body attempt fails intentionally.");
    }
}

public sealed class SandboxRetryAsyncLifetimeScenario : Xunit.IAsyncLifetime
{
    private static int s_constructions;
    private static int s_attempts;
    private readonly int _instanceNumber = Interlocked.Increment(ref s_constructions);

    public ValueTask InitializeAsync()
    {
        if (_instanceNumber == 2)
            ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/async-initialize");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        if (_instanceNumber == 2)
            ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/async-dispose");
        return ValueTask.CompletedTask;
    }

    [ServerScenario(Attempts = 2, Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void RecordsScopedEvents()
    {
        int attempt = Interlocked.Increment(ref s_attempts);
        Sandbox sandbox = ScenarioTestInfo.Current?.Sandbox
            ?? throw new InvalidOperationException("The retry instance did not receive its attempt sandbox.");
        if (attempt == 1)
        {
            throw new InvalidOperationException("First body attempt fails intentionally.");
        }

        Assert.Contains(sandbox.Events, item => item.Target == "/outside/async-initialize");
        sandbox.Check("retrytestmod", "file write", "/outside/async-body");
    }
}

public sealed class SandboxRetryDisposableScenario : IDisposable
{
    private static int s_constructions;
    private static int s_attempts;
    private readonly int _instanceNumber = Interlocked.Increment(ref s_constructions);

    public void Dispose()
    {
        if (_instanceNumber == 2)
            ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/sync-dispose");
    }

    [ServerScenario(Attempts = 2, Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void RecordsScopedEvents()
    {
        if (Interlocked.Increment(ref s_attempts) == 1)
            throw new InvalidOperationException("First body attempt fails intentionally.");

        ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/sync-body");
    }
}

public sealed class SandboxRetryTeardownFailureScenario : Xunit.IAsyncLifetime
{
    private static int s_constructions;
    private static int s_attempts;
    private readonly int _instanceNumber = Interlocked.Increment(ref s_constructions);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        if (_instanceNumber != 2) return ValueTask.CompletedTask;

        ScenarioTestInfo.Current?.Sandbox?.Check("retrytestmod", "file write", "/outside/teardown-failure");
        throw new InvalidOperationException("Retry teardown fails intentionally.");
    }

    [ServerScenario(Attempts = 3, Explicit = true)]
    [Sandbox(SandboxMode.Report)]
    public void RecordsScopedEvents()
    {
        if (Interlocked.Increment(ref s_attempts) == 1)
            throw new InvalidOperationException("First body attempt fails intentionally.");
    }
}
