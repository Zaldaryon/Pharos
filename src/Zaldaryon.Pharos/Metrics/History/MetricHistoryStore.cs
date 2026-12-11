using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zaldaryon.Pharos.Metrics.History;

/// <summary>One metric observation stored in a Pharos JSON-lines metric history store.</summary>
public sealed record MetricHistoryEntry
{
    /// <summary>Format schema version (currently <c>1</c>).</summary>
    public int SchemaVersion { get; init; } = MetricHistoryStore.CurrentSchemaVersion;

    /// <summary>Discriminator for JSONL records (<c>metric</c>).</summary>
    public string Kind { get; init; } = MetricHistoryStore.MetricKind;

    /// <summary>UTC timestamp when the run was recorded.</summary>
    public DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Git branch name (for example <c>main</c>).</summary>
    public string Branch { get; init; } = "main";

    /// <summary>Git commit SHA.</summary>
    public string Commit { get; init; } = "";

    /// <summary>Testbed identifier (for example <c>linux-llvmpipe</c> or <c>windows-nvidia</c>).</summary>
    public string Testbed { get; init; } = "unknown";

    /// <summary>Fully qualified test name, or empty for run-level aggregates.</summary>
    public string Test { get; init; } = "";

    /// <summary>
    /// The test's display name when it differs from <see cref="Test"/>, so each theory row keeps its
    /// own series; otherwise empty.
    /// </summary>
    public string Row { get; init; } = "";

    /// <summary>Metric name (for example <c>tick.modsystem.mymod:ForgeSystem.ms</c>).</summary>
    public required string Metric { get; init; }

    /// <summary>Series version from <see cref="CollectMetricsAttribute.Version"/> or <see cref="Performance.FrameBudgetAttribute.Version"/>.</summary>
    public int SeriesVersion { get; init; } = 1;

    /// <summary>Metric unit (<c>count</c>, <c>ms</c>, <c>bytes</c>, <c>ratio</c>).</summary>
    public string Unit { get; init; } = "count";

    /// <summary>Preferred direction (<c>lowerIsBetter</c>, <c>higherIsBetter</c>, <c>neutral</c>).</summary>
    public string Direction { get; init; } = "neutral";

    /// <summary>Clock kind (<c>exact</c>, <c>frame</c>, <c>tick</c>, <c>stopwatch</c>).</summary>
    public string Clock { get; init; } = "exact";

    /// <summary>Representative value (sum for counts/bytes, mean for times/ratios).</summary>
    public double Value { get; init; }

    /// <summary>50th percentile (median).</summary>
    public double P50 { get; init; }

    /// <summary>95th percentile.</summary>
    public double P95 { get; init; }

    /// <summary>99th percentile.</summary>
    public double P99 { get; init; }

    /// <summary>Arithmetic mean.</summary>
    public double Mean { get; init; }

    /// <summary>Minimum sample.</summary>
    public double Min { get; init; }

    /// <summary>Maximum sample.</summary>
    public double Max { get; init; }

    /// <summary>Number of samples recorded for this metric in the test.</summary>
    public int Count { get; init; } = 1;

    /// <summary>
    /// The scalar value used by history trend charts and statistical budgets:
    /// <see cref="Value"/> for exact metrics, <see cref="P50"/> for sampled metrics.
    /// </summary>
    [JsonIgnore]
    public double RepresentativeValue => string.Equals(Clock, "exact", StringComparison.OrdinalIgnoreCase) ? Value : P50;

    // The name of the series in exports and charts: a display name often repeats the test name.
    [JsonIgnore]
    internal string SeriesName =>
        string.IsNullOrEmpty(Row) ? Test
        : Row.StartsWith(Test, StringComparison.Ordinal) ? Row
        : $"{Test} [{Row}]";

    // `pharos history add` and a window inside the running test must agree on this.
    internal static string RowOf(string test, string? displayName) =>
        displayName == null || string.Equals(displayName, test, StringComparison.Ordinal) ? "" : displayName;

    internal bool HasValidNumbers() =>
        double.IsFinite(Value)
        && double.IsFinite(P50)
        && double.IsFinite(P95)
        && double.IsFinite(P99)
        && double.IsFinite(Mean)
        && double.IsFinite(Min)
        && double.IsFinite(Max)
        && SeriesVersion >= 1
        && Count >= 0
        && !string.IsNullOrWhiteSpace(Metric);
}

/// <summary>One test outcome observation stored in a Pharos JSON-lines metric history store.</summary>
public sealed record RunHistoryEntry
{
    /// <summary>Format schema version (currently <c>1</c>).</summary>
    public int SchemaVersion { get; init; } = MetricHistoryStore.CurrentSchemaVersion;

    /// <summary>Discriminator for JSONL records (<c>run</c>).</summary>
    public string Kind { get; init; } = MetricHistoryStore.RunKind;

    /// <summary>UTC timestamp when the run was recorded.</summary>
    public DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Git branch name.</summary>
    public string Branch { get; init; } = "main";

    /// <summary>Git commit SHA.</summary>
    public string Commit { get; init; } = "";

    /// <summary>Testbed identifier.</summary>
    public string Testbed { get; init; } = "unknown";

    /// <summary>Run identifier from the manifest.</summary>
    public string RunId { get; init; } = "";

    /// <summary>Fully qualified test name.</summary>
    public required string Test { get; init; }

    /// <summary>Declaring test class name.</summary>
    public string TestClass { get; init; } = "";

    /// <summary>Final outcome (<c>Passed</c>, <c>Failed</c>, <c>Skipped</c>, <c>Quarantined</c>).</summary>
    public string Outcome { get; init; } = "Passed";

    /// <summary>Whether the test flaked during the run.</summary>
    public bool Flaky { get; init; }

    /// <summary>Optional test duration in milliseconds.</summary>
    public double? DurationMs { get; init; }

    /// <summary>Optional boot/isolation duration in milliseconds.</summary>
    public double? BootMs { get; init; }

    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(Test)
        && (DurationMs is null || (double.IsFinite(DurationMs.Value) && DurationMs.Value >= 0))
        && (BootMs is null || (double.IsFinite(BootMs.Value) && BootMs.Value >= 0));
}

/// <summary>All records loaded from a <see cref="MetricHistoryStore"/>.</summary>
/// <param name="Metrics">Metric observations in file order (oldest first).</param>
/// <param name="Runs">Test run observations in file order (oldest first).</param>
/// <param name="SkippedLines">Number of malformed, truncated, or unknown-schema lines ignored.</param>
public sealed record HistoryReadResult(
    IReadOnlyList<MetricHistoryEntry> Metrics,
    IReadOnlyList<RunHistoryEntry> Runs,
    int SkippedLines);

/// <summary>
/// Append-only JSON-lines store for metric history and test run outcomes.
/// </summary>
/// <remarks>
/// Writers serialize an entire batch into a single UTF-8 LF-delimited buffer and hold a cross-process
/// advisory lock while appending. Readers open the file with <see cref="FileShare.ReadWrite"/> and
/// tolerate any truncated or unknown-schema lines without throwing.
/// </remarks>
public sealed class MetricHistoryStore
{
    /// <summary>Current JSONL record schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Record kind for metric entries.</summary>
    public const string MetricKind = "metric";

    /// <summary>Record kind for run outcome entries.</summary>
    public const string RunKind = "run";

    /// <summary>Default filename used when a directory path is passed as the store.</summary>
    public const string DefaultFileName = "history.jsonl";

    /// <summary>Maximum JSONL file size accepted on read (100 MB).</summary>
    public const long MaxFileBytes = 100L * 1024 * 1024;

    /// <summary>Maximum number of records loaded in a single read (500,000).</summary>
    public const int MaxRecordsPerRead = 500_000;

    /// <summary>The size <see cref="Prune"/> keeps a store under unless told otherwise (48 MiB).</summary>
    public const long DefaultPruneBytes = 48L * 1024 * 1024;

    private static readonly Encoding s_utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly object s_inProcessLock = new();
    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    /// <summary>Creates a store handle for a JSONL file path or a directory containing <c>history.jsonl</c>.</summary>
    /// <param name="path">File or directory path.</param>
    public MetricHistoryStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = ResolveFilePath(path);
    }

    /// <summary>The resolved absolute path to the JSON-lines file.</summary>
    public string FilePath { get; }

    /// <summary>Resolves a file or directory path to its JSONL file path.</summary>
    public static string ResolveFilePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = Path.GetFullPath(path);
        if (Directory.Exists(full)
            || path.EndsWith(Path.DirectorySeparatorChar)
            || path.EndsWith(Path.AltDirectorySeparatorChar)
            || !string.Equals(Path.GetExtension(full), ".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(full, DefaultFileName);
        }

        return full;
    }

    /// <summary>Appends metric and optional run entries atomically as LF-delimited JSON lines.</summary>
    /// <param name="metrics">Metric entries to append.</param>
    /// <param name="runs">Optional run entries to append.</param>
    /// <returns>Total number of JSONL records written.</returns>
    public int Append(IEnumerable<MetricHistoryEntry> metrics, IEnumerable<RunHistoryEntry>? runs = null)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        StringBuilder buffer = new();
        int written = 0;

        foreach (MetricHistoryEntry entry in metrics)
        {
            ArgumentNullException.ThrowIfNull(entry);
            if (!entry.HasValidNumbers())
            {
                throw new ArgumentException($"Metric history entry '{entry.Metric}' contains non-finite or invalid numeric values.", nameof(metrics));
            }

            MetricHistoryEntry normalized = entry with
            {
                SchemaVersion = CurrentSchemaVersion,
                Kind = MetricKind,
            };
            buffer.Append(JsonSerializer.Serialize(normalized, s_json));
            buffer.Append('\n');
            written++;
        }

        if (runs != null)
        {
            foreach (RunHistoryEntry entry in runs)
            {
                ArgumentNullException.ThrowIfNull(entry);
                if (!entry.IsValid())
                {
                    throw new ArgumentException($"Run history entry '{entry.Test}' contains invalid fields.", nameof(runs));
                }

                RunHistoryEntry normalized = entry with
                {
                    SchemaVersion = CurrentSchemaVersion,
                    Kind = RunKind,
                };
                buffer.Append(JsonSerializer.Serialize(normalized, s_json));
                buffer.Append('\n');
                written++;
            }
        }

        if (written == 0) return 0;

        byte[] payload = s_utf8NoBom.GetBytes(buffer.ToString());
        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        lock (s_inProcessLock)
        {
            using FileStream gate = AcquireWriteLock(FilePath);
            using FileStream stream = new(FilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

            // A writer killed mid-line leaves no newline; end that line so it does not swallow ours.
            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                if (stream.ReadByte() != '\n') stream.WriteByte((byte)'\n');
            }

            stream.Seek(0, SeekOrigin.End);
            stream.Write(payload, 0, payload.Length);
            stream.Flush(flushToDisk: true);
        }

        return written;
    }

    /// <summary>
    /// Drops the oldest recordings until the file is no larger than <paramref name="maxBytes"/> and
    /// within <see cref="MaxRecordsPerRead"/>. A recording is the records sharing a timestamp,
    /// branch, testbed and commit, as one <c>pharos history add</c> writes them; the newest one is
    /// always kept. A store within both limits is left untouched.
    /// </summary>
    /// <param name="maxBytes">The size to keep the file under, at most <see cref="MaxFileBytes"/>.</param>
    /// <returns>The number of lines removed.</returns>
    public int Prune(long maxBytes = DefaultPruneBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBytes, MaxFileBytes);

        lock (s_inProcessLock)
        {
            if (!File.Exists(FilePath)) return 0;
            using FileStream gate = AcquireWriteLock(FilePath);

            // The file may already be past the read limit, so it is streamed, never loaded.
            Dictionary<string, int> recordings = new(StringComparer.Ordinal);
            List<(long Bytes, int Records)> sizes = [];
            List<int> lineRecordings = [];
            long totalBytes = 0;
            int totalRecords = 0;
            foreach (string line in File.ReadLines(FilePath, s_utf8NoBom))
            {
                if (RecordingOf(line) is not { } key)
                {
                    lineRecordings.Add(-1);
                    continue;
                }

                if (!recordings.TryGetValue(key, out int index))
                {
                    recordings[key] = index = sizes.Count;
                    sizes.Add((0, 0));
                }

                long bytes = s_utf8NoBom.GetByteCount(line) + 1;
                sizes[index] = (sizes[index].Bytes + bytes, sizes[index].Records + 1);
                lineRecordings.Add(index);
                totalBytes += bytes;
                totalRecords++;
            }

            if (new FileInfo(FilePath).Length <= maxBytes && totalRecords <= MaxRecordsPerRead) return 0;

            int first = 0;
            while (first < sizes.Count - 1 && (totalBytes > maxBytes || totalRecords > MaxRecordsPerRead))
            {
                totalBytes -= sizes[first].Bytes;
                totalRecords -= sizes[first].Records;
                first++;
            }

            int removed = 0;
            string temporary = $"{FilePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (StreamWriter writer = new(temporary, append: false, s_utf8NoBom) { NewLine = "\n" })
                {
                    int number = 0;
                    foreach (string line in File.ReadLines(FilePath, s_utf8NoBom))
                    {
                        if (number < lineRecordings.Count && lineRecordings[number] >= first) writer.WriteLine(line);
                        else removed++;
                        number++;
                    }
                }

                Replace(temporary, FilePath);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            return removed;
        }
    }

    // Null for a line no reader could use: blank, cut short or not a record.
    private static string? RecordingOf(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string Field(string name) =>
                root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? ""
                    : "";
            return string.Join('\0', Field("timestampUtc"), Field("branch"), Field("testbed"), Field("commit"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Windows refuses to replace a file a reader still holds; readers are short.
    private static void Replace(string source, string destination)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 20)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Reads all valid metric and run records from the store.</summary>
    public HistoryReadResult ReadAll()
    {
        if (!File.Exists(FilePath))
        {
            return new HistoryReadResult([], [], 0);
        }

        FileInfo info = new(FilePath);
        if (info.Length > MaxFileBytes)
        {
            throw new InvalidDataException($"Metric history file '{FilePath}' is {info.Length} bytes, exceeding the {MaxFileBytes} byte limit.");
        }

        List<MetricHistoryEntry> metrics = [];
        List<RunHistoryEntry> runs = [];
        int skipped = 0;
        int totalRecords = 0;

        using FileStream stream = new(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream, s_utf8NoBom, detectEncodingFromByteOrderMarks: true);

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (totalRecords >= MaxRecordsPerRead)
            {
                throw new InvalidDataException($"Metric history file '{FilePath}' exceeds the {MaxRecordsPerRead} record read limit.");
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    skipped++;
                    continue;
                }

                if (!root.TryGetProperty("schemaVersion", out JsonElement versionElement)
                    || versionElement.ValueKind != JsonValueKind.Number
                    || !versionElement.TryGetInt32(out int schemaVersion)
                    || schemaVersion != CurrentSchemaVersion)
                {
                    skipped++;
                    continue;
                }

                string kind = root.TryGetProperty("kind", out JsonElement kindElement) && kindElement.ValueKind == JsonValueKind.String
                    ? kindElement.GetString() ?? MetricKind
                    : MetricKind;

                if (string.Equals(kind, RunKind, StringComparison.Ordinal))
                {
                    RunHistoryEntry? run = JsonSerializer.Deserialize<RunHistoryEntry>(line, s_json);
                    if (run != null && run.IsValid())
                    {
                        runs.Add(run);
                        totalRecords++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
                else if (string.Equals(kind, MetricKind, StringComparison.Ordinal))
                {
                    MetricHistoryEntry? metric = JsonSerializer.Deserialize<MetricHistoryEntry>(line, s_json);
                    if (metric != null && metric.HasValidNumbers())
                    {
                        metrics.Add(metric);
                        totalRecords++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
                else
                {
                    skipped++;
                }
            }
            catch (JsonException)
            {
                // Tolerate truncated or malformed lines from interrupted writers.
                skipped++;
            }
        }

        return new HistoryReadResult(metrics, runs, skipped);
    }

    /// <summary>
    /// Queries metric entries matching <paramref name="metricName"/>, optionally filtered by
    /// <paramref name="testbed"/>, <paramref name="seriesVersion"/>, <paramref name="branch"/>,
    /// <paramref name="test"/> and theory <paramref name="row"/>,
    /// and limited to the last <paramref name="lastCount"/> entries.
    /// </summary>
    public IReadOnlyList<MetricHistoryEntry> QueryMetrics(
        string metricName,
        string? testbed = null,
        int? seriesVersion = null,
        string? branch = null,
        int? lastCount = null,
        string? test = null,
        string? row = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metricName);
        if (lastCount is < 1) throw new ArgumentOutOfRangeException(nameof(lastCount), lastCount, "lastCount must be at least 1.");

        HistoryReadResult all = ReadAll();
        IEnumerable<MetricHistoryEntry> filtered = all.Metrics.Where(entry =>
            string.Equals(entry.Metric, metricName, StringComparison.Ordinal)
            && (testbed == null || string.Equals(entry.Testbed, testbed, StringComparison.Ordinal))
            && (seriesVersion == null || entry.SeriesVersion == seriesVersion.Value)
            && (branch == null || string.Equals(entry.Branch, branch, StringComparison.Ordinal))
            && (test == null || string.Equals(entry.Test, test, StringComparison.Ordinal))
            && (row == null || string.Equals(entry.Row, row, StringComparison.Ordinal)));

        List<MetricHistoryEntry> list = [.. filtered];
        if (lastCount is { } limit && list.Count > limit)
        {
            return list.GetRange(list.Count - limit, limit);
        }

        return list;
    }

    private static FileStream AcquireWriteLock(string filePath)
    {
        string lockPath = filePath + ".lock";
        System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
        int delayMs = 15;
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (waited.Elapsed < TimeSpan.FromSeconds(30))
            {
                Thread.Sleep(delayMs);
                delayMs = Math.Min(delayMs * 2, 200);
            }
        }
    }
}

/// <summary>A window of recent history entries used by <see cref="Performance.PerfBudget"/>.</summary>
/// <param name="Count">Maximum number of recent observations to include.</param>
/// <param name="StorePath">Path to the JSONL store file or directory, or null to use <see cref="History.StoreVariable"/>.</param>
/// <param name="Testbed">Optional exact testbed filter (for example <c>linux-llvmpipe</c>).</param>
/// <param name="SeriesVersion">Series version filter (default <c>1</c>).</param>
/// <param name="Branch">Optional branch filter (for example <c>main</c>).</param>
/// <param name="Test">Fully qualified test name, or null for the running scenario test.</param>
public sealed record HistoryWindow(
    int Count,
    string? StorePath = null,
    string? Testbed = null,
    int SeriesVersion = 1,
    string? Branch = null,
    string? Test = null)
{
    /// <summary>
    /// The theory row to read, as stored in <see cref="MetricHistoryEntry.Row"/>. When both this and
    /// <see cref="Test"/> are null, the running test's own row is read.
    /// </summary>
    public string? Row { get; init; }

    /// <summary>Loads matching history entries for <paramref name="metricName"/> from the configured store.</summary>
    public IReadOnlyList<MetricHistoryEntry> Load(string metricName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metricName);
        ArgumentOutOfRangeException.ThrowIfLessThan(Count, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(SeriesVersion, 1);

        string? resolvedPath = StorePath ?? Environment.GetEnvironmentVariable(History.StoreVariable);
        if (string.IsNullOrWhiteSpace(resolvedPath))
        {
            return [];
        }

        string? test = Test;
        string? row = Row;
        if (test == null && Scenarios.ScenarioTestInfo.Current is { Method: { } method } current)
        {
            // The name `pharos history add` stores: the TRX fully qualified name.
            test = $"{current.TestClass.FullName}.{method.Name}";
            row ??= MetricHistoryEntry.RowOf(test, current.DisplayName);
        }

        MetricHistoryStore store = new(resolvedPath);
        return store.QueryMetrics(metricName, Testbed, SeriesVersion, Branch, Count, test, row);
    }
}

/// <summary>Factory methods for building <see cref="HistoryWindow"/> queries.</summary>
public static class History
{
    /// <summary>Environment variable pointing to the default metric history store.</summary>
    public const string StoreVariable = "PHAROS_HISTORY_STORE";

    /// <summary>Returns a window over the last <paramref name="count"/> observations in the history store.</summary>
    /// <param name="count">Maximum number of recent observations.</param>
    /// <param name="testbed">Optional exact testbed key filter.</param>
    /// <param name="seriesVersion">Series version (default <c>1</c>).</param>
    /// <param name="storePath">Optional path to the JSONL store; defaults to <see cref="StoreVariable"/>.</param>
    /// <param name="branch">Optional branch filter.</param>
    /// <param name="test">Fully qualified test name; defaults to the running scenario test.</param>
    /// <param name="row">Theory row; see <see cref="HistoryWindow.Row"/>.</param>
    public static HistoryWindow Last(
        int count,
        string? testbed = null,
        int seriesVersion = 1,
        string? storePath = null,
        string? branch = null,
        string? test = null,
        string? row = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(seriesVersion, 1);
        return new HistoryWindow(count, storePath, testbed, seriesVersion, branch, test) { Row = row };
    }

    /// <summary>Opens a <see cref="MetricHistoryStore"/> at <paramref name="path"/>.</summary>
    public static MetricHistoryStore Open(string path) => new(path);
}
