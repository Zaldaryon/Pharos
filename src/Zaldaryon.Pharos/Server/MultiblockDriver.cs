using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Zaldaryon.Pharos.Server;

/// <summary>A mismatched block in a multiblock structure.</summary>
public sealed class StructureMismatch
{
    /// <summary>Creates a mismatch with an independent position and its expected and actual codes.</summary>
    /// <param name="pos">The mismatched world position.</param>
    /// <param name="expected">The expected block code or wildcard pattern.</param>
    /// <param name="actual">The actual block code, or null when the position is air.</param>
    public StructureMismatch(BlockPos pos, string expected, string? actual)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentException.ThrowIfNullOrWhiteSpace(expected);
        Pos = pos.Copy();
        Expected = expected;
        Actual = actual;
    }

    /// <summary>The mismatched world position, independent of the caller's position.</summary>
    public BlockPos Pos { get; }

    /// <summary>The expected block code or wildcard pattern.</summary>
    public string Expected { get; }

    /// <summary>The actual block code, or null when the position is air.</summary>
    public string? Actual { get; }
}

/// <summary>The completeness check for a multiblock structure.</summary>
public sealed class StructureCheck
{
    /// <summary>Creates a completeness result with a read-only copy of its mismatches.</summary>
    /// <param name="complete">Whether every required position matched its expected block.</param>
    /// <param name="missing">Every missing or incorrect block, with its world position and codes.</param>
    public StructureCheck(bool complete, IReadOnlyList<StructureMismatch> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        Complete = complete;
        Missing = Array.AsReadOnly(missing.ToArray());
    }

    /// <summary>Whether every required position matched its expected block.</summary>
    public bool Complete { get; }

    /// <summary>Every missing or incorrect block, with its world position and codes.</summary>
    public IReadOnlyList<StructureMismatch> Missing { get; }
}

/// <summary>Checks a multiblock structure against the server's blocks.</summary>
public sealed class MultiblockDriver
{
    private readonly EmbeddedServerHost _host;

    internal MultiblockDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>
    /// Checks a multiblock at its control position, rotating its offsets from north to the given direction.
    /// The input structure is not changed. All structure positions must be in loaded chunks.
    /// </summary>
    /// <param name="structure">The structure definition, including its block-number map and offsets.</param>
    /// <param name="controlPos">The world position from which the structure offsets are measured.</param>
    /// <param name="orientation">The direction the structure faces: north, west, south or east.</param>
    /// <returns>The native completeness result and each mismatched position.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="orientation"/> is not a horizontal direction.</exception>
    /// <exception cref="InvalidOperationException">A structure offset references an unknown block number, or any checked position is outside a loaded chunk.</exception>
    [TimeDomain(TimeDomain.None)]
    public StructureCheck Check(MultiblockStructure structure, BlockPos controlPos, string orientation)
    {
        ArgumentNullException.ThrowIfNull(structure);
        ArgumentNullException.ThrowIfNull(controlPos);
        ArgumentException.ThrowIfNullOrWhiteSpace(orientation);
        float rotation = Rotation(orientation);
        return _host.RunOnGameThread(() => CheckOnGameThread(structure, controlPos.Copy(), rotation));
    }

    private StructureCheck CheckOnGameThread(MultiblockStructure structure, BlockPos controlPos, float rotation) => _host.RunOnGameThread(() =>
    {
        MultiblockStructure working = Copy(structure);
        working.InitForUse(rotation);

        Dictionary<int, AssetLocation> expectedByNumber = [];
        foreach ((AssetLocation code, int number) in working.BlockNumbers)
        {
            // Match MultiblockStructure.InitForUse: when several codes use the same number, the last one wins.
            expectedByNumber[number] = code;
        }

        IWorldAccessor world = _host.Api.World;
        List<StructureMismatch> mismatches = [];
        foreach (BlockOffsetAndNumber offset in working.TransformedOffsets)
        {
            if (!expectedByNumber.TryGetValue(offset.W, out AssetLocation? expected))
                throw new InvalidOperationException($"Multiblock offset ({offset.X}, {offset.Y}, {offset.Z}) references unknown block number {offset.W}.");

            BlockPos pos = controlPos.AddCopy(offset.X, offset.Y, offset.Z);
            if (_host.Api.World.BlockAccessor.GetChunkAtBlockPos(pos) is null)
                throw new InvalidOperationException($"Cannot check multiblock position {pos}: its chunk is not loaded.");

            Block actual = world.BlockAccessor.GetBlockRaw(pos.X, pos.InternalY, pos.Z);
            if (!WildcardUtil.Match(expected, actual.Code))
            {
                mismatches.Add(new StructureMismatch(pos.Copy(), expected.ToString(), actual.Id == 0 ? null : actual.Code.ToString()));
            }
        }

        int nativeMismatchCount = working.InCompleteBlockCount(world, controlPos);
        if (nativeMismatchCount != mismatches.Count)
        {
            throw new InvalidOperationException(
                $"The multiblock reported {nativeMismatchCount} mismatches, but the position walk found {mismatches.Count}.");
        }

        return new StructureCheck(mismatches.Count == 0, mismatches);
    });

    private static MultiblockStructure Copy(MultiblockStructure structure) => new()
    {
        BlockNumbers = structure.BlockNumbers.ToDictionary(
            pair => new AssetLocation(pair.Key.Domain, pair.Key.Path),
            pair => pair.Value),
        Offsets = structure.Offsets.Select(offset => new BlockOffsetAndNumber
        {
            X = offset.X,
            Y = offset.Y,
            Z = offset.Z,
            W = offset.W,
        }).ToList(),
        OffsetsOrientation = structure.OffsetsOrientation,
    };

    private static float Rotation(string orientation) => orientation.Trim().ToLowerInvariant() switch
    {
        "north" => 0,
        "west" => 90,
        "south" => 180,
        "east" => 270,
        _ => throw new ArgumentException("Orientation must be north, west, south or east.", nameof(orientation)),
    };
}
