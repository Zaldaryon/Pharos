using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Server;

/// <summary>Runs seeded properties against one embedded server.</summary>
internal sealed class PropertyTestRunner
{
    private const int MaximumTrials = 10_000;
    private const int MaximumSize = 100_000;
    private const int MaximumShrinkAttempts = 10_000;
    private const int MaximumReplayCharacters = 5 * 1024 * 1024;
    private readonly EmbeddedServerHost _host;
    private readonly Func<PropertyReplayEnvironment>? _environmentOverride;

    public PropertyTestRunner(EmbeddedServerHost host) => _host = host ?? throw new ArgumentNullException(nameof(host));

    internal PropertyTestRunner(EmbeddedServerHost host, Func<PropertyReplayEnvironment> environmentOverride)
    {
        _host = host;
        _environmentOverride = environmentOverride ?? throw new ArgumentNullException(nameof(environmentOverride));
    }

    public async Task<PropertyTestReport> RunAsync<T>(
        string property,
        Gen<T> generator,
        Func<T, CancellationToken, Task> assertion,
        PropertyTestOptions? options,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(assertion);
        options ??= new PropertyTestOptions();
        Validate(options);

        PropertyReplayEnvironment baselineEnvironment = Environment();
        PropertyReplay? replay = options.Replay;
        if (replay is not null)
        {
            if (!StringComparer.Ordinal.Equals(property, replay.Property))
                throw new ArgumentException($"Replay property '{replay.Property}' does not match '{property}'.", nameof(options));
            if (!StringComparer.Ordinal.Equals(generator.Id, replay.GeneratorId))
                throw new ArgumentException($"Replay generator '{replay.GeneratorId}' does not match '{generator.Id}'.", nameof(generator));
            if (options.Seed is { } replayOverride && replayOverride != replay.Seed)
                throw new ArgumentException("A replay must use the seed recorded in the replay file.", nameof(options));
            cancellationToken.ThrowIfCancellationRequested();
            if (options.ResetAsync is { } replayReset)
                await replayReset(replay.TrialSeed, cancellationToken).ConfigureAwait(false);

            if (!options.AllowEnvironmentMismatch && !CompatibleEnvironment(replay.Environment, Environment()))
                throw new InvalidOperationException("The property replay environment does not match this server. Set AllowEnvironmentMismatch only when the difference is intentional.");

            T replayInput = generator.Deserialize(replay.MinimizedCase.GetRawText());
            var replayEvaluation = await EvaluateAsync(replayInput, replay.TrialSeed, runReset: false).ConfigureAwait(false);
            Exception? replayFailure = replayEvaluation.Failure;
            if (replayFailure is not null)
            {
                (PropertyReplayState? replayState, string? replayStateError) = CaptureState(options);
                throw new PropertyTestFailedException(replay.WithMinimizedFailure(Failure(replayFailure), replayState, replayStateError), replayFailure);
            }
            return new PropertyTestReport(property, replay.Seed, 1, Replayed: true);
        }

        int seed = options.Seed ?? _host.Random.CurrentSeed
            ?? throw new InvalidOperationException("A property run needs a seed. Set PropertyTestOptions.Seed or seed the scenario with [Seeded].");

        for (int trialIndex = 0; trialIndex < options.Trials; trialIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int trialSeed = DeriveTrialSeed(seed, property, trialIndex);
            int size = options.Trials == 1
                ? options.MaxSize
                : (int)((long)trialIndex * options.MaxSize / (options.Trials - 1));
            T original = generator.Generate(new PropertyRandom(trialSeed), size);
            string originalJson = generator.Serialize(original);
            (Exception? originalFailure, PropertyReplayEnvironment originalEnvironment) = await EvaluateAsync(original, trialSeed).ConfigureAwait(false);
            if (originalFailure is null) continue;

            (PropertyReplayState? originalState, string? originalStateError) = CaptureState(options);
            T minimized = original;
            string minimizedJson = originalJson;
            long shrinkPathCharacters = 0;
            Exception minimizedFailure = originalFailure;
            PropertyReplayEnvironment failureEnvironment = originalEnvironment;
            PropertyReplayState? minimizedState = originalState;
            string? minimizedStateError = originalStateError;
            List<JsonElement> shrinkPath = [];
            int attempts = 0;
            bool locallyMinimal = false;

            while (true)
            {
                if (attempts >= options.MaxShrinkAttempts)
                {
                    locallyMinimal = false;
                    break;
                }

                bool accepted = false;
                HashSet<string> seenCandidates = new(StringComparer.Ordinal) { generator.Serialize(minimized) };
                foreach (T candidate in generator.ShrinkCandidates(minimized))
                {
                    attempts++;
                    cancellationToken.ThrowIfCancellationRequested();
                    string candidateJson = generator.Serialize(candidate);
                    if (!seenCandidates.Add(candidateJson))
                    {
                        if (attempts >= options.MaxShrinkAttempts) goto ShrinkingFinished;
                        continue;
                    }
                    if (originalJson.Length + shrinkPathCharacters + (long)candidateJson.Length * 2 > MaximumReplayCharacters)
                    {
                        locallyMinimal = false;
                        goto ShrinkingFinished;
                    }

                    (Exception? candidateFailure, PropertyReplayEnvironment candidateEnvironment) = await EvaluateAsync(candidate, trialSeed).ConfigureAwait(false);
                    if (candidateFailure is null)
                    {
                        if (attempts >= options.MaxShrinkAttempts) goto ShrinkingFinished;
                        continue;
                    }

                    minimized = candidate;
                    minimizedJson = candidateJson;
                    shrinkPathCharacters += candidateJson.Length;
                    minimizedFailure = candidateFailure;
                    failureEnvironment = candidateEnvironment;
                    shrinkPath.Add(PropertyReplay.ToElement(minimizedJson));
                    (minimizedState, minimizedStateError) = CaptureState(options);
                    accepted = true;
                    if (attempts >= options.MaxShrinkAttempts) goto ShrinkingFinished;
                    break;
                }

                if (!accepted)
                {
                    locallyMinimal = true;
                    break;
                }
            }

        ShrinkingFinished:
            PropertyReplay result = new(
                property,
                generator.Id,
                seed,
                options.Trials,
                options.MaxSize,
                options.MaxShrinkAttempts,
                trialIndex,
                trialSeed,
                PropertyReplay.ToElement(originalJson),
                PropertyReplay.ToElement(minimizedJson),
                shrinkPath,
                attempts,
                locallyMinimal,
                Failure(originalFailure),
                Failure(minimizedFailure),
                failureEnvironment,
                originalState,
                originalStateError,
                minimizedState,
                minimizedStateError);
            throw new PropertyTestFailedException(result, minimizedFailure);
        }

        return new PropertyTestReport(property, seed, options.Trials, Replayed: false);

        async Task<(Exception? Failure, PropertyReplayEnvironment Environment)> EvaluateAsync(T value, int trialSeed, bool runReset = true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (runReset && options.ResetAsync is { } reset)
                await reset(trialSeed, cancellationToken).ConfigureAwait(false);

            PropertyReplayEnvironment environment = _environmentOverride is null
                ? baselineEnvironment with { GameRandomSeed = _host.Random.CurrentSeed }
                : Environment();
            T isolated = generator.Clone(value);
            try
            {
                await assertion(isolated, cancellationToken).ConfigureAwait(false);
                return (null, environment);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (ex, environment);
            }
        }
    }

    private (PropertyReplayState? State, string? Error) CaptureState(PropertyTestOptions options)
    {
        if (!options.RecordState) return (null, null);
        try
        {
            StateHashTick state = _host.RunOnGameThread(() => StateHashing.Sample(_host, options.StateRegion, options.StateParts, _host.TickCount));
            return (new PropertyReplayState(state.Tick, state.Blocks, state.Entities, state.Players), null);
        }
        catch (Exception ex)
        {
            return (null, $"{ex.GetType().FullName}: {ex.Message}");
        }
    }

    private PropertyReplayEnvironment Environment()
    {
        if (_environmentOverride is { } environmentOverride) return environmentOverride();
        string config = _host.Options.WorldConfigurationJson ?? "{}";
        string configHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config))).ToLowerInvariant();
        return new PropertyReplayEnvironment(
            FailureArtifactWriter.PharosVersion,
            FailureArtifactWriter.GameVersionLoaded,
            _host.Options.Seed,
            _host.Options.WorldType,
            _host.Options.PlayStyle,
            configHash,
            _host.Random.CurrentSeed,
            _host.TickMsForHashes == 0 ? null : _host.TickMsForHashes);
    }

    private static PropertyReplayFailure Failure(Exception exception) => new(
        exception.GetType().FullName ?? exception.GetType().Name,
        exception.Message);

    private static bool CompatibleEnvironment(PropertyReplayEnvironment expected, PropertyReplayEnvironment current) =>
        StringComparer.Ordinal.Equals(expected.PharosVersion, current.PharosVersion)
        && StringComparer.Ordinal.Equals(expected.GameVersion, current.GameVersion)
        && StringComparer.Ordinal.Equals(expected.WorldSeed, current.WorldSeed)
        && StringComparer.Ordinal.Equals(expected.WorldType, current.WorldType)
        && StringComparer.Ordinal.Equals(expected.PlayStyle, current.PlayStyle)
        && StringComparer.Ordinal.Equals(expected.WorldConfigurationSha256, current.WorldConfigurationSha256)
        && expected.GameRandomSeed == current.GameRandomSeed
        && expected.TickMilliseconds == current.TickMilliseconds;

    private static void Validate(PropertyTestOptions options)
    {
        if (options.Trials < 1 || options.Trials > MaximumTrials) throw new ArgumentOutOfRangeException(nameof(options), $"Trials must be from 1 to {MaximumTrials}.");
        if (options.MaxSize < 0 || options.MaxSize > MaximumSize) throw new ArgumentOutOfRangeException(nameof(options), $"MaxSize must be from 0 to {MaximumSize}.");
        if (options.MaxShrinkAttempts < 0 || options.MaxShrinkAttempts > MaximumShrinkAttempts)
            throw new ArgumentOutOfRangeException(nameof(options), $"MaxShrinkAttempts must be from 0 to {MaximumShrinkAttempts}.");
        const StateHashParts supported = StateHashParts.Blocks | StateHashParts.Entities | StateHashParts.Players;
        if ((options.StateParts & ~supported) != 0) throw new ArgumentOutOfRangeException(nameof(options), "StateParts contains unsupported flags.");
        if (options.StateParts.HasFlag(StateHashParts.Blocks) && options.StateRegion is null)
            throw new ArgumentException("StateRegion is required when StateParts includes blocks.", nameof(options));
    }

    internal static int DeriveTrialSeed(int seed, string property, int trialIndex)
    {
        byte[] name = Encoding.UTF8.GetBytes(property);
        byte[] input = new byte[sizeof(int) * 3 + name.Length];
        BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(0, sizeof(int)), seed);
        BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(sizeof(int), sizeof(int)), name.Length);
        name.CopyTo(input.AsSpan(sizeof(int) * 2));
        BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(sizeof(int) * 2 + name.Length), trialIndex);
        byte[] hash = SHA256.HashData(input);
        return BinaryPrimitives.ReadInt32LittleEndian(hash);
    }
}
