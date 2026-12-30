using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerWorld(seed: 4242, playStyle: "surviveandbuild", worldType: "superflat")]
public sealed class LiveGlidingEncounterTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public async Task Glider_DeploysByNativeClientJumpActionAndSynchronizesToServer()
    {
        Assert.False(Server.Encounters.Gliding(ServerPlayer).HasGlider);
        Server.RunOnGameThread(() =>
        {
            var inventory = ServerPlayer.Player!.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
            var slot = inventory.First(s => s is ItemSlotBackpack);
            slot.Itemstack = new ItemStack(Server.Api.World.GetItem(new AssetLocation("game:glider")));
            slot.MarkDirty();
        });
        Assert.True(await TryStepUntilAsync(() => Client.RunOnClientThread(() =>
            Player.Inventory.Backpack?.Any(s => s is ItemSlotBackpack && s.Itemstack?.Collectible.Code.ToString() == "game:glider") == true),
            maxFrames: 180), "The equipped glider did not reach the real client.");

        var ground = Server.RunOnGameThread(() => ServerPlayer.Entity!.Pos.XYZ);
        await ServerPlayer.TeleportToAsync(ground.X, ground.Y + 15, ground.Z);
        Assert.True(await TryStepUntilAsync(() => Client.RunOnClientThread(() =>
            !Client.Client.EntityPlayer.OnGround && Client.Client.EntityPlayer.Pos.Y > ground.Y + 4), maxFrames: 180),
            "The player did not become airborne.");
        Assert.False(Server.Encounters.Gliding(ServerPlayer).IsGliding);

        Client.Controls.Press(PlayerAction.Jump);
        try
        {
            Assert.True(await TryStepUntilAsync(() => Client.RunOnClientThread(() => Client.Client.EntityPlayer.Controls.Gliding),
                maxFrames: 60), "The native gliding mod did not deploy the equipped glider.");
            Assert.True(await TryStepUntilAsync(() => Server.Encounters.Gliding(ServerPlayer).IsGliding, maxFrames: 120),
                "The gliding control did not synchronize to the server.");
        }
        finally { Client.Controls.Release(PlayerAction.Jump); }
    }
}
