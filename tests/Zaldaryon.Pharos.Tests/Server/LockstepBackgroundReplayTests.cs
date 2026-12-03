using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.Server;
using Xunit;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class LockstepBackgroundReplayTests
{
    static LockstepBackgroundReplayTests() => HeadlessPlatformResolver.Initialize();

    [Fact]
    public async Task SameSeedAndInputs_ProduceTheSameStateHashesAcrossTwoServers()
    {
        StateHashFile first = await RecordReplayAsync();
        StateHashFile second = await RecordReplayAsync();

        Assert.Null(StateHashFile.Compare(first, second));
    }

    private static async Task<StateHashFile> RecordReplayAsync()
    {
        using EmbeddedServerHost host = EmbeddedServerHost.Boot(new ServerWorldOptions
        {
            Seed = "344",
            WorldName = "PharosLockstepReplay",
            PlayStyle = "creativebuilding",
            WorldType = "superflat",
        });

        try
        {
            host.Random.Seed(344, typeof(LockstepBackgroundReplayTests).Assembly);
            using ServerTestPlayer player = await host.JoinPlayerAsync("LockstepReplay");
            await host.WaitForBackgroundWorkAsync();

            using VirtualClock clock = host.UseVirtualClock(tickMs: 50);
            using LockstepBackground background = host.UseLockstepBackground(BackgroundSystems.All);
            Assert.Contains("Lighting", background.TakenOver);
            Assert.Contains("RandomTicks", background.TakenOver);
            Assert.Contains("CreatureSpawning", background.TakenOver);
            Assert.Contains("Pathfinding", background.TakenOver);

            BlockPos origin = host.RunOnGameThread(() => host.Server.DefaultSpawnPosition.AsBlockPos);
            BlockPos torch = origin.AddCopy(2, 0, 2);
            host.SetBlock(torch, "game:torch-basic-lit-up");
            Cuboidi region = new(origin.X, origin.Y - 1, origin.Z, origin.X + 4, origin.Y + 2, origin.Z + 4);

            int originalBlockTickInterval = host.RunOnGameThread(() =>
            {
                int original = host.Server.Config.BlockTickInterval;
                host.Server.Config.BlockTickInterval = clock.TickMs;
                return original;
            });

            try
            {
                using StateHashRecording recording = host.StateHash.Record(region, new StateHashOptions
                {
                    Parts = StateHashParts.Blocks | StateHashParts.Entities,
                });
                host.Ticks(20);
                Assert.Equal(20, background.Ticks);
                Assert.Equal(20, recording.Ticks.Count);
                return StateHashFile.Parse(recording.ToJson());
            }
            finally
            {
                host.RunOnGameThread(() => host.Server.Config.BlockTickInterval = originalBlockTickInterval);
            }
        }
        finally
        {
            host.Random.Restore();
        }
    }
}
