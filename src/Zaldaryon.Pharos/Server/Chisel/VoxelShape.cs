using System.Text;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// An immutable set of voxels inside one block, 16 on each side. A shape written by a test names only which voxels
/// are in it; a shape read from a chiseled block also names each voxel's material.
/// </summary>
public sealed class VoxelShape : IEquatable<VoxelShape>
{
    /// <summary>The voxels along each side of a block.</summary>
    public const int Size = 16;

    private const int CellCount = Size * Size * Size;
    private const string Unnamed = "";

    // Null is an empty voxel, the empty string a voxel with no material named, anything else a block code.
    private readonly string?[] _cells;

    private VoxelShape(string?[] cells)
    {
        _cells = cells;
        Count = cells.Count(cell => cell is not null);
    }

    /// <summary>The shape with no voxels.</summary>
    public static VoxelShape Empty { get; } = new(new string?[CellCount]);

    /// <summary>The shape with every voxel of the block.</summary>
    public static VoxelShape Full { get; } = Box(0, 0, 0, Size - 1, Size - 1, Size - 1);

    /// <summary>How many voxels are in the shape.</summary>
    public int Count { get; }

    /// <summary>
    /// Reads ASCII layers, bottom layer first, in the layout of <see cref="Zaldaryon.Pharos.World.Scene"/>: columns map
    /// to X and rows to increasing Z. <c>#</c> is a voxel in the shape and <c>.</c> is not. Layers, rows and columns
    /// that are left out are empty.
    /// </summary>
    /// <param name="layers">Up to 16 layers of up to 16 equal-width rows of up to 16 characters.</param>
    /// <exception cref="ArgumentException">A layer does not fit a block, its rows differ in width, or it has another character.</exception>
    public static VoxelShape Layers(params string[][] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Length > Size) throw new ArgumentException($"A block has {Size} layers, not {layers.Length}.", nameof(layers));
        var cells = new string?[CellCount];
        for (int y = 0; y < layers.Length; y++) ReadLayer(cells, y, layers[y], nameof(layers));
        return new VoxelShape(cells);
    }

    /// <summary>Reads one ASCII layer at a height, as <see cref="Layers"/> reads each of its layers.</summary>
    /// <param name="y">The layer's height inside the block, from 0 to 15.</param>
    /// <param name="rows">Equal-width rows, from low to high Z.</param>
    public static VoxelShape Layer(int y, params string[] rows)
    {
        RequireInside(y, nameof(y));
        var cells = new string?[CellCount];
        ReadLayer(cells, y, rows, nameof(rows));
        return new VoxelShape(cells);
    }

    /// <summary>The voxels of a box, both corners inclusive.</summary>
    /// <param name="x1">The low X, from 0 to 15.</param>
    /// <param name="y1">The low Y, from 0 to 15.</param>
    /// <param name="z1">The low Z, from 0 to 15.</param>
    /// <param name="x2">The high X, from <paramref name="x1"/> to 15.</param>
    /// <param name="y2">The high Y, from <paramref name="y1"/> to 15.</param>
    /// <param name="z2">The high Z, from <paramref name="z1"/> to 15.</param>
    public static VoxelShape Box(int x1, int y1, int z1, int x2, int y2, int z2)
    {
        RequireInside(x1, nameof(x1));
        RequireInside(y1, nameof(y1));
        RequireInside(z1, nameof(z1));
        RequireInside(x2, nameof(x2));
        RequireInside(y2, nameof(y2));
        RequireInside(z2, nameof(z2));
        if (x2 < x1 || y2 < y1 || z2 < z1) throw new ArgumentException("The box's high corner is below its low corner.");
        var cells = new string?[CellCount];
        for (int x = x1; x <= x2; x++)
            for (int y = y1; y <= y2; y++)
                for (int z = z1; z <= z2; z++)
                    cells[Index(x, y, z)] = Unnamed;
        return new VoxelShape(cells);
    }

    /// <summary>The shape with the listed voxels.</summary>
    /// <param name="voxels">The voxels' coordinates inside the block, each from 0 to 15.</param>
    public static VoxelShape Of(params Vec3i[] voxels)
    {
        ArgumentNullException.ThrowIfNull(voxels);
        var cells = new string?[CellCount];
        foreach (Vec3i voxel in voxels)
        {
            ArgumentNullException.ThrowIfNull(voxel, nameof(voxels));
            RequireInside(voxel.X, nameof(voxels));
            RequireInside(voxel.Y, nameof(voxels));
            RequireInside(voxel.Z, nameof(voxels));
            cells[Index(voxel.X, voxel.Y, voxel.Z)] = Unnamed;
        }
        return new VoxelShape(cells);
    }

    /// <summary>
    /// Turns a shape around the block's vertical axis, in the direction the game turns a chiseled block when a schematic
    /// is rotated by <paramref name="quarterTurns"/> times 90 degrees: clockwise seen from above.
    /// </summary>
    /// <param name="shape">The shape to turn.</param>
    /// <param name="quarterTurns">How many quarter turns; negative turns the other way.</param>
    public static VoxelShape Rotate(VoxelShape shape, int quarterTurns)
    {
        ArgumentNullException.ThrowIfNull(shape);
        int turns = ((quarterTurns % 4) + 4) % 4;
        string?[] cells = shape._cells;
        for (int turn = 0; turn < turns; turn++)
        {
            var next = new string?[CellCount];
            for (int x = 0; x < Size; x++)
                for (int y = 0; y < Size; y++)
                    for (int z = 0; z < Size; z++)
                        next[Index(Size - 1 - z, y, x)] = cells[Index(x, y, z)];
            cells = next;
        }
        return turns == 0 ? shape : new VoxelShape(cells);
    }

    /// <summary>Whether a voxel is in the shape.</summary>
    /// <param name="x">The voxel's X, from 0 to 15.</param>
    /// <param name="y">The voxel's Y, from 0 to 15.</param>
    /// <param name="z">The voxel's Z, from 0 to 15.</param>
    public bool Contains(int x, int y, int z) => Cell(x, y, z) is not null;

    /// <summary>The block code of a voxel's material, or null when the voxel is empty or no material is named.</summary>
    /// <param name="x">The voxel's X, from 0 to 15.</param>
    /// <param name="y">The voxel's Y, from 0 to 15.</param>
    /// <param name="z">The voxel's Z, from 0 to 15.</param>
    public string? MaterialAt(int x, int y, int z) => Cell(x, y, z) is { Length: > 0 } material ? material : null;

    /// <summary>The voxels of either shape. Where both have a voxel, the other shape's material wins.</summary>
    /// <param name="other">The shape to add.</param>
    public VoxelShape Union(VoxelShape other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var cells = (string?[])_cells.Clone();
        for (int i = 0; i < CellCount; i++)
        {
            if (other._cells[i] is { } material) cells[i] = material;
        }
        return new VoxelShape(cells);
    }

    /// <summary>The voxels of this shape that are not in the other, whatever their materials.</summary>
    /// <param name="other">The shape to take away.</param>
    public VoxelShape Except(VoxelShape other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var cells = (string?[])_cells.Clone();
        for (int i = 0; i < CellCount; i++)
        {
            if (other._cells[i] is not null) cells[i] = null;
        }
        return new VoxelShape(cells);
    }

    /// <inheritdoc />
    public bool Equals(VoxelShape? other) => other is not null && _cells.AsSpan().SequenceEqual(other._cells);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as VoxelShape);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (string? cell in _cells) hash.Add(cell, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    /// <summary>The voxel count and the non-empty layers, in the ASCII layout <see cref="Layers"/> reads.</summary>
    public override string ToString()
    {
        var text = new StringBuilder().Append(Count).Append(" voxel(s)");
        for (int y = 0; y < Size; y++)
        {
            var layer = new StringBuilder();
            bool any = false;
            for (int z = 0; z < Size; z++)
            {
                layer.AppendLine();
                for (int x = 0; x < Size; x++)
                {
                    bool set = _cells[Index(x, y, z)] is not null;
                    any |= set;
                    layer.Append(set ? '#' : '.');
                }
            }
            if (any) text.AppendLine().Append("y=").Append(y).Append(':').Append(layer);
        }
        return text.ToString();
    }

    /// <summary>A shape whose voxels carry the materials a function gives; null leaves the voxel empty.</summary>
    internal static VoxelShape Create(Func<int, int, int, string?> material)
    {
        var cells = new string?[CellCount];
        for (int x = 0; x < Size; x++)
            for (int y = 0; y < Size; y++)
                for (int z = 0; z < Size; z++)
                    cells[Index(x, y, z)] = material(x, y, z);
        return new VoxelShape(cells);
    }

    private string? Cell(int x, int y, int z)
    {
        RequireInside(x, nameof(x));
        RequireInside(y, nameof(y));
        RequireInside(z, nameof(z));
        return _cells[Index(x, y, z)];
    }

    private static void ReadLayer(string?[] cells, int y, string[] rows, string parameter)
    {
        ArgumentNullException.ThrowIfNull(rows, parameter);
        if (rows.Length > Size) throw new ArgumentException($"Layer {y} has {rows.Length} rows; a block has {Size}.", parameter);
        for (int z = 0; z < rows.Length; z++)
        {
            string row = rows[z] ?? throw new ArgumentException($"Row {z} of layer {y} is null.", parameter);
            if (row.Length > Size) throw new ArgumentException($"Row {z} of layer {y} has {row.Length} columns; a block has {Size}.", parameter);
            if (row.Length != rows[0].Length) throw new ArgumentException($"The rows of layer {y} differ in width.", parameter);
            for (int x = 0; x < row.Length; x++)
            {
                cells[Index(x, y, z)] = row[x] switch
                {
                    '#' => Unnamed,
                    '.' => null,
                    _ => throw new ArgumentException($"Row {z} of layer {y} has '{row[x]}'; use '#' for a voxel and '.' for none.", parameter),
                };
            }
        }
    }

    private static void RequireInside(int value, string parameter)
    {
        if (value is < 0 or >= Size) throw new ArgumentOutOfRangeException(parameter, value, $"A voxel coordinate is from 0 to {Size - 1}.");
    }

    private static int Index(int x, int y, int z) => x + Size * (z + Size * y);
}
