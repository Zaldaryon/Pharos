using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;

namespace Zaldaryon.Pharos.Cli.ParallelRuns;

internal sealed class CoverageRun : IAsyncDisposable
{
    private const long MaxCoberturaFileBytes = 128L * 1024 * 1024;
    private readonly string _toolPath;
    private readonly CoverageSettings _settings;
    private readonly string _workDirectory;
    private readonly string _reportPath;
    private readonly bool _perTest;
    private readonly ConcurrentBag<WorkerCoverageResult> _workers = [];
    private readonly ConcurrentQueue<string> _errors = new();
    private CoverageCollector? _sharedCollector;

    public string ReportPath => _reportPath;
    public WorkerCoverageSession? SharedWorkerSession => _sharedCollector == null
        ? null
        : new WorkerCoverageSession(_sharedCollector, _workDirectory, "");

    private CoverageRun(string toolPath, CoverageSettings settings, string workDirectory, string reportPath, bool perTest)
    {
        _toolPath = toolPath;
        _settings = settings;
        _workDirectory = workDirectory;
        _reportPath = reportPath;
        _perTest = perTest;
    }

    public static CoverageRun Create(string assembly, RunOptions options, string resultsDirectory, string artifactsDirectory)
    {
        if (RuntimeInformation.OSArchitecture == Architecture.Arm64
            && (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)))
            throw new RunCommand.RunSetupException("dotnet-coverage dynamic instrumentation is not supported on Linux ARM64 or macOS ARM64.");

        string toolPath = CoverageTool.Find(options.CoverageToolPath)
            ?? throw new RunCommand.RunSetupException("--coverage needs dotnet-coverage on PATH. Install it with: dotnet tool install --global dotnet-coverage");

        string coverageDirectory = Path.Combine(artifactsDirectory, "coverage");
        if (options.CoverageRunIndex is { } runIndex) coverageDirectory = Path.Combine(coverageDirectory, $"run-{runIndex:D3}");
        if (options.Shard is { } shard) coverageDirectory = Path.Combine(coverageDirectory, $"shard-{shard.Index:D3}-of-{shard.Total:D3}");
        string reportPath = Path.Combine(coverageDirectory, "coverage.cobertura.xml");
        string workDirectory = Path.Combine(resultsDirectory, "coverage-work", Guid.NewGuid().ToString("N"));
        string symbolsDirectory = Path.Combine(workDirectory, "symbols");
        CoverageSettings settings;
        try { settings = CoverageSettings.Resolve(assembly, options, symbolsDirectory); }
        catch (RunCommand.RunSetupException) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BadImageFormatException or FileLoadException or FileNotFoundException)
        {
            throw new RunCommand.RunSetupException($"Could not resolve mod assemblies for coverage: {exception.Message}. Use --coverage-include to name the mod assemblies explicitly.");
        }
        Directory.CreateDirectory(workDirectory);
        Directory.CreateDirectory(coverageDirectory);
        return new CoverageRun(toolPath, settings, workDirectory, reportPath, options.CoveragePerTest);
    }

    public async Task StartSharedAsync(CancellationToken ct)
    {
        if (_perTest) return;
        _sharedCollector = await CoverageCollector.StartAsync(
            _toolPath, _settings, Path.Combine(_workDirectory, "settings.xml"),
            Path.Combine(_workDirectory, "collection.cobertura.xml"), ct).ConfigureAwait(false);
    }

    public async Task<WorkerCoverageSession?> StartWorkerAsync(int workerIndex, CancellationToken ct)
    {
        if (!_perTest) return null;
        string directory = Path.Combine(_workDirectory, $"worker-{workerIndex:D5}");
        string snapshots = Path.Combine(directory, "snapshots");
        Directory.CreateDirectory(snapshots);
        CoverageCollector collector = await CoverageCollector.StartAsync(
            _toolPath, _settings, Path.Combine(directory, "settings.xml"),
            Path.Combine(directory, "collection.cobertura.xml"), ct).ConfigureAwait(false);
        return new WorkerCoverageSession(collector, directory, snapshots) { WorkerIndex = workerIndex };
    }

    public IReadOnlyDictionary<string, string> WorkerEnvironment(WorkerCoverageSession? session)
    {
        Dictionary<string, string> environment = new(StringComparer.Ordinal)
        {
            ["DOTNET_COVERAGE_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_COVERAGE_NOLOGO"] = "1",
        };
        if (_perTest && session != null)
        {
            environment["PHAROS_COVERAGE_PER_TEST"] = "1";
            environment["PHAROS_COVERAGE_TOOL_PATH"] = _toolPath;
            environment["PHAROS_COVERAGE_SESSION_ID"] = session.Collector.SessionId;
            environment["PHAROS_COVERAGE_SNAPSHOT_DIRECTORY"] = session.SnapshotDirectory;
        }
        return environment;
    }

    public async Task FinishWorkerAsync(WorkerCoverageSession session, CancellationToken ct)
    {
        try
        {
            try { await session.Collector.ShutdownAsync(ct).ConfigureAwait(false); }
            catch (Exception exception) when (exception is RunCommand.RunSetupException or IOException or UnauthorizedAccessException)
            {
                RecordFailure($"Coverage collector for worker {session.WorkerIndex} failed to shut down: {exception.Message}");
            }

            string errorsPath = Path.Combine(session.SnapshotDirectory, "coverage-errors.txt");
            if (File.Exists(errorsPath))
                RecordFailure($"Per-scenario coverage snapshot failed for worker {session.WorkerIndex}: {File.ReadAllText(errorsPath).Trim()}");
            _workers.Add(new WorkerCoverageResult(session.Directory, session.SnapshotDirectory, session.Collector.OutputPath));
        }
        finally
        {
            await session.Collector.DisposeAsync().ConfigureAwait(false);
        }
    }

    public void RecordFailure(string message) => _errors.Enqueue(message);

    public async Task FinishAsync(Action<string> note, CancellationToken ct)
    {
        if (!_perTest)
        {
            if (_sharedCollector == null) throw new InvalidOperationException("The shared coverage collector was not started.");
            string collectionPath = _sharedCollector.OutputPath;
            try
            {
                await _sharedCollector.ShutdownAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                await _sharedCollector.DisposeAsync().ConfigureAwait(false);
                _sharedCollector = null;
            }

            File.Copy(collectionPath, _reportPath, overwrite: true);
        }
        else
        {
            await MergeWorkerReportsAsync(ct).ConfigureAwait(false);
        }

        CoverageSummary summary = ReadSummary(_reportPath);
        if (summary.LinesValid == 0)
            throw new RunCommand.RunSetupException($"Coverage report has no instrumented source lines. Ensure the mod assemblies have matching PDB files. Report: {_reportPath}");

        if (_perTest) await WriteImpactAsync(_reportPath, Path.Combine(Path.GetDirectoryName(_reportPath)!, "impact.json")).ConfigureAwait(false);
        note($"Coverage: {summary.LinesCovered}/{summary.LinesValid} lines ({summary.Percentage.ToString("0.0", CultureInfo.InvariantCulture)}%) across {summary.Files} files.");
        foreach (CoverageImpactFile file in summary.FileSummaries)
        {
            double percentage = file.LinesValid == 0 ? 0 : (double)file.LinesCovered / file.LinesValid * 100;
            note($"  {file.Path}: {file.LinesCovered}/{file.LinesValid} lines ({percentage.ToString("0.0", CultureInfo.InvariantCulture)}%)");
        }
        note($"Coverage report: {_reportPath}");
        if (_perTest) note($"Coverage impact: {Path.Combine(Path.GetDirectoryName(_reportPath)!, "impact.json")}");
        if (!_errors.IsEmpty) throw new RunCommand.RunSetupException(string.Join(Environment.NewLine, _errors));
    }

    private async Task MergeWorkerReportsAsync(CancellationToken ct)
    {
        List<string> inputs = [];
        foreach (WorkerCoverageResult worker in _workers.OrderBy(worker => worker.Directory, StringComparer.Ordinal))
        {
            inputs.AddRange(Directory.EnumerateFiles(worker.SnapshotDirectory, "*.cobertura.xml").Order(StringComparer.Ordinal));
            if (File.Exists(worker.ReportPath)) inputs.Add(worker.ReportPath);
        }

        if (inputs.Count == 0) throw new RunCommand.RunSetupException("No per-test coverage snapshots were produced.");
        List<string> pending = inputs;
        int level = 0;
        while (pending.Count > 1)
        {
            List<string> merged = [];
            for (int start = 0, batch = 0; start < pending.Count; start += 32, batch++)
            {
                string[] items = pending.Skip(start).Take(32).ToArray();
                if (items.Length == 1)
                {
                    merged.Add(items[0]);
                    continue;
                }

                string destination = Path.Combine(_workDirectory, $"merge-{level:D2}-{batch:D5}.cobertura.xml");
                List<string> arguments = ["merge", .. items, "--output", destination, "--output-format", "cobertura", "--nologo"];
                CoverageTool.ToolResult merge = await CoverageTool.RunAsync(_toolPath, arguments, TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
                if (!merge.Succeeded || !File.Exists(destination))
                    throw new RunCommand.RunSetupException($"Could not merge per-test coverage snapshots. {merge.Output}");
                merged.Add(destination);
            }

            pending = merged;
            level++;
        }

        if (!Path.GetFullPath(pending[0]).Equals(Path.GetFullPath(_reportPath), StringComparison.OrdinalIgnoreCase))
            File.Copy(pending[0], _reportPath, overwrite: true);
    }

    private async Task WriteImpactAsync(string reportPath, string impactPath)
    {
        List<CoverageImpactTest> tests = [];
        foreach (WorkerCoverageResult worker in _workers.OrderBy(worker => worker.Directory, StringComparer.Ordinal))
        {
            string metadataPath = Path.Combine(worker.SnapshotDirectory, "scenarios.jsonl");
            if (!File.Exists(metadataPath)) continue;
            foreach (string line in await File.ReadAllLinesAsync(metadataPath).ConfigureAwait(false))
            {
                CoverageSnapshotMetadata? metadata;
                try { metadata = JsonSerializer.Deserialize<CoverageSnapshotMetadata>(line); }
                catch (JsonException exception)
                {
                    RecordFailure($"Could not read per-scenario coverage metadata in {metadataPath}: {exception.Message}");
                    continue;
                }
                if (metadata == null) continue;
                if (string.IsNullOrWhiteSpace(metadata.File) || !IsSnapshotFileName(metadata.File)
                    || string.IsNullOrWhiteSpace(metadata.FullyQualifiedName)
                    || string.IsNullOrWhiteSpace(metadata.DisplayName))
                {
                    RecordFailure($"Per-scenario coverage metadata in {metadataPath} contains an invalid row.");
                    continue;
                }
                string snapshotPath = Path.Combine(worker.SnapshotDirectory, metadata.File);
                if (!File.Exists(snapshotPath))
                {
                    RecordFailure($"Per-scenario coverage snapshot {metadata.File} is missing from {worker.SnapshotDirectory}.");
                    continue;
                }
                if (new FileInfo(snapshotPath).LinkTarget != null)
                {
                    RecordFailure($"Per-scenario coverage snapshot {metadata.File} must not be a symbolic link.");
                    continue;
                }
                tests.Add(new CoverageImpactTest(metadata.FullyQualifiedName, metadata.DisplayName, ReadFiles(snapshotPath)));
            }
        }

        string temporary = impactPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                report = Path.GetFileName(reportPath),
                tests,
            }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase })).ConfigureAwait(false);
            File.Move(temporary, impactPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static CoverageSummary ReadSummary(string path)
    {
        IReadOnlyList<CoverageImpactFile> files = ReadFiles(path);
        int linesCovered = files.Sum(file => file.LinesCovered);
        int linesValid = files.Sum(file => file.LinesValid);
        return new CoverageSummary(linesCovered, linesValid, files.Count, files);
    }

    internal static bool IsSnapshotFileName(string? fileName)
    {
        const string Prefix = "scenario-";
        const string Suffix = ".cobertura.xml";
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        if (Path.IsPathRooted(fileName) || fileName.Contains('/') || fileName.Contains('\\')
            || !fileName.StartsWith(Prefix, StringComparison.Ordinal) || !fileName.EndsWith(Suffix, StringComparison.Ordinal)) return false;
        int digits = fileName.Length - Prefix.Length - Suffix.Length;
        return digits > 0 && int.TryParse(fileName.AsSpan(Prefix.Length, digits), NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    private static XDocument LoadCobertura(string path)
    {
        FileInfo file = new(path);
        if (file.Length > MaxCoberturaFileBytes)
            throw new RunCommand.RunSetupException($"Cobertura report {path} is larger than {MaxCoberturaFileBytes / (1024 * 1024)} MiB.");
        return XDocument.Load(path);
    }

    private static IReadOnlyList<CoverageImpactFile> ReadFiles(string path)
    {
        XDocument document = LoadCobertura(path);
        StringComparer pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        Dictionary<string, Dictionary<int, bool>> linesByFile = new(pathComparer);
        foreach (XElement classElement in document.Descendants("class"))
        {
            string? file = (string?)classElement.Attribute("filename");
            if (string.IsNullOrWhiteSpace(file)) continue;
            if (!linesByFile.TryGetValue(file, out Dictionary<int, bool>? lines)) linesByFile[file] = lines = [];
            foreach (XElement line in classElement.Descendants("line"))
            {
                if (!int.TryParse((string?)line.Attribute("number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) continue;
                bool covered = int.TryParse((string?)line.Attribute("hits"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hits) && hits > 0;
                lines[number] = lines.GetValueOrDefault(number) || covered;
            }
        }

        return linesByFile
            .Select(entry => new CoverageImpactFile(entry.Key, entry.Value.Count(line => line.Value), entry.Value.Count))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        if (_sharedCollector != null)
        {
            await _sharedCollector.DisposeAsync().ConfigureAwait(false);
            _sharedCollector = null;
        }
    }

    internal sealed record WorkerCoverageSession(CoverageCollector Collector, string Directory, string SnapshotDirectory)
    {
        public int WorkerIndex { get; init; }
    }

    private sealed record WorkerCoverageResult(string Directory, string SnapshotDirectory, string ReportPath);
    private sealed record CoverageSnapshotMetadata(string File, string FullyQualifiedName, string DisplayName);
    private sealed record CoverageImpactTest(string FullyQualifiedName, string DisplayName, IReadOnlyList<CoverageImpactFile> Files);
    private sealed record CoverageImpactFile(string Path, int LinesCovered, int LinesValid);
    private sealed record CoverageSummary(int LinesCovered, int LinesValid, int Files, IReadOnlyList<CoverageImpactFile> FileSummaries)
    {
        public double Percentage => LinesValid == 0 ? 0 : (double)LinesCovered / LinesValid * 100;
    }
}
