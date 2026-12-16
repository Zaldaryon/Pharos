using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class MultiblockForwardTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task MultiblockForwards_ObservesDirectAndInterfaceRoutesWithoutRunningControllerBody()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos controlPos = player.Entity!.Pos.AsBlockPos.AddCopy(3, 0, 0);
        BlockPos partPos = controlPos.UpCopy();
        Server.SetBlock(controlPos, "game:rock-granite");
        Server.SetBlock(partPos, "game:multiblock-monolithic-0-p1-0");

        PharosAssert.MultiblockForwards(Server, partPos);

        Server.SetBlock(controlPos, "game:air");
        PharosAssertException orphan = Assert.Throws<PharosAssertException>(() => PharosAssert.MultiblockForwards(Server, partPos));
        Assert.Contains("no usable control block", orphan.Message, StringComparison.Ordinal);
        Server.SetBlock(controlPos, "game:rock-granite");

        (Block control, BlockBehavior[] originalBehaviors, ForwardingProbe behavior) = Server.RunOnGameThread(() =>
        {
            Block placedControl = Api!.World.GetBlock(new AssetLocation("game:rock-granite"))!;
            BlockBehavior[] original = placedControl.BlockBehaviors;
            ForwardingProbe probe = new(placedControl);
            placedControl.BlockBehaviors = [.. original, probe];
            return (placedControl, original, probe);
        });
        try
        {
            PharosAssert.MultiblockForwards(Server, partPos);
            Assert.Equal(0, behavior.ForwardCalls);

            Server.RunOnGameThread(() =>
            {
                Block part = Api.World.BlockAccessor.GetBlock(partPos);
                BlockSelection selection = new(partPos.Copy(), BlockFacing.UP, part)
                {
                    HitPosition = new Vec3d(0.5, 0.5, 0.5),
                };
                _ = part.OnBlockInteractStart(Api.World, player.Player!, selection);
            });
            Assert.Equal(1, behavior.ForwardCalls);
        }
        finally
        {
            Server.RunOnGameThread(() => control.BlockBehaviors = originalBehaviors);
        }
    }

    private sealed class ForwardingProbe(Block block) : BlockBehavior(block), IMultiBlockInteract
    {
        public int ForwardCalls { get; private set; }

        public bool MBDoPartialSelection(IWorldAccessor world, BlockPos pos, Vec3i offset) => false;

        public bool MBOnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset)
        {
            ForwardCalls++;
            return false;
        }

        public bool MBOnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset) => false;

        public void MBOnBlockInteractStop(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset) { }

        public bool MBOnBlockInteractCancel(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, EnumItemUseCancelReason cancelReason, Vec3i offset) => false;

        public ItemStack MBOnPickBlock(IWorldAccessor world, BlockPos pos, Vec3i offset) => null!;

        public WorldInteraction[] MBGetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection blockSel, IPlayer forPlayer, Vec3i offset) => [];

        public BlockSounds MBGetSounds(IBlockAccessor blockAccessor, BlockSelection blockSel, ItemStack stack, Vec3i offset) => null!;
    }
}
