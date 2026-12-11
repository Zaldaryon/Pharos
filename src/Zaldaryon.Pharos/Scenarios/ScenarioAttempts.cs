using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zaldaryon.Pharos.Scenarios;

/// <summary>Defines the retry attempt policy for flaky scenarios.</summary>
public readonly record struct ScenarioAttemptPolicy(int Attempts, int RequiredSuccesses)
{
    /// <summary>Reads the attempt policy from attributes on the method.</summary>
    public static ScenarioAttemptPolicy Read(MethodInfo method)
    {
        Attribute? attribute = method.GetCustomAttributes().FirstOrDefault(a =>
            a.GetType().GetProperty("Attempts")?.PropertyType == typeof(int) &&
            a.GetType().GetProperty("RequiredSuccesses")?.PropertyType == typeof(int));
        int attempts = (int?)attribute?.GetType().GetProperty("Attempts")?.GetValue(attribute) ?? 1;
        int required = (int?)attribute?.GetType().GetProperty("RequiredSuccesses")?.GetValue(attribute) ?? 1;
        if (attempts < 1 || required < 1 || required > attempts)
            throw new ArgumentOutOfRangeException(nameof(attempts), $"Scenario attempts must satisfy 1 <= RequiredSuccesses <= Attempts; got Attempts={attempts}, RequiredSuccesses={required}.");
        return new(attempts, required);
    }
}

/// <summary>Tracks execution state and artifacts across attempt retries.</summary>
public sealed class ScenarioAttemptState
{
    private static readonly AsyncLocal<ScenarioAttemptState?> s_current = new();
    private readonly List<string> _artifactDirectories = [];
    private readonly List<ScenarioAttemptEntry> _attemptHistory = [];

    internal Sandbox? Sandbox { get; set; }

    internal List<ScenarioAttemptEntry> AttemptHistory => _attemptHistory;

    internal void RecordAttempt(ScenarioAttemptEntry attempt) => _attemptHistory.Add(attempt);

    /// <summary>The active attempt state on this async flow.</summary>
    public static ScenarioAttemptState? Current { get => s_current.Value; set => s_current.Value = value; }

    /// <summary>Whether the scenario test method body was entered.</summary>
    public bool BodyEntered { get; set; }

    /// <summary>Whether the failure is eligible for retry.</summary>
    public bool RetryableBodyFailure { get; set; }

    /// <summary>The retryable failure exception.</summary>
    public Exception? RetryableFailure { get; set; }

    /// <summary>Whether the failure is non-retryable.</summary>
    public bool NonRetryableFailure { get; private set; }

    /// <summary>Whether the scenario requested a skip.</summary>
    public bool Skipped { get; set; }

    /// <summary>The current execution phase (e.g. setup, body, teardown, timeout, logged-errors).</summary>
    public string Phase { get; private set; } = "setup";

    /// <summary>All artifact directories captured during this attempt.</summary>
    public IReadOnlyList<string> ArtifactDirectories => _artifactDirectories;

    /// <summary>The folder the test's metrics were written to, when they were.</summary>
    public string? MetricsDirectory { get; private set; }

    /// <summary>The metrics this attempt collected, for its <c>pharos-run.json</c> record.</summary>
    public IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>? Metrics { get; private set; }

    /// <summary>The effective configuration this attempt used.</summary>
    public IReadOnlyDictionary<string, string>? Configuration { get; private set; }

    /// <summary>Records where the attempt's <c>result.json</c> was written.</summary>
    public void SetMetricsDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        MetricsDirectory = directory;
    }

    /// <summary>Records the attempt's metrics summary.</summary>
    public void SetMetrics(IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary> metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        Metrics = metrics;
    }

    /// <summary>Records the configuration used by this attempt.</summary>
    public void SetConfiguration(IReadOnlyDictionary<string, string>? configuration) => Configuration = configuration;

    // For a runner that keeps one state per test around one per attempt: the last attempt's
    // metrics are the test's, and its configuration adds to what the test's boot recorded.
    internal void TakeResultsOf(ScenarioAttemptState attempt)
    {
        Metrics = attempt.Metrics;
        if (attempt.Configuration is not { } later) return;

        Dictionary<string, string> merged = Configuration != null
            ? new Dictionary<string, string>(Configuration, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, string value) in later) merged[key] = value;
        Configuration = merged;
    }

    /// <summary>Marks this attempt as non-retryable.</summary>
    public void MarkNonRetryable(string phase = "setup")
    {
        NonRetryableFailure = true;
        Phase = phase;
    }

    /// <summary>Marks that the test body has started executing.</summary>
    public void EnterBody()
    {
        BodyEntered = true;
        Phase = "body";
    }

    /// <summary>Records an artifact directory generated by this attempt.</summary>
    public void AddArtifactDirectory(string directory) => _artifactDirectories.Add(directory);
}

/// <summary>An individual attempt's recorded outcome and metadata.</summary>
public sealed record ScenarioAttemptEntry(int Number, string Phase, string Outcome, double DurationSeconds, string? Failure,
    IReadOnlyList<string> ArtifactDirectories)
{
    /// <summary>Managed sandbox events observed during this attempt, when guards were active.</summary>
    public IReadOnlyList<SandboxEvent>? SandboxEvents { get; init; }
}

/// <summary>One per-test JSON manifest record of attempt history.</summary>
public sealed record ScenarioAttemptFragment(
    int SchemaVersion,
    string RunId,
    string Assembly,
    string FullyQualifiedName,
    string DisplayName,
    int Attempts,
    int RequiredSuccesses,
    string RawOutcome,
    string FinalOutcome,
    bool Flaky,
    IReadOnlyList<ScenarioAttemptEntry> AttemptHistory,
    IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>? Metrics = null,
    IReadOnlyDictionary<string, string>? Configuration = null);

/// <summary>Writes attempt manifests to disk for worker coordination and flaky test analysis.</summary>
public static class ScenarioAttemptManifestWriter
{
    /// <summary>Environment variable designating the manifest directory.</summary>
    public const string DirectoryVariable = "PHAROS_ATTEMPT_MANIFEST_DIR";

    private static readonly AsyncLocal<string?> s_directoryOverride = new();

    internal static string? DirectoryOverride
    {
        get => s_directoryOverride.Value;
        set => s_directoryOverride.Value = value;
    }

    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    /// <summary>Writes an attempt fragment to the designated manifest directory.</summary>
    public static void Write(
        string assembly,
        string fullyQualifiedName,
        string displayName,
        ScenarioAttemptPolicy policy,
        IReadOnlyList<ScenarioAttemptEntry> attempts,
        string outcome,
        bool flaky,
        IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>? metrics = null,
        IReadOnlyDictionary<string, string>? configuration = null)
    {
        string? directory = s_directoryOverride.Value ?? Environment.GetEnvironmentVariable(DirectoryVariable);
        if (string.IsNullOrWhiteSpace(directory)) return;

        try
        {
            WriteCore(assembly, fullyQualifiedName, displayName, policy, attempts, outcome, flaky, directory, metrics, configuration);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or
                                   JsonException or ArgumentException or NotSupportedException)
        {
            System.Diagnostics.Trace.TraceWarning($"Could not write Pharos attempt metadata: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void WriteCore(
        string assembly,
        string fullyQualifiedName,
        string displayName,
        ScenarioAttemptPolicy policy,
        IReadOnlyList<ScenarioAttemptEntry> attempts,
        string outcome,
        bool flaky,
        string directory,
        IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSummary>? metrics,
        IReadOnlyDictionary<string, string>? configuration)
    {
        Directory.CreateDirectory(directory);
        string identity = fullyQualifiedName + "\0" + displayName;
        string stem = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16].ToLowerInvariant();
        ScenarioAttemptFragment record = new(1, Environment.GetEnvironmentVariable("PHAROS_RUN_ID") ?? "",
            assembly,
            fullyQualifiedName, displayName,
            policy.Attempts, policy.RequiredSuccesses, outcome, outcome, flaky, attempts, metrics, configuration);
        string path = Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}.json");
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(record, s_json));
            File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
