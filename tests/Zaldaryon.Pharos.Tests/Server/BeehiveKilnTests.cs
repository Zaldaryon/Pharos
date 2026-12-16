using System.Reflection;
using System.Runtime.ExceptionServices;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class BeehiveKilnTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task BeehiveKiln_ReportsItsOrientationAndMissingStructureBlocks()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0);
        Server.SetBlock(pos, "game:air");
        Server.SetBlock(pos.UpCopy(), "game:air");
        Server.SetBlock(pos.DownCopy(), "game:rock-granite");

        (bool Placed, string Failure) placement = Server.RunOnGameThread(() =>
        {
            Block door = Api!.World.GetBlock(new AssetLocation("game:doorkiln-tier1"))!;
            BlockSelection selection = new(pos.Copy(), BlockFacing.UP, door)
            {
                HitPosition = new Vec3d(0.5, 0.5, 0.5),
            };
            string failure = string.Empty;
            return (door.TryPlaceBlock(Api.World, player.Player!, new ItemStack(door), selection, ref failure), failure);
        });
        Assert.True(placement.Placed, placement.Failure);

        BeehiveKilnFacade kiln = Server.Firing.BeehiveKiln(pos);

        Assert.Contains(kiln.Orientation, new[] { "north", "west", "south", "east" });
        StructureCheck incomplete = kiln.Structure;
        Assert.False(incomplete.Complete);
        Assert.NotEmpty(incomplete.Missing);
        Assert.Equal(0, kiln.TotalHoursHeatReceived);
        Assert.Equal(0, await kiln.HeatAsync(TimeSpan.FromSeconds(6)));
    }

    [ServerScenario]
    public async Task BeehiveKiln_AccumulatesHeatOnlyAfterACompleteClosedStructureAndBurningFuel()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(4, 3, 0);
        for (int x = -3; x <= 3; x++)
        {
            for (int y = -2; y <= 5; y++)
            {
                for (int z = -5; z <= 2; z++) Server.SetBlock(pos.AddCopy(x, y, z), "game:air");
            }
        }
        Server.SetBlock(pos.DownCopy(), "game:rock-granite");

        Block door = Api.World.GetBlock(new AssetLocation("game:doorkiln-tier1"))!;
        MultiblockStructure source = door.Attributes["multiblockStructure"].AsObject<MultiblockStructure>()!;
        MultiblockStructure structure = Copy(source);
        BlockSelection selection = new(pos.Copy(), BlockFacing.UP, door)
        {
            HitPosition = new Vec3d(0.5, 0.5, 0.5),
        };
        string failure = string.Empty;
        Assert.True(door.TryPlaceBlock(Api.World, player.Player!, new ItemStack(door), selection, ref failure), failure);

        BeehiveKilnFacade kiln = Server.Firing.BeehiveKiln(pos);
        float rotation = kiln.Orientation switch
        {
            "north" => 0,
            "west" => 90,
            "south" => 180,
            "east" => 270,
            _ => throw new InvalidOperationException($"Unexpected beehive orientation {kiln.Orientation}."),
        };
        structure.InitForUse(rotation);
        foreach (BlockOffsetAndNumber offset in structure.TransformedOffsets!)
        {
            string code = offset.W switch
            {
                1 => "game:refractorybricks-good-tier1",
                2 => "game:multiblock-monolithic-0-p1-0",
                3 => "game:doorkiln-tier1",
                4 => "game:cokeovendoor-closed-north",
                5 => "game:refractorybrickgrating-good-tier1",
                6 or 7 or 8 => "game:air",
                _ => throw new InvalidOperationException($"Unexpected beehive structure block number {offset.W}."),
            };
            if (offset.W == 3) continue;
            Server.SetBlock(pos.AddCopy(offset.X, offset.Y, offset.Z), code);
        }

        StructureCheck complete = kiln.Structure;
        Assert.True(complete.Complete, string.Join("; ", complete.Missing.Select(missing => $"{missing.Pos}: expected {missing.Expected}, found {missing.Actual ?? "air"}")));
        Assert.Equal(0, kiln.TotalHoursHeatReceived);

        BlockFacing orientation = BlockFacing.HORIZONTALS.Single(face => face.Code == kiln.Orientation);
        BlockPos fuelCenter = pos.AddCopy(orientation.Normali * 2).DownCopy(2);
        List<BlockPos> fuelPositions = [];
        foreach (int x in new[] { -1, 0, 1 })
        {
            foreach (int z in new[] { -1, 0, 1 })
            {
                BlockPos fuelPos = fuelCenter.AddCopy(x, 0, z);
                fuelPositions.Add(fuelPos);
                Server.SetBlock(fuelPos.DownCopy(), "game:rock-granite");
                Server.SetBlock(fuelPos, "game:groundstorage");
            }
        }

        Server.RunOnGameThread(() =>
        {
            foreach (BlockPos fuelPos in fuelPositions)
            {
                BlockEntity be = Api.World.BlockAccessor.GetBlockEntity(fuelPos)!;
                InventoryBase inventory = (InventoryBase)GetMember(be, "Inventory")!;
                inventory[0].Itemstack = new ItemStack(Api.World.GetItem(new AssetLocation("game:firewood")), 16);
                inventory[0].MarkDirty();
                CallNative(be, "DetermineStorageProperties", (object?)null);
                CallNative(be, "UpdateIgnitable");
                Assert.True((bool)GetMember(be, "CanIgnite")!, $"Ground storage at {fuelPos} cannot burn firewood.");
                CallNative(be, "TryIgnite");
                Assert.True((bool)GetMember(be, "IsBurning")!, $"Ground storage at {fuelPos} did not ignite.");
            }
        });

        Server.Calendar.Freeze();
        double first = await kiln.HeatAsync(TimeSpan.FromHours(1));
        double second = await kiln.HeatAsync(TimeSpan.FromHours(1));

        Assert.Equal(0, first, 4);
        Assert.Equal(1, second, 4);
        Assert.Equal(second, kiln.TotalHoursHeatReceived);
    }

    private static MultiblockStructure Copy(MultiblockStructure source) => new()
    {
        BlockNumbers = source.BlockNumbers.ToDictionary(
            pair => new AssetLocation(pair.Key.Domain, pair.Key.Path),
            pair => pair.Value),
        Offsets = source.Offsets.Select(offset => new BlockOffsetAndNumber
        {
            X = offset.X,
            Y = offset.Y,
            Z = offset.Z,
            W = offset.W,
        }).ToList(),
        OffsetsOrientation = source.OffsetsOrientation,
    };

    private static object? GetMember(object target, string name)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        return target.GetType().GetProperty(name, flags)?.GetValue(target)
            ?? target.GetType().GetField(name, flags)?.GetValue(target);
    }

    private static object? CallNative(object target, string name, params object?[] args)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        MethodInfo method = target.GetType().GetMethods(flags).Single(candidate => candidate.Name == name && candidate.GetParameters().Length == args.Length);
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
