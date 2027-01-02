using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Server;
using Xunit;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Items;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Determinism;

/// <summary>Runs one deterministic gameplay probe for every public server and item driver.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class GameplayDriverReplayTests
{
    private const int Seed = 342;
    private const string PlayerName = "DriverProof";
    private const string FishingPole = "game:fishingpole-simple-wood";
    private const string FishingBait = "game:creature-earthworm";
    private const ServerEvents RecordedEvents = ServerEvents.Blocks | ServerEvents.Players | ServerEvents.Entities | ServerEvents.WorldSaved;

    private static readonly IReadOnlyDictionary<string, string[]> DriversByGroup = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["administration"] =
        [
            Driver<AdminDriver>(), Driver<CalendarDriver>(), Driver<GroupDriver>(), Driver<LandClaimDriver>(),
            Driver<PlayerDataDriver>(), Driver<PvpDriver>(), Driver<ReinforcementDriver>(), Driver<RoleDriver>(),
            Driver<WorldConfigDriver>(), Driver<ServerConfigDriver>(), Driver<ModConfigDriver>(),
        ],
        ["world"] =
        [
            Driver<BlockOutcomeDriver>(), Driver<BlockTickDriver>(), Driver<ClimateDriver>(), Driver<ClutterDriver>(), Driver<FarmingDriver>(),
            Driver<FireDriver>(), Driver<RegionSnapshotDriver>(), Driver<SnowDriver>(), Driver<TemporalDriver>(),
            Driver<MultiblockDriver>(), Driver<FiringDriver>(), Driver<WeatherDriver>(), Driver<WorldPhysicsDriver>(),
            Driver<EcologyDriver>(), Driver<EcologyFishingDriver>(),
        ],
        ["items"] =
        [
            Driver<GearDriver>(), Driver<global::Zaldaryon.Pharos.Items.HeldDriver>(), Driver<global::Zaldaryon.Pharos.Items.ItemDriver>(), Driver<LiquidDriver>(),
            Driver<InventoryDriver>(), Driver<ProcessingDriver>(), Driver<MechanicsDriver>(), Driver<MetallurgyDriver>(), Driver<ChiselDriver>(), Driver<RecipeDriver>(),
            Driver<PlayerJournalDriver>(), Driver<TextDriver>(), Driver<SignTextDriver>(),
        ],
        ["entities"] =
        [
            Driver<ServerEntityDriver>(), Driver<AnimalDriver>(), Driver<DialogueDriver>(),
            Driver<ProjectileDriver>(), Driver<TradeDriver>(),
        ],
        ["encounters"] =
        [
            Driver<EncounterDriver>(), Driver<CorpseReturnDriver>(),
        ],
        ["travel"] = [ Driver<TeleportDriver>(), Driver<MiniDimensionDriver>() ],
        ["structures"] = [ Driver<StructureDriver>(), Driver<StructureLootDriver>() ],
        ["communication"] =
        [
            Driver<BotModNetworkDriver>(), Driver<ServerModNetworkDriver>(), Driver<CommandDriver>(), Driver<ChatDriver>(),
        ],
        ["measurement"] =
        [
            Driver<ServerProfileDriver>(), Driver<ServerSavesDriver>(), Driver<ServerWorldgenDriver>(),
        ],
        ["load"] =
        [
            Driver<LoadDriver>(),
        ],
        ["lifecycle"] =
        [
            Driver<ServerLifecycleDriver>(), Driver<ServerThreadDriver>(),
            Driver<ServerMainThreadTaskDriver>(), Driver<ServerTimerDriver>(),
        ],
    };

    static GameplayDriverReplayTests() => HeadlessPlatformResolver.Initialize();

    [Fact]
    public void ReplayCatalog_CoversEveryPublicServerAndItemDriver()
    {
        string[] expected = typeof(TimeDomainAttribute).Assembly.GetTypes()
            .Where(IsGameplayDriver)
            .Select(type => type.FullName!)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] covered = DriversByGroup.Values.SelectMany(group => group).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(expected, covered);
        Assert.Equal(62, covered.Length);
    }

    [Theory]
    [InlineData("administration")]
    [InlineData("world")]
    [InlineData("items")]
    [InlineData("entities")]
    [InlineData("encounters")]
    [InlineData("travel")]
    [InlineData("structures")]
    [InlineData("communication")]
    [InlineData("measurement")]
    [InlineData("load")]
    [InlineData("lifecycle")]
    public async Task GameplayDrivers_ReplayTheSameStateAndEvents(string group)
    {
        ReplayEvidence first = await RecordAsync(group);
        ReplayEvidence second = await RecordAsync(group);

        Assert.Equal(DriversByGroup[group], first.Observations.Select(DriverOf).ToArray());
        AssertReplayObservationsAreIdentical(first.Observations, second.Observations);
        AssertReplayStateIsIdentical(first.State, second.State);
        Assert.Equal(first.Events, second.Events);
        Assert.NotEmpty(first.Events);
    }

    private static async Task<ReplayEvidence> RecordAsync(string group)
    {
        using ServerSandbox sandbox = new();
        StageMods(group, sandbox);
        using EmbeddedServerHost host = EmbeddedServerHost.Boot(sandbox, new ServerWorldOptions
        {
            Seed = (group == "structures" ? 12345 : Seed).ToString(CultureInfo.InvariantCulture),
            WorldName = "PharosGameplayDriverReplay",
            PlayStyle = group is "encounters" or "structures" ? "surviveandbuild" : "creativebuilding",
            WorldType = group == "structures" ? "standard" : "superflat",
            WorldConfigurationJson = group == "structures" ? "{\"spawnRadius\":\"0\"}" : "{}",
        });

        try
        {
            host.Random.Seed(Seed, typeof(GameplayDriverReplayTests).Assembly);
            using ServerTestPlayer player = await host.JoinPlayerAsync(PlayerName);
            BlockPos? structureReplayAnchor = null;
            if (group == "structures")
            {
                // Native standard-world initial generation spawns unrelated fauna and may randomize
                // the join position before the virtual clock owns simulation. Normalize this fixture
                // before recording, not the state hashes; full native worldgen has its own live test.
                host.RunOnGameThread(() =>
                {
                    host.Api.WorldManager.SaveGame.EntitySpawning = false;
                    player.Player!.WorldData.CurrentGameMode = EnumGameMode.Creative;
                });
                // Reserve a separate sky platform for the common bot event and block hash.
                // Its initial state does not depend on randomly timed terrain decoration.
                BlockPos pad = host.RunOnGameThread(() => host.Server.DefaultSpawnPosition.AsBlockPos).AddCopy(0, 64, 0);
                structureReplayAnchor = pad;
                host.SetBlock(pad, "game:rock-granite");
                host.SetBlock(pad.AddCopy(2, 0, 2), "game:rock-granite");
                await player.TeleportToAsync(pad.X + 0.5, pad.Y + 1, pad.Z + 0.5);
                host.RunOnGameThread(() => player.Entity!.Pos.Yaw = 0);
            }
            await host.WaitForBackgroundWorkAsync();

            using VirtualClock clock = host.UseVirtualClock(tickMs: 50);
            host.Calendar.Freeze();
            host.Calendar.SetTime(8f);
            host.Calendar.SetDate(2024, 1, 2);
            if (group is "entities" or "encounters" or "structures")
            {
                // Creature and standard-world structure groups can run creature AI. The other groups measure what a save holds, which the extra ticks change.
                StartPastUptimeWindow(clock);
                // The ticks that got the clock here can queue chunk work; lockstep takes the systems over only when they are idle.
                await host.WaitForBackgroundWorkAsync();
            }
            using LockstepBackground background = host.UseLockstepBackground(BackgroundSystems.All);
            AssertBackgroundCoverage(host, background);
            // Drain any pre-lockstep queued random ticks or background handoffs while background threads are paused,
            // then re-seed so World.Rand and every stream start the recorded replay from an identical state.
            host.Ticks(2);
            host.Random.Seed(Seed, typeof(GameplayDriverReplayTests).Assembly);

            if (group == "structures")
            {
                // Initial worldgen entities have already served their purpose. Remove incidental
                // fauna before measuring this structure/loot probe; all recorded entities remain
                // covered by the ordinary, unfiltered state hash and event comparison.
                host.RunOnGameThread(() =>
                {
                    foreach (Entity entity in host.Api.World.LoadedEntities.Values.Where(e => e is not EntityPlayer).ToArray())
                        host.Api.World.DespawnEntity(entity, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
                });
                host.Ticks(2);
                Assert.Empty(host.RunOnGameThread(() => host.Api.World.LoadedEntities.Values.Where(e => e is not EntityPlayer).ToArray()));
                host.Random.Seed(Seed, typeof(GameplayDriverReplayTests).Assembly);
            }

            BlockPos origin = host.RunOnGameThread(() => host.Server.DefaultSpawnPosition.AsBlockPos);
            List<string> observations = [];
            if (group == "load")
            {
                await ExerciseLoadAsync(host, origin, observations);
                host.Random.Seed(Seed, typeof(GameplayDriverReplayTests).Assembly);
            }

            BlockPos replayAnchor = structureReplayAnchor ?? origin;
            Cuboidi region = new(replayAnchor.X - 8, replayAnchor.Y - 2, replayAnchor.Z - 8,
                replayAnchor.X + 8, replayAnchor.Y + 8, replayAnchor.Z + 8);
            using ServerEventLog events = host.Events.Record(RecordedEvents);
            long eventStartTick = host.TickCount;
            using StateHashRecording hashes = host.StateHash.Record(region, new StateHashOptions
            {
                Parts = StateHashParts.Blocks | StateHashParts.Entities | StateHashParts.Players,
            });

            await ExerciseAsync(group, host, sandbox, player, origin, observations);

            // A real bot packet gives every replay a structured gameplay event at a fixed tick.
            player.GiveItem("game:rock-granite");
            BlockPos marker = replayAnchor.AddCopy(2, 1, 2);
            int markerSlot = SlotOf(host, player, "game:rock-granite");
            Assert.True((await player.Bot.SelectSlotAsync(markerSlot)).Accepted);
            await host.SameTick(() => player.Bot.QueuePlaceBlock(marker));
            Assert.Equal("game:rock-granite", host.GetBlock(marker).Code.ToString());
            host.Ticks(2);

            StateHashFile state = StateHashFile.Parse(hashes.ToJson());
            GameplayEventSnapshot[] eventSnapshots = events.All.Select(record => Snapshot(record, eventStartTick)).ToArray();
            return new(state, eventSnapshots, observations);
        }
        finally
        {
            host.Random.Restore();
        }
    }

    // The virtual clock starts at the server's uptime, which is how long this host took to boot. The game reads its
    // uptime too: a creature nobody attacked counts as recently attacked for the server's first 30 seconds, and that
    // changes how many draws its tasks make. Two recordings that boot at 27 and 31 seconds therefore differ. Every
    // recording starts past that window, reached by ticking when the boot was faster.
    private static void StartPastUptimeWindow(VirtualClock clock)
    {
        const long floor = MinimumStartUptimeMs;
        long now = clock.ElapsedMilliseconds;
        if (now < floor) clock.Advance(TimeSpan.FromMilliseconds(floor - now));
        Assert.True(clock.ElapsedMilliseconds >= floor, $"The server's uptime was {now} ms before the advance and {clock.ElapsedMilliseconds} ms after it.");
    }

    // The game's window is 30 seconds. The margin covers the seconds the recording itself runs.
    private const long MinimumStartUptimeMs = 45_000;

    private static async Task ExerciseAsync(
        string group,
        EmbeddedServerHost host,
        ServerSandbox sandbox,
        ServerTestPlayer player,
        BlockPos origin,
        List<string> observations)
    {
        switch (group)
        {
            case "administration":
                ExerciseAdministration(host, sandbox, player, origin, observations);
                break;
            case "world":
                await ExerciseWorldAsync(host, player, origin, observations);
                break;
            case "items":
                await ExerciseItemsAsync(host, player, origin, observations);
                break;
            case "entities":
                await ExerciseEntitiesAsync(host, player, origin, observations);
                break;
            case "encounters":
                await ExerciseEncountersAsync(host, player, origin, observations);
                break;
            case "travel":
                BlockPos a = origin.AddCopy(-4, 2, -4), b = a.AddCopy(4, 0, 0);
                host.SetBlock(a, "game:teleporterbase");
                host.SetBlock(b, "game:teleporterbase");
                host.Teleport.Link(a, b);
                Assert.Equal(b, host.Teleport.Target(a));
                Observe<TeleportDriver>(observations, $"{host.Teleport.Target(a)}|{host.Teleport.Target(b)}");
                int id = host.MiniDimensions.Create([new MiniDimensionBlock(0, 0, 0, "game:rock-granite")], origin.ToVec3d());
                host.MiniDimensions.Move(id, new Vec3d(0, 0, 10));
                var mini = host.MiniDimensions.Read(id);
                Observe<MiniDimensionDriver>(observations, $"{id}|{mini.Origin}|{string.Join(";", mini.Blocks)}");
                break;
            case "structures":
                await ExerciseStructuresAsync(host, origin, observations);
                break;
            case "communication":
                await ExerciseCommunicationAsync(host, player, observations);
                break;
            case "measurement":
                await ExerciseMeasurementAsync(host, origin, observations);
                break;
            case "load":
                break;
            case "lifecycle":
                await ExerciseLifecycleAsync(host, observations);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(group), group, "Unknown gameplay-driver proof group.");
        }
    }

    private static async Task ExerciseStructuresAsync(EmbeddedServerHost host, BlockPos origin, List<string> observations)
    {
        // The original structure fixture uses real standard-world climate, terrain and native claims.
        var candidates = host.RunOnGameThread(() =>
        {
            var world = host.Api.World;
            var result = new List<BlockPos>();
            for (int x = origin.X - 12; x < origin.X + 12; x += 4)
                for (int z = origin.Z - 12; z < origin.Z + 12; z += 4)
                {
                    var p = new BlockPos(x, 0, z, 0);
                    p.Y = world.BlockAccessor.GetTerrainMapheightAt(p) + 1;
                    if (p.Y > world.SeaLevel - 2) result.Add(p);
                }
            return result;
        });
        StructurePlacement? placed = null;
        foreach (BlockPos candidate in candidates)
        {
            placed = await host.Structures.PlaceAsync("pharosstructuremod:marker", candidate, 90);
            if (placed.Placed) break;
        }
        Assert.NotNull(placed);
        Assert.True(placed.Placed, placed.Reason);
        var record = Assert.Single(placed.Parts);
        Assert.True(record.Protected);
        Assert.Contains(host.Structures.Generated(record.Bounds), r => r.NativeCode == record.NativeCode);
        // Read the full rotated fixture from its actual native bounds, independently of the sky
        // platform hash. A matching plan/claim alone cannot prove a structure materialized.
        string[] materialized = host.RunOnGameThread(() =>
        {
            var blocks = new List<string>();
            var bounds = record.Bounds;
            for (int y = bounds.Y1; y < bounds.Y2; y++)
                for (int z = bounds.Z1; z < bounds.Z2; z++)
                    for (int x = bounds.X1; x < bounds.X2; x++)
                        blocks.Add(host.Api.World.BlockAccessor.GetBlock(new BlockPos(x, y, z, 0)).Code.ToString());
            return blocks.ToArray();
        });
        Assert.Contains("game:rock-basalt", materialized);
        Assert.True(materialized.Count(code => code == "game:rock-granite") >= 3);
        var dungeon = host.Structures.PlanDungeon("refinerynew", origin.AddCopy(0, -20, 0), 2, 6, 42);
        Assert.True(dungeon.Found);
        Assert.NotEmpty(dungeon.Tiles);
        Observe<StructureDriver>(observations,
            $"{record.NativeCode}|{record.Bounds}|{record.Protected}|{string.Join(";", materialized)}|" +
            string.Join(";", dungeon.Tiles.Select(t => $"{t.Code}|{t.Schematic}|{t.Rotation}|{t.Bounds}")));

        string vessel = host.RunOnGameThread(() => host.Api.World.Blocks.First(b =>
            b?.Code?.Path.StartsWith("lootvessel", StringComparison.Ordinal) == true).Code.ToString());
        var loot = host.Structures.Loot.Roll(vessel, 64, Seed);
        Assert.NotEmpty(loot.Counts);
        Observe<StructureLootDriver>(observations, $"{loot.Rolls}|{loot.EmptyRolls}|" +
            string.Join(";", loot.Counts.Select(c => $"{c.Code}|{c.Class}|{c.Quantity}|{c.Occurrences}")));
    }

    private static void ExerciseAdministration(
        EmbeddedServerHost host,
        ServerSandbox sandbox,
        ServerTestPlayer player,
        BlockPos origin,
        List<string> observations)
    {
        host.Admin.Whitelist(player.PlayerName!, "a friend");
        Observe<AdminDriver>(observations, host.Admin.IsWhitelisted(player.PlayerName!).ToString());

        host.Calendar.Freeze();
        host.Calendar.SetDate(2024, 1, 2);
        Observe<CalendarDriver>(observations, $"{host.Calendar.Year:D4}-{host.Calendar.Month:D2}-{host.Calendar.DayOfMonth:D2}");

        PlayerGroup group = host.Groups.Create("deterministic-traders", player);
        Observe<GroupDriver>(observations, $"{group.Name}|{group.OwnerUID}|{group.CreatedDate}|{group.Md5Identifier}");

        BlockPos claimPos = origin.AddCopy(3, 0, 0);
        Cuboidi claimArea = new(claimPos.X - 2, claimPos.Y - 1, claimPos.Z - 2, claimPos.X + 2, claimPos.Y + 2, claimPos.Z + 2);
        LandClaim claim = host.LandClaims.Add(player, claimArea);
        Observe<LandClaimDriver>(observations, $"{claim.OwnedByPlayerUid}|{host.LandClaims.At(claimPos).Length}");

        host.PlayerData.Of(player).CustomPlayerData["pharos:rank"] = "elder";
        Observe<PlayerDataDriver>(observations, host.PlayerData.Of(player.PlayerUID).CustomPlayerData["pharos:rank"]);

        host.Pvp.Enabled = true;
        host.Pvp.Enabled = false;
        Observe<PvpDriver>(observations, host.Pvp.Enabled.ToString());

        BlockPos reinforced = origin.AddCopy(4, 0, 0);
        host.SetBlock(reinforced, "game:rock-granite");
        bool accepted = host.Reinforcement.Reinforce(reinforced, 10, player);
        Observe<ReinforcementDriver>(observations, $"{accepted}|{host.Reinforcement.Strength(reinforced)}");

        string assignedRole = host.Roles.Assign(player, "suplayer");
        Observe<RoleDriver>(observations, $"{assignedRole}|{player.Player!.Role.Code}");

        host.WorldConfig.Set("temporalStorms", "veryoften");
        Observe<WorldConfigDriver>(observations, host.Api.World.Config.GetString("temporalStorms"));

        host.ServerConfig.Set(config => config.MaxChunkRadius = 4);
        Observe<ServerConfigDriver>(observations, host.Server.Config.MaxChunkRadius.ToString(CultureInfo.InvariantCulture));

        host.ModConfig.Write("pharosconfig.json", new { Label = "written", Port = 7 });
        string path = Path.Combine(sandbox.ConfigPath, "pharosconfig.json");
        string configJson = File.ReadAllText(path);
        Assert.Contains("written", configJson, StringComparison.Ordinal);
        Assert.Contains("7", configJson, StringComparison.Ordinal);
        Observe<ModConfigDriver>(observations, configJson.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    private static async Task ExerciseWorldAsync(
        EmbeddedServerHost host,
        ServerTestPlayer player,
        BlockPos origin,
        List<string> observations)
    {
        BlockPos block = origin.DownCopy();
        DropDistribution drops = host.Blocks.Drops(block, player.Player, rolls: 200);
        Observe<BlockOutcomeDriver>(observations, DropSummary(drops));

        host.BlockTicks.Pause();
        bool paused = host.BlockTicks.IsPaused;
        host.BlockTicks.Resume();
        Observe<BlockTickDriver>(observations, $"{paused}|{host.BlockTicks.IsPaused}");

        BlockPos climatePos = origin.AddCopy(5, -1, 0);
        Cuboidi climateBox = new(climatePos.X - 1, climatePos.Y - 1, climatePos.Z - 1, climatePos.X + 1, climatePos.Y + 1, climatePos.Z + 1);
        using (host.Climate.Override(climateBox, temperature: -5))
        {
            ClimateReading climate = host.Climate.At(climatePos);
            Assert.Equal(-5, climate.Temperature);
            Observe<ClimateDriver>(observations, climate.Temperature.ToString("R", CultureInfo.InvariantCulture));
        }

        ClutterType[] clutterTypes = host.Clutter.Types.ToArray();
        Observe<ClutterDriver>(observations,
            $"{clutterTypes.Length}|{string.Join(",", clutterTypes.Take(3).Select(type => type.Code))}");

        BlockPos field = origin.AddCopy(2, -1, 3);
        host.Farming.PlaceField(field, "game:farmland-moist-medium");
        host.RunOnGameThread(() =>
        {
            Block water = host.Api.World.GetBlock(new AssetLocation("game:water-still-7"))!;
            host.Api.World.BlockAccessor.SetBlock(water.BlockId, field.AddCopy(1, 0, 0));
        });
        bool planted = await host.Farming.PlantAsync(player, field, "game:seeds-carrot");
        string? crop = host.Farming.Farmland(field).Crop;
        Assert.True(planted);
        Observe<FarmingDriver>(observations, $"{planted}|{crop}");

        BlockPos fuel = origin.AddCopy(-4, -1, 0);
        BlockPos fire = fuel.UpCopy();
        host.SetBlock(fuel, "game:log-placed-oak-ud");
        host.World.Fire.Ignite(fire);
        FireState fireState = host.World.Fire.State(fire);
        Assert.True(fireState.Burning);
        Observe<FireDriver>(observations, $"{fireState.Block}|{fireState.Burning}");

        BlockPos snapshotTorch = origin.AddCopy(6, -1, 0);
        host.SetBlock(snapshotTorch, "game:torch-basic-lit-up");
        string snapshot = host.Snapshot.Region(snapshotTorch, snapshotTorch);
        Assert.Contains("game:torch-basic-lit-up", snapshot, StringComparison.Ordinal);
        Observe<RegionSnapshotDriver>(observations, snapshot);

        BlockPos snow = origin.AddCopy(7, -1, 0);
        host.SetBlock(snow, "game:snowlayer-3");
        Observe<SnowDriver>(observations, host.Snow.LevelAt(snow).ToString("R", CultureInfo.InvariantCulture));

        float stability = host.Temporal.StabilityAt(origin);
        Assert.InRange(stability, 0f, 2f);
        Observe<TemporalDriver>(observations, stability.ToString("R", CultureInfo.InvariantCulture));

        BlockPos structurePos = origin.AddCopy(-7, -1, -6);
        BlockPos missingPos = structurePos.AddCopy(1, 0, 0);
        host.SetBlock(structurePos, "game:rock-granite");
        host.SetBlock(missingPos, "game:air");
        MultiblockStructure structure = new()
        {
            BlockNumbers = new Dictionary<AssetLocation, int> { [new AssetLocation("game:rock-*")] = 1 },
            Offsets =
            [
                new BlockOffsetAndNumber { X = 0, Y = 0, Z = 0, W = 1 },
                new BlockOffsetAndNumber { X = 1, Y = 0, Z = 0, W = 1 },
            ],
        };
        StructureCheck structureCheck = host.Multiblocks.Check(structure, structurePos, "north");
        StructureMismatch missing = Assert.Single(structureCheck.Missing);
        Assert.False(structureCheck.Complete);
        Assert.Equal(missingPos, missing.Pos);
        Assert.Equal("game:rock-*", missing.Expected);
        Observe<MultiblockDriver>(observations,
            $"{structureCheck.Complete}|{missing.Expected}|{missing.Pos.X - origin.X},{missing.Pos.Y - origin.Y},{missing.Pos.Z - origin.Z}|{missing.Actual ?? "air"}");

        FiringDriver firing = host.Firing;
        BlockPos firingPos = origin.AddCopy(-5, 0, -4);
        host.SetBlock(firingPos, "game:air");
        host.SetBlock(firingPos.UpCopy(), "game:air");
        host.SetBlock(firingPos.DownCopy(), "game:rock-granite");
        foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            host.SetBlock(firingPos.AddCopy(face), "game:rock-granite");
        PitKilnFacade pitKiln = firing.PitKiln(firingPos);
        await pitKiln.BuildAsync(player, ["game:bowl-blue-raw"], straw: 10, firewood: 4);
        BeehiveKilnFacade beehive = firing.BeehiveKiln(origin.AddCopy(-5, 0, -1));
        CharcoalPitFacade charcoalPit = firing.CharcoalPit(origin.AddCopy(-5, -1, -1));
        Observe<FiringDriver>(observations,
            $"{host.GetBlock(firingPos).Code}|{pitKiln.IsComplete}|{pitKiln.CanIgnite}|{pitKiln.Lit}|{pitKiln.Output.Count}|{beehive.GetType().Name}|{charcoalPit.GetType().Name}");

        host.Weather.SetPrecipitation(1);
        float? precipitation = host.Weather.PrecipitationOverride;
        Assert.Equal(1f, precipitation);
        Observe<WeatherDriver>(observations, precipitation!.Value.ToString("R", CultureInfo.InvariantCulture));

        BlockPos torch = origin.AddCopy(-2, 0, 2);
        BlockPos beside = torch.AddCopy(1, 0, 0);
        host.SetBlock(torch, "game:torch-basic-lit-up");
        host.Ticks(2);
        LightReading light = host.World.Light(beside);
        Assert.True(light.Block > 0, $"Expected block light beside the torch, got {light.Block}.");
        Observe<WorldPhysicsDriver>(observations, $"{light.Block}|{light.Sun}");

        BlockPos bushSoil = origin.AddCopy(8, -2, 6);
        BlockPos bushPos = bushSoil.UpCopy();
        host.SetBlock(bushSoil, "game:soil-medium-normal");
        host.SetBlock(bushPos, "game:smallberrybush-blueberry-empty");
        BerryBushReading bush = host.Ecology.Bush(bushPos).Read();
        Observe<EcologyDriver>(observations, $"{bush.BlockCode}|{bush.State}|{bush.HoursUntilNextStage.ToString("R", CultureInfo.InvariantCulture)}");

        BlockPos pondOrigin = host.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos);
        BlockPos water = pondOrigin.AddCopy(0, -1, 5);
        host.RunOnGameThread(() =>
        {
            int waterId = host.Api.World.GetBlock(new AssetLocation("game:water-still-7"))!.BlockId;
            for (int x = -20; x <= 20; x++)
            for (int z = 2; z <= 31; z++)
                host.Api.World.BlockAccessor.SetBlock(waterId, pondOrigin.AddCopy(x, -1, z));
        });
        player.GiveItem(FishingPole, 1);
        player.GiveItem(FishingBait, 1);
        int poleSlot = host.RunOnGameThread(() => Enumerable.Range(0, player.Player!.InventoryManager.GetHotbarInventory().Count)
            .First(index => player.Player.InventoryManager.GetHotbarInventory()[index]?.Itemstack?.Collectible?.Code.ToString() == FishingPole));
        FishMapFixture fishMap = InstallEmptyFishMap(host, water);
        try
        {
            host.Random.Seed(Seed, typeof(GameplayDriverReplayTests).Assembly);
            FishingResult fishing = await host.Ecology.Fishing.CastAsync(player, poleSlot, water, FishingBait, maxTicks: 10);
            string fishingDrops = string.Join(";", fishing.Drops.OrderBy(drop => drop.Code, StringComparer.Ordinal).Select(drop => $"{drop.Code}={drop.Quantity}"));
            Observe<EcologyFishingDriver>(observations,
                $"{fishing.Outcome}|{fishingDrops}|{fishing.LandingPosition.X - pondOrigin.X},{fishing.LandingPosition.Y - pondOrigin.Y},{fishing.LandingPosition.Z - pondOrigin.Z}|{fishing.TicksWaited}|{fishing.SimulatedHours.ToString("R", CultureInfo.InvariantCulture)}|{fishing.DepletionBefore.ToString("R", CultureInfo.InvariantCulture)}|{fishing.DepletionAfter.ToString("R", CultureInfo.InvariantCulture)}");
        }
        finally
        {
            fishMap.Restore();
        }
    }

    private static FishMapFixture InstallEmptyFishMap(EmbeddedServerHost host, BlockPos water) => host.RunOnGameThread(() =>
    {
        ICoreServerAPI api = (ICoreServerAPI)host.Server.Api;
        int regionSize = api.World.BlockAccessor.RegionSize;
        int regionX = (int)Math.Floor((double)water.X / regionSize);
        int regionZ = (int)Math.Floor((double)water.Z / regionSize);
        IMapRegion region = api.World.BlockAccessor.GetMapRegion(regionX, regionZ)
            ?? throw new InvalidOperationException($"No map region is loaded for fishing pond {water}.");
        Dictionary<string, ByteDataMap2D> oldMaps = region.AnimalSpawnMaps;
        region.AnimalSpawnMaps = new Dictionary<string, ByteDataMap2D>(StringComparer.Ordinal);
        return new FishMapFixture(host, region, oldMaps);
    });

    private sealed class FishMapFixture(
        EmbeddedServerHost host,
        IMapRegion region,
        Dictionary<string, ByteDataMap2D> oldMaps)
    {
        public void Restore() => host.RunOnGameThread(() => region.AnimalSpawnMaps = oldMaps);
    }

    private static async Task ExerciseItemsAsync(
        EmbeddedServerHost host,
        ServerTestPlayer player,
        BlockPos origin,
        List<string> observations)
    {
        bool equipped = await player.Gear.EquipAsync("armorbody", "game:armor-body-jerkin-leather");
        GearStats gear = player.Gear.Stats;
        Assert.True(equipped);
        Assert.NotNull(gear.Protection);
        Observe<GearDriver>(observations, $"{equipped}|{gear.Warmth.ToString("R", CultureInfo.InvariantCulture)}|{gear.Protection!.ProtectionTier}");

        const string breadCode = "game:bread-spelt-partbaked";
        player.GiveItem(breadCode, 1);
        int breadSlot = SlotOf(host, player, breadCode);
        Assert.True((await player.Bot.SelectSlotAsync(breadSlot)).Accepted);
        using HeldTraceScope held = host.Held.Trace();
        BotResult use = await player.Bot.UseHeldAsync(40, player.Entity!.Pos.AsBlockPos);
        Assert.True(use.Accepted, use.Reason ?? use.Error?.Code);
        string[] heldCalls = held.Trace.Calls.Select(call => $"{call.Hook}:{call.Side}:{call.ItemCode}").ToArray();
        Assert.Contains(held.Trace.Calls, call => call.Hook == HeldHook.InteractStart);
        Assert.Contains(held.Trace.Calls, call => call.Hook == HeldHook.InteractStep);
        Observe<global::Zaldaryon.Pharos.Items.HeldDriver>(observations, string.Join(";", heldCalls));

        BlockPos granite = origin.AddCopy(8, -1, 0);
        host.SetBlock(granite, "game:rock-granite");
        ItemStack pickaxe = host.RunOnGameThread(() => new ItemStack(host.Api.World.GetItem(new AssetLocation("game:pickaxe-iron"))!, 1));
        float miningTime = host.Items.MiningTime(pickaxe, granite, player.Player);
        Assert.InRange(miningTime, 0.1f, 60f);
        Observe<global::Zaldaryon.Pharos.Items.ItemDriver>(observations, miningTime.ToString("R", CultureInfo.InvariantCulture));

        (ItemStack bucket, ItemStack jug) = host.RunOnGameThread(() =>
        {
            Block woodBucket = host.Api.World.GetBlock(new AssetLocation("game:woodbucket"))!;
            ItemStack full = new(woodBucket, 1);
            full.Attributes["ucontents"] = TreeAttribute.FromJson(
                "[{\"type\":\"item\",\"code\":\"waterportion\",\"makefull\":true}]");
            return (full, new ItemStack(woodBucket, 1));
        });
        float moved = host.Liquids.Pour(bucket, jug, 3);
        float remaining = host.Liquids.In(bucket).Litres;
        Assert.Equal(3, moved, 2);
        Assert.Equal(7, remaining, 1);
        Observe<LiquidDriver>(observations, $"{moved.ToString("R", CultureInfo.InvariantCulture)}|{remaining.ToString("R", CultureInfo.InvariantCulture)}");

        BlockPos chest = origin.AddCopy(5, -1, 3);
        host.SetBlock(chest, "game:chest-east");
        ContainerInventory inventory = host.Inventories.At(chest);
        bool filled = inventory.Fill(0, "game:ingot-copper", 32);
        ItemTotals totals = host.Inventories.Totals(chest, radius: 2);
        Assert.True(filled);
        Observe<InventoryDriver>(observations, $"{inventory.Count("game:ingot-copper")}|{totals.Count("game:ingot-copper")}|{totals.Total}");

        BlockPos firepitPos = origin.AddCopy(5, -1, -3);
        host.SetBlock(firepitPos, "game:firepit-extinct");
        FirepitFacade firepit = host.Processing.Firepit(firepitPos).Fill(FirepitSlot.Fuel, "game:firewood", 3);
        Assert.Equal(3, firepit.FuelLeft);
        Observe<ProcessingDriver>(observations, $"{firepit.FuelLeft}|{firepit.State.Burning}");

        BlockPos quern = origin.AddCopy(7, -1, 7);
        host.SetBlock(quern, "game:quern-granite");
        (Block block, BlockEntity? blockEntity) = host.RunOnGameThread(() => (host.GetBlock(quern), host.GetBlockEntity(quern)));
        Assert.Equal("game:quern-granite", block.Code.ToString());
        Assert.NotNull(blockEntity);
        bool mechanicsAvailable = host.Mechanics.IsAvailable;
        Assert.True(mechanicsAvailable);
        MechanicalNetworkSnapshot? network = host.Mechanics.NetworkAt(quern);
        Assert.Null(network);
        Observe<MechanicsDriver>(observations, $"{mechanicsAvailable}|{network is null}");

        BlockPos cruciblePos = origin.AddCopy(5, -1, -5);
        host.SetBlock(cruciblePos, "game:firepit-extinct");
        CrucibleFacade crucible = host.Metallurgy.Crucible(cruciblePos);
        crucible.Firepit.Fill(FirepitSlot.Input, "game:crucible-blue-fired");
        crucible.Put("game:nugget-nativecopper", 18).Put("game:nugget-cassiterite", 2);
        AlloyMatch? alloy = crucible.MatchingAlloy;
        Assert.NotNull(alloy);
        Observe<MetallurgyDriver>(observations, $"{alloy.Output}|{alloy.Units}|{crucible.MeltingPoint.ToString("R", CultureInfo.InvariantCulture)}");

        BlockPos chiseledPos = origin.AddCopy(2, 0, -2);
        host.Chisel.Make(chiseledPos, "game:rock-granite");
        player.GiveItem("game:chisel-copper");
        Assert.True((await player.Bot.SelectSlotAsync(SlotOf(host, player, "game:chisel-copper"))).Accepted);
        await host.Chisel.CarveAsync(player, chiseledPos, VoxelShape.Box(0, 12, 0, 3, 15, 3), size: 4);
        ChiselState chiseled = await host.Chisel.RotateAsync(chiseledPos, 1);
        Observe<ChiselDriver>(observations, $"{chiseled.Voxels.Count}|{chiseled.Materials[0].Used}|{chiseled.Voxels.Contains(15, 15, 0)}");

        GridMatch match = host.Recipes.Match(player, new string?[,]
        {
            { "game:drygrass", "game:stick", null },
            { "game:stick", null, null },
            { null, null, null },
        });
        Assert.Equal(("game:firestarter", 1), match.Output);
        Observe<RecipeDriver>(observations, $"{match.Recipe}|{match.Output?.Code}|{match.Output?.Quantity}");

        IReadOnlyList<PlayerJournalEntry> journalEntries = player.Journal.Entries;
        IReadOnlyList<string> discoveredLore = player.Journal.DiscoveredLoreCodes;
        Observe<PlayerJournalDriver>(observations,
            $"{journalEntries.Count}|{discoveredLore.Count}|{player.Journal.DidDiscoverLore("return", 0)}");

        Item book = host.RunOnGameThread(() => host.Api.World.Items.First(item =>
            IsSurvivalType(item, "ItemBook") && item.Attributes["editable"].AsBool(false)));
        string bookCode = book.Code.ToString();
        player.GiveItem(bookCode);
        int bookIndex = SlotOf(host, player, bookCode);
        ItemSlot bookSlot = host.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[bookIndex]!);
        BookTextSnapshot bookText = host.Text.ReadBook(bookSlot);
        Observe<TextDriver>(observations, $"{bookText.Title}|{bookText.Text}|{bookText.SignedBy}");

        BlockPos signPos = origin.AddCopy(8, -1, 2);
        Block signBlock = host.RunOnGameThread(() => host.Api.World.GetBlock(new AssetLocation("game:sign-ground-north"))!);
        host.RunOnGameThread(() => host.Api.World.BlockAccessor.SetBlock(signBlock.BlockId, signPos));
        SignTextSnapshot signText = host.Text.Sign(signPos).Read();
        Observe<SignTextDriver>(observations, $"{signText.Text}|{signText.FontSize.ToString("R", CultureInfo.InvariantCulture)}");
    }

    private static async Task ExerciseEntitiesAsync(
        EmbeddedServerHost host,
        ServerTestPlayer player,
        BlockPos origin,
        List<string> observations)
    {
        Vec3d basePosition = origin.ToVec3d().Add(4, 0, 0);
        Entity chicken = await host.Entities.SpawnAsync("game:chicken-hen", basePosition);
        Observe<ServerEntityDriver>(observations, $"{chicken.EntityId}|{chicken.Code}");

        Entity sow = await host.Entities.SpawnAsync("game:pig-eurasian-adult-female", basePosition.AddCopy(2, 0, 0));
        AnimalState animal = host.Animals.Of(sow);
        Assert.NotNull(animal.Breeding);
        Observe<AnimalDriver>(observations, $"{animal.Breeding!.IsPregnant}|{animal.Breeding.PregnancyDays.ToString("R", CultureInfo.InvariantCulture)}|{animal.Breeding.PortionsEatenForMultiply.ToString("R", CultureInfo.InvariantCulture)}");

        Entity villager = await host.Entities.SpawnAsync("game:villager-nadiya-female-generic-generic", basePosition.AddCopy(4, 0, 0));
        DialogueLines dialogue = await host.Dialogue.StartAsync(player, villager);
        Assert.NotEmpty(dialogue.Lines);
        Observe<DialogueDriver>(observations, string.Join("|", dialogue.Lines) + "\n" + string.Join("|", dialogue.Answers));

        player.GiveItem("game:bow-long", 1);
        player.GiveItem("game:arrow-copper", 10);
        Entity dummy = await host.Entities.SpawnAsync("game:strawdummy", player.Entity!.Pos.XYZ.AddCopy(10, 0, 0));
        Vec3d aim = dummy.Pos.XYZ.Add(0, 1.2, 0);
        using ProjectileLog projectiles = host.Projectiles.Track(player.Entity.Pos.AsBlockPos, radius: 24);
        int bowSlot = SlotOf(host, player, "game:bow-long");
        ProjectileRecord? arrow = await host.Projectiles.FireAsync(player, bowSlot, aim, charge: 1.5f);
        Assert.NotNull(arrow);
        ProjectileHit hit = await host.Projectiles.WaitForImpactAsync(arrow, maxTicks: 200);
        Assert.Equal(dummy.EntityId, hit.Entity?.EntityId);
        Assert.NotEmpty(arrow.Path);
        Observe<ProjectileDriver>(observations,
            $"{hit.Entity?.EntityId}|{hit.Damage.ToString("R", CultureInfo.InvariantCulture)}|" +
            ReplayPath(arrow.Path));

        Entity trader = await host.Entities.SpawnAsync("game:trader-male-artisan-temperate", basePosition.AddCopy(6, 0, 0));
        TraderView view = host.Trade.Of(trader, player);
        Assert.NotEmpty(view.Selling);
        Assert.NotEmpty(view.Buying);
        Observe<TradeDriver>(observations,
            string.Join(";", view.Selling.Select(Stock)) + "|" + string.Join(";", view.Buying.Select(Stock)) +
            $"|{view.PlayerAssets}|{view.TraderAssets}|{view.NextRefreshDays.ToString("R", CultureInfo.InvariantCulture)}");
    }

    private static async Task ExerciseEncountersAsync(
        EmbeddedServerHost host,
        ServerTestPlayer player,
        BlockPos origin,
        List<string> observations)
    {
        // Keep the death and the pad inside the recorded region, at a fixed position.
        Vec3d death = origin.ToVec3d().Add(0.5, 0, 0.5);
        await player.TeleportToAsync(death.X, death.Y, death.Z);
        await player.KillAsync();
        DownedState downed = host.Encounters.Downed(player);
        Assert.True(downed.IsDowned);
        Assert.False(downed.IsAlive);
        Observe<EncounterDriver>(observations,
            $"{downed.IsDowned}|{downed.RemainingGameHours.ToString("R", CultureInfo.InvariantCulture)}");
        await player.RespawnAsync();

        BlockPos pad = origin.AddCopy(6, 0, 0);
        host.SetBlock(pad, "game:corpsereturnteleporter-north");
        host.SetBlock(pad.UpCopy(), "game:air");
        host.RunOnGameThread(() =>
        {
            ItemSlot slot = player.Player!.InventoryManager.ActiveHotbarSlot;
            slot.Itemstack = new ItemStack(host.Api.World.GetItem(new AssetLocation("game:gear-temporal")), 2);
            slot.MarkDirty();
        });
        await player.TeleportToAsync(pad.X + 0.5, pad.Y + 0.125, pad.Z + 0.5);
        Vec3d arrived = await host.Encounters.CorpseReturn.UseAsync(player, pad);
        Assert.InRange(arrived.DistanceTo(death), 0, 1);
        int remaining = host.RunOnGameThread(() => player.Player!.InventoryManager.ActiveHotbarSlot.StackSize);
        Assert.Equal(1, remaining);
        Observe<CorpseReturnDriver>(observations, $"{arrived.X.ToString("R", CultureInfo.InvariantCulture)}|{arrived.Y.ToString("R", CultureInfo.InvariantCulture)}|{arrived.Z.ToString("R", CultureInfo.InvariantCulture)}|{remaining}");
    }

    private static async Task ExerciseCommunicationAsync(
        EmbeddedServerHost host,
        ServerTestPlayer player,
        List<string> observations)
    {
        using ServerModMessageLog network = host.ModNetwork.Record("pharosnet");
        long startTick = host.TickCount;
        await player.ModNetwork.SendAsync("pharosnet", new MultiplayerDepthTests.SyncPacket { Version = 359, Text = "bot" });
        ServerModMessage<MultiplayerDepthTests.SyncPacket> received = Assert.Single(network.Received<MultiplayerDepthTests.SyncPacket>("pharosnet"));
        ServerModMessage<MultiplayerDepthTests.SyncAck> sent = Assert.Single(network.Sent<MultiplayerDepthTests.SyncAck>("pharosnet"));
        Assert.Equal(359, sent.Message.Version);
        Assert.Equal("bot", received.Message.Text);
        long firstSequence = received.Envelope.Sequence;
        Observe<BotModNetworkDriver>(observations,
            $"{received.Envelope.PlayerUID}|{received.Envelope.Tick - startTick}|{received.Envelope.Sequence - firstSequence}|{sent.Message.Version}|{sent.Envelope.Sequence - firstSequence}");
        Observe<ServerModNetworkDriver>(observations,
            string.Join(";", network.Messages().Select(message => $"{message.Direction}|{message.Channel}|{message.PlayerUID}|{message.Sequence - firstSequence}|{message.Tick - startTick}|{message.TypeName}")));

        CommandNode root = host.Commands.Tree("pharoscmd")["pharoscmd"];
        Assert.Equal("buildblocks", root.Privilege);
        Observe<CommandDriver>(observations,
            $"{root.Name}|{root.Privilege}|{root.Description}|{string.Join(",", root.Subcommands.Keys.Order(StringComparer.Ordinal))}");

        using ChatLog chat = host.Chat.Record();
        await player.SayAsync("hello pharoschat");
        ChatMessage message = Assert.Single(chat.Messages);
        Assert.Contains("hello pharos-chat", message.FinalText, StringComparison.Ordinal);
        Observe<ChatDriver>(observations,
            $"{message.PlayerName}|{message.OriginalText}|{message.FinalText}|{message.FinalPlainText}|{message.Consumed}");
    }

    private static async Task ExerciseMeasurementAsync(EmbeddedServerHost host, BlockPos origin, List<string> observations)
    {
        ServerProfile profile = await host.Profile.MeasureAsync(20);
        Assert.Equal(20, profile.Ticks);
        Assert.Equal(20, profile.TickTimes.Count);
        Assert.NotEmpty(profile.Systems);
        string systems = string.Join(";", profile.Systems.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}|{pair.Value.Calls}|{pair.Value.Ticks}|{pair.Value.Instances}"));
        Observe<ServerProfileDriver>(observations, $"{profile.Ticks}|{profile.TickTimes.Count}|{systems}");

        host.RunOnGameThread(() =>
        {
            IServerChunk chunk = host.Api.WorldManager.AllLoadedChunks.Values.First();
            chunk.SetModdata("pharosproof:save", new byte[2048]);
        });
        SaveProfile save = await host.Saves.MeasureAsync();
        Assert.True(save.SaveGame.Count > 0);
        Assert.Contains(save.ModData, entry => entry.Key == "pharosproof:save" && entry.Bytes == 2048);
        string categories = string.Join(";", save.Categories.OrderBy(category => category.Name, StringComparer.Ordinal)
            .Select(category => $"{category.Name}|{category.Bytes}|{category.Count}"));
        string modData = string.Join(";", save.ModData.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => $"{entry.Key}|{entry.Mod}|{entry.Bytes}"));
        Observe<ServerSavesDriver>(observations, $"{save.TotalBytes}|{categories}|{modData}");

        BlockPos worldgen = origin.AddCopy(5, 8, 5);
        Block hook = host.RunOnGameThread(() => host.Api.World.GetBlock(new AssetLocation("pharoshookmod:hooksurface"))!);
        long callsBefore = HookCallCount(hook, WorldgenProbe);
        bool placed = host.Worldgen.TryPlaceBlockForWorldGen("pharoshookmod:hooksurface", worldgen, BlockFacing.UP, seed: 307);
        long callsAfter = HookCallCount(hook, WorldgenProbe);
        Assert.True(callsAfter > callsBefore, "ServerWorldgenDriver did not invoke the target block's worldgen hook.");
        Observe<ServerWorldgenDriver>(observations, $"{placed}|{callsAfter - callsBefore}|{BlockCode(host, worldgen)}");
    }

    private static async Task ExerciseLoadAsync(EmbeddedServerHost host, BlockPos origin, List<string> observations)
    {
        LoadArea area = new(origin.AddCopy(-12, -1, -12), origin.AddCopy(12, 4, 12));
        List<BotPositionSample[]> trajectories = [];
        void CapturePositions()
        {
            if (ServerProfiler.Active is not { IsGameThread: true }) return;
            ServerTestPlayer[] bots = host.TestPlayers
                .Where(bot => bot.PlayerName?.StartsWith("PharosLoad", StringComparison.Ordinal) == true)
                .OrderBy(bot => bot.PlayerUID, StringComparer.Ordinal)
                .ToArray();
            trajectories.Add(bots.Select(bot =>
            {
                EntityPlayer entity = bot.Entity ?? throw new InvalidOperationException($"Load bot {bot.PlayerUID} has no entity during a measured tick.");
                return new BotPositionSample(bot.PlayerUID, entity.Pos.X, entity.Pos.Z);
            }).ToArray());
        }

        host.TickProcessed += CapturePositions;
        LoadReport report;
        try
        {
            report = await host.Load.Crowd(2, BotBehaviour.Wander(area, seed: Seed))
                .RunAsync(ticks: 10, warmupTicks: 2);
        }
        finally
        {
            host.TickProcessed -= CapturePositions;
        }

        Assert.Equal(2, report.Players);
        Assert.Equal(10, report.Ticks);
        Assert.Equal(10, trajectories.Count);
        string[] botUids = trajectories[0].Select(bot => bot.PlayerUid).ToArray();
        Assert.Equal(2, botUids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(trajectories, sample => Assert.Equal(botUids, sample.Select(bot => bot.PlayerUid)));
        foreach (string uid in botUids)
        {
            int distinctPositions = trajectories
                .Select(sample => sample.Single(bot => bot.PlayerUid == uid))
                .Select(bot => (bot.X, bot.Z))
                .Distinct()
                .Count();
            Assert.True(distinctPositions > 1, $"Load bot {uid} did not move horizontally during measured ticks.");
        }

        string trajectory = string.Join("/", trajectories.Select(sample => string.Join(";", sample.Select(bot =>
            string.Create(CultureInfo.InvariantCulture, $"{bot.PlayerUid}:{bot.X:R},{bot.Z:R}")))));
        Observe<LoadDriver>(observations,
            $"{report.Players}|{report.SpawnedEntities}|{report.Ticks}|{report.ActionsSent}|{report.ActionsSkipped}|{trajectory}");
    }

    private sealed record BotPositionSample(string PlayerUid, double X, double Z);

    private static async Task ExerciseLifecycleAsync(EmbeddedServerHost host, List<string> observations)
    {
        Observe<ServerLifecycleDriver>(observations,
            $"{host.Lifecycle.CurrentRunPhase}|{host.Lifecycle.Phases.Count}|{host.Lifecycle.IsSuspended}|{host.Lifecycle.IsShuttingDown}");

        string[] serverThreads = host.Threads.All
            .Select(thread => thread.Name)
            .Where(name => name is "Relight" or "ServerBlockTicks")
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] expectedThreads = ["Relight", "ServerBlockTicks"];
        Assert.Equal(expectedThreads, serverThreads);
        Observe<ServerThreadDriver>(observations, string.Join(",", serverThreads));

        int taskRuns = 0;
        const string taskCode = "pharos-replay-lifecycle-drain";
        host.Api.Event.EnqueueMainThreadTask(() => taskRuns++, taskCode);
        host.Ticks(1);
        ServerMainThreadTaskRecord task = Assert.Single(host.MainThreadTasks.All, record => record.Code == taskCode);
        Assert.Equal(ServerMainThreadTaskState.Completed, task.State);
        Assert.Equal(1, taskRuns);
        Observe<ServerMainThreadTaskDriver>(observations, $"{task.State}|{taskRuns}");

        int timerRuns = 0;
        long previousTimerId = host.Timers.All.Select(timer => timer.Id).DefaultIfEmpty(0).Max();
        host.RunOnGameThread(() => host.Api.Event.Timer(() => timerRuns++, interval: 3600));
        ServerTimerRecord timer = Assert.Single(host.Timers.All, record => record.Id > previousTimerId);
        Assert.True(timer.IsRegistered);
        Assert.Equal(3600d, timer.IntervalSeconds);
        bool fired = await host.Timers.FireAsync(timer.Id);
        Assert.True(fired);
        Assert.Equal(1, timerRuns);
        Observe<ServerTimerDriver>(observations,
            $"{timer.IntervalSeconds.ToString("R", CultureInfo.InvariantCulture)}|{fired}|{timerRuns}");
    }

    private static long HookCallCount(Block block, string probe)
    {
        object? calls = block.GetType().GetMethod("CallCount", BindingFlags.Public | BindingFlags.Instance)?.Invoke(block, [probe]);
        if (calls is long value) return value;
        throw new InvalidOperationException($"The hook block {block.GetType().FullName} does not expose its {probe} call count.");
    }

    private const string WorldgenProbe = "Block.Boolean TryPlaceBlockForWorldGen(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.IRandom, Vintagestory.API.Common.BlockPatchAttributes)";

    private static void StageMods(string group, ServerSandbox sandbox)
    {
        string output = AppContext.BaseDirectory;
        if (group == "communication")
        {
            string[] mods = [
                Path.Combine(output, "TestMods", "pharosnetmod"),
                Path.Combine(output, "TestMods", "pharoscommandmod"),
            ];
            ScenarioAttributes.StageMods(mods, sandbox.ModsPath);
        }
        else if (group == "structures")
        {
            ScenarioAttributes.StageMods([Path.Combine(output, "TestMods", "pharosstructuremod")], sandbox.ModsPath);
        }
        else if (group == "measurement")
        {
            IReadOnlyList<string> mods = ScenarioAttributes.ServerMods(typeof(HookModSource));
            ScenarioAttributes.StageServerMods(typeof(HookModSource), mods, sandbox.ModsPath);
        }
    }

    private static string BlockCode(EmbeddedServerHost host, BlockPos pos) => host.GetBlock(pos).Code.ToString();

    private static int SlotOf(EmbeddedServerHost host, ServerTestPlayer player, string code) => host.RunOnGameThread(() =>
    {
        IInventory hotbar = player.Player!.InventoryManager.GetHotbarInventory();
        return Enumerable.Range(0, hotbar.Count)
            .First(index => hotbar[index]?.Itemstack?.Collectible?.Code.ToString() == code);
    });

    private static bool IsSurvivalType(object instance, string name)
    {
        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName == $"Vintagestory.GameContent.{name}" && type.Assembly.GetName().Name == "VSSurvivalMod") return true;
        }

        return false;
    }

    private static string DropSummary(DropDistribution drops) =>
        $"{drops.Rolls}|" + string.Join(";", drops.Entries.OrderBy(entry => entry.Code, StringComparer.Ordinal)
            .Select(entry => $"{entry.Code}|{entry.Rolls}|{entry.Amount.ToString("R", CultureInfo.InvariantCulture)}"));

    private static string Stock(TradeStockEntry entry) => $"{entry.Code}:{entry.Price}:{entry.Stock}";

    private static string ReplayPath(IReadOnlyList<ProjectileSample> path) =>
        string.Join(";", path.Select(sample =>
            $"{sample.Position.X.ToString("R", CultureInfo.InvariantCulture)}," +
            $"{sample.Position.Y.ToString("R", CultureInfo.InvariantCulture)}," +
            $"{sample.Position.Z.ToString("R", CultureInfo.InvariantCulture)}"));

    private static string Driver<T>() where T : class => typeof(T).FullName!;

    private static string DriverOf(string observation) => observation[..observation.IndexOf(':')];

    private static bool IsGameplayDriver(Type type)
    {
        if (!type.IsClass || type.IsAbstract || !type.IsPublic || !type.Name.EndsWith("Driver", StringComparison.Ordinal)) return false;
        string? ns = type.Namespace;
        return ns == "Zaldaryon.Pharos.Items" || ns == "Zaldaryon.Pharos.Server" ||
               ns?.StartsWith("Zaldaryon.Pharos.Server.", StringComparison.Ordinal) == true;
    }

    private static void Observe<TDriver>(List<string> observations, string value) where TDriver : class =>
        observations.Add($"{Driver<TDriver>()}:{value}");

    private static void AssertReplayObservationsAreIdentical(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        Assert.Equal(first.Count, second.Count);
        for (int index = 0; index < first.Count; index++)
        {
            Assert.True(first[index] == second[index],
                $"Driver observations first diverged at index {index}: first '{first[index]}', second '{second[index]}'.");
        }
    }

    private static void AssertReplayStateIsIdentical(StateHashFile first, StateHashFile second)
    {
        StateHashDivergence? divergence = StateHashFile.Compare(first, second);
        string divergenceDetails = divergence is { Kind: "diverged" } sample
            ? $"State hashes first diverged at sample {sample.Index}, tick +{first.Ticks[sample.Index].Tick - first.StartTick}: " +
              $"{string.Join(", ", sample.Parts)}; first {first.Ticks[sample.Index]}, second {second.Ticks[sample.Index]}."
            : $"State hashes first diverged: {divergence}.";
        Assert.True(divergence is null, divergenceDetails);
        Assert.Equal(first.Truncated, second.Truncated);
        Assert.NotEmpty(first.Ticks);

        for (int index = 0; index < first.Ticks.Count; index++)
        {
            long firstRelativeTick = first.Ticks[index].Tick - first.StartTick;
            long secondRelativeTick = second.Ticks[index].Tick - second.StartTick;
            Assert.True(firstRelativeTick == secondRelativeTick,
                $"State hash samples first diverged in timing at sample {index}: first tick +{firstRelativeTick}, second tick +{secondRelativeTick}.");
        }
    }

    private static GameplayEventSnapshot Snapshot(GameEventRecord record, long startTick)
    {
        string detail = record switch
        {
            BlockPlaced placed => $"{placed.Player.PlayerUID}|{placed.OldBlockId}|{Position(placed.Pos)}|{placed.Stack?.Collectible?.Code}|{placed.Stack?.StackSize}",
            BlockBroken broken => $"{broken.Player.PlayerUID}|{broken.OldBlockId}|{Position(broken.Pos)}",
            BlockUsed used => $"{used.Player.PlayerUID}|{Position(used.Pos)}",
            PlayerDied died => $"{died.Player.PlayerUID}|{Damage(died.Source)}",
            PlayerRespawned respawned => respawned.Player.PlayerUID,
            GameModeChanged mode => $"{mode.Player.PlayerUID}|{mode.Mode}",
            ActiveSlotChanged slot => $"{slot.Player.PlayerUID}|{slot.FromSlot}|{slot.ToSlot}",
            EntityInteracted interaction => $"{interaction.Player.PlayerUID}|{interaction.Code}|{interaction.EntityId}|{interaction.Mode}|{interaction.Stack?.Collectible?.Code}|{interaction.Stack?.StackSize}",
            EntitySpawnAttempted attempt => $"{attempt.Code}|{Vector(attempt.Position)}|{attempt.HerdId}|{attempt.OnGameThread}",
            EntitySpawned spawned => $"{spawned.Code}|{spawned.EntityId}",
            EntityDied died => $"{died.Code}|{died.EntityId}|{Damage(died.Source)}",
            EntityDespawned despawned => $"{despawned.Code}|{despawned.EntityId}|{despawned.Reason?.Reason}",
            EntityMounted mounted => $"{mounted.Code}|{mounted.EntityId}|{mounted.Seat?.SeatId}",
            EntityUnmounted unmounted => $"{unmounted.Code}|{unmounted.EntityId}|{unmounted.Seat?.SeatId}",
            WorldSaved => "saved",
            _ => throw new InvalidOperationException($"No structured replay snapshot is defined for {record.GetType().FullName}.")
        };
        return new(record.GetType().Name, record.Index, record.Step - startTick, detail);
    }

    private static string Damage(DamageSource? source) => source == null
        ? "none"
        : $"{source.Source}|{source.Type}|{source.SourceEntity?.Code}";

    private static string Position(BlockPos pos) => $"{pos.X},{pos.Y},{pos.Z}";

    private static string Vector(Vec3d pos) =>
        $"{pos.X.ToString("R", CultureInfo.InvariantCulture)},{pos.Y.ToString("R", CultureInfo.InvariantCulture)},{pos.Z.ToString("R", CultureInfo.InvariantCulture)}";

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

    private sealed record ReplayEvidence(
        StateHashFile State,
        IReadOnlyList<GameplayEventSnapshot> Events,
        IReadOnlyList<string> Observations);

    private sealed record GameplayEventSnapshot(string Kind, long Index, long RelativeTick, string Detail);

    [ServerMods(FromProject = "../../../TestMods/pharoshookmod/PharosHookMod.csproj")]
    private sealed class HookModSource;
}
