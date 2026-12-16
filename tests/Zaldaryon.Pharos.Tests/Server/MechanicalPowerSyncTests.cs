using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class MechanicalPowerSyncTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public async Task ClientSpeedMatchesTheServerMechanicalNetwork()
    {
        using var clock = Server.UseVirtualClock(tickMs: 50);
        await Session.StepFramesAsync(30);
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos quern = Client.RunOnClientThread(() => Client.Client.EntityPlayer!.Pos.AsBlockPos.AddCopy(3, 0, 0));

        PlaceFixture(player, quern);
        bool synced = await Session.TryStepUntilAsync(() =>
        {
            MechanicalNetworkSnapshot? network = Server.Mechanics.NetworkAt(quern);
            if (network is null || !network.FullyLoaded || network.Speed <= 0.1f || network.MemberAt(quern)?.SampleTick is null)
                return false;

            try
            {
                ClientServerAssert.MechanicalSpeedSynced(Session, quern, tolerance: 0.05f);
                return true;
            }
            catch (PharosAssertException)
            {
                return false;
            }
        }, maxFrames: 120, serverTicksPerFrame: 2);

        if (!synced)
        {
            MechanicalNetworkSnapshot? network = Server.Mechanics.NetworkAt(quern);
            Assert.True(network is { FullyLoaded: true, Speed: > 0.1f },
                $"Server mechanical network at {quern} did not reach speed. Snapshot: {network}.");
            ClientServerAssert.MechanicalSpeedSynced(Session, quern, tolerance: 0.05f);
            Assert.Fail($"Client mechanical speed at {quern} did not synchronize within 120 frames.");
        }

        ClientServerAssert.MechanicalSpeedSynced(Session, quern, tolerance: 0.05f);
    }

    private void PlaceFixture(ServerTestPlayer player, BlockPos quern)
    {
        SetBlock(quern.AddCopy(-1, 1, 0), "game:rock-granite");
        SetBlock(quern.AddCopy(1, 1, 0), "game:rock-granite");
        PlaceAxleVertical(quern.AddCopy(0, 1, 0));
        PlaceAxleHorizontal(quern.AddCopy(-1, 2, 0));
        Place(player, "game:angledgears-s", quern.AddCopy(0, 2, 0));
        Place(player, "game:creativerotor-north", quern.AddCopy(-2, 2, 0));
        Place(player, "game:quern-granite", quern);
    }

    private void PlaceAxleVertical(BlockPos pos) => Server.RunOnGameThread(() =>
    {
        var world = Server.Api.World;
        Block axle = world.GetBlock(new AssetLocation("game:woodenaxle-ud"))!;
        world.BlockAccessor.SetBlock(axle.BlockId, pos);
        axle.GetType().GetMethod("WasPlaced")!.Invoke(axle, [world, pos, null]);
    });

    private void PlaceAxleHorizontal(BlockPos pos) => Server.RunOnGameThread(() =>
    {
        var world = Server.Api.World;
        Block axle = world.GetBlock(new AssetLocation("game:woodenaxle-we"))!;
        world.BlockAccessor.SetBlock(axle.BlockId, pos);
        axle.GetType().GetMethod("WasPlaced")!.Invoke(axle, [world, pos, null]);
    });

    private void Place(ServerTestPlayer player, string code, BlockPos pos) => Server.RunOnGameThread(() =>
    {
        var world = Server.Api.World;
        Block block = world.GetBlock(new AssetLocation(code))
            ?? throw new InvalidOperationException($"The game has no block named {code}.");
        string failure = "";
        var selection = new BlockSelection(pos, BlockFacing.UP, block);
        if (!block.TryPlaceBlock(world, player.Player!, new ItemStack(block), selection, ref failure))
            throw new InvalidOperationException($"{code} did not place at {pos}: {failure}");
    });
}
