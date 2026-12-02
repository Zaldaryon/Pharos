using System.Text.Json;
using Vintagestory.API.Common;
using Xunit;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.XUnit;

namespace Zaldaryon.Pharos.Tests.Scenarios;

[Collection(FailureArtifactCollection.Name)]
public sealed class PropertyTestingTests : IDisposable
{
    private readonly string _artifactRoot = Path.Combine(Path.GetTempPath(), "pharos-property-artifacts-" + Guid.NewGuid().ToString("N")[..8]);

    public PropertyTestingTests() => FailureArtifactWriter.RootOverride = _artifactRoot;

    public void Dispose()
    {
        FailureArtifactWriter.RootOverride = null;
        if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true);
    }

    [Fact]
    public void PropertyRandom_AndTrialSeeds_AreDeterministicAndSeparated()
    {
        PropertyRandom left = new(12345);
        PropertyRandom right = new(12345);
        int[] first = Enumerable.Range(0, 20).Select(_ => left.NextInt32(int.MinValue, int.MaxValue)).ToArray();
        int[] second = Enumerable.Range(0, 20).Select(_ => right.NextInt32(int.MinValue, int.MaxValue)).ToArray();

        Assert.Equal(first, second);
        Assert.Equal(
            PropertyTestRunner.DeriveTrialSeed(12345, "inventory", 4),
            PropertyTestRunner.DeriveTrialSeed(12345, "inventory", 4));
        Assert.NotEqual(PropertyTestRunner.DeriveTrialSeed(12345, "inventory", 4), PropertyTestRunner.DeriveTrialSeed(12345, "inventory", 5));
        Assert.NotEqual(PropertyTestRunner.DeriveTrialSeed(12345, "inventory", 4), PropertyTestRunner.DeriveTrialSeed(12345, "packet", 4));
    }

    [Fact]
    public async Task PropertyRunner_RepeatsTheSameTrialsForTheSameSeed()
    {
        PropertyTestRunner runner = Runner();
        Gen<int> values = Gen.Int32(-100, 100);
        PropertyTestOptions options = new() { Seed = 8123, Trials = 40, MaxSize = 100, RecordState = false };
        List<int> first = [];
        List<int> second = [];

        PropertyTestReport firstRun = await runner.RunAsync("stable-sequence", values, (value, _) => { first.Add(value); return Task.CompletedTask; }, options, default);
        PropertyTestReport secondRun = await runner.RunAsync("stable-sequence", values, (value, _) => { second.Add(value); return Task.CompletedTask; }, options, default);

        Assert.Equal(first, second);
        Assert.Equal(options.Trials, firstRun.TrialsCompleted);
        Assert.False(firstRun.Replayed);
        Assert.Equal(firstRun.Seed, secondRun.Seed);
    }

    [Fact]
    public async Task PropertyRunner_ShrinksToAOneMinimalFailingValue_AndHonorsTheBudget()
    {
        PropertyTestRunner runner = Runner();
        List<int> resetSeeds = [];
        Gen<int> chain = Gen<int>.Create(
            "test-shrink-chain:v1",
            (_, _) => 3,
            value => value switch { 3 => [2, 1], 2 => [1], _ => [] },
            PropertyValueCodec<int>.Json());
        PropertyTestFailedException failure = await Assert.ThrowsAsync<PropertyTestFailedException>(() => runner.RunAsync(
            "always-fails",
            chain,
            (_, _) => Task.FromException(new InvalidOperationException("expected failure")),
            new PropertyTestOptions
            {
                Seed = 9,
                Trials = 1,
                MaxShrinkAttempts = 20,
                RecordState = false,
                ResetAsync = (trialSeed, _) => { resetSeeds.Add(trialSeed); return Task.CompletedTask; },
            },
            default));

        Assert.Equal(1, failure.Replay.MinimizedCase.GetInt32());
        Assert.True(failure.Replay.LocallyMinimal);
        Assert.Equal(2, failure.Replay.ShrinkPath.Count);
        Assert.Equal(3, failure.Replay.OriginalCase.GetInt32());
        Assert.Equal(3, resetSeeds.Count);
        Assert.All(resetSeeds, seed => Assert.Equal(failure.Replay.TrialSeed, seed));

        PropertyTestFailedException limited = await Assert.ThrowsAsync<PropertyTestFailedException>(() => runner.RunAsync(
            "budget-limited",
            chain,
            (_, _) => Task.FromException(new InvalidOperationException("expected failure")),
            new PropertyTestOptions { Seed = 9, Trials = 1, MaxShrinkAttempts = 1, RecordState = false },
            default));
        Assert.Equal(2, limited.Replay.MinimizedCase.GetInt32());
        Assert.False(limited.Replay.LocallyMinimal);
        Assert.Equal(1, limited.Replay.ShrinkAttempts);
    }

    [Fact]
    public async Task PropertyRunner_BoundsDuplicateCandidatesFromACustomShrinker()
    {
        int yielded = 0;
        IEnumerable<int> Repeated(int value)
        {
            while (true)
            {
                yielded++;
                yield return value;
            }
        }

        Gen<int> generator = Gen<int>.Create("duplicate-shrinker:v1", (_, _) => 3, Repeated, PropertyValueCodec<int>.Json());
        PropertyTestFailedException failure = await Assert.ThrowsAsync<PropertyTestFailedException>(() => Runner().RunAsync(
            "duplicate-shrinker",
            generator,
            (_, _) => Task.FromException(new InvalidOperationException("always fails")),
            new PropertyTestOptions { Seed = 1, Trials = 1, MaxShrinkAttempts = 7, RecordState = false },
            default));

        Assert.Equal(7, yielded);
        Assert.Equal(7, failure.Replay.ShrinkAttempts);
        Assert.False(failure.Replay.LocallyMinimal);
        Assert.Empty(failure.Replay.ShrinkPath);

        yielded = 0;
        Assert.Empty(generator.Shrink(3, maxCandidates: 5));
        Assert.Equal(5, yielded);
    }

    [Fact]
    public async Task PropertyRunner_ReplayEvaluatesTheStoredMinimizedInputDirectly()
    {
        int currentGameSeed = 0;
        PropertyTestRunner runner = new(null!, () => new PropertyReplayEnvironment(
            "test", "test", "seed", "flat", "creative", new string('0', 64), currentGameSeed, 50));
        int generated = 0;
        Gen<int> generator = Gen<int>.Create(
            "replay-direct:v1",
            (_, _) => { generated++; return 3; },
            value => value switch { 3 => [2], 2 => [1], _ => [] },
            PropertyValueCodec<int>.Json());
        PropertyTestFailedException failure = await Assert.ThrowsAsync<PropertyTestFailedException>(() => runner.RunAsync(
            "replay-direct",
            generator,
            (_, _) =>
            {
                currentGameSeed = 44;
                return Task.FromException(new InvalidOperationException("first run fails"));
            },
            new PropertyTestOptions
            {
                Seed = 5,
                Trials = 1,
                RecordState = false,
                ResetAsync = (_, _) => { currentGameSeed = 0; return Task.CompletedTask; },
            },
            default));
        Assert.Equal(1, generated);
        Assert.Equal(0, failure.Replay.Environment.GameRandomSeed);

        int? replayInput = null;
        PropertyTestRunner mismatchedGameSeed = new(null!, () => new PropertyReplayEnvironment(
            "test", "test", "seed", "flat", "creative", new string('0', 64), 91, 50));
        await Assert.ThrowsAsync<InvalidOperationException>(() => mismatchedGameSeed.RunAsync(
            "replay-direct",
            generator,
            (value, _) => { replayInput = value; return Task.CompletedTask; },
            new PropertyTestOptions { Replay = failure.Replay, RecordState = false },
            default));

        PropertyTestReport report = await mismatchedGameSeed.RunAsync(
            "replay-direct",
            generator,
            (value, _) => { replayInput = value; return Task.CompletedTask; },
            new PropertyTestOptions { Replay = failure.Replay, AllowEnvironmentMismatch = true, RecordState = false },
            default);

        Assert.Equal(1, replayInput);
        Assert.Equal(1, generated);
        Assert.True(report.Replayed);

        currentGameSeed = 91;
        int? resetSeed = null;
        PropertyTestRunner resetAwareEnvironment = new(null!, () => new PropertyReplayEnvironment(
            "test", "test", "seed", "flat", "creative", new string('0', 64), currentGameSeed, 50));
        report = await resetAwareEnvironment.RunAsync(
            "replay-direct",
            generator,
            (value, _) => { replayInput = value; return Task.CompletedTask; },
            new PropertyTestOptions
            {
                Replay = failure.Replay,
                RecordState = false,
                ResetAsync = (trialSeed, _) =>
                {
                    resetSeed = trialSeed;
                    currentGameSeed = failure.Replay.Environment.GameRandomSeed ?? -1;
                    return Task.CompletedTask;
                },
            },
            default);

        Assert.Equal(failure.Replay.TrialSeed, resetSeed);
        Assert.Equal(1, replayInput);
        Assert.True(report.Replayed);
    }

    [Fact]
    public async Task PropertyReplay_RoundTripsRunnerFailureAndFailureArtifactWriterAddsSidecar()
    {
        Gen<int> values = Gen<int>.Create("artifact-v1", (_, _) => 7, value => value switch { 7 => [3], 3 => [1], _ => [] }, PropertyValueCodec<int>.Json());
        PropertyTestFailedException propertyFailure = await Assert.ThrowsAsync<PropertyTestFailedException>(() => Runner().RunAsync(
            "artifact-property",
            values,
            (_, _) => Task.FromException(new InvalidOperationException("minimized failure")),
            new PropertyTestOptions { Seed = 1234, Trials = 10, MaxSize = 20, MaxShrinkAttempts = 50, RecordState = false },
            default));
        PropertyReplay replay = propertyFailure.Replay;
        PropertyReplay parsed = PropertyReplay.Parse(replay.ToJson());
        Assert.Equal(replay.GeneratorId, parsed.GeneratorId);
        Assert.Equal(replay.MinimizedCase.GetRawText(), parsed.MinimizedCase.GetRawText());
        Assert.Equal(replay.ShrinkPath.Select(item => item.GetRawText()), parsed.ShrinkPath.Select(item => item.GetRawText()));
        Assert.Equal(replay.Environment, parsed.Environment);

        FailureReport report = FailureArtifactWriter.Write(new ScenarioFailure
        {
            DisplayName = "PropertyTestingTests.PropertyFailure",
            TestClass = typeof(PropertyTestingTests),
            MethodName = "PropertyFailure",
            Exception = new InvalidOperationException("wrapper", propertyFailure),
        });

        Assert.Contains("property-replay.json", report.Files);
        PropertyReplay saved = PropertyReplay.Load(Path.Combine(report.Directory, "property-replay.json"));
        Assert.Equal(1, saved.MinimizedCase.GetInt32());
        Assert.Equal(1234, saved.Seed);
    }

    [Fact]
    public void PacketPayload_UsesBoundedBase64ReplayValues()
    {
        Gen<byte[]> payloads = Gen.PacketPayload(128);
        byte[] generated = payloads.Generate(new PropertyRandom(24), size: 100);
        string json = payloads.Serialize(generated);

        Assert.Equal(Convert.ToBase64String(generated), JsonSerializer.Deserialize<string>(json));
        Assert.Equal(generated, payloads.Deserialize(json));
        Assert.Throws<JsonException>(() => payloads.Deserialize(JsonSerializer.Serialize(Convert.ToBase64String(new byte[129]))));
    }

    [Fact]
    public void InventorySlice_ShrinksStartSlotTowardZeroWithoutShiftingItsContents()
    {
        Gen<ItemStack> unusedItems = Gen<ItemStack>.Create(
            "unused-item-for-inventory-slice:v1",
            (_, _) => throw new InvalidOperationException("No item is generated for this empty-slice test."),
            _ => [],
            new PropertyValueCodec<ItemStack>(
                _ => throw new InvalidOperationException("No item is serialized for this empty-slice test."),
                _ => throw new InvalidOperationException("No item is deserialized for this empty-slice test.")));
        Gen<InventorySlice> generator = Gen.InventorySlice(unusedItems, maxSlots: 4, maxStartSlot: 8);
        InventorySlice input = new(8, Array.Empty<ItemStack?>());

        Assert.Contains(generator.Shrink(input), candidate => candidate.StartSlot == 0);
    }

    [Fact]
    public async Task PropertyRunner_PropagatesCancellationInsteadOfShrinkingIt()
    {
        PropertyTestRunner runner = Runner();
        using CancellationTokenSource cancellation = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(
            "cancelled",
            Gen.Boolean(),
            (_, _) => { cancellation.Cancel(); return Task.FromCanceled(cancellation.Token); },
            new PropertyTestOptions { Seed = 7, Trials = 5, RecordState = false },
            cancellation.Token));
    }

    private PropertyTestRunner Runner() => new(null!, () => new PropertyReplayEnvironment(
        "test", "test", "seed", "flat", "creative", new string('0', 64), 0, 50));

}
