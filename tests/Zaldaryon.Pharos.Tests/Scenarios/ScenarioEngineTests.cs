using System.Diagnostics;
using System.Text.Json;
using Zaldaryon.Pharos.Scenarios;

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
        // The engine pumps the body on the calling thread: the cancellation is armed before the call.
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(200));
        Bodies.SawCancellation = false;
        Stopwatch watch = Stopwatch.StartNew();
        ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(Request(nameof(Bodies.WaitsForCancellation)) with
        {
            TimeoutMs = 120_000,
            CancellationToken = cancel.Token,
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

    private static ScenarioExecutionRequest Request(string method) => new()
    {
        DisplayName = method + " display",
        TestClass = typeof(Bodies),
        Method = typeof(Bodies).GetMethod(method)!,
        TimeoutMs = 30_000,
    };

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
