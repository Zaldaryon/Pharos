using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.Tests.Support;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class MultiblockDriverTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task Check_FindsMissingAndWrongBlocks_WithoutMutatingTheStructure()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(3, 0, 0);
        MultiblockStructure structure = SingleBlockStructure(0, 0, 0);

        Server.SetBlock(pos, "game:rock-granite");
        StructureCheck complete = Server.Multiblocks.Check(structure, pos, "north");

        Assert.True(complete.Complete);
        Assert.Empty(complete.Missing);
        Assert.Null(structure.TransformedOffsets);

        Server.SetBlock(pos, "game:air");
        StructureCheck missing = Server.Multiblocks.Check(structure, pos, "north");

        StructureMismatch absent = Assert.Single(missing.Missing);
        Assert.False(missing.Complete);
        Assert.Equal(pos, absent.Pos);
        Assert.Equal("game:rock-granite", absent.Expected);
        Assert.Null(absent.Actual);

        Server.SetBlock(pos, "game:soil-medium-normal");
        StructureMismatch wrong = Assert.Single(Server.Multiblocks.Check(structure, pos, "north").Missing);
        Assert.Equal("game:soil-medium-normal", wrong.Actual);
        Assert.Null(structure.TransformedOffsets);
    }

    [ServerScenario]
    public async Task Check_RotatesNorthOffsetsToEachHorizontalDirection()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos control = player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0);
        BlockPos north = control.AddCopy(0, 0, -1);
        BlockPos west = control.AddCopy(-1, 0, 0);
        BlockPos south = control.AddCopy(0, 0, 1);
        BlockPos east = control.AddCopy(1, 0, 0);
        MultiblockStructure structure = SingleBlockStructure(0, 0, -1);

        Server.SetBlock(north, "game:rock-granite");
        Server.SetBlock(west, "game:rock-granite");
        Server.SetBlock(south, "game:rock-granite");
        Server.SetBlock(east, "game:rock-granite");
        Assert.True(Server.Multiblocks.Check(structure, control, "north").Complete);
        Assert.True(Server.Multiblocks.Check(structure, control, "west").Complete);
        Assert.True(Server.Multiblocks.Check(structure, control, "south").Complete);
        Assert.True(Server.Multiblocks.Check(structure, control, "east").Complete);
        Assert.Null(structure.TransformedOffsets);
    }

    [ServerScenario]
    public async Task Check_MatchesWildcardAndExplicitAir()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos wildcardPos = player.Entity!.Pos.AsBlockPos.AddCopy(3, 0, 0);
        BlockPos airPos = wildcardPos.AddCopy(1, 0, 0);
        MultiblockStructure structure = new()
        {
            BlockNumbers = new Dictionary<AssetLocation, int>
            {
                [new AssetLocation("game:rock-*")] = 1,
                [new AssetLocation("game:air")] = 2,
            },
            Offsets =
            [
                new BlockOffsetAndNumber { X = 0, Y = 0, Z = 0, W = 1 },
                new BlockOffsetAndNumber { X = 1, Y = 0, Z = 0, W = 2 },
            ],
        };

        Server.SetBlock(wildcardPos, "game:rock-granite");
        Server.SetBlock(airPos, "game:air");

        StructureCheck check = Server.Multiblocks.Check(structure, wildcardPos, "north");

        Assert.True(check.Complete);
        Assert.Empty(check.Missing);
    }

    [ServerScenario]
    public async Task Check_UsesTheLastCodeForADuplicateBlockNumberLikeTheGame()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(3, 0, 0);
        MultiblockStructure structure = new()
        {
            BlockNumbers = new Dictionary<AssetLocation, int>
            {
                [new AssetLocation("game:rock-granite")] = 1,
                [new AssetLocation("game:soil-medium-normal")] = 1,
            },
            Offsets = [new BlockOffsetAndNumber { X = 0, Y = 0, Z = 0, W = 1 }],
        };

        Server.SetBlock(pos, "game:soil-medium-normal");
        Assert.True(Server.Multiblocks.Check(structure, pos, "north").Complete);

        Server.SetBlock(pos, "game:rock-granite");
        StructureMismatch mismatch = Assert.Single(Server.Multiblocks.Check(structure, pos, "north").Missing);
        Assert.Equal("game:soil-medium-normal", mismatch.Expected);
    }

    [ServerScenario]
    public async Task Check_RejectsAnUnknownOrientationBeforeReadingTheWorld()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        MultiblockStructure structure = SingleBlockStructure(0, 0, 0);

        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            Server.Multiblocks.Check(structure, player.Entity!.Pos.AsBlockPos, "up"));

        Assert.Contains("north, west, south or east", error.Message, StringComparison.Ordinal);
    }

    private static MultiblockStructure SingleBlockStructure(int x, int y, int z) => new()
    {
        BlockNumbers = new Dictionary<AssetLocation, int>
        {
            [new AssetLocation("game:rock-granite")] = 1,
        },
        Offsets =
        [
            new BlockOffsetAndNumber { X = x, Y = y, Z = z, W = 1 },
        ],
    };
}
