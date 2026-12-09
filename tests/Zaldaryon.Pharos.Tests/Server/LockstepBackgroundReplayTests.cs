using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Server;
using Xunit;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class LockstepBackgroundReplayTests
{
    // Parallel worldgen is reported in Background.Skipped and cannot provide replay-stable chunk timing.
    private const ServerEvents GameplayReplayEvents = ServerEvents.Blocks;

    static LockstepBackgroundReplayTests() => HeadlessPlatformResolver.Initialize();

    [Fact]
    public async Task SameSeedAndInputs_ProduceTheSameStateHashesAndGameplayEventsAcrossTwoServers()
    {
        ReplayEvidence first = await RecordReplayAsync();
        ReplayEvidence second = await RecordReplayAsync();

        AssertReplayStateIsIdentical(first.State, second.State);
        string? divergence = FirstEventDivergence(first.Events, second.Events);
        Assert.True(divergence is null, divergence);
        Assert.NotEmpty(first.Events);
    }

    [Fact]
    public async Task GroupDriverProof_ReplaysTheSameGroupStateHashAndGameplayEvents()
    {
        GroupReplayEvidence first = await RecordGroupReplayAsync();
        GroupReplayEvidence second = await RecordGroupReplayAsync();

        Assert.Equal(first.Group, second.Group);
        AssertReplayStateIsIdentical(first.State, second.State);
        string? divergence = FirstEventDivergence(first.Events, second.Events);
        Assert.True(divergence is null, divergence);
        Assert.NotEmpty(first.Events);
    }

    private static async Task<ReplayEvidence> RecordReplayAsync()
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
            host.Ticks(5);
            await host.WaitForBackgroundWorkAsync();

            using LockstepBackground background = host.UseLockstepBackground(BackgroundSystems.All);
            AssertBackgroundCoverage(host, background);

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
                using ServerEventLog events = host.Events.Record(GameplayReplayEvents);
                long eventStartTick = host.TickCount;
                player.GiveItem("game:rock-granite");
                BlockPos placedBlock = torch.AddCopy(0, 1, 0);
                await host.SameTick(() => player.Bot.QueuePlaceBlock(placedBlock));
                Assert.Equal("game:rock-granite", host.GetBlock(placedBlock).Code.ToString());

                long startingBackgroundTicks = background.Ticks;
                using StateHashRecording recording = host.StateHash.Record(region, new StateHashOptions
                {
                    Parts = StateHashParts.Blocks | StateHashParts.Entities,
                });
                long beforeExplicitTicks = host.TickCount;
                host.Ticks(20);
                Assert.Equal(20, host.TickCount - beforeExplicitTicks);
                long recordedTicks = host.TickCount - recording.StartTick;
                Assert.Equal(startingBackgroundTicks + recordedTicks, background.Ticks);
                Assert.Equal((int)recordedTicks, recording.Ticks.Count);
                StateHashFile state = StateHashFile.Parse(recording.ToJson());
                IReadOnlyList<GameplayEventSnapshot> eventLines = events.All.Select(record => Snapshot(record, eventStartTick)).ToArray();
                return new(state, eventLines);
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

    private static async Task<GroupReplayEvidence> RecordGroupReplayAsync()
    {
        using EmbeddedServerHost host = EmbeddedServerHost.Boot(new ServerWorldOptions
        {
            Seed = "342",
            WorldName = "PharosGroupDeterminism",
            PlayStyle = "creativebuilding",
            WorldType = "superflat",
        });

        try
        {
            host.Random.Seed(342, typeof(LockstepBackgroundReplayTests).Assembly);
            using ServerTestPlayer player = await host.JoinPlayerAsync("GroupDeterminism");
            await host.WaitForBackgroundWorkAsync();

            using VirtualClock clock = host.UseVirtualClock(tickMs: 50);
            using LockstepBackground background = host.UseLockstepBackground(BackgroundSystems.All);
            AssertBackgroundCoverage(host, background);
            host.Calendar.Freeze();
            host.Calendar.SetDate(2024, 1, 2);
            using ServerEventLog events = host.Events.Record(GameplayReplayEvents);
            long eventStartTick = host.TickCount;

            BlockPos origin = host.RunOnGameThread(() => host.Server.DefaultSpawnPosition.AsBlockPos);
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
                PlayerGroup group = host.Groups.Create("deterministic-group", player);
                player.GiveItem("game:rock-granite");
                BlockPos placedBlock = origin.AddCopy(2, 1, 2);
                await host.SameTick(() => player.Bot.QueuePlaceBlock(placedBlock));
                Assert.Equal("game:rock-granite", host.GetBlock(placedBlock).Code.ToString());
                host.Ticks(2);
                var groupState = (group.Uid, group.Name, group.OwnerUID, group.CreatedDate, group.Md5Identifier);
                StateHashFile state = StateHashFile.Parse(recording.ToJson());
                IReadOnlyList<GameplayEventSnapshot> eventLines = events.All.Select(record => Snapshot(record, eventStartTick)).ToArray();
                return new(groupState, state, eventLines);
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

    private static void AssertReplayStateIsIdentical(StateHashFile first, StateHashFile second)
    {
        StateHashDivergence? stateDivergence = StateHashFile.Compare(first, second);
        Assert.True(stateDivergence is null, $"State hashes first diverged: {stateDivergence}");
        Assert.Equal(first.Truncated, second.Truncated);

        for (int index = 0; index < first.Ticks.Count; index++)
        {
            long firstRelativeTick = first.Ticks[index].Tick - first.StartTick;
            long secondRelativeTick = second.Ticks[index].Tick - second.StartTick;
            Assert.True(firstRelativeTick == secondRelativeTick,
                $"State hash samples first diverged in timing at sample {index}: first tick +{firstRelativeTick}, second tick +{secondRelativeTick}.");
        }
    }

    private static GameplayEventSnapshot Snapshot(GameEventRecord record, long startTick) => record switch
    {
        BlockPlaced placed => new(
            "BlockPlaced", placed.Index, placed.Step - startTick, placed.Player.PlayerUID, placed.OldBlockId,
            placed.Pos.X, placed.Pos.Y, placed.Pos.Z, placed.Stack?.Collectible?.Code?.ToString(), placed.Stack?.StackSize),
        BlockBroken broken => new(
            "BlockBroken", broken.Index, broken.Step - startTick, broken.Player.PlayerUID, broken.OldBlockId,
            broken.Pos.X, broken.Pos.Y, broken.Pos.Z, null, null),
        BlockUsed used => new(
            "BlockUsed", used.Index, used.Step - startTick, used.Player.PlayerUID, null,
            used.Pos.X, used.Pos.Y, used.Pos.Z, null, null),
        _ => throw new InvalidOperationException($"The lockstep replay did not define a structured snapshot for {record.GetType().FullName}.")
    };

    private static string? FirstEventDivergence(IReadOnlyList<GameplayEventSnapshot> first, IReadOnlyList<GameplayEventSnapshot> second)
    {
        int sharedCount = Math.Min(first.Count, second.Count);
        for (int index = 0; index < sharedCount; index++)
        {
            if (first[index] != second[index])
            {
                return $"Event log first diverged at record {index}: first '{first[index]}', second '{second[index]}'.";
            }
        }

        return first.Count == second.Count
            ? null
            : $"Event log first diverged at record {sharedCount}: first {(sharedCount < first.Count ? $"'{first[sharedCount]}'" : "<end>")}, second {(sharedCount < second.Count ? $"'{second[sharedCount]}'" : "<end>")}.";
    }

    private static void AssertBackgroundCoverage(EmbeddedServerHost host, LockstepBackground background)
    {
        object chunkThread = AccessTools.Field(typeof(ServerMain), "chunkThread")!.GetValue(host.Server)!;
        int parallelWorldgenThreads = (int)AccessTools.Field(chunkThread.GetType(), "additionalWorldGenThreadsCount")!.GetValue(chunkThread)!;
        string[] expectedTakenOver = parallelWorldgenThreads == 0
            ? ["Lighting", "RandomTicks", "CreatureSpawning", "Chunks", "Pathfinding"]
            : ["Lighting", "RandomTicks", "CreatureSpawning", "Pathfinding"];
        Assert.Equal(expectedTakenOver, background.TakenOver);
        if (parallelWorldgenThreads == 0)
        {
            Assert.Empty(background.Skipped);
        }
        else
        {
            Assert.Contains(background.Skipped, skipped => skipped.StartsWith("chunks: the server uses parallel world-generation workers", StringComparison.Ordinal));
        }
    }

    private sealed record ReplayEvidence(StateHashFile State, IReadOnlyList<GameplayEventSnapshot> Events);

    private sealed record GameplayEventSnapshot(
        string Kind,
        long Index,
        long RelativeTick,
        string PlayerUid,
        int? OldBlockId,
        int X,
        int Y,
        int Z,
        string? StackCode,
        int? StackSize);

    private sealed record GroupReplayEvidence(
        (int Uid, string Name, string OwnerUid, string CreatedDate, string Md5Identifier) Group,
        StateHashFile State,
        IReadOnlyList<GameplayEventSnapshot> Events);
}
