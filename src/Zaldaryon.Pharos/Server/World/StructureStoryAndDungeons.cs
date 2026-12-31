using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>Reads the native story structure registry and its worldgen exclusions.</summary>
public sealed class StoryStructureInspector
{
    private const string SystemName = "Vintagestory.GameContent.GenStoryStructures";
    private readonly StructureDriver _driver;
    internal StoryStructureInspector(StructureDriver driver) => _driver = driver;

    /// <summary>Story locations that the game attempted to generate but could not place.</summary>
    public IReadOnlyList<string> Missing => _driver.Host.RunOnGameThread(() => _driver.Quiesce(() =>
        Array.AsReadOnly(StructureDriver.Objects(GameMembers.Call(_driver.NativeSystem(SystemName), "GetMissingStructures"))
            .Cast<string>().Order(StringComparer.Ordinal).ToArray())));

    /// <summary>Copied locations from the story generator's live registry.</summary>
    public IReadOnlyList<StructureLocation> Locations => _driver.Host.RunOnGameThread(() => _driver.Quiesce(() =>
    {
        object system = _driver.NativeSystem(SystemName);
        return Array.AsReadOnly(StructureDriver.Objects(GameMembers.Get(system, "Structures")).Select(pair =>
        {
            var location = (IStructureLocation)GameMembers.Get(pair, "Value")!;
            return new StructureLocation(location.Code, location.Location,
                (bool)GameMembers.Get(location, "DidGenerate")!, _driver.IsProtected(location.Location));
        }).OrderBy(location => location.Code, StringComparer.Ordinal).ToArray());
    }));

    /// <summary>Asks the native story generator whether a worldgen category is blocked at a position.</summary>
    public bool PreventPlacementAt(int x, int z, int category) => _driver.Host.RunOnGameThread(() => _driver.Quiesce(() =>
        (bool)GameMembers.Call(_driver.NativeSystem(SystemName), "PreventPlacementAt", x, z, category)!));


}

/// <summary>An independent dungeon tile from a native generation plan.</summary>
public sealed class DungeonTileRecord
{
    private readonly Cuboidi _bounds;
    internal DungeonTileRecord(string code, string schematic, int rotation, Cuboidi bounds)
        => (Code, Schematic, Rotation, _bounds) = (code, schematic, rotation, bounds.Clone());
    /// <summary>Native tile identifier.</summary>
    public string Code { get; }
    /// <summary>Resolved schematic asset.</summary>
    public string Schematic { get; }
    /// <summary>Rotation in degrees.</summary>
    public int Rotation { get; }
    /// <summary>Native tile bounds, exclusive at the upper coordinates.</summary>
    public Cuboidi Bounds => _bounds.Clone();
}

/// <summary>The native tiled-dungeon solver's result.</summary>
public sealed class DungeonPlan
{
    private readonly Cuboidi? _bounds;
    internal DungeonPlan(string code, IReadOnlyList<DungeonTileRecord> tiles, Cuboidi? bounds)
        => (Code, Tiles, _bounds) = (code, tiles, bounds?.Clone());
    /// <summary>The dungeon definition.</summary>
    public string Code { get; }
    /// <summary>Whether the native solver found a plan.</summary>
    public bool Found => _bounds != null;
    /// <summary>The native plan's tiles, in placement order.</summary>
    public IReadOnlyList<DungeonTileRecord> Tiles { get; }
    /// <summary>The full plan boundaries, including reserved surface space.</summary>
    public Cuboidi? Bounds => _bounds?.Clone();
}

public sealed partial class StructureDriver
{
    /// <summary>Runs the native tiled-dungeon solver with a fixed seed and live generated records as obstacles.</summary>
    /// <remarks>Planning does not stamp blocks or mutate the map region. Generate the area to inspect naturally placed dungeons.</remarks>
    [TimeDomain(TimeDomain.Random)]
    public DungeonPlan PlanDungeon(string code, BlockPos pos, int minTiles, int maxTiles, int seed = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ValidatePosition(pos);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minTiles);
        if (maxTiles < minTiles || maxTiles > 512) throw new ArgumentOutOfRangeException(nameof(maxTiles));
        BlockPos target = pos.Copy();
        return _host.RunOnGameThread(() => Quiesce(() =>
        {
            object native = NativeSystem(TiledSystem);
            object config = GameMembers.Get(native, "Tcfg") ?? throw new InvalidOperationException("The native tiled-dungeon config is not initialized.");
            var byCode = (IDictionary)GameMembers.Get(config, "DungeonsByCode")!;
            var assetCode = new AssetLocation(code);
            object dungeon = byCode[code] ?? (assetCode.Domain == "game" ? byCode[assetCode.Path] : null) ?? throw new ArgumentException($"Unknown tiled dungeon '{code}'.", nameof(code));
            var random = new LCGRandom(seed);
            random.InitPositionSeed(target.X, target.Z);
            var existing = _host.Api.WorldManager.AllLoadedMapRegions.Values.SelectMany(region => region.GeneratedStructures).ToList();
            object? plan = GameMembers.Call(native, "TryPregenerateTiledDungeon", random, dungeon, existing, target, minTiles, maxTiles);
            if (plan == null) return new DungeonPlan(code, Array.Empty<DungeonTileRecord>(), null);
            var tiles = Objects(GameMembers.Get(plan, "TilePlaceTasks")).Select(tile =>
            {
                var tilePos = (BlockPos)GameMembers.Get(tile, "Pos")!;
                var bounds = new Cuboidi(tilePos.X, tilePos.Y, tilePos.Z,
                    checked(tilePos.X + (int)GameMembers.Get(tile, "SizeX")!), checked(tilePos.Y + (int)GameMembers.Get(tile, "SizeY")!),
                    checked(tilePos.Z + (int)GameMembers.Get(tile, "SizeZ")!));
                return new DungeonTileRecord((string)GameMembers.Get(tile, "TileCode")!, GameMembers.Get(tile, "FileName")!.ToString()!,
                    90 * (int)GameMembers.Get(tile, "Rotation")!, bounds);
            }).ToArray();
            return new DungeonPlan((string)GameMembers.Get(plan, "Code")!, Array.AsReadOnly(tiles), (Cuboidi)GameMembers.Get(plan, "DungeonBoundaries")!);
        }));
    }
}
