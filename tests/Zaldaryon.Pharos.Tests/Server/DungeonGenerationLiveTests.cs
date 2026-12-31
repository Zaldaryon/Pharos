using System.Collections;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using Xunit.Abstractions;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(seed: 12345, playStyle: "surviveandbuild", worldType: "standard", Isolation = Isolation.Restart)]
public sealed class DungeonGenerationLiveTests(ITestOutputHelper output) : ServerScenarioBase
{
    [ServerScenario]
    public async Task NativeWorldgenMaterializesCompleteDungeon()
    {
        var (spawn, regionSize) = Server.RunOnGameThread(() =>
            (Server.Api.World.DefaultSpawnPosition.AsBlockPos.Copy(), Server.Api.WorldManager.RegionSize));
        var known = Server.Structures.Dungeons();
        BlockPos probeTarget = spawn;
        output.WriteLine($"Spawn: {spawn}, regionSize={regionSize}, existing={known.Count}");
        var offsets = new (int X, int Z)[] { (4,0), (-4,0), (0,4), (0,-4), (4,4), (-4,-4), (8,0), (0,8) };
        foreach (var (dx, dz) in offsets)
        {
            if (known.Count > 0) break;
            var p = spawn.AddCopy(dx * regionSize, 0, dz * regionSize);
            probeTarget = p;
            await Server.EnsureChunksLoadedAsync(p, p, maxTicks: 6000);
            known = Server.Structures.Dungeons();
            output.WriteLine($"Probed {p}: {known.Count} native locations");
        }
        Assert.NotEmpty(known);
        // Different game versions prefetch different numbers of neighbouring map regions.
        // Select relative to the requested generation point, not the incidental number/order of plans.
        var selected = known.OrderBy(d => probeTarget.HorDistanceSqTo(
                (d.Bounds.X1 + d.Bounds.X2) / 2, (d.Bounds.Z1 + d.Bounds.Z2) / 2))
            .ThenBy(d => d.Bounds.X1).ThenBy(d => d.Bounds.Z1).First();
        Assert.Null(selected.Generated);
        output.WriteLine($"Selected: {selected.Code} {selected.Bounds}");
        var b = selected.Bounds;
        var min = new BlockPos(b.X1, b.Y1, b.Z1, 0);
        var max = new BlockPos(b.X2 - 1, b.Y2 - 1, b.Z2 - 1, 0);
        var columns = await Server.EnsureChunksLoadedAsync(min, max, maxTicks: 12000);
        output.WriteLine($"Loaded columns: {columns.Count}");
        var complete = Server.RunOnGameThread(() => Server.Structures.Quiesce(() =>
        {
            var task = FindTask(selected);
            var underground = Tiles(task, "TilePlaceTasks");
            var surface = Tiles(task, "SurfacePlaceTasks");
            Assert.NotEmpty(underground);
            Assert.True(surface.Length > 1, "Expected both shaft and surface tasks.");
            Assert.Equal("surface", (string)Read(surface[^1], "TileCode")!);
            return BoundsOf(underground.Concat(surface));
        }));
        // DungeonBoundaries reserves horizontal shaft space, but its Y range is underground-only.
        var loaded = await Server.EnsureChunksLoadedAsync(
            new BlockPos(complete.X1, complete.Y1, complete.Z1, 0),
            new BlockPos(complete.X2 - 1, complete.Y2 - 1, complete.Z2 - 1, 0), maxTicks: 12000);
        Assert.NotEmpty(loaded);
        var records = Server.Structures.Generated(complete);
        var evidence = Server.RunOnGameThread(() => Server.Structures.Quiesce(() =>
        {
            var task = FindTask(selected);
            var underground = Tiles(task, "TilePlaceTasks");
            var surface = Tiles(task, "SurfacePlaceTasks");
            var tiled = Server.Structures.NativeSystem("Vintagestory.ServerMods.ModSystemTiledDungeons");
            object config = Read(tiled, "Tcfg")!;
            var dungeon = ((IDictionary)Read(config, "DungeonsByCode")!)[selected.Code]!;
            var rock = Server.Api.World.GetBlock(new AssetLocation((string)Read(task, "RockBlockCode")!));
            Assert.NotNull(rock);
            var remaps = Read(dungeon, "resolvedRockTypeRemaps") as Dictionary<int, Dictionary<int, int>>;
            var layers = (Read(dungeon, "replacewithblocklayersBlockids") as int[] ?? []).ToHashSet();
            var world = Server.Api.World;
            var accessor = world.BlockAccessor;
            var containers = new HashSet<BlockPos>();
            int exact = 0, natural = 0, looseRockVariants = 0, skipped = 0, blockEntities = 0;
            // The cave patch may legally replace one already-placed loose rock with another of
            // the same material. Check the narrow oracle against actual registered native blocks.
            var looseStones = world.GetBlock(new AssetLocation("game:loosestones-granite-free"));
            var looseBoulders = world.GetBlock(new AssetLocation("game:looseboulders-granite-free"));
            var otherRock = world.GetBlock(new AssetLocation("game:looseboulders-basalt-free"));
            var solidRock = world.GetBlock(new AssetLocation("game:rock-granite"));
            Assert.True(LooseRockPostPassReplacement(looseStones, looseBoulders, underground: true));
            Assert.True(LooseRockPostPassReplacement(looseBoulders, looseStones, underground: true));
            Assert.False(LooseRockPostPassReplacement(looseStones, looseBoulders, underground: false));
            Assert.False(LooseRockPostPassReplacement(looseStones, otherRock, underground: true));
            Assert.False(LooseRockPostPassReplacement(solidRock, looseBoulders, underground: true));
            List<string> failures = [];
            foreach (var (tile, above) in underground.Select(t => (t, false)).Concat(surface.Select(t => (t, true))))
            {
                var pos = (BlockPos)Read(tile, "Pos")!;
                var schematic = ResolveSchematic(dungeon, tile, above);
                var bounds = TileBounds(tile);
                Assert.Contains(records, r => r.Group == selected.Code && r.Bounds.ToString() == bounds.ToString());
                int matched = 0;
                var blocksAt = new Dictionary<uint, Block>();
                for (int i = 0; i < schematic.Indices.Count; i++)
                {
                    uint index = schematic.Indices[i];
                    var code = schematic.BlockCodes[schematic.BlockIds[i]];
                    var expected = world.GetBlock(code);
                    Assert.NotNull(expected);
                    if (expected.ForFluidsLayer || layers.Contains(expected.Id))
                    {
                        // Fluid simulation and climate-driven layer replacement are not fixed block IDs.
                        skipped++;
                        continue;
                    }
                    bool carve = schematic.IsFillerOrPath(expected);
                    if (!carve && expected.Code.Path.StartsWith("meta-", StringComparison.Ordinal))
                    {
                        // Generator-only metadata is not intended to appear as a world block.
                        skipped++;
                        continue;
                    }
                    int expectedId = carve ? 0 : expected.Id;
                    if (remaps != null && remaps.TryGetValue(expectedId, out var byRock) &&
                        byRock.TryGetValue(rock.Id, out int mapped)) expectedId = mapped;
                    var at = At(pos, index);
                    var actual = accessor.GetBlock(at, BlockLayersAccess.Solid);
                    var remapped = world.GetBlock(expectedId);
                    blocksAt[index] = remapped;
                    if (actual.Id == expectedId) { exact++; matched++; }
                    else if (LooseRockPostPassReplacement(remapped, actual, at.Y < world.SeaLevel))
                    {
                        looseRockVariants++; natural++; matched++;
                        output.WriteLine($"Native cave decoration at {at}: {remapped.Code} -> {actual.Code}");
                    }
                    else if (NaturalReplacement(remapped, actual)) { natural++; matched++; }
                    else if (failures.Count < 32)
                        failures.Add($"{Read(schematic, "FromFile")} at {at}: expected {remapped.Code}, found {actual.Code}");
                }
                Assert.True(matched > 0, $"No materialized cells in {Read(schematic, "FromFile")} at {pos}");
                foreach (uint index in schematic.BlockEntities.Keys)
                {
                    if (!blocksAt.TryGetValue(index, out var expected) || expected.EntityClass == null) continue;
                    var at = At(pos, index);
                    var entity = accessor.GetBlockEntity(at);
                    Assert.NotNull(entity);
                    Assert.Equal(expected.EntityClass, world.ClassRegistry.GetBlockEntityClass(entity.GetType()));
                    blockEntities++;
                    if (entity is IBlockEntityContainer) containers.Add(at);
                }
            }
            foreach (string failure in failures) output.WriteLine(failure);
            Assert.Empty(failures);
            output.WriteLine($"Dungeon evidence: {underground.Length} underground, {surface.Length} shaft/surface, {exact} exact cells, {natural} native post-pass variants, {skipped} fluid/layer/meta cells excluded, {blockEntities} block entities, {containers.Count} containers, zero unexpected differences");
            output.WriteLine($"Verified {looseRockVariants} same-material loose-rock cave replacements.");
            return containers.ToArray();
        }));
        Assert.NotEmpty(evidence);
        int stacks = 0;
        foreach (BlockPos container in evidence)
        {
            var contents = Server.Structures.Loot.Contents(container);
            Assert.All(contents, stack => Assert.True(stack.StackSize > 0 && stack.Collectible?.Code != null));
            stacks += contents.Count;
        }
        Assert.True(stacks > 0, "No generated container has loot.");
        output.WriteLine($"Read back {stacks} resolved stacks from {evidence.Length} placed containers.");
    }

    private object FindTask(StructureLocation selected)
    {
        var system = Server.Structures.NativeSystem("Vintagestory.ServerMods.GenDungeons");
        var dictionary = (IDictionary)Read(system, "dungeonPlaceTasksByRegion")!;
        return dictionary.Values.Cast<IEnumerable>().SelectMany(v => v.Cast<object>()).Single(t =>
            (string)Read(t, "Code")! == selected.Code &&
            ((Cuboidi)Read(t, "DungeonBoundaries")!).ToString() == selected.Bounds.ToString());
    }

    private static object[] Tiles(object task, string name) =>
        (Read(task, name) as IEnumerable)?.Cast<object>().ToArray() ?? [];

    private static Cuboidi TileBounds(object tile)
    {
        var p = (BlockPos)Read(tile, "Pos")!;
        return new Cuboidi(p.X, p.Y, p.Z, p.X + (int)Read(tile, "SizeX")!,
            p.Y + (int)Read(tile, "SizeY")!, p.Z + (int)Read(tile, "SizeZ")!);
    }

    private static Cuboidi BoundsOf(IEnumerable<object> tiles)
    {
        var boxes = tiles.Select(TileBounds).ToArray();
        return new Cuboidi(boxes.Min(b => b.X1), boxes.Min(b => b.Y1), boxes.Min(b => b.Z1),
            boxes.Max(b => b.X2), boxes.Max(b => b.Y2), boxes.Max(b => b.Z2));
    }

    private static BlockSchematic ResolveSchematic(object dungeon, object tile, bool above)
    {
        var code = (string)Read(tile, "TileCode")!;
        var rotation = (int)Read(tile, "Rotation")!;
        var file = Read(tile, "FileName")!.ToString();
        if (above && code == "surface")
            return (BlockSchematic)((Array)Read(dungeon, "Surface")!).GetValue(rotation)!;
        var definition = above ? Read(dungeon, "StairCase")! : dungeon;
        var native = ((IDictionary)Read(definition, "TilesByCode")!)[code]!;
        var variants = ((IEnumerable)Read(native, "ResolvedSchematics")!).Cast<Array>();
        return (BlockSchematic)variants.Single(v => string.Equals(Read(v.GetValue(0)!, "FromFile")!.ToString(), file, StringComparison.Ordinal)).GetValue(rotation)!;
    }

    // Deposits and cave decorations run in the real worldgen pipeline. Do not accept arbitrary
    // substitutions: these cases are constrained to raw stone or carved air, never furniture,
    // walls made of manufactured blocks, or containers.
    // Native loose-rock cave patches can replace a block with Replaceable >= 6000.
    // Accept only a free loose stone/boulder swapped for its same-rock counterpart below sea
    // level. A different rock, solid construction, furniture or any other block still fails.
    private static bool LooseRockPostPassReplacement(Block expected, Block actual, bool underground)
    {
        if (!underground || expected.Replaceable < 6000 ||
            expected.Code.Domain != "game" || actual.Code.Domain != "game") return false;
        string from = expected.Code.Path, to = actual.Code.Path;
        const string stones = "loosestones-", boulders = "looseboulders-";
        if (!from.EndsWith("-free", StringComparison.Ordinal)) return false;
        if (from.StartsWith(stones, StringComparison.Ordinal)) return to == boulders + from[stones.Length..];
        if (from.StartsWith(boulders, StringComparison.Ordinal)) return to == stones + from[boulders.Length..];
        return false;
    }

    private static bool NaturalReplacement(Block expected, Block actual)
    {
        if (expected.Code.Domain != "game" || actual.Code.Domain != "game") return false;
        string from = expected.Code.Path, to = actual.Code.Path;
        if (from.StartsWith("rock-", StringComparison.Ordinal))
        {
            string rock = from["rock-".Length..];
            return to == "cracked" + from ||
                (to.StartsWith("ore-", StringComparison.Ordinal) && to.EndsWith("-" + rock, StringComparison.Ordinal)) ||
                to == "muddygravel"; // Native cave/soil layer.
        }
        return expected.Id == 0 &&
            (to.StartsWith("stalagsection-", StringComparison.Ordinal) || to.StartsWith("looseboulders-", StringComparison.Ordinal));
    }

    private static BlockPos At(BlockPos anchor, uint index) => anchor.AddCopy(
        (int)(index & 1023), (int)((index >> 20) & 1023), (int)((index >> 10) & 1023));

    private static object? Read(object instance, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = instance.GetType();
        return type.GetField(name, flags) is { } field ? field.GetValue(instance)
            : (type.GetProperty(name, flags) ?? throw new MissingMemberException(type.FullName, name)).GetValue(instance);
    }
}
