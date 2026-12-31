using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Server;

/// <summary>A copied record from a native map region, including its schematic and protection.</summary>
public sealed class StructureRecord
{
    private readonly Cuboidi _bounds;
    internal StructureRecord(GeneratedStructure record, bool isProtected)
    {
        NativeCode = record.Code;
        int separator = record.Code.IndexOf('/');
        if (separator > 0 && !record.Code[..separator].EndsWith(".json", StringComparison.Ordinal)) separator = -1;
        Code = separator < 0 ? record.Code : record.Code[(separator + 1)..];
        if (!Code.Contains(':') && separator > 0 && record.Code[..separator].Contains(':'))
            Code = record.Code[..record.Code.IndexOf(':')] + ":" + Code;
        Group = record.Group;
        _bounds = record.Location.Clone();
        Protected = isProtected;
        SuppressesTrees = record.SuppressTreesAndShrubs;
        SuppressesRivulets = record.SuppressRivulets;
    }
    /// <summary>The definition code, qualified with the schematic's domain when available.</summary>
    public string Code { get; }
    /// <summary>The unmodified code stored by the engine, including the schematic name.</summary>
    public string NativeCode { get; }
    /// <summary>The native distance group.</summary>
    public string Group { get; }
    /// <summary>The native structure bounds (upper coordinates are exclusive).</summary>
    public Cuboidi Bounds => _bounds.Clone();
    /// <summary>Whether a native land claim covers the structure.</summary>
    public bool Protected { get; }
    /// <summary>Whether the generator suppresses trees and shrubs here.</summary>
    public bool SuppressesTrees { get; }
    /// <summary>Whether the generator suppresses rivulets here.</summary>
    public bool SuppressesRivulets { get; }
}

/// <summary>The result of a native structure or settlement placement attempt.</summary>
public sealed class StructurePlacement
{
    internal StructurePlacement(IReadOnlyList<StructureRecord> parts, string? reason)
        => (Parts, Reason) = (parts, reason);
    /// <summary>True when the native generator accepted the placement.</summary>
    public bool Placed => Reason == null;
    /// <summary>The generated records for this attempt.</summary>
    public IReadOnlyList<StructureRecord> Parts { get; }
    /// <summary>The native bounds of all placed parts, or null for a refused placement.</summary>
    public Cuboidi? Bounds => Parts.Count == 0 ? null : new Cuboidi(
        Parts.Min(p => p.Bounds.X1), Parts.Min(p => p.Bounds.Y1), Parts.Min(p => p.Bounds.Z1),
        Parts.Max(p => p.Bounds.X2), Parts.Max(p => p.Bounds.Y2), Parts.Max(p => p.Bounds.Z2));
    /// <summary>Why an attempt was refused, or null on success.</summary>
    public string? Reason { get; }
}

/// <summary>A native story or dungeon location.</summary>
public sealed class StructureLocation
{
    private readonly Cuboidi _bounds;
    internal StructureLocation(string code, Cuboidi bounds, bool? generated, bool isProtected)
        => (Code, _bounds, Generated, Protected) = (code, bounds.Clone(), generated, isProtected);
    /// <summary>The location code.</summary>
    public string Code { get; }
    /// <summary>Native location bounds.</summary>
    public Cuboidi Bounds => _bounds.Clone();
    /// <summary>Whether the game reports completed generation of the location; null if the native registry does not record completion.</summary>
    public bool? Generated { get; }
    /// <summary>Whether the location is covered by a land claim.</summary>
    public bool Protected { get; }
}

/// <summary>Native world-generation operations on an embedded server.</summary>
/// <remarks>Use a standard world and restart isolation for placement; native generator metadata persists in the world.</remarks>
public sealed partial class StructureDriver
{
    private const string StructureSystem = "Vintagestory.ServerMods.GenStructures";
    private const string StorySystem = "Vintagestory.GameContent.GenStoryStructures";
    private const string DungeonSystem = "Vintagestory.ServerMods.GenDungeons";
    private const string TiledSystem = "Vintagestory.ServerMods.ModSystemTiledDungeons";
    private readonly EmbeddedServerHost _host;
    internal StructureDriver(EmbeddedServerHost host)
    {
        _host = host;
        Story = new StoryStructureInspector(this);
        Loot = new StructureLootDriver(host);
    }
    /// <summary>Story generator locations, missing locations and exclusion checks.</summary>
    public StoryStructureInspector Story { get; }
    /// <summary>Native loot-vessel and container randomizer sampling.</summary>
    public StructureLootDriver Loot { get; }

    /// <summary>Returns copied generated records intersecting a loaded chunk rectangle.</summary>
    [TimeDomain(TimeDomain.None)]
    public IReadOnlyList<StructureRecord> Generated(WorldgenArea region) => _host.RunOnGameThread(() =>
    {
        var min = region.BlockMin; var max = region.BlockMax;
        return Quiesce(() => Inspect(new(min.X, 0, min.Z, checked(max.X + 1), _host.Api.WorldManager.MapSizeY, checked(max.Z + 1))));
    });

    /// <summary>Returns copied map-region records intersecting native structure bounds.</summary>
    [TimeDomain(TimeDomain.None)]
    public IReadOnlyList<StructureRecord> Generated(Cuboidi bounds)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        Cuboidi copy = bounds.Clone();
        return _host.RunOnGameThread(() => Quiesce(() => Inspect(copy)));
    }

    /// <summary>Attempts native placement at the supplied position, optionally selecting a quarter-turn rotation.</summary>
    /// <remarks>Native climate, terrain, overlap and distance conditions can refuse an attempt. A null rotation delegates orientation to the game.</remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background)]
    public async Task<StructurePlacement> PlaceAsync(string code, BlockPos pos, int? rotation = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ValidatePosition(pos);
        if (rotation.HasValue && rotation.Value is not (0 or 90 or 180 or 270))
            throw new ArgumentOutOfRangeException(nameof(rotation), "Rotation must be 0, 90, 180 or 270 degrees.");
        BlockPos target = pos.Copy();
        int radius = _host.RunOnGameThread(() => Quiesce(() => MatchingDefinitions(code, village: false).Max(d => SchematicRadius(d, false))));
        await LoadNeighbourhood(target, radius, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return _host.RunOnGameThread(() => Quiesce(() => TryDefinitions(code, target, false, (d, p) => PlaceCore(d, p, rotation, _host.Api.World))));
    }

    /// <summary>Attempts native settlement placement and returns the actual generated parts or a refusal.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background)]
    public async Task<StructurePlacement> TryVillageAsync(string code, BlockPos pos, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ValidatePosition(pos);
        BlockPos target = pos.Copy();
        int radius = _host.RunOnGameThread(() => Quiesce(() => MatchingDefinitions(code, village: true).Max(d => SchematicRadius(d, true)) + 26));
        await LoadNeighbourhood(target, radius, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return _host.RunOnGameThread(() => Quiesce(() => TryDefinitions(code, target, true, (d, p) => VillageCore(d, p, _host.Api.World))));
    }

    /// <summary>Returns the native dungeon generator's known planned locations, not guessed from block names.</summary>
    [TimeDomain(TimeDomain.None)]
    public IReadOnlyList<StructureLocation> Dungeons() => _host.RunOnGameThread(() => Quiesce(() =>
        Array.AsReadOnly(Objects(GameMembers.Get(NativeSystem(DungeonSystem), "Dungeons")).Select(entry =>
        {
            var location = (IStructureLocation)entry;
            return new StructureLocation(location.Code, location.Location, null, IsProtected(location.Location));
        }).OrderBy(entry => entry.Code, StringComparer.Ordinal).ThenBy(entry => entry.Bounds.X1).ThenBy(entry => entry.Bounds.Z1).ToArray())));

    /// <summary>Publishes generated structure counts and density under worldgen.structures.</summary>
    [TimeDomain(TimeDomain.None)]
    public void Publish(WorldgenArea region, string metricKey = "all")
    {
        int count = Generated(region).Count;
        string key = FindResult.NormalizeMetricKey(metricKey);
        Zaldaryon.Pharos.Metrics.Metrics.Publish([
            new MetricReading($"worldgen.structures.{key}.count", count, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact),
            new MetricReading($"worldgen.structures.{key}.per_column", count / (double)region.ColumnCount, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact)]);
    }

    internal int MinimumDistance(string group, string code) => _host.RunOnGameThread(() => Quiesce(() =>
    {
        object[] definitions = Definitions(false).Concat(Definitions(true)).Where(d =>
            string.Equals(GameMembers.Get(d, "Group") as string, group, StringComparison.Ordinal)).ToArray();
        object[] matching = definitions.Where(d => MatchesCode((string)GameMembers.Get(d, "Code")!, code)).ToArray();
        return (matching.Length != 0 ? matching : definitions).Select(d => (int)GameMembers.Get(d, "MinGroupDistance")!).DefaultIfEmpty(0).Max();
    }));

    private StructurePlacement PlaceCore(object definition, BlockPos target, int? rotation, IWorldAccessor world)
    {
        var (region, ul, ur, bl, br, forest) = ClimateAt(target, world);
        if (GameMembers.Call(definition, "SatisfiesMinDistance", target, world) is not true)
            return Refused("Minimum group distance was not satisfied.");
        int minSpawn = (int)GameMembers.Get(definition, "MinSpawnDistance")!;
        BlockPos spawn = world.DefaultSpawnPosition.AsBlockPos;
        if (minSpawn > 0 && spawn.HorDistanceSqTo(target.X, target.Z) < (long)minSpawn * minSpawn)
            return Refused("Minimum spawn distance was not satisfied.");
        Array original = (Array)GameMembers.Get(definition, "schematicDatas")!;
        try
        {
            if (rotation.HasValue) GameMembers.Set(definition, "schematicDatas", SelectRotation(original, rotation.Value / 90));
            if (GameMembers.Call(definition, "TryGenerate", world.BlockAccessor, world, target, ul, ur, bl, br, forest, null) is not true)
                return Refused("The native generator rejected climate, terrain or overlap conditions at this position.");
            Cuboidi bounds = (Cuboidi)GameMembers.Get(definition, "LastPlacedSchematicLocation")!;
            object? schematic = GameMembers.Get(definition, "LastPlacedSchematic");
            return new StructurePlacement(Array.AsReadOnly(new[] { Register(region, definition, schematic, bounds, false, world) }), null);
        }
        finally
        {
            if (rotation.HasValue) GameMembers.Set(definition, "schematicDatas", original);
        }
    }

    private StructurePlacement VillageCore(object definition, BlockPos target, IWorldAccessor world)
    {
        var (region, ul, ur, bl, br, _) = ClimateAt(target, world);
        var parts = new List<StructureRecord>();
        // The game exposes a native callback with the placed schematic type; bind that exact delegate.
        var method = definition.GetType().GetMethods().Single(m => m.Name == "TryGenerate" && m.GetParameters().Length == 9);
        Type callbackType = method.GetParameters()[7].ParameterType;
        var parameters = callbackType.GetMethod("Invoke")!.GetParameters().Select(p => System.Linq.Expressions.Expression.Parameter(p.ParameterType)).ToArray();
        Action<Cuboidi, object> onPlaced = (bounds, schematic) => parts.Add(Register(region, definition, schematic, bounds, true, world));
        var callback = System.Linq.Expressions.Expression.Lambda(callbackType,
            System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(onPlaced), parameters[0],
                System.Linq.Expressions.Expression.Convert(parameters[1], typeof(object))), parameters).Compile();
        if (GameMembers.Call(definition, "TryGenerate", world.BlockAccessor, world, target, ul, ur, bl, br, callback, world.DefaultSpawnPosition.AsBlockPos) is not true)
            return new StructurePlacement(parts.AsReadOnly(), "The native village generator could not fit its required settlement parts.");
        return new StructurePlacement(parts.AsReadOnly(), null);
    }

    private Array SelectRotation(Array original, int turn)
    {
        Array result = Array.CreateInstance(original.GetType().GetElementType()!, original.Length);
        for (int i = 0; i < original.Length; i++)
        {
            var row = (Array)original.GetValue(i)!;
            object schematic = row.GetValue(turn)!;
            // Pre-unpack the actual native rotation. The generator may draw any random index;
            // with all four entries pointing at the already-unpacked variant it cannot rotate it twice.
            GameMembers.Call(schematic, "Unpack", _host.Api, turn);
            Array selected = Array.CreateInstance(row.GetType().GetElementType()!, 4);
            for (int j = 0; j < 4; j++) selected.SetValue(schematic, j);
            result.SetValue(selected, i);
        }
        return result;
    }

    private StructureRecord Register(IMapRegion region, object definition, object? schematic, Cuboidi bounds, bool village, IWorldAccessor world)
    {
        var asset = schematic == null ? null : GameMembers.Get(schematic, "FromFile") as AssetLocation;
        var record = new GeneratedStructure
        {
            Code = (asset == null ? "" : asset.GetNameWithDomain()) + "/" + (string)GameMembers.Get(definition, "Code")!,
            Group = (string)GameMembers.Get(definition, "Group")!,
            Location = bounds.Clone(),
            SuppressTreesAndShrubs = !village && (bool)GameMembers.Get(definition, "SuppressTrees")!,
            SuppressRivulets = !village && (bool)GameMembers.Get(definition, "SuppressWaterfalls")!,
        };
        region.AddGeneratedStructure(record);
        if ((bool)GameMembers.Get(definition, "BuildProtected")!)
            world.Claims.Add(new LandClaim
            {
                Areas = [bounds.Clone()], Description = (string?)GameMembers.Get(definition, "BuildProtectionDesc"),
                LastKnownOwnerName = (string?)GameMembers.Get(definition, "BuildProtectionName"),
                ProtectionLevel = (int)GameMembers.Get(definition, "ProtectionLevel")!,
                AllowUseEveryone = (bool)GameMembers.Get(definition, "AllowUseEveryone")!,
                AllowTraverseEveryone = (bool)GameMembers.Get(definition, "AllowTraverseEveryone")!,
            });
        return new StructureRecord(record, IsProtected(bounds));
    }

    private IReadOnlyList<StructureRecord> Inspect(Cuboidi bounds)
    {
        var manager = _host.Api.WorldManager;
        if (bounds.X1 < 0 || bounds.Y1 < 0 || bounds.Z1 < 0 || bounds.X2 > manager.MapSizeX || bounds.Y2 > manager.MapSizeY || bounds.Z2 > manager.MapSizeZ ||
            bounds.X1 >= bounds.X2 || bounds.Y1 >= bounds.Y2 || bounds.Z1 >= bounds.Z2)
            throw new ArgumentOutOfRangeException(nameof(bounds), "Structure bounds must be a nonempty normal-world box.");
        int regionSize = manager.RegionSize;
        for (int x = bounds.X1 / regionSize; x <= (bounds.X2 - 1) / regionSize; x++)
            for (int z = bounds.Z1 / regionSize; z <= (bounds.Z2 - 1) / regionSize; z++)
                if (manager.GetMapRegion(x, z) == null)
                    throw new InvalidOperationException($"Map region ({x}, {z}) is not loaded. Generate or load the area first.");
        return Array.AsReadOnly(manager.AllLoadedMapRegions.Values.SelectMany(r => r.GeneratedStructures)
            .Where(record => record.Location.Intersects(bounds))
            .GroupBy(record => (record.Code, record.Group, record.Location.X1, record.Location.Y1, record.Location.Z1, record.Location.X2, record.Location.Y2, record.Location.Z2))
            .Select(g => g.First()).OrderBy(record => record.Code, StringComparer.Ordinal)
            .ThenBy(record => record.Location.X1).ThenBy(record => record.Location.Z1).ThenBy(record => record.Location.Y1)
            .Select(record => new StructureRecord(record, IsProtected(record.Location))).ToArray());
    }

    internal bool IsProtected(Cuboidi bounds) => _host.RunOnGameThread(() => _host.Api.World.Claims.All.Any(claim => claim.Areas.Any(area =>
        area.X1 <= bounds.X1 && area.Y1 <= bounds.Y1 && area.Z1 <= bounds.Z1 && area.X2 >= bounds.X2 && area.Y2 >= bounds.Y2 && area.Z2 >= bounds.Z2)));

    internal object NativeSystem(string name) => _host.Api.ModLoader.GetModSystem(name)
        ?? throw new InvalidOperationException($"Native world generator '{name}' is unavailable in this world.");

    private object[] Definitions(bool village)
    {
        object generator = NativeSystem(StructureSystem);
        object config = (village ? GameMembers.Get(generator, "vcfg") : GameMembers.Get(generator, "scfg"))
            ?? throw new InvalidOperationException("The native structure generator is not initialized. Boot a standard world with structure generation enabled.");
        return Objects(village ? GameMembers.Get(config, "VillageTypes") : GameMembers.Get(config, "Structures")).ToArray();
    }

    private StructurePlacement TryDefinitions(string code, BlockPos target, bool village, System.Func<object, BlockPos, StructurePlacement> attempt)
    {
        var failures = new List<string>();
        foreach (object definition in MatchingDefinitions(code, village))
        {
            var result = attempt(definition, target.Copy());
            if (result.Placed || result.Parts.Count > 0) return result;
            failures.Add(result.Reason!);
        }
        return Refused(string.Join("; ", failures.Distinct(StringComparer.Ordinal)));
    }

    private object[] MatchingDefinitions(string code, bool village)
    {
        object[] matches = Definitions(village).Where(obj => MatchesCode((string)GameMembers.Get(obj, "Code")!, code) &&
            (!code.Contains(':') || ((string)GameMembers.Get(obj, "Code")!).Contains(':') ||
                Schematics(obj, village).Any(s => (GameMembers.Get(s, "FromFile") as AssetLocation)?.Domain == new AssetLocation(code).Domain))).ToArray();
        if (matches.Length == 0) throw new ArgumentException($"No native {(village ? "village" : "structure")} definition for '{code}'.", nameof(code));
        // Multiple native definitions may share a code but have distinct climate bands.
        return matches;
    }

    private static bool MatchesCode(string definition, string code) => string.Equals(definition, code, StringComparison.Ordinal) ||
        (!definition.Contains(':') && string.Equals(definition, new AssetLocation(code).Path, StringComparison.Ordinal));

    private static IEnumerable<object> Schematics(object definition, bool village) => village
        ? Objects(GameMembers.Get(definition, "Schematics")).SelectMany(o => Objects(GameMembers.Get(o, "Structures")))
        : Objects(GameMembers.Get(definition, "schematicDatas")).SelectMany(Objects);

    internal static IEnumerable<object> Objects(object? value) => value is IEnumerable list ? list.Cast<object>() : [];

    private int SchematicRadius(object definition, bool village)
    {
        IEnumerable<object> shapes = Schematics(definition, village);
        // Include both possible orientation extents and native entrance/offset checks.
        int[] extents = shapes.Select(o => Math.Max((int)GameMembers.Get(o, "SizeX")!, (int)GameMembers.Get(o, "SizeZ")!)).ToArray();
        if (extents.Length == 0) throw new InvalidOperationException("The native definition has no initialized schematics.");
        return Math.Max(GlobalConstants.ChunkSize, extents.Max() + 8);
    }

    private async Task LoadNeighbourhood(BlockPos pos, int radius, CancellationToken ct)
    {
        var min = pos.AddCopy(-radius, 0, -radius);
        var max = pos.AddCopy(radius, 0, radius);
        await _host.EnsureChunksLoadedAsync(min, max, maxTicks: 6000, ct: ct).ConfigureAwait(false);
    }

    private (IMapRegion, int, int, int, int, int) ClimateAt(BlockPos pos, IWorldAccessor world)
    {
        var accessor = world.BlockAccessor;
        int size = GlobalConstants.ChunkSize;
        int cx = pos.X / size, cz = pos.Z / size;
        IMapRegion region = accessor.GetMapChunk(cx, cz)?.MapRegion ?? throw new InvalidOperationException("The target map chunk is not loaded.");
        int regionChunks = accessor.RegionSize / size;
        int rx = cx % regionChunks, rz = cz % regionChunks;
        var climate = region.ClimateMap; var forest = region.ForestMap;
        float cf = (float)climate.InnerSize / regionChunks, ff = (float)forest.InnerSize / regionChunks;
        int ul = climate.GetUnpaddedInt((int)(rx * cf), (int)(rz * cf));
        int ur = climate.GetUnpaddedInt((int)((rx + 1) * cf), (int)(rz * cf));
        int bl = climate.GetUnpaddedInt((int)(rx * cf), (int)((rz + 1) * cf));
        int br = climate.GetUnpaddedInt((int)((rx + 1) * cf), (int)((rz + 1) * cf));
        int f = GameMath.BiLerpRgbColor((float)(pos.X % size) / size, (float)(pos.Z % size) / size,
            forest.GetUnpaddedInt((int)(rx * ff), (int)(rz * ff)), forest.GetUnpaddedInt((int)((rx + 1) * ff), (int)(rz * ff)),
            forest.GetUnpaddedInt((int)(rx * ff), (int)((rz + 1) * ff)), forest.GetUnpaddedInt((int)((rx + 1) * ff), (int)((rz + 1) * ff)));
        return (region, ul, ur, bl, br, f);
    }

    internal T Quiesce<T>(System.Func<T> operation)
    {
        bool wasSuspended = _host.Server.Suspended;
        if (!wasSuspended && !_host.Server.Suspend(true, 10000)) throw new InvalidOperationException("Could not pause the world generation thread.");
        try { return operation(); }
        finally { if (!wasSuspended && _host.Server.Suspended) _host.Server.Suspend(false); }
    }
    internal void ValidatePosition(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        if (pos.dimension != Dimensions.NormalWorld) throw new ArgumentException("Structures are generated in the normal world.", nameof(pos));
        _host.CheckedRegion(pos, pos);
    }
    private static StructurePlacement Refused(string reason) => new(Array.Empty<StructureRecord>(), reason);
    internal EmbeddedServerHost Host => _host;
}
