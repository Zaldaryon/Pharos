using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Assertions;

public static partial class PharosAssert
{
    /// <summary>
    /// Passes when two voxel shapes have the same voxels. Materials are compared only on voxels where both shapes name
    /// one, so a shape written in a test can be compared with a shape read from a chiseled block.
    /// </summary>
    /// <param name="expected">The expected voxels.</param>
    /// <param name="actual">The voxels found.</param>
    public static void SameVoxels(VoxelShape expected, VoxelShape actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        var differences = new List<string>();
        int total = 0;
        for (int y = 0; y < VoxelShape.Size; y++)
            for (int z = 0; z < VoxelShape.Size; z++)
                for (int x = 0; x < VoxelShape.Size; x++)
                {
                    bool wanted = expected.Contains(x, y, z);
                    bool found = actual.Contains(x, y, z);
                    string? wantedMaterial = expected.MaterialAt(x, y, z);
                    string? foundMaterial = actual.MaterialAt(x, y, z);
                    if (wanted == found && (wantedMaterial is null || foundMaterial is null || wantedMaterial == foundMaterial)) continue;
                    if (++total <= 10)
                        differences.Add($"({x}, {y}, {z}): expected {Describe(wanted, wantedMaterial)}, found {Describe(found, foundMaterial)}");
                }
        if (total > 0)
            throw new PharosAssertException($"Voxels differ at {total} position(s): {string.Join("; ", differences)}{(total > differences.Count ? "; ..." : "")}");

        static string Describe(bool set, string? material) => !set ? "empty" : material ?? "a voxel";
    }
}
