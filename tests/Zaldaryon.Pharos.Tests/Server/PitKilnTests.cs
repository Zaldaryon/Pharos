using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using PharosMetrics = Zaldaryon.Pharos.Metrics.Metrics;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class PitKilnTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task PitKiln_BuildsEveryStageAndFiresItsRawPottery()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0);
        Server.SetBlock(pos, "game:air");
        Server.SetBlock(pos.UpCopy(), "game:air");
        Server.SetBlock(pos.DownCopy(), "game:rock-granite");
        foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            Server.SetBlock(pos.AddCopy(face), "game:rock-granite");

        ItemStack previousHand = Server.RunOnGameThread(() =>
        {
            ItemSlot hand = player.Player!.InventoryManager.ActiveHotbarSlot;
            hand.Itemstack = new ItemStack(Api!.World.GetItem(new AssetLocation("game:stick")), 3);
            hand.MarkDirty();
            return hand.Itemstack.Clone();
        });

        PitKilnFacade kiln = Server.Firing.PitKiln(pos);
        await kiln.BuildAsync(player, ["game:bowl-blue-raw"], straw: 10, firewood: 4);

        Assert.Equal("game:pitkiln", Server.GetBlock(pos).Code.ToString());
        Assert.True(kiln.IsComplete);
        Assert.True(kiln.CanIgnite);
        Assert.Empty(kiln.Output);
        Assert.Equal("game:stick", HeldCode(player));
        Assert.Equal(previousHand.StackSize, HeldCount(player));

        kiln.Ignite();
        Assert.True(kiln.Lit);
        Assert.True(kiln.BurningUntilTotalHours > 0);

        IReadOnlyList<ItemStack> output = await kiln.FireAsync();

        ItemStack fired = Assert.Single(output);
        Assert.Equal("game:bowl-blue-fired", fired.Collectible.Code.ToString());
        Assert.Equal(1, fired.StackSize);
        Assert.Equal("game:groundstorage", Server.GetBlock(pos).Code.ToString());
        Assert.False(kiln.Lit);
        Assert.Equal("game:bowl-blue-fired", Assert.Single(kiln.Output).Collectible.Code.ToString());
        IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSeries> metrics = PharosMetrics.Current!.Snapshot();
        Assert.Equal(1, metrics["firing.items_per_firing"].Count);
        Assert.Equal(1, metrics["firing.items_per_firing"].Value);
        Assert.Equal("game:stick", HeldCode(player));
        Assert.Equal(previousHand.StackSize, HeldCount(player));
    }

    [ServerScenario]
    public async Task PitKiln_BrokenStructureAfterIgnitionDoesNotCountRawItemsAsFired()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0);
        Server.SetBlock(pos, "game:air");
        Server.SetBlock(pos.UpCopy(), "game:air");
        Server.SetBlock(pos.DownCopy(), "game:rock-granite");
        foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            Server.SetBlock(pos.AddCopy(face), "game:rock-granite");

        PitKilnFacade kiln = Server.Firing.PitKiln(pos);
        await kiln.BuildAsync(player, ["game:bowl-blue-raw"], straw: 10, firewood: 4);
        kiln.Ignite();
        Server.SetBlock(pos.AddCopy(BlockFacing.NORTH), "game:air");

        int metricCount = PharosMetrics.Current!.Snapshot().TryGetValue("firing.items_per_firing", out Zaldaryon.Pharos.Metrics.MetricSeries? metric)
            ? metric.Count
            : 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => kiln.FireAsync());

        Assert.Empty(kiln.Output);
        int metricCountAfter = PharosMetrics.Current!.Snapshot().TryGetValue("firing.items_per_firing", out metric)
            ? metric.Count
            : 0;
        Assert.Equal(metricCount, metricCountAfter);
    }

    private string HeldCode(ServerTestPlayer player) => Server.RunOnGameThread(() =>
        player.Player!.InventoryManager.ActiveHotbarSlot.Itemstack?.Collectible.Code.ToString() ?? "nothing");

    private int HeldCount(ServerTestPlayer player) => Server.RunOnGameThread(() =>
        player.Player!.InventoryManager.ActiveHotbarSlot.Itemstack?.StackSize ?? 0);
}
