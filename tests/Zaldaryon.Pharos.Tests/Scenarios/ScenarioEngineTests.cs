using System.Diagnostics;
using System.Text.Json;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Scenarios;

/// <summary>
/// The framework-neutral engine that the NUnit, MSTest and TUnit adapters hand each scenario to,
/// checked without booting the game: its bodies are plain methods.
/// </summary>
public sealed class ScenarioEngineTests
{
    [Fact]
    public async Task AttemptManifest_NamesTheAssemblyAsPharosRunReadsIt()
    {
        string directory = Directory.CreateTempSubdirectory("pharos-engine-").FullName;
        string? previous = ScenarioAttemptManifestWriter.DirectoryOverride;
        try
        {
            ScenarioAttemptManifestWriter.DirectoryOverride = directory;
            ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(Request(nameof(Bodies.Passes)) with
            {
                FullyQualifiedName = "Some.Fixture.Passes(1,\"a\")",
            });

            Assert.Equal(ScenarioOutcome.Passed, result.Outcome);
            using JsonDocument fragment = JsonDocument.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(directory, "*.json"))));
            // pharos run drops every fragment whose assembly is not the full name of the one it ran.
            Assert.Equal(typeof(Bodies).Assembly.FullName, fragment.RootElement.GetProperty("assembly").GetString());
            Assert.Equal("Some.Fixture.Passes(1,\"a\")", fragment.RootElement.GetProperty("fullyQualifiedName").GetString());
            Assert.Equal("Passes display", fragment.RootElement.GetProperty("displayName").GetString());
        }
        finally
        {
            ScenarioAttemptManifestWriter.DirectoryOverride = previous;
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AttemptManifest_DefaultsToTheClassAndMethod()
    {
        string directory = Directory.CreateTempSubdirectory("pharos-engine-").FullName;
        string? previous = ScenarioAttemptManifestWriter.DirectoryOverride;
        try
        {
            ScenarioAttemptManifestWriter.DirectoryOverride = directory;
            await ScenarioEngine.ExecuteAsync(Request(nameof(Bodies.Passes)));

            using JsonDocument fragment = JsonDocument.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(directory, "*.json"))));
            Assert.Equal($"{typeof(Bodies).FullName}.{nameof(Bodies.Passes)}", fragment.RootElement.GetProperty("fullyQualifiedName").GetString());
        }
        finally
        {
            ScenarioAttemptManifestWriter.DirectoryOverride = previous;
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CancellingTheRequest_ReachesTheBodyAndStopsItsWatchdog()
    {
        using CancellationTokenSource cancel = new();
        Bodies.SawCancellation = false;
        Stopwatch watch = Stopwatch.StartNew();
        ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(Request(nameof(Bodies.WaitsForCancellation)) with
        {
            TimeoutMs = 120_000,
            CancellationToken = cancel.Token,
            BodyInvoker = instance =>
            {
                // Cancel only after the body has registered its wait. A timer armed before
                // execution depends on runner scheduling and can cancel before the body starts.
                Task body = ((Bodies)instance).WaitsForCancellation();
                cancel.Cancel();
                return body;
            },
        });

        // Before the request's token reached the body, it waited for the two-minute watchdog.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"The run took {watch.Elapsed}.");
        Assert.True(Bodies.SawCancellation);
        Assert.Equal(ScenarioOutcome.Failed, result.Outcome);
        Assert.IsType<ScenarioTimeoutException>(result.Exception);
    }

    [Fact]
    public async Task ScenarioTestInfo_CarriesTheRequestToken()
    {
        using CancellationTokenSource cancel = new();
        Bodies.SeenToken = default;
        await ScenarioEngine.ExecuteAsync(Request(nameof(Bodies.RecordsToken)) with { CancellationToken = cancel.Token });

        Assert.Equal(cancel.Token, Bodies.SeenToken);
    }

    [Fact]
    public async Task ABodySkip_IsASkippedResultWithItsReason()
    {
        ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(Request(nameof(Bodies.Skips)));

        Assert.Equal(ScenarioOutcome.Skipped, result.Outcome);
        Assert.Equal("not today", result.SkipReason);
    }

    [Fact]
    public async Task AFailingBody_IsAFailedResultWithItsException()
    {
        ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(Request(nameof(Bodies.Fails)));

        Assert.Equal(ScenarioOutcome.Failed, result.Outcome);
        Assert.Equal("boom", result.Exception?.Message);
        Assert.Single(result.AttemptHistory);
    }

    [Fact]
    public async Task AFailureWithDetails_IsRetried_AndTheRetryCanPass()
    {
        // The failure details wrap the body's failure: they take its place, so the attempt is
        // still a retryable body failure and not a teardown failure on top of it.
        Retried.Attempts = 0;
        ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(new ScenarioExecutionRequest
        {
            DisplayName = "retried",
            TestClass = typeof(Retried),
            Method = typeof(Retried).GetMethod(nameof(Retried.FailsOnce))!,
            TimeoutMs = 30_000,
        });

        Assert.Equal(ScenarioOutcome.Passed, result.Outcome);
        Assert.Equal(2, Retried.Attempts);
        Assert.Equal(["Failed", "Passed"], result.AttemptHistory.Select(attempt => attempt.Outcome));
        Assert.Equal("body", result.AttemptHistory[0].Phase);
        Assert.Contains("details of the first attempt", result.AttemptHistory[0].Failure, StringComparison.Ordinal);
        Assert.DoesNotContain("AggregateException", result.AttemptHistory[0].Failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailureWithDetails_IsReportedOnce()
    {
        Retried.Attempts = 0;
        ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(new ScenarioExecutionRequest
        {
            DisplayName = "fails",
            TestClass = typeof(Retried),
            Method = typeof(Retried).GetMethod(nameof(Retried.AlwaysFails))!,
            TimeoutMs = 30_000,
        });

        Assert.Equal(ScenarioOutcome.Failed, result.Outcome);
        ScenarioFailedException failure = Assert.IsType<ScenarioFailedException>(result.Exception);
        // The details describe the test's exception, not the reflection call that carried it.
        Assert.IsType<InvalidOperationException>(failure.Failure);
        Assert.StartsWith("System.InvalidOperationException: always", failure.Message, StringComparison.Ordinal);
    }

    private static ScenarioExecutionRequest Request(string method) => new()
    {
        DisplayName = method + " display",
        TestClass = typeof(Bodies),
        Method = typeof(Bodies).GetMethod(method)!,
        TimeoutMs = 30_000,
    };

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class TwoAttemptsAttribute : Attribute
    {
        public int Attempts => 2;

        public int RequiredSuccesses => 1;
    }

    /// <summary>A scenario whose lifecycle saves failure details, as the scenario base classes do.</summary>
    public sealed class Retried : IScenarioLifecycle
    {
        public static int Attempts;

        public global::Zaldaryon.Pharos.Server.EmbeddedServerHost? FixtureServer => null;

        [TwoAttempts]
        public void FailsOnce()
        {
            if (Interlocked.Increment(ref Attempts) == 1) throw new InvalidOperationException("the first attempt fails");
        }

        public void AlwaysFails() => throw new InvalidOperationException("always");

        public Task InitializeAsync() => Task.CompletedTask;

        public void BeforeBody()
        {
        }

        public Task ApplyEnvironmentsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task CleanupEnvironmentsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void CheckLoggedErrors()
        {
        }

        public void BodyTimedOut(bool stillRunning)
        {
        }

        public string? CaptureFailure(ScenarioTestInfo test, Exception exception, bool timedOut) => "details of the first attempt";

        public Task DisposeAsync() => Task.CompletedTask;
    }

    public sealed class Bodies
    {
        public static volatile bool SawCancellation;
        public static CancellationToken SeenToken;

        public void Passes()
        {
        }

        public void Fails() => throw new InvalidOperationException("boom");

        public void Skips() => throw new ScenarioSkipException("not today");

        public void RecordsToken() => SeenToken = ScenarioTestInfo.Current!.CancellationToken;

        public async Task WaitsForCancellation()
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ScenarioTestInfo.Current!.CancellationToken);
            }
            catch (OperationCanceledException)
            {
                SawCancellation = true;
                throw;
            }
        }
    }
}
