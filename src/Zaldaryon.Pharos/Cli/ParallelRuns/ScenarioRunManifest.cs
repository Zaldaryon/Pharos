using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Cli.ParallelRuns;

internal sealed record ScenarioRunManifest(
    int SchemaVersion,
    string RunId,
    DateTimeOffset StartedUtc,
    DateTimeOffset FinishedUtc,
    string Assembly,
    string Trx,
    IReadOnlyList<ScenarioRunWorker> Workers,
    IReadOnlyList<string> LostTests,
    IReadOnlyList<string> MetadataWarnings,
    IReadOnlyList<ScenarioRunTest> Tests);

internal sealed record ScenarioRunWorker(int Index, string Group, int? ExitCode, bool TimedOut, string? Aborted,
    IReadOnlyList<string> LostTests);

internal sealed record ScenarioRunTest(string FullyQualifiedName, string DisplayName, string RawOutcome,
    string FinalOutcome, bool? Flaky, bool Quarantined, string? QuarantineOwner, string? QuarantineExpiresOn,
    string? FailurePhase, IReadOnlyList<ScenarioAttemptEntry>? Attempts,
    IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>? Metrics = null,
    IReadOnlyDictionary<string, string>? Configuration = null,
    IReadOnlyList<SandboxEvent>? SandboxEvents = null,
    IReadOnlyList<IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>>? VariantSamples = null,
    double? DurationMs = null);

internal static class ScenarioRunManifestWriter
{
    public static string PathFor(string trxPath) => Path.Combine(Path.GetDirectoryName(trxPath)!, "pharos-run.json");

    public static ScenarioRunManifest Write(string path, string runId, DateTimeOffset started, DateTimeOffset finished,
        string assembly, string trxPath, XDocument mergedTrx, IReadOnlyList<WorkerOutcome> outcomes,
        IEnumerable<TrxResult> notStartedTests, string attemptsDirectory, QuarantinePolicy? quarantinePolicy)
    {
        List<ScenarioAttemptFragment> fragments = [];
        List<string> warnings = [];
        string expectedAssembly = System.Reflection.AssemblyName.GetAssemblyName(assembly).FullName ?? "";
        if (Directory.Exists(attemptsDirectory))
        {
            foreach (string file in Directory.EnumerateFiles(attemptsDirectory, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    if (JsonSerializer.Deserialize<ScenarioAttemptFragment>(File.ReadAllText(file), Options()) is not { } fragment ||
                        fragment.SchemaVersion != 1 || fragment.RunId != runId || fragment.Assembly != expectedAssembly ||
                        fragment.Attempts < 1 || fragment.RequiredSuccesses < 1 || fragment.RequiredSuccesses > fragment.Attempts ||
                        string.IsNullOrWhiteSpace(fragment.FullyQualifiedName) || string.IsNullOrWhiteSpace(fragment.DisplayName) ||
                        fragment.AttemptHistory == null || fragment.AttemptHistory.Count == 0 ||
                        fragment.AttemptHistory.Any(attempt => attempt == null || attempt.Number < 1 || string.IsNullOrWhiteSpace(attempt.Phase) || string.IsNullOrWhiteSpace(attempt.Outcome)))
                    {
                        warnings.Add($"Ignored invalid or mismatched attempt fragment: {Path.GetFileName(file)}");
                        continue;
                    }
                    fragments.Add(fragment);
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    // An invalid worker fragment is unknown metadata, never a test result.
                    warnings.Add($"Ignored unreadable attempt fragment {Path.GetFileName(file)}: {ex.GetType().Name}");
                }
            }
        }

        static bool IsVariantFragment(ScenarioAttemptFragment fragment) =>
            fragment.Configuration != null && fragment.Configuration.TryGetValue("variant", out string? v) && !string.IsNullOrWhiteSpace(v);

        HashSet<string> duplicates = fragments
            .Where(f => !IsVariantFragment(f))
            .GroupBy(f => (f.FullyQualifiedName, f.DisplayName))
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key.FullyQualifiedName}\0{group.Key.DisplayName}")
            .ToHashSet(StringComparer.Ordinal);
        foreach (string duplicate in duplicates) warnings.Add("Duplicate attempt metadata ignored for " + duplicate.Replace('\0', ' '));

        Dictionary<string, List<ScenarioAttemptFragment>> variantFragmentsByIdentity = fragments
            .Where(IsVariantFragment)
            .GroupBy(f => f.FullyQualifiedName + "\0" + f.DisplayName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        Dictionary<string, int> variantCursor = new(StringComparer.Ordinal);

        IReadOnlyList<TrxResult> trxResults = Trx.Results(mergedTrx);
        Dictionary<string, int> trxCountByIdentity = trxResults
            .GroupBy(r => r.FullyQualifiedName + "\0" + r.TestName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

        HashSet<string> infrastructureTests = outcomes
            .Where(outcome => outcome.Crashed || outcome.TimedOut)
            .SelectMany(outcome => outcome.Group.Tests)
            .Concat(outcomes.SelectMany(outcome => outcome.Lost.Select(test => test.FullyQualifiedName)))
            .Concat(notStartedTests.Select(test => test.FullyQualifiedName))
            .ToHashSet(StringComparer.Ordinal);

        IReadOnlyList<ScenarioRunTest> tests = trxResults.Select(result =>
        {
            string identity = result.FullyQualifiedName + "\0" + result.TestName;
            ScenarioAttemptFragment? fragment = null;
            IReadOnlyList<IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>>? variantSamples = null;

            if (variantFragmentsByIdentity.TryGetValue(identity, out List<ScenarioAttemptFragment>? variantList) && variantList.Count > 0)
            {
                int trxCount = trxCountByIdentity.GetValueOrDefault(identity);
                if (trxCount >= variantList.Count)
                {
                    int index = variantCursor.GetValueOrDefault(identity);
                    if (index < variantList.Count)
                    {
                        fragment = variantList[index];
                        variantCursor[identity] = index + 1;
                    }
                }
                else
                {
                    // The test runner collapsed repeated variant rows into fewer TRX entries; keep
                    // every repeat's metrics in VariantSamples so pharos compare --variants sees all repeats.
                    fragment = variantList[^1];
                    IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>[] samples =
                        [.. variantList.Where(f => f.Metrics != null).Select(f => f.Metrics!)];
                    if (samples.Length > 0) variantSamples = samples;
                }
            }
            else if (!duplicates.Contains(identity))
            {
                fragment = fragments.FirstOrDefault(candidate =>
                    candidate.FullyQualifiedName == result.FullyQualifiedName && candidate.DisplayName == result.TestName);
            }

            string? phase = result.Failed ? fragment?.AttemptHistory.LastOrDefault()?.Phase : null;
            // Quarantine only a classified body failure. Missing metadata must fail closed: it
            // could represent setup, teardown, timeout, or a worker that never ran the body.
            bool canQuarantine = CanQuarantine(result.Failed, phase, infrastructureTests.Contains(result.FullyQualifiedName));
            QuarantineEntry? quarantine = canQuarantine
                ? quarantinePolicy?.Match(result.FullyQualifiedName, result.TestName)
                : null;
            SandboxEvent[] sandboxEvents = fragment?.AttemptHistory
                .SelectMany(attempt => attempt.SandboxEvents ?? [])
                .Distinct()
                .ToArray() ?? [];
            return new ScenarioRunTest(result.FullyQualifiedName, result.TestName, result.Outcome,
                quarantine == null ? result.Outcome : "Quarantined", fragment?.Flaky, quarantine != null,
                quarantine?.Owner, quarantine?.ExpiresOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                phase, fragment?.AttemptHistory, fragment?.Metrics, fragment?.Configuration,
                sandboxEvents.Length == 0 ? null : sandboxEvents, variantSamples, result.Duration.TotalMilliseconds);
        }).ToList();
        ScenarioRunManifest manifest = new(1, runId, started.ToUniversalTime(), finished.ToUniversalTime(), assembly,
            Path.GetFullPath(trxPath), outcomes.Select(o => new ScenarioRunWorker(o.Index, o.Group.Name, o.ExitCode,
                o.TimedOut, o.Aborted, o.Lost.Select(test => test.TestName).ToArray())).ToArray(),
            outcomes.SelectMany(o => o.Lost.Select(test => test.TestName)).Concat(notStartedTests.Select(test => test.TestName)).ToArray(), warnings, tests);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(manifest, Options()));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return manifest;
    }

    public const long MaxManifestBytes = 50L * 1024 * 1024;

    public static ScenarioRunManifest Load(string path)
    {
        FileInfo info = new(path);
        if (info.Exists && info.Length > MaxManifestBytes)
        {
            throw new FormatException($"Run manifest '{path}' is {info.Length} bytes, exceeding the {MaxManifestBytes} byte limit.");
        }

        string json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ScenarioRunManifest>(json, Options())
            ?? throw new FormatException($"Failed to deserialize run manifest from {path}.");
    }

    public static ScenarioRunManifest Merge(IEnumerable<ScenarioRunManifest> manifests, string? trxPath = null)
    {
        List<ScenarioRunManifest> list = manifests.ToList();
        if (list.Count == 0) throw new ArgumentException("No manifests to merge.", nameof(manifests));
        if (list.Count == 1) return list[0];

        string runId = list.FirstOrDefault(m => !string.IsNullOrEmpty(m.RunId))?.RunId ?? Guid.NewGuid().ToString("N")[..12];
        DateTimeOffset started = list.Min(m => m.StartedUtc);
        DateTimeOffset finished = list.Max(m => m.FinishedUtc);
        string assembly = list.FirstOrDefault(m => !string.IsNullOrEmpty(m.Assembly))?.Assembly ?? "";
        string trx = trxPath ?? list.FirstOrDefault(m => !string.IsNullOrEmpty(m.Trx))?.Trx ?? "";

        List<ScenarioRunWorker> workers = [];
        int workerIndex = 1;
        foreach (ScenarioRunWorker worker in list.SelectMany(m => m.Workers))
        {
            workers.Add(worker with { Index = workerIndex++ });
        }

        List<string> lostTests = list.SelectMany(m => m.LostTests).Distinct(StringComparer.Ordinal).ToList();
        List<string> warnings = list.SelectMany(m => m.MetadataWarnings).Distinct(StringComparer.Ordinal).ToList();

        Dictionary<string, ScenarioRunTest> mergedTests = new(StringComparer.Ordinal);
        foreach (ScenarioRunTest test in list.SelectMany(m => m.Tests))
        {
            string key = test.FullyQualifiedName + "\0" + test.DisplayName;
            if (!mergedTests.TryGetValue(key, out ScenarioRunTest? existing))
            {
                mergedTests[key] = test;
            }
            else
            {
                bool testFailed = test.RawOutcome is "Failed" or "Error" or "Timeout" or "Aborted";
                bool existingFailed = existing.RawOutcome is "Failed" or "Error" or "Timeout" or "Aborted";
                SandboxEvent[] mergedEvents = (existing.SandboxEvents ?? []).Concat(test.SandboxEvents ?? []).Distinct().ToArray();
                IReadOnlyList<SandboxEvent>? events = mergedEvents.Length == 0 ? null : mergedEvents;
                mergedTests[key] = testFailed && !existingFailed
                    ? test with { SandboxEvents = events }
                    : existing with { SandboxEvents = events };
            }
        }

        return new ScenarioRunManifest(1, runId, started, finished, assembly, trx, workers, lostTests, warnings, [.. mergedTests.Values]);
    }

    public static void Save(string path, ScenarioRunManifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(manifest, Options()));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static bool CanQuarantine(bool rawFailure, string? failurePhase, bool infrastructureFailure) =>
        rawFailure && failurePhase == "body" && !infrastructureFailure;

    private static JsonSerializerOptions Options() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };
}
