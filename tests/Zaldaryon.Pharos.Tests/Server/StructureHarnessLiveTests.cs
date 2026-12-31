using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(seed: 12345, playStyle: "surviveandbuild", worldType: "standard", Isolation = Isolation.Restart)]
[ServerMods("TestMods/pharosstructuremod", "TestMods/pharosinvalidlootmod")]
public sealed class StructureHarnessLiveTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task NativeStructuresAndLootUseTheLiveWorld()
    {
        string vessel = Server.RunOnGameThread(() => Server.Api.World.Blocks.First(b =>
            b?.Code?.Path.StartsWith("lootvessel", StringComparison.Ordinal) == true).Code.ToString());
        var first = Server.Structures.Loot.Roll(vessel, 64, 42, stack => stack.StackSize);
        var second = Server.Structures.Loot.Roll(vessel, 64, 42, stack => stack.StackSize);
        Assert.NotEmpty(first.Counts);
        Assert.Equal(first.Counts, second.Counts);
        Assert.Equal(first.EmptyRolls, second.EmptyRolls);
        Assert.Equal(first.TotalValue, second.TotalValue);
        first.Publish("fixture");
        ItemStack template = Server.RunOnGameThread(() =>
        {
            Item item = Server.Api.World.Items.First(i => i?.GetType().Name == "ItemLootRandomizer");
            var stack = new ItemStack(item);
            var tree = new TreeAttribute();
            tree.SetItemstack("stack", new ItemStack(Server.Api.World.GetBlock(new AssetLocation("game:rock-granite")), 2));
            tree.SetFloat("chance", 100);
            stack.Attributes["stack0"] = tree;
            return stack;
        });
        var containerLoot = Server.Structures.Loot.Roll(template, 8, 42);
        Assert.Equal(16, Assert.Single(containerLoot.Counts).Quantity);
        Assert.Equal(0, containerLoot.EmptyRolls);
        Assert.NotNull(template.Attributes["stack0"]);

        BlockPos spawn = Server.RunOnGameThread(() => Server.Api.World.DefaultSpawnPosition.AsBlockPos.Copy());
        int cx = spawn.X / 32, cz = spawn.Z / 32;
        var area = Server.Worldgen.Area(cx - 1, cz - 1, cx + 1, cz + 1);
        await Server.EnsureChunksLoadedAsync(area.BlockMin, area.BlockMax, maxTicks: 6000);
        var candidates = Server.RunOnGameThread(() =>
        {
            var ba = Server.Api.World.BlockAccessor;
            var result = new List<BlockPos>();
            for (int x = spawn.X - 12; x < spawn.X + 12; x += 4)
                for (int z = spawn.Z - 12; z < spawn.Z + 12; z += 4)
                {
                    var p = new BlockPos(x, 0, z, 0);
                    p.Y = ba.GetTerrainMapheightAt(p) + 1;
                    if (p.Y > Server.Api.World.SeaLevel - 2) result.Add(p);
                }
            return result;
        });
        StructurePlacement? placed = null;
        BlockPos? origin = null;
        foreach (var candidate in candidates)
        {
            placed = await Server.Structures.PlaceAsync("pharosstructuremod:marker", candidate, 90);
            if (placed.Placed) { origin = candidate; break; }
        }
        Assert.NotNull(origin);
        var record = Assert.Single(placed!.Parts);
        Assert.True(record.Protected);
        Assert.Equal("pharos-fixture", record.Group);
        Assert.Equal(2, record.Bounds.X2 - record.Bounds.X1);
        Assert.Equal(3, record.Bounds.Z2 - record.Bounds.Z1);
        Assert.Contains(Server.Structures.Generated(area), r => r.NativeCode == record.NativeCode);
        Assert.Contains(Server.Structures.Generated(record.Bounds), r => r.Code == "pharosstructuremod:marker");
        Assert.True(Server.RunOnGameThread(() =>
        {
            var ba = Server.Api.World.BlockAccessor;
            var bounds = record.Bounds;
            for (int x = bounds.X1; x < bounds.X2; x++)
                for (int z = bounds.Z1; z < bounds.Z2; z++)
                    if (ba.GetBlock(new BlockPos(x, bounds.Y1, z, 0)).Code?.Path == "rock-basalt")
                        return true;
            return false;
        }));
        Assert.False((await Server.Structures.PlaceAsync("pharosstructuremod:marker", origin!, 90)).Placed);
        PharosAssert.MinDistanceRespected(Server, "pharos-fixture", area);
        PharosAssert.LootResolves(Server, "pharosstructuremod");
        var missing = Assert.Single(Server.Structures.Loot.Unresolved("pharosinvalidlootmod"));
        Assert.Equal("pharosinvalidlootmod:not-registered", missing.Code);
        Assert.Throws<PharosAssertException>(() => PharosAssert.LootResolves(Server, "pharosinvalidlootmod"));

        StructurePlacement? village = null;
        foreach (var candidate in candidates)
        {
            village = await Server.Structures.TryVillageAsync("pharosstructuremod:settlement", candidate);
            if (village.Placed && village.Parts.Count > 0) break;
        }
        Assert.NotNull(village);
        Assert.True(village!.Placed, village.Reason);
        Assert.NotEmpty(village.Parts);
        Assert.All(village.Parts, part => Assert.True(part.Protected));
        _ = Server.Structures.Story.Locations;
        _ = Server.Structures.Story.Missing;
        _ = Server.Structures.Dungeons();
        var dungeon = Server.Structures.PlanDungeon("refinerynew", spawn.AddCopy(0, -20, 0), 2, 6, 42);
        var repeat = Server.Structures.PlanDungeon("refinerynew", spawn.AddCopy(0, -20, 0), 2, 6, 42);
        Assert.True(dungeon.Found);
        Assert.NotEmpty(dungeon.Tiles);
        Assert.Equal(dungeon.Found, repeat.Found);
        Assert.Equal(dungeon.Tiles.Select(t => (t.Code, t.Rotation, t.Bounds.ToString())),
            repeat.Tiles.Select(t => (t.Code, t.Rotation, t.Bounds.ToString())));
    }
}
