using System.Text.Json;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Tests.XUnit;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(seed: 420, playStyle: "creativebuilding", worldType: "superflat")]
public sealed class PropertyTestingLiveTests : ServerScenarioBase
{
    [ServerScenario]
    [Seeded(420)]
    public async Task VintageStoryInputsAndServerPropertyRunner_AreConnected()
    {
        Gen<Vintagestory.API.MathTools.BlockPos> positions = Gen.BlockPos(-32, 32);
        Vintagestory.API.MathTools.BlockPos position = positions.Generate(new PropertyRandom(1), size: 16);
        Assert.Equal(position.ToString(), positions.Deserialize(positions.Serialize(position)).ToString());

        Gen<ItemStack> items = Server.RunOnGameThread(() => Gen.Item(Server.Api, "game:stick", maxStackSize: 16));
        ItemStack item = items.Generate(new PropertyRandom(2), size: 16);
        Assert.Equal(item.Collectible.Code, items.Deserialize(items.Serialize(item)).Collectible.Code);
        Assert.Throws<JsonException>(() => items.Serialize(new ItemStack(item.Collectible, 17)));
        Assert.Throws<JsonException>(() => items.Deserialize($"{{\"code\":{System.Text.Json.JsonSerializer.Serialize(item.Collectible.Code.ToString())},\"count\":17}}"));
        Gen<ItemStack> engineBoundItems = Server.RunOnGameThread(() => Gen.Item(Server.Api, "game:stick", maxStackSize: int.MaxValue));
        Assert.Throws<JsonException>(() => engineBoundItems.Serialize(new ItemStack(item.Collectible, item.Collectible.MaxStackSize + 1)));
        string? outOfDomainCode = Server.RunOnGameThread(() => Server.Api.World
            .SearchItems(new AssetLocation("game:*"))
            .Select(candidate => candidate.Code.ToString())
            .Where(code => !StringComparer.Ordinal.Equals(code, item.Collectible.Code.ToString()))
            .Order(StringComparer.Ordinal)
            .FirstOrDefault());
        Assert.NotNull(outOfDomainCode);
        Assert.Throws<JsonException>(() => items.Deserialize($"{{\"code\":{System.Text.Json.JsonSerializer.Serialize(outOfDomainCode)},\"count\":1}}"));
        Item outOfDomainItem = Server.RunOnGameThread(() => Server.Api.World.GetItem(new AssetLocation(outOfDomainCode!)))!;
        Assert.Throws<JsonException>(() => items.Serialize(new ItemStack(outOfDomainItem, 1)));

        Gen<InventorySlice> grid = Gen.GridArrangement(items, maxItems: 9);
        InventorySlice generatedGrid = grid.Generate(new PropertyRandom(3), size: 9);
        InventorySlice restoredGrid = grid.Deserialize(grid.Serialize(generatedGrid));
        Assert.Equal(generatedGrid.StartSlot, restoredGrid.StartSlot);
        Assert.Equal(generatedGrid.Slots.Select(stack => stack?.StackSize), restoredGrid.Slots.Select(stack => stack?.StackSize));
        Assert.All(generatedGrid.Slots, stack => Assert.True(stack is null || stack.StackSize <= stack.Collectible.MaxStackSize));
        Gen<InventorySlice> offsetGrid = Gen.InventorySlice(items, maxSlots: 9, maxStartSlot: 8);
        InventorySlice positioned = new(8, [new ItemStack(item.Collectible, item.StackSize)]);
        InventorySlice moved = Assert.Single(offsetGrid.Shrink(positioned), candidate => candidate.StartSlot == 0);
        Assert.Single(moved.Slots);
        Assert.Equal(item.Collectible.Code, moved.Slots[0]!.Collectible.Code);
        Assert.Equal(item.StackSize, moved.Slots[0]!.StackSize);

        if (generatedGrid.Slots.Count >= 2 && generatedGrid.Slots[1] is { } secondItem)
        {
            Assert.Contains(grid.Shrink(generatedGrid), candidate =>
                candidate.StartSlot == generatedGrid.StartSlot
                && candidate.Slots.Count > 1
                && candidate.Slots[0] is null
                && candidate.Slots[1]?.Collectible.Code == secondItem.Collectible.Code);
        }

        Gen<byte[]> packets = Gen.PacketPayload(64);
        byte[] payload = packets.Generate(new PropertyRandom(4), size: 32);
        Assert.Equal(payload, packets.Deserialize(packets.Serialize(payload)));

        List<int> observedSlots = [];
        List<int> resetSeeds = [];
        PropertyTestReport report = await Server.PropertyTestAsync(
            "generated-grid-slots",
            grid,
            arrangement =>
            {
                Assert.InRange(arrangement.Slots.Count, 0, 9);
                Assert.All(arrangement.Slots, stack => Assert.True(stack is null || stack.StackSize is >= 1 and <= 16));
                observedSlots.Add(arrangement.Slots.Count);
                return Task.CompletedTask;
            },
            new PropertyTestOptions
            {
                Trials = 20,
                MaxSize = 9,
                RecordState = false,
                ResetAsync = (trialSeed, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    resetSeeds.Add(trialSeed);
                    return Task.CompletedTask;
                },
            });

        Assert.Equal(20, report.TrialsCompleted);
        Assert.Equal(420, report.Seed);
        Assert.False(report.Replayed);
        Assert.Equal(20, observedSlots.Count);
        Assert.Equal(20, resetSeeds.Count);
        Assert.Equal(20, resetSeeds.Distinct().Count());
    }
}

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class PropertyTestingArtifactLiveTests : IDisposable
{
    private readonly string _artifactRoot = Path.Combine(Path.GetTempPath(), "pharos-property-live-artifacts-" + Guid.NewGuid().ToString("N")[..8]);

    public PropertyTestingArtifactLiveTests() => FailureArtifactWriter.RootOverride = _artifactRoot;

    public void Dispose()
    {
        FailureArtifactWriter.RootOverride = null;
        if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true);
    }

    [Fact]
    public async Task ScenarioFailure_WritesTheRunnerReplayThroughTheLifecycle()
    {
        ScenarioRunnerHarness.RunResult result = await ScenarioRunnerHarness.RunAsync(typeof(FailingProperty), nameof(FailingProperty.Fails));

        Assert.Single(result.Failed);
        string folder = Path.Combine(_artifactRoot, nameof(FailingProperty), nameof(FailingProperty.Fails));
        PropertyReplay replay = PropertyReplay.Load(Path.Combine(folder, "property-replay.json"));
        Assert.Equal("artifact-lifecycle", replay.Property);
        Assert.Equal(1, replay.MinimizedCase.GetInt32());
    }

#pragma warning disable xUnit1000 // The nested scenario is invoked through ScenarioRunnerHarness.
    [ServerWorld(seed: 420, playStyle: "creativebuilding", worldType: "superflat")]
    private sealed class FailingProperty : ServerScenarioBase
    {
        [ServerScenario]
        public async Task Fails()
        {
            Gen<int> values = Gen<int>.Create(
                "artifact-lifecycle:v1",
                (_, _) => 3,
                value => value switch { 3 => [2], 2 => [1], _ => [] },
                PropertyValueCodec<int>.Json());
            await Server.PropertyTestAsync(
                "artifact-lifecycle",
                values,
                _ => Task.FromException(new InvalidOperationException("intentional property failure")),
                new PropertyTestOptions { Seed = 420, Trials = 1, RecordState = false });
        }
    }
#pragma warning restore xUnit1000
}
