using System.Text.Json;
using System.Text;

namespace Zaldaryon.Pharos.Scenarios;

/// <summary>The Pharos, game, and world settings recorded with a failing property case.</summary>
public sealed record PropertyReplayEnvironment(
    string PharosVersion,
    string GameVersion,
    string WorldSeed,
    string WorldType,
    string PlayStyle,
    string WorldConfigurationSha256,
    int? GameRandomSeed,
    int? TickMilliseconds);

/// <summary>A state hash captured after a property case failed.</summary>
public sealed record PropertyReplayState(long Tick, ulong Blocks, ulong Entities, ulong Players);

/// <summary>The exception recorded for the original or minimized failing case.</summary>
public sealed record PropertyReplayFailure(string Type, string Message);

/// <summary>A versioned, portable record of a failing property input and its minimized case.</summary>
public sealed class PropertyReplay
{
    /// <summary>The current property replay schema.</summary>
    public const int CurrentSchema = 1;

    private const string ReplayKind = "pharos-property-replay";
    private const int MaximumReplayBytes = 16 * 1024 * 1024;
    private const int MaximumTrials = 10_000;
    private const int MaximumSize = 100_000;
    private const int MaximumShrinkAttempts = 10_000;
    private static readonly JsonSerializerOptions s_json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    internal PropertyReplay(
        string property,
        string generatorId,
        int seed,
        int trials,
        int maxSize,
        int maxShrinkAttempts,
        int trialIndex,
        int trialSeed,
        JsonElement originalCase,
        JsonElement minimizedCase,
        IReadOnlyList<JsonElement> shrinkPath,
        int shrinkAttempts,
        bool locallyMinimal,
        PropertyReplayFailure originalFailure,
        PropertyReplayFailure minimizedFailure,
        PropertyReplayEnvironment environment,
        PropertyReplayState? originalState,
        string? originalStateError,
        PropertyReplayState? minimizedState,
        string? minimizedStateError)
    {
        Property = property;
        GeneratorId = generatorId;
        Seed = seed;
        Trials = trials;
        MaxSize = maxSize;
        MaxShrinkAttempts = maxShrinkAttempts;
        TrialIndex = trialIndex;
        TrialSeed = trialSeed;
        OriginalCase = originalCase.Clone();
        MinimizedCase = minimizedCase.Clone();
        ShrinkPath = Array.AsReadOnly(shrinkPath.Select(item => item.Clone()).ToArray());
        ShrinkAttempts = shrinkAttempts;
        LocallyMinimal = locallyMinimal;
        OriginalFailure = originalFailure;
        MinimizedFailure = minimizedFailure;
        Environment = environment;
        OriginalState = originalState;
        OriginalStateError = originalStateError;
        MinimizedState = minimizedState;
        MinimizedStateError = minimizedStateError;
    }

    /// <summary>The property identifier supplied to the runner.</summary>
    public string Property { get; }

    /// <summary>The stable generator identifier.</summary>
    public string GeneratorId { get; }

    /// <summary>The property seed, before deriving a separate stream for each trial.</summary>
    public int Seed { get; }

    /// <summary>The number of generated trials requested for the original run.</summary>
    public int Trials { get; }

    /// <summary>The largest generator size requested for the original run.</summary>
    public int MaxSize { get; }

    /// <summary>The original run's maximum shrink candidate count.</summary>
    public int MaxShrinkAttempts { get; }

    /// <summary>The zero-based failing trial index.</summary>
    public int TrialIndex { get; }

    /// <summary>The deterministic seed used by the failing trial's generator.</summary>
    public int TrialSeed { get; }

    /// <summary>The generated input before shrinking.</summary>
    public JsonElement OriginalCase { get; }

    /// <summary>The smallest locally failing input found within the shrink budget.</summary>
    public JsonElement MinimizedCase { get; }

    /// <summary>The failing inputs accepted during shrinking, in order.</summary>
    public IReadOnlyList<JsonElement> ShrinkPath { get; }

    /// <summary>How many candidate inputs were checked.</summary>
    public int ShrinkAttempts { get; }

    /// <summary>Whether every shrink candidate was checked and none still failed.</summary>
    public bool LocallyMinimal { get; }

    /// <summary>The failure from the original generated input.</summary>
    public PropertyReplayFailure OriginalFailure { get; }

    /// <summary>The failure from the minimized input.</summary>
    public PropertyReplayFailure MinimizedFailure { get; }

    /// <summary>Environment details needed to identify the original scenario.</summary>
    public PropertyReplayEnvironment Environment { get; }

    /// <summary>The state hash captured after the original input failed, when available.</summary>
    public PropertyReplayState? OriginalState { get; }

    /// <summary>Why Pharos could not capture the original case's state hash, when applicable.</summary>
    public string? OriginalStateError { get; }

    /// <summary>The state hash captured after the minimized input failed, when available.</summary>
    public PropertyReplayState? MinimizedState { get; }

    /// <summary>Why Pharos could not capture the minimized case's state hash, when applicable.</summary>
    public string? MinimizedStateError { get; }

    /// <summary>Writes this replay as UTF-8 JSON, creating its parent directory.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, ToJson());
    }

    /// <summary>Returns this replay in the versioned JSON format used by failure artifacts.</summary>
    public string ToJson()
    {
        string json = JsonSerializer.Serialize(ToDocument(), s_json);
        if (Encoding.UTF8.GetByteCount(json) > MaximumReplayBytes) throw new InvalidDataException("The property replay exceeds 16 MiB.");
        return json;
    }

    /// <summary>Reads a replay file, refusing unsupported schemas and oversized inputs.</summary>
    public static PropertyReplay Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FileInfo file = new(path);
        if (!file.Exists) throw new FileNotFoundException("The property replay file was not found.", path);
        if (file.Length > MaximumReplayBytes) throw new InvalidDataException("The property replay file exceeds 16 MiB.");
        return Parse(File.ReadAllText(path));
    }

    /// <summary>Reads a replay from JSON text.</summary>
    public static PropertyReplay Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Encoding.UTF8.GetByteCount(json) > MaximumReplayBytes) throw new InvalidDataException("The property replay exceeds 16 MiB.");
        PropertyReplayDocument document = JsonSerializer.Deserialize<PropertyReplayDocument>(json, s_json)
            ?? throw new InvalidDataException("The property replay is empty.");
        if (document.Kind != ReplayKind || document.Schema != CurrentSchema)
        {
            throw new InvalidDataException($"The property replay kind or schema is unsupported. Expected {ReplayKind} schema {CurrentSchema}.");
        }

        if (string.IsNullOrWhiteSpace(document.Property) || string.IsNullOrWhiteSpace(document.GeneratorId)
            || document.Trials < 1 || document.Trials > MaximumTrials
            || document.MaxSize < 0 || document.MaxSize > MaximumSize
            || document.MaxShrinkAttempts < 0 || document.MaxShrinkAttempts > MaximumShrinkAttempts
            || document.TrialIndex < 0 || document.TrialIndex >= document.Trials
            || document.ShrinkAttempts < 0 || document.ShrinkAttempts > document.MaxShrinkAttempts
            || document.ShrinkPath is null || document.ShrinkPath.Count > document.ShrinkAttempts
            || document.Environment is null
            || document.OriginalFailure is null || document.MinimizedFailure is null
            || string.IsNullOrWhiteSpace(document.Environment.PharosVersion)
            || string.IsNullOrWhiteSpace(document.Environment.GameVersion)
            || document.Environment.WorldSeed is null || document.Environment.WorldType is null
            || document.Environment.PlayStyle is null
            || document.Environment.WorldConfigurationSha256 is null
            || document.OriginalFailure.Type is null || document.OriginalFailure.Message is null
            || document.MinimizedFailure.Type is null || document.MinimizedFailure.Message is null
            || document.RandomAlgorithm != PropertyRandomAlgorithm.Name
            || document.TrialSeed != Zaldaryon.Pharos.Server.PropertyTestRunner.DeriveTrialSeed(document.Seed, document.Property, document.TrialIndex)
            || document.OriginalCase.ValueKind == JsonValueKind.Undefined
            || document.MinimizedCase.ValueKind == JsonValueKind.Undefined)
        {
            throw new InvalidDataException("The property replay is missing required fields or contains an invalid trial.");
        }

        return new PropertyReplay(
            document.Property,
            document.GeneratorId,
            document.Seed,
            document.Trials,
            document.MaxSize,
            document.MaxShrinkAttempts,
            document.TrialIndex,
            document.TrialSeed,
            document.OriginalCase,
            document.MinimizedCase,
            document.ShrinkPath,
            document.ShrinkAttempts,
            document.LocallyMinimal,
            document.OriginalFailure,
            document.MinimizedFailure,
            document.Environment,
            document.OriginalState,
            document.OriginalStateError,
            document.MinimizedState,
            document.MinimizedStateError);
    }

    internal static JsonElement ToElement(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    internal PropertyReplay WithMinimizedFailure(PropertyReplayFailure failure, PropertyReplayState? state, string? stateError) =>
        new(
            Property,
            GeneratorId,
            Seed,
            Trials,
            MaxSize,
            MaxShrinkAttempts,
            TrialIndex,
            TrialSeed,
            OriginalCase,
            MinimizedCase,
            ShrinkPath,
            ShrinkAttempts,
            LocallyMinimal,
            OriginalFailure,
            failure,
            Environment,
            OriginalState,
            OriginalStateError,
            state,
            stateError);

    private PropertyReplayDocument ToDocument() => new(
        ReplayKind,
        CurrentSchema,
        Property,
        GeneratorId,
        PropertyRandomAlgorithm.Name,
        Seed,
        Trials,
        MaxSize,
        MaxShrinkAttempts,
        TrialIndex,
        TrialSeed,
        OriginalCase,
        MinimizedCase,
        ShrinkPath,
        ShrinkAttempts,
        LocallyMinimal,
        OriginalFailure,
        MinimizedFailure,
        Environment,
        OriginalState,
        OriginalStateError,
        MinimizedState,
        MinimizedStateError);

    private sealed record PropertyReplayDocument(
        string Kind,
        int Schema,
        string Property,
        string GeneratorId,
        string RandomAlgorithm,
        int Seed,
        int Trials,
        int MaxSize,
        int MaxShrinkAttempts,
        int TrialIndex,
        int TrialSeed,
        JsonElement OriginalCase,
        JsonElement MinimizedCase,
        IReadOnlyList<JsonElement>? ShrinkPath,
        int ShrinkAttempts,
        bool LocallyMinimal,
        PropertyReplayFailure? OriginalFailure,
        PropertyReplayFailure? MinimizedFailure,
        PropertyReplayEnvironment? Environment,
        PropertyReplayState? OriginalState,
        string? OriginalStateError,
        PropertyReplayState? MinimizedState,
        string? MinimizedStateError);
}

/// <summary>Limits, seeds, and reset behavior for a property run.</summary>
public sealed record PropertyTestOptions
{
    /// <summary>How many generated values to check. Defaults to 100 and is ignored for a replay.</summary>
    public int Trials { get; init; } = 100;

    /// <summary>The root seed. Defaults to the running server's active <c>GameRandom</c> seed.</summary>
    public int? Seed { get; init; }

    /// <summary>The largest size passed to a generator. Defaults to 100.</summary>
    public int MaxSize { get; init; } = 100;

    /// <summary>The maximum number of shrink candidates to evaluate. Defaults to 500.</summary>
    public int MaxShrinkAttempts { get; init; } = 500;

    /// <summary>Resets the target to the same baseline before every generated or shrink case.</summary>
    public Func<int, CancellationToken, Task>? ResetAsync { get; init; }

    /// <summary>Runs one saved minimized case instead of generating trials.</summary>
    public PropertyReplay? Replay { get; init; }

    /// <summary>Allows replay on a different Pharos, game, or world configuration. Defaults to false.</summary>
    public bool AllowEnvironmentMismatch { get; init; }

    /// <summary>Whether the replay records a state hash after a failing case. Defaults to true.</summary>
    public bool RecordState { get; init; } = true;

    /// <summary>The state parts to record when <see cref="RecordState"/> is true.</summary>
    public Server.StateHashParts StateParts { get; init; } = Server.StateHashParts.Entities | Server.StateHashParts.Players;

    /// <summary>The block region to hash when <see cref="StateParts"/> includes blocks.</summary>
    public Vintagestory.API.MathTools.Cuboidi? StateRegion { get; init; }
}

/// <summary>The result of a successful property run or replay.</summary>
public sealed record PropertyTestReport(string Property, int Seed, int TrialsCompleted, bool Replayed);

/// <summary>The property failed. The minimized counterexample is available in <see cref="Replay"/>.</summary>
public sealed class PropertyTestFailedException : Exception
{
    internal PropertyTestFailedException(PropertyReplay replay, Exception innerException)
        : base($"Property '{replay.Property}' failed at trial {replay.TrialIndex} with seed {replay.Seed}. "
            + "The failure artifact contains property-replay.json with the minimized input.", innerException) => Replay = replay;

    /// <summary>The original case, shrink path, minimized case, environment, and state hashes.</summary>
    public PropertyReplay Replay { get; }
}

/// <summary>The random algorithm name stored in a property replay.</summary>
internal static class PropertyRandomAlgorithm
{
    public const string Name = "SplitMix64-v1";
}
