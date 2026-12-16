using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class QuernMechanicalTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task CreativeRotor_TurnsAQuernThroughAnAxleAndAnAngledGear()
    {
        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Entity entity = player.Entity!;
        BlockPos quern = new((int)Math.Floor(entity.Pos.X) + 3, (int)Math.Floor(entity.Pos.Y), (int)Math.Floor(entity.Pos.Z));

        // Support blocks: under the horizontal axle, beside the vertical axle.
        Stone(quern.AddCopy(-1, 1, 0));
        Stone(quern.AddCopy(1, 1, 0));

        // The quern connects to the axle above it, so that axle goes first, then the quern on top of the ground.
        // An axle placed with no connected neighbour takes the player's facing, so the vertical one is set in its
        // orientation and then reports its placement, as the game does once a neighbour is there.
        PlaceAxleVertical(quern.AddCopy(0, 1, 0));
        PlaceAxleHorizontal(quern.AddCopy(-1, 2, 0));
        Assert.True(Place(player, "game:angledgears-s", quern.AddCopy(0, 2, 0)), "The angled gear did not place.");
        Assert.True(Place(player, "game:creativerotor-north", quern.AddCopy(-2, 2, 0)), "The creative rotor did not place.");
        Assert.True(Place(player, "game:quern-granite", quern), "The quern did not place.");

        BlockPos rotor = quern.AddCopy(-2, 2, 0);
        BlockPos horizontalAxle = quern.AddCopy(-1, 2, 0);
        BlockPos angledGear = quern.AddCopy(0, 2, 0);
        BlockPos verticalAxle = quern.AddCopy(0, 1, 0);
        QuernFacade mill = Server.Processing.Quern(quern).Fill("game:grain-spelt", 1);
        await Server.WaitTickUntilAsync(() => IsAutomated(quern), maxTicks: 400, conditionDescription: "quern network connection");

        MechanicalNetworkSnapshot reached = await Server.Mechanics.WaitForSpeedAsync(
            quern,
            network => network.FullyLoaded && network.Speed > 0.1f,
            maxTicks: 600);
        MechanicalNetworkSnapshot settled = await Server.Mechanics.SettleAsync(quern, maxTicks: 600, tolerance: 0.01f, stableTicks: 5);
        Assert.Equal(reached.NetworkId, settled.NetworkId);
        Assert.True(settled.Speed > 0);
        Assert.True(settled.TotalAvailableTorque > 0);
        Assert.True(settled.MemberAt(rotor)?.Torque.HasValue);
        Assert.True(settled.MemberAt(rotor)?.Resistance.HasValue);
        Assert.True(settled.MemberAt(angledGear)?.GearRatio.HasValue);
        Assert.True(float.IsFinite(settled.MemberAt(angledGear)!.GearRatio!.Value));
        Assert.True(settled.MemberAt(verticalAxle)?.SampleTick.HasValue);

        Server.Mechanics.Break(horizontalAxle);
        await Server.WaitTickUntilAsync(() =>
        {
            MechanicalNetworkSnapshot? sourceNetwork = Server.Mechanics.NetworkAt(rotor);
            MechanicalNetworkSnapshot? consumerNetwork = Server.Mechanics.NetworkAt(quern);
            return sourceNetwork != null
                && consumerNetwork == null
                && sourceNetwork.MemberAt(horizontalAxle) == null
                && sourceNetwork.MemberAt(quern) == null;
        }, maxTicks: 120, conditionDescription: "mechanical network split");

        Server.Mechanics.Rejoin(horizontalAxle);
        await Server.WaitTickUntilAsync(() =>
        {
            MechanicalNetworkSnapshot? sourceNetwork = Server.Mechanics.NetworkAt(rotor);
            MechanicalNetworkSnapshot? consumerNetwork = Server.Mechanics.NetworkAt(quern);
            return sourceNetwork != null && consumerNetwork != null && sourceNetwork.NetworkId == consumerNetwork.NetworkId;
        }, maxTicks: 120, conditionDescription: "mechanical network merge");
        Server.Mechanics.Rebuild(quern);
        Assert.True(IsAutomated(quern), "The rejoined quern did not reconnect to the power network.");

        // Keep advancing the global mechanics tick while the existing quern listener is fast-forwarded.
        for (int i = 0; i < 400 && mill.State.Input is not null; i++)
        {
            Server.Ticks(20);
            await Server.TickListeners.FastForwardAsync(quern, TimeSpan.FromMilliseconds(200));
        }

        PharosAssert.Produces(mill.State.Output, "game:flour-spelt", 1);
        Server.Mechanics.RecordConsumerWork(quern, mill.State.Output?.Quantity ?? 0);
    }

    private bool IsAutomated(BlockPos quern) => Server.RunOnGameThread(() =>
    {
        object be = ((Vintagestory.API.Server.ICoreServerAPI)Server.Api).World.BlockAccessor.GetBlockEntity(quern)!;
        return (bool)be.GetType().GetField("automated", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(be)!;
    });

    private void Stone(BlockPos pos) => Server.RunOnGameThread(() =>
    {
        var world = ((Vintagestory.API.Server.ICoreServerAPI)Server.Api).World;
        world.BlockAccessor.SetBlock(world.GetBlock(new AssetLocation("game:rock-granite"))!.BlockId, pos);
    });

    private void PlaceAxleVertical(BlockPos pos) => Server.RunOnGameThread(() =>
    {
        var world = ((Vintagestory.API.Server.ICoreServerAPI)Server.Api).World;
        Block axle = world.GetBlock(new AssetLocation("game:woodenaxle-ud"))!;
        world.BlockAccessor.SetBlock(axle.BlockId, pos);
        axle.GetType().GetMethod("WasPlaced")!.Invoke(axle, [world, pos, null]);
    });

    private void PlaceAxleHorizontal(BlockPos pos) => Server.RunOnGameThread(() =>
    {
        var world = ((Vintagestory.API.Server.ICoreServerAPI)Server.Api).World;
        Block axle = world.GetBlock(new AssetLocation("game:woodenaxle-we"))!;
        world.BlockAccessor.SetBlock(axle.BlockId, pos);
        axle.GetType().GetMethod("WasPlaced")!.Invoke(axle, [world, pos, null]);
    });

    private bool Place(ServerTestPlayer player, string code, BlockPos pos) => Server.RunOnGameThread(() =>
    {
        var world = ((Vintagestory.API.Server.ICoreServerAPI)Server.Api).World;
        Block block = world.GetBlock(new AssetLocation(code))
            ?? throw new InvalidOperationException($"The game has no block named {code}.");
        string failure = "";
        var selection = new BlockSelection(pos, BlockFacing.UP, block);
        bool placed = block.TryPlaceBlock(world, player.Player!, new ItemStack(block), selection, ref failure);
        if (!placed) throw new InvalidOperationException($"{code} did not place at {pos}: {failure}");
        return placed;
    });
}
