using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.Network;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Network;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(seed: 4242, playStyle: "creativebuilding", worldType: "superflat", ListenPort = 0)]
public sealed class RemoteClientLiveTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        Width = 640,
        Height = 360,
        BootMode = ClientBootMode.Engine,
    };

    [ClientServerScenario(TimeoutMs = 600_000)]
    public async Task JoinAsync_RendersInASeparateProcessAndSupportsRemoteQueries()
    {
        await using RemoteClient remote = await JoinRemoteClientAsync("RemoteRenderer", new RemoteClientOptions
        {
            FramesPerSecond = 30,
            Client = new HeadlessClientOptions
            {
                Width = 640,
                Height = 360,
                BootMode = ClientBootMode.Engine,
            },
        });

        RemoteClientSnapshot state = await remote.SnapshotAsync();
        Assert.True(state.IsJoined);
        Assert.True(remote.IsRunning);

        FramebufferSnapshot frame = await remote.CaptureFrameAsync();
        Assert.Equal(640, frame.Width);
        Assert.Equal(360, frame.Height);

        long playerEntityId = Player.Entity?.EntityId
            ?? throw new InvalidOperationException("The in-process player entity was not available after joining.");
        Client.Controls.Press(PlayerAction.Forward);
        bool observedWalk;
        try
        {
            observedWalk = await remote.TryWaitForAsync(
                RemoteClientCondition.AnimationActive(playerEntityId, "walk"),
                maxFrames: 120);
        }
        finally
        {
            Client.Controls.Release(PlayerAction.Forward);
        }

        if (!observedWalk)
        {
            IReadOnlyList<AnimationSnapshot> animations = await remote.Entities.AnimationsAsync(playerEntityId);
            Assert.True(observedWalk,
                $"The second renderer did not observe the main player's walk animation. Observed: {string.Join(", ", animations.Select(animation => animation.Code))}");
        }

        bool missingDialogOpened = await remote.TryWaitForAsync(
            RemoteClientCondition.DialogOpen("PharosDialogThatDoesNotExist"),
            maxFrames: 3);
        Assert.False(missingDialogOpened);
    }
}
