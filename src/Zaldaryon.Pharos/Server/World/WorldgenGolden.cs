using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// Describes a single column whose actual hash differs from the golden file, including every
/// differing 32-block Y range.
/// </summary>
public sealed class WorldgenColumnDiff
{
    /// <summary>Creates a column diff record.</summary>
    public WorldgenColumnDiff(
        int chunkX,
        int chunkZ,
        ulong expectedHash,
        ulong actualHash,
        IReadOnlyList<(int MinY, int MaxY)> differingYRanges)
    {
        ArgumentNullException.ThrowIfNull(differingYRanges);
        ChunkX = chunkX;
        ChunkZ = chunkZ;
        ExpectedHash = expectedHash;
        ActualHash = actualHash;
        DifferingYRanges = differingYRanges;
    }

    /// <summary>Chunk X coordinate.</summary>
    public int ChunkX { get; }

    /// <summary>Chunk Z coordinate.</summary>
    public int ChunkZ { get; }

    /// <summary>Expected column hash from the golden file.</summary>
    public ulong ExpectedHash { get; }

    /// <summary>Actual column hash computed from the world.</summary>
    public ulong ActualHash { get; }

    /// <summary>Merged inclusive Y ranges where subchunk hashes differed.</summary>
    public IReadOnlyList<(int MinY, int MaxY)> DifferingYRanges { get; }

    /// <summary>Human-readable Y-range list such as <c>Y 64..127</c>.</summary>
    public string FormattedYRanges => DifferingYRanges.Count == 0
        ? "unknown Y range"
        : string.Join(", ", DifferingYRanges.Select(range => $"Y {range.MinY}..{range.MaxY}"));

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"column ({ChunkX},{ChunkZ}) at {FormattedYRanges} (expected {ExpectedHash:x16}, actual {ActualHash:x16})");
}

/// <summary>
/// Result of comparing an actual <see cref="WorldgenAreaHash"/> against a golden <see cref="WorldgenAreaHash"/>.
/// </summary>
public sealed class WorldgenGoldenDiff
{
    /// <summary>Creates a golden comparison diff.</summary>
    public WorldgenGoldenDiff(
        WorldgenArea area,
        WorldgenHashLayers layers,
        IReadOnlyList<WorldgenColumnDiff> differingColumns)
    {
        ArgumentNullException.ThrowIfNull(differingColumns);
        Area = area;
        Layers = layers;
        DifferingColumns = differingColumns;
    }

    /// <summary>The compared chunk area.</summary>
    public WorldgenArea Area { get; }

    /// <summary>The compared layers.</summary>
    public WorldgenHashLayers Layers { get; }

    /// <summary>All columns that differed, in deterministic row-major order.</summary>
    public IReadOnlyList<WorldgenColumnDiff> DifferingColumns { get; }

    /// <summary>Whether every column and subchunk matched the golden.</summary>
    public bool IsMatch => DifferingColumns.Count == 0;

    /// <summary>The first differing column, or <see langword="null"/> when <see cref="IsMatch"/> is true.</summary>
    public WorldgenColumnDiff? FirstDifference => DifferingColumns.Count > 0 ? DifferingColumns[0] : null;
}

/// <summary>
/// Thrown by <see cref="WorldgenGolden.Assert"/> when generated columns differ from the golden file.
/// </summary>
public sealed class WorldgenGoldenMismatchException : Exception
{
    /// <summary>Creates a mismatch exception for <paramref name="goldenPath"/> and <paramref name="diff"/>.</summary>
    public WorldgenGoldenMismatchException(string goldenPath, WorldgenGoldenDiff diff)
        : base(FormatMessage(goldenPath, diff))
    {
        GoldenPath = goldenPath;
        Diff = diff;
    }

    /// <summary>The golden file path that was compared.</summary>
    public string GoldenPath { get; }

    /// <summary>Structured column and Y-range diff details.</summary>
    public WorldgenGoldenDiff Diff { get; }

    private static string FormatMessage(string goldenPath, WorldgenGoldenDiff diff)
    {
        WorldgenColumnDiff first = diff.FirstDifference!;
        return string.Create(CultureInfo.InvariantCulture,
            $"Worldgen golden mismatch against '{goldenPath}' ({diff.DifferingColumns.Count} of {diff.Area.ColumnCount} columns differ). " +
            $"First difference: {first}. Set {WorldgenGolden.UpdateEnvironmentVariable}=1 to update the golden.");
    }
}

/// <summary>
/// Compares chunk-column worldgen hashes against a checked-in JSON golden file, naming the first
/// differing column and Y range on mismatch. Set <c>PHAROS_UPDATE_GOLDENS=1</c> to rewrite the golden.
/// </summary>
public static class WorldgenGolden
{
    /// <summary>Environment variable that rewrites golden files when set to <c>1</c>.</summary>
    public const string UpdateEnvironmentVariable = "PHAROS_UPDATE_GOLDENS";

    private const int CurrentSchemaVersion = 1;

    private static readonly AsyncLocal<bool?> s_updateOverride = new();
    private static readonly ConcurrentDictionary<string, object> s_fileLocks = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    internal static bool? UpdateOverride
    {
        get => s_updateOverride.Value;
        set => s_updateOverride.Value = value;
    }

    private static bool UpdateEnabled =>
        UpdateOverride ?? Environment.GetEnvironmentVariable(UpdateEnvironmentVariable) == "1";

    /// <summary>
    /// Hashes <paramref name="area"/> on <paramref name="host"/> and asserts that every column
    /// matches <paramref name="goldenPath"/>. When <c>PHAROS_UPDATE_GOLDENS=1</c> is set, writes
    /// the current hashes atomically to <paramref name="goldenPath"/> instead.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="goldenPath"/> is blank or contains path traversal segments.</exception>
    /// <exception cref="WorldgenGoldenMismatchException">One or more columns differ from the golden file.</exception>
    /// <exception cref="InvalidOperationException">The golden file is missing, malformed, or covers a different area or layer set.</exception>
    public static void Assert(
        EmbeddedServerHost host,
        WorldgenArea area,
        string goldenPath,
        WorldgenHashLayers layers = WorldgenHashLayers.Blocks)
    {
        ArgumentNullException.ThrowIfNull(host);
        WorldgenAreaHash actual = host.Worldgen.Hash(area, layers);
        AssertHash(actual, goldenPath);
    }

    /// <summary>
    /// Asserts that <paramref name="actual"/> matches <paramref name="goldenPath"/>, or writes it
    /// atomically when <c>PHAROS_UPDATE_GOLDENS=1</c> is set.
    /// </summary>
    public static void AssertHash(WorldgenAreaHash actual, string goldenPath)
    {
        ArgumentNullException.ThrowIfNull(actual);
        string resolvedPath = ValidateAndResolvePath(goldenPath);

        if (UpdateEnabled)
        {
            SaveAtomically(actual, resolvedPath);
            return;
        }

        if (!File.Exists(resolvedPath))
        {
            throw new InvalidOperationException(
                $"Worldgen golden file '{resolvedPath}' does not exist. Run with {UpdateEnvironmentVariable}=1 to create it.");
        }

        WorldgenAreaHash expected = Load(resolvedPath);
        WorldgenGoldenDiff diff = Compare(expected, actual);
        if (!diff.IsMatch)
        {
            throw new WorldgenGoldenMismatchException(resolvedPath, diff);
        }
    }

    /// <summary>
    /// Compares <paramref name="expected"/> against <paramref name="actual"/> and reports every
    /// differing column along with its merged differing Y ranges.
    /// </summary>
    public static WorldgenGoldenDiff Compare(WorldgenAreaHash expected, WorldgenAreaHash actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        if (expected.Area != actual.Area)
        {
            throw new InvalidOperationException(
                $"Golden area {expected.Area} does not match actual area {actual.Area}.");
        }

        if (expected.Layers != actual.Layers)
        {
            throw new InvalidOperationException(
                $"Golden layers [{expected.Layers}] do not match actual layers [{actual.Layers}].");
        }

        Dictionary<(int X, int Z), WorldgenColumnHash> expectedByColumn = expected.Columns
            .ToDictionary(column => (column.ChunkX, column.ChunkZ));
        List<WorldgenColumnDiff> diffs = [];

        foreach (WorldgenColumnHash actualColumn in actual.Columns)
        {
            if (!expectedByColumn.TryGetValue((actualColumn.ChunkX, actualColumn.ChunkZ), out WorldgenColumnHash? expectedColumn))
            {
                throw new InvalidOperationException(
                    $"Golden file is missing column ({actualColumn.ChunkX},{actualColumn.ChunkZ}).");
            }

            if (expectedColumn.Hash == actualColumn.Hash) continue;

            List<(int MinY, int MaxY)> ranges = ComputeDifferingYRanges(expectedColumn, actualColumn);
            diffs.Add(new WorldgenColumnDiff(
                actualColumn.ChunkX,
                actualColumn.ChunkZ,
                expectedColumn.Hash,
                actualColumn.Hash,
                ranges));
        }

        return new WorldgenGoldenDiff(actual.Area, actual.Layers, diffs);
    }

    internal static WorldgenAreaHash Load(string resolvedPath)
    {
        GoldenFileDto? dto;
        try
        {
            string json = File.ReadAllText(resolvedPath, Encoding.UTF8);
            dto = JsonSerializer.Deserialize<GoldenFileDto>(json, s_jsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Worldgen golden file '{resolvedPath}' contains invalid JSON: {ex.Message}", ex);
        }

        if (dto is null)
        {
            throw new InvalidOperationException($"Worldgen golden file '{resolvedPath}' is empty.");
        }

        if (dto.Version != CurrentSchemaVersion)
        {
            throw new InvalidOperationException(
                $"Worldgen golden file '{resolvedPath}' has schema version {dto.Version}; expected {CurrentSchemaVersion}.");
        }

        if (dto.Area is null || dto.Columns is null)
        {
            throw new InvalidOperationException(
                $"Worldgen golden file '{resolvedPath}' is missing required area or columns data.");
        }

        if (dto.Columns.Count > 4096)
        {
            throw new InvalidOperationException(
                $"Worldgen golden file '{resolvedPath}' declares {dto.Columns.Count} columns, exceeding the 4096-column limit.");
        }

        if (!Enum.TryParse(dto.Layers, ignoreCase: true, out WorldgenHashLayers layers) || layers == 0)
        {
            throw new InvalidOperationException(
                $"Worldgen golden file '{resolvedPath}' has invalid layers value '{dto.Layers}'.");
        }

        WorldgenArea area = new(dto.Area.MinX, dto.Area.MinZ, dto.Area.MaxX, dto.Area.MaxZ);
        List<WorldgenColumnHash> columns = new(dto.Columns.Count);
        foreach (GoldenColumnDto col in dto.Columns)
        {
            ulong colHash = ParseHexHash(col.Hash, resolvedPath);
            List<WorldgenSubchunkHash> subchunks = [];
            if (col.Subchunks != null)
            {
                foreach (GoldenSubchunkDto sub in col.Subchunks)
                {
                    subchunks.Add(new WorldgenSubchunkHash(sub.ChunkY, ParseHexHash(sub.Hash, resolvedPath)));
                }
            }

            columns.Add(new WorldgenColumnHash(col.ChunkX, col.ChunkZ, layers, colHash, subchunks));
        }

        return new WorldgenAreaHash(area, layers, columns);
    }

    internal static void SaveAtomically(WorldgenAreaHash areaHash, string resolvedPath)
    {
        GoldenFileDto dto = new()
        {
            Version = CurrentSchemaVersion,
            Layers = areaHash.Layers.ToString(),
            Area = new GoldenAreaDto
            {
                MinX = areaHash.Area.MinX,
                MinZ = areaHash.Area.MinZ,
                MaxX = areaHash.Area.MaxX,
                MaxZ = areaHash.Area.MaxZ,
            },
            Columns =
            [
                .. areaHash.Columns.Select(column => new GoldenColumnDto
                {
                    ChunkX = column.ChunkX,
                    ChunkZ = column.ChunkZ,
                    Hash = column.Hex,
                    Subchunks =
                    [
                        .. column.Subchunks.Select(sub => new GoldenSubchunkDto
                        {
                            ChunkY = sub.ChunkY,
                            MinY = sub.MinY,
                            MaxY = sub.MaxY,
                            Hash = sub.Hex,
                        }),
                    ],
                }),
            ],
        };

        string json = JsonSerializer.Serialize(dto, s_jsonOptions) + "\n";
        object gate = s_fileLocks.GetOrAdd(resolvedPath, static _ => new object());
        lock (gate)
        {
            string directory = Path.GetDirectoryName(resolvedPath)!;
            Directory.CreateDirectory(directory);
            string tempPath = Path.Combine(
                directory,
                "." + Path.GetFileName(resolvedPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tempPath, resolvedPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }
    }

    internal static string ValidateAndResolvePath(string goldenPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goldenPath);
        if (goldenPath.Contains('\0'))
        {
            throw new ArgumentException("Golden path cannot contain NUL characters.", nameof(goldenPath));
        }

        string normalized = goldenPath.Replace('\\', '/');
        string[] segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment == ".."))
        {
            throw new ArgumentException("Golden path cannot contain '..' directory traversal segments.", nameof(goldenPath));
        }

        return Path.GetFullPath(goldenPath);
    }

    private static List<(int MinY, int MaxY)> ComputeDifferingYRanges(
        WorldgenColumnHash expected,
        WorldgenColumnHash actual)
    {
        Dictionary<int, WorldgenSubchunkHash> expectedByY = expected.Subchunks.ToDictionary(sub => sub.ChunkY);
        Dictionary<int, WorldgenSubchunkHash> actualByY = actual.Subchunks.ToDictionary(sub => sub.ChunkY);
        SortedSet<int> allChunkYs = [.. expectedByY.Keys, .. actualByY.Keys];

        List<(int MinY, int MaxY)> merged = [];
        foreach (int cy in allChunkYs)
        {
            bool hasExpected = expectedByY.TryGetValue(cy, out WorldgenSubchunkHash? exp);
            bool hasActual = actualByY.TryGetValue(cy, out WorldgenSubchunkHash? act);
            if (hasExpected && hasActual && exp!.Hash == act!.Hash) continue;

            WorldgenSubchunkHash sample = act ?? exp!;
            if (merged.Count > 0 && merged[^1].MaxY + 1 == sample.MinY)
            {
                merged[^1] = (merged[^1].MinY, sample.MaxY);
            }
            else
            {
                merged.Add((sample.MinY, sample.MaxY));
            }
        }

        return merged;
    }

    private static ulong ParseHexHash(string? hex, string path)
    {
        if (string.IsNullOrWhiteSpace(hex) || !ulong.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong value))
        {
            throw new InvalidOperationException($"Worldgen golden file '{path}' contains invalid hash '{hex}'.");
        }

        return value;
    }

    private sealed class GoldenFileDto
    {
        public int Version { get; set; }
        public string Layers { get; set; } = string.Empty;
        public GoldenAreaDto? Area { get; set; }
        public List<GoldenColumnDto>? Columns { get; set; }
    }

    private sealed class GoldenAreaDto
    {
        public int MinX { get; set; }
        public int MinZ { get; set; }
        public int MaxX { get; set; }
        public int MaxZ { get; set; }
    }

    private sealed class GoldenColumnDto
    {
        public int ChunkX { get; set; }
        public int ChunkZ { get; set; }
        public string Hash { get; set; } = string.Empty;
        public List<GoldenSubchunkDto>? Subchunks { get; set; }
    }

    private sealed class GoldenSubchunkDto
    {
        public int ChunkY { get; set; }
        public int MinY { get; set; }
        public int MaxY { get; set; }
        public string Hash { get; set; } = string.Empty;
    }
}
