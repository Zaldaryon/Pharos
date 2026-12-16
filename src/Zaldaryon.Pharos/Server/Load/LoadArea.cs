using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>A bounded, inclusive, dimension-zero block region used by a server load scenario.</summary>
public sealed class LoadArea
{
    private readonly BlockPos _min;
    private readonly BlockPos _max;

    /// <summary>Creates an area from its inclusive minimum and maximum block coordinates.</summary>
    /// <exception cref="ArgumentException">The corners use different dimensions or are out of order.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The corners use a dimension other than zero.</exception>
    public LoadArea(BlockPos min, BlockPos max)
    {
        ArgumentNullException.ThrowIfNull(min);
        ArgumentNullException.ThrowIfNull(max);
        if (min.dimension != max.dimension)
            throw new ArgumentException("The area corners must use the same dimension.", nameof(max));
        if (min.dimension != 0)
            throw new ArgumentOutOfRangeException(nameof(min), min.dimension, "Load areas currently support dimension zero only.");
        if (min.X > max.X || min.Y > max.Y || min.Z > max.Z)
            throw new ArgumentException("The minimum corner must be at or below the maximum corner on every axis.", nameof(max));

        _min = Copy(min);
        _max = Copy(max);
    }

    /// <summary>The inclusive minimum block coordinate.</summary>
    public BlockPos Min => Copy(_min);

    /// <summary>The inclusive maximum block coordinate.</summary>
    public BlockPos Max => Copy(_max);

    internal BlockPos MinValue => _min;
    internal BlockPos MaxValue => _max;
    internal int Width => checked(_max.X - _min.X + 1);
    internal int Height => checked(_max.Y - _min.Y + 1);
    internal int Depth => checked(_max.Z - _min.Z + 1);
    internal int Dimension => _min.dimension;

    internal BlockPos Position(int x, int y, int z) => new(x, y, z, Dimension);

    internal Vec3d Center => new(
        _min.X + (Width - 1) / 2d + 0.5,
        _min.Y + (Height - 1) / 2d + 1,
        _min.Z + (Depth - 1) / 2d + 0.5);

    internal Vec3d PlayerPosition(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (index >= count) throw new ArgumentOutOfRangeException(nameof(index));
        int columns = (int)Math.Ceiling(Math.Sqrt(count));
        int rows = (count - 1) / columns + 1;
        int column = index % columns;
        int row = index / columns;
        return new Vec3d(
            _min.X + (column + 0.5) * Width / columns,
            _min.Y + 1,
            _min.Z + (row + 0.5) * Depth / rows);
    }

    internal static BlockPos Copy(BlockPos position) => new(position.X, position.Y, position.Z, position.dimension);
}
