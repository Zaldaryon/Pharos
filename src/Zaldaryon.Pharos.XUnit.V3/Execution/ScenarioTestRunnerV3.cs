using System.Reflection;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.XUnit.V3.Execution;

/// <summary>
/// Runs an individual scenario test in xUnit v3, managing the scenario lifecycle,
/// watchdog timeouts, gates, dynamic skips, and attaching failure artifacts to TestContext.
/// </summary>
public class ScenarioTestRunnerV3 : XunitTestRunner
{
    /// <summary>The singleton instance of the scenario test runner.</summary>
    public static readonly new ScenarioTestRunnerV3 Instance = new();

    /// <summary>The maximum size for a single attachment in bytes (10 MB).</summary>
    public const long MaxAttachmentSize = 10L * 1024 * 1024;

    /// <inheritdoc />
    protected override async ValueTask<TimeSpan> RunTest(XunitTestRunnerContext ctxt)
    {
        Type testClass = ClassOf(ctxt);
        MethodInfo method = ctxt.TestMethod;
        ScenarioRandomSeed? randomSeed = ScenarioRandomSeed.Resolve(testClass, method, ctxt.TestMethodArguments);
        ScenarioTestInfo info = new(ctxt.Test.TestDisplayName, testClass, method.Name, method)
        {
            RandomSeed = randomSeed,
            MethodArguments = [.. ctxt.TestMethodArguments],
            CancellationToken = TestContext.Current?.CancellationToken ?? CancellationToken.None,
        };
        ScenarioAttemptState state = new();
        Sandbox sandbox = ModSandboxRuntime.Create(info);
        info.Sandbox = sandbox;
        state.Sandbox = sandbox;

        ScenarioTestInfo? previousInfo = ScenarioTestInfo.Current;
        ScenarioAttemptState? previousState = ScenarioAttemptState.Current;
        IsolationLog.Notes? previousNotes = IsolationLog.Current;
        IsolationLog.Notes notes = new();
        ScenarioTestInfo.Current = info;
        ScenarioAttemptState.Current = state;
        IsolationLog.Current = notes;
        using IDisposable sandboxScope = ModSandboxRuntime.Enter(sandbox);
        System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            return await base.RunTest(ctxt).ConfigureAwait(false);
        }
        finally
        {
            if (state.AttemptHistory.Count == 0)
            {
                Exception? failure = ctxt.Aggregator.ToException();
                string? initialSkipReason = failure == null ? null : ctxt.GetSkipReason(failure);
                string initialOutcome = initialSkipReason != null ? "Skipped" : failure == null ? "Passed" : "Failed";
                state.RecordAttempt(new ScenarioAttemptEntry(1, state.Phase, initialOutcome,
                    elapsed.Elapsed.TotalSeconds, initialOutcome == "Skipped" ? null : failure?.ToString(), state.ArtifactDirectories.ToArray())
                {
                    SandboxEvents = sandbox.Events,
                });
            }
            else
            {
                ScenarioAttemptEntry firstAttempt = state.AttemptHistory[0];
                state.AttemptHistory[0] = firstAttempt with { SandboxEvents = sandbox.Events };
            }

            ScenarioAttemptPolicy policy;
            try { policy = ScenarioAttemptPolicy.Read(method); }
            catch (ArgumentOutOfRangeException) { policy = new(1, 1); }
            Exception? finalFailure = ctxt.Aggregator.ToException();
            string? skipReason = finalFailure == null ? null : ctxt.GetSkipReason(finalFailure);
            bool failed = ctxt.Aggregator.HasExceptions && skipReason == null;
            string outcome = skipReason != null ? "Skipped" : failed ? "Failed" : "Passed";
            bool flaky = outcome == "Passed" && state.AttemptHistory.Any(attempt => attempt.Outcome == "Failed");
            AddIsolationWarnings(notes);
            ScenarioAttemptManifestWriter.Write(
                testClass.Assembly.FullName ?? testClass.Assembly.GetName().Name ?? "",
                $"{testClass.FullName}.{method.Name}",
                ctxt.Test.TestDisplayName,
                policy,
                state.AttemptHistory,
                outcome,
                flaky,
                state.Metrics,
                state.Configuration);
            await ScenarioCoverageSnapshot.CaptureAsync($"{testClass.FullName}.{method.Name}", ctxt.Test.TestDisplayName).ConfigureAwait(false);
            AddSandboxEvents(AggregateSandboxEvents(state.AttemptHistory));
            ScenarioTestInfo.Current = previousInfo;
            ScenarioAttemptState.Current = previousState;
            IsolationLog.Current = previousNotes;
        }
    }

    /// <inheritdoc />
    protected override async ValueTask<TimeSpan> InvokeTest(XunitTestRunnerContext ctxt, object? testClassInstance)
    {
        Type testClass = ClassOf(ctxt);
        MethodInfo method = ctxt.TestMethod;

        // 1. Evaluate gates
        var gate = ScenarioGate.Evaluate(testClass, method);
        if (gate.Exception != null)
        {
            ctxt.Aggregator.Add(gate.Exception);
            return TimeSpan.Zero;
        }
        if (gate.SkipReason != null)
        {
            throw new ScenarioSkipException(gate.SkipReason);
        }

        // 2. Read attempt policy and timeout
        ScenarioAttemptPolicy policy = ScenarioAttemptPolicy.Read(method);
        int timeoutMs = ScenarioTimeouts.Of(method);

        // Get the test's cancellation token from TestContext
        CancellationToken testToken = TestContext.Current?.CancellationToken ?? CancellationToken.None;
        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            testToken, ctxt.CancellationTokenSource.Token);

        Action<string, string> onArtifact = (name, path) => AttachArtifact(name, path);

        // 3. Single attempt path (default)
        if (policy.Attempts <= 1)
        {
            Sandbox sandbox = ModSandboxRuntime.Current
                ?? throw new InvalidOperationException("The xUnit v3 scenario sandbox scope is missing.");
            return await RunAttemptAsync(ctxt, testClassInstance, method, timeoutMs, onArtifact, linkedCts.Token, 1, sandbox).ConfigureAwait(false);
        }

        // 4. Multiple attempts retry loop
        TimeSpan totalTime = TimeSpan.Zero;
        int successes = 0;
        Exception? lastFailure = null;

        Sandbox firstSandbox = ModSandboxRuntime.Current
            ?? throw new InvalidOperationException("The xUnit v3 scenario sandbox scope is missing.");
        for (int attempt = 1; attempt <= policy.Attempts; attempt++)
        {
            if (linkedCts.IsCancellationRequested) break;

            ScenarioTestInfo? previousInfo = null;
            Sandbox attemptSandbox;
            if (attempt == 1)
            {
                attemptSandbox = firstSandbox;
            }
            else
            {
                previousInfo = ScenarioTestInfo.Current;
                ScenarioTestInfo retryInfo = CreateAttemptInfo(ctxt, testClass, method, linkedCts.Token);
                attemptSandbox = CreateAttemptSandbox(retryInfo, attempt, firstSandbox);
                retryInfo.Sandbox = attemptSandbox;
                ScenarioTestInfo.Current = retryInfo;
            }

            using (ModSandboxRuntime.Enter(attemptSandbox))
            {
                try
                {
                    System.Diagnostics.Stopwatch attemptWatch = System.Diagnostics.Stopwatch.StartNew();
                    object? currentInstance;
                    try
                    {
                        currentInstance = attempt == 1
                            ? testClassInstance
                            : Activator.CreateInstance(testClass, ctxt.ConstructorArguments ?? Array.Empty<object>());
                    }
                    catch (Exception ex)
                    {
                        lastFailure = ex;
                        ScenarioAttemptState.Current?.RecordAttempt(new ScenarioAttemptEntry(attempt, "setup", "Failed",
                            attemptWatch.Elapsed.TotalSeconds, ex.ToString(), [])
                        {
                            SandboxEvents = attemptSandbox.Events,
                        });
                        ScenarioAttemptState.Current?.MarkNonRetryable("setup");
                        break;
                    }

                    ExceptionAggregator attemptAggregator = new();
                    XunitTestRunnerContext attemptContext = new(
                        ctxt.Test,
                        ctxt.MessageBus,
                        ctxt.ExplicitOption,
                        attemptAggregator,
                        ctxt.CancellationTokenSource,
                        ctxt.BeforeAfterTestAttributes,
                        ctxt.ConstructorArguments!);

                    TimeSpan attemptTime = await RunAttemptAsync(attemptContext, currentInstance, method, timeoutMs, onArtifact,
                        linkedCts.Token, attempt, attemptSandbox, manageRetryInstance: attempt > 1).ConfigureAwait(false);
                    totalTime += attemptTime;

                    if (!attemptAggregator.HasExceptions)
                    {
                        successes++;
                        if (successes >= policy.RequiredSuccesses)
                            return totalTime;
                    }
                    else
                    {
                        lastFailure = attemptAggregator.ToException();
                        if (ScenarioAttemptState.Current is { NonRetryableFailure: true } or { Skipped: true })
                            break;
                    }
                }
                finally
                {
                    if (attempt > 1) ScenarioTestInfo.Current = previousInfo;
                }
            }
        }

        if (successes < policy.RequiredSuccesses && lastFailure != null)
        {
            ctxt.Aggregator.Add(lastFailure);
        }

        return totalTime;
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeTestClassInstance(XunitTestRunnerContext ctxt, object? testClassInstance)
    {
        if (testClassInstance == null) return;

        System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await base.DisposeTestClassInstance(ctxt, testClassInstance).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordTestClassDisposalFailure(ctxt, ex, elapsed.Elapsed);
            throw;
        }
    }

    private static async ValueTask<TimeSpan> RunAttemptAsync(
        XunitTestRunnerContext ctxt,
        object? instance,
        MethodInfo method,
        int timeoutMs,
        Action<string, string> onArtifact,
        CancellationToken ct,
        int attemptNumber,
        Sandbox sandbox,
        bool manageRetryInstance = false)
    {
        IScenarioLifecycle? lifecycle = instance as IScenarioLifecycle;
        bool hasNativeAsyncLifetime = instance is Xunit.IAsyncLifetime;
        ScenarioRandomSeed? randomSeed = ScenarioRandomSeed.Resolve(ClassOf(ctxt), method, ctxt.TestMethodArguments);
        ScenarioTestInfo info = new(ctxt.Test.TestDisplayName, ClassOf(ctxt), method.Name, method)
        {
            RandomSeed = randomSeed,
            MethodArguments = [.. ctxt.TestMethodArguments],
            CancellationToken = ct,
        };
        ScenarioAttemptState state = new();
        IsolationLog.Notes notes = new();

        ScenarioTestInfo? previousInfo = ScenarioTestInfo.Current;
        ScenarioAttemptState? previousState = ScenarioAttemptState.Current;
        IsolationLog.Notes? previousNotes = IsolationLog.Current;

        // A native IAsyncLifetime boots before this attempt: keep what its boot configured.
        info.Configuration = previousInfo?.Configuration;
        ScenarioTestInfo.Current = info;
        ScenarioAttemptState.Current = state;
        IsolationLog.Current = notes;

        info.Sandbox = sandbox;
        state.Sandbox = sandbox;
        System.Diagnostics.Stopwatch attemptWatch = System.Diagnostics.Stopwatch.StartNew();

        bool initialized = false;
        try
        {
            if (manageRetryInstance && instance is Xunit.IAsyncLifetime retryLifetime)
            {
                try
                {
                    await retryLifetime.InitializeAsync().ConfigureAwait(false);
                    initialized = true;
                }
                catch (Exception ex)
                {
                    ctxt.Aggregator.Add(ex);
                    state.MarkNonRetryable("setup");
                    return TimeSpan.Zero;
                }
            }
            else if (lifecycle != null && !hasNativeAsyncLifetime)
            {
                try
                {
                    await lifecycle.InitializeAsync().ConfigureAwait(false);
                    initialized = true;
                }
                catch (Exception ex)
                {
                    ctxt.Aggregator.Add(ex);
                    state.MarkNonRetryable("setup");
                    return TimeSpan.Zero;
                }
            }

            decimal elapsed = await ScenarioEngine.ExecuteBodyAsync(
                info,
                lifecycle,
                () =>
                {
                    object? result = method.Invoke(instance, ctxt.TestMethodArguments);
                    return result switch
                    {
                        Task t => t,
                        ValueTask vt => vt.AsTask(),
                        _ => Task.CompletedTask
                    };
                },
                timeoutMs,
                ex => ctxt.Aggregator.Add(ex),
                reason => ctxt.Aggregator.Add(new ScenarioSkipException(reason)),
                onArtifact,
                ct).ConfigureAwait(false);

            // Add isolation warnings to TestContext
            AddIsolationWarnings(notes);

            return TimeSpan.FromSeconds((double)elapsed);
        }
        finally
        {
            if (manageRetryInstance && instance is Xunit.IAsyncLifetime)
            {
                try
                {
                    if (instance is IAsyncDisposable asyncDisposable)
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    ctxt.Aggregator.Add(ex);
                    state.MarkNonRetryable("teardown");
                }
            }
            else if (initialized && lifecycle != null)
            {
                try
                {
                    await lifecycle.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    ctxt.Aggregator.Add(ex);
                    state.MarkNonRetryable("teardown");
                }
            }
            else if (manageRetryInstance)
            {
                try
                {
                    if (instance is IAsyncDisposable asyncDisposable)
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                    else if (instance is IDisposable disposable)
                        disposable.Dispose();
                }
                catch (Exception ex)
                {
                    ctxt.Aggregator.Add(ex);
                    state.MarkNonRetryable("teardown");
                }
            }
            previousState?.RecordAttempt(new ScenarioAttemptEntry(attemptNumber, state.Phase,
                GetAttemptOutcome(ctxt), attemptWatch.Elapsed.TotalSeconds, GetAttemptFailure(ctxt),
                state.ArtifactDirectories.ToArray())
            {
                SandboxEvents = sandbox.Events,
            });
            previousState?.TakeResultsOf(state);
            if (state.Skipped && previousState != null) previousState.Skipped = true;
            if (state.NonRetryableFailure) previousState?.MarkNonRetryable(state.Phase);
            ScenarioTestInfo.Current = previousInfo;
            ScenarioAttemptState.Current = previousState;
            IsolationLog.Current = previousNotes;
        }
    }

    // The class that runs, not the one that declares the method: ModSmokeTest's scenario is inherited.
    private static Type ClassOf(XunitTestRunnerContext ctxt) => ctxt.Test.TestCase.TestMethod.TestClass.Class;

    private static string GetAttemptOutcome(XunitTestRunnerContext ctxt)
    {
        Exception? failure = ctxt.Aggregator.ToException();
        if (failure == null) return ScenarioAttemptState.Current?.Skipped == true ? "Skipped" : "Passed";
        return ctxt.GetSkipReason(failure) != null ? "Skipped" : "Failed";
    }

    private static string? GetAttemptFailure(XunitTestRunnerContext ctxt)
    {
        Exception? failure = ctxt.Aggregator.ToException();
        return failure == null || ctxt.GetSkipReason(failure) != null ? null : failure.ToString();
    }

    private static void RecordTestClassDisposalFailure(XunitTestRunnerContext ctxt, Exception exception, TimeSpan elapsed)
    {
        ScenarioAttemptState? state = ScenarioAttemptState.Current;
        if (state == null) return;

        bool skipped = ctxt.GetSkipReason(exception) != null;
        Sandbox? sandbox = ModSandboxRuntime.Current ?? ScenarioTestInfo.Current?.Sandbox;
        int attemptIndex = state.AttemptHistory.FindIndex(attempt => attempt.Number == 1);
        if (attemptIndex < 0)
        {
            state.RecordAttempt(new ScenarioAttemptEntry(1, "teardown", skipped ? "Skipped" : "Failed", elapsed.TotalSeconds,
                skipped ? null : exception.ToString(), state.ArtifactDirectories.ToArray())
            {
                SandboxEvents = sandbox?.Events,
            });
        }
        else
        {
            ScenarioAttemptEntry firstAttempt = state.AttemptHistory[attemptIndex];
            bool failed = firstAttempt.Outcome == "Failed" || !skipped;
            string? failure = firstAttempt.Failure;
            if (!skipped)
            {
                failure = string.IsNullOrEmpty(failure)
                    ? exception.ToString()
                    : failure + Environment.NewLine + exception;
            }
            state.AttemptHistory[attemptIndex] = firstAttempt with
            {
                Phase = "teardown",
                Outcome = failed ? "Failed" : "Skipped",
                DurationSeconds = firstAttempt.DurationSeconds + elapsed.TotalSeconds,
                Failure = failure,
                SandboxEvents = sandbox?.Events ?? firstAttempt.SandboxEvents,
            };
        }

        state.MarkNonRetryable("teardown");
    }

    /// <summary>
    /// Attaches an artifact file to the test context, respecting size limits.
    /// </summary>
    private static void AttachArtifact(string name, string path)
    {
        try
        {
            if (!File.Exists(path)) return;

            FileInfo fileInfo = new(path);
            if (fileInfo.Length > MaxAttachmentSize)
            {
                TestContext.Current?.AddWarning($"Artifact '{name}' exceeds {MaxAttachmentSize / (1024 * 1024)} MB limit and was not attached.");
                return;
            }

            string mediaType = GetMediaType(path);
            TestContext.Current?.AddAttachment(name, File.ReadAllBytes(path), mediaType);
        }
        catch (Exception ex)
        {
            TestContext.Current?.AddWarning($"Failed to attach artifact '{name}': {ex.Message}");
        }
    }

    /// <summary>
    /// Gets the media type for a file based on its extension.
    /// </summary>
    private static string GetMediaType(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".json" => "application/json",
            ".xml" => "application/xml",
            ".txt" or ".log" => "text/plain",
            ".csv" => "text/csv",
            ".html" => "text/html",
            _ => "application/octet-stream"
        };
    }

    /// <summary>
    /// Adds isolation warnings from the isolation log to the test context.
    /// </summary>
    private static void AddIsolationWarnings(IsolationLog.Notes notes)
    {
        if (TestContext.Current == null) return;

        string text = notes.Text;
        if (string.IsNullOrWhiteSpace(text)) return;

        foreach (string line in text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("isolation:", StringComparison.OrdinalIgnoreCase) &&
                (line.Contains("booted again", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("restarted", StringComparison.OrdinalIgnoreCase)))
            {
                TestContext.Current.AddWarning(line);
            }
        }
    }

    internal static Sandbox CreateAttemptSandbox(ScenarioTestInfo info, int attemptNumber, Sandbox firstAttemptSandbox)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(firstAttemptSandbox);
        ArgumentOutOfRangeException.ThrowIfLessThan(attemptNumber, 1);
        return attemptNumber == 1 ? firstAttemptSandbox : ModSandboxRuntime.Create(info);
    }

    internal static SandboxEvent[] AggregateSandboxEvents(IEnumerable<ScenarioAttemptEntry> attempts) =>
        attempts.SelectMany(attempt => attempt.SandboxEvents ?? []).Distinct().ToArray();

    private static ScenarioTestInfo CreateAttemptInfo(XunitTestRunnerContext ctxt, Type testClass, MethodInfo method, CancellationToken cancellationToken)
    {
        ScenarioRandomSeed? randomSeed = ScenarioRandomSeed.Resolve(testClass, method, ctxt.TestMethodArguments);
        return new ScenarioTestInfo(ctxt.Test.TestDisplayName, testClass, method.Name, method)
        {
            RandomSeed = randomSeed,
            MethodArguments = [.. ctxt.TestMethodArguments],
            CancellationToken = cancellationToken,
        };
    }

    private static void AddSandboxEvents(IReadOnlyList<SandboxEvent> sandboxEvents)
    {
        if (TestContext.Current == null || sandboxEvents.Count == 0) return;
        foreach (SandboxEvent sandboxEvent in sandboxEvents)
        {
            TestContext.Current.AddWarning(
                $"Sandbox: {sandboxEvent.Mod} {sandboxEvent.Operation} {sandboxEvent.Target} ({(sandboxEvent.Blocked ? "blocked" : "reported")}) in {sandboxEvent.Test}");
        }

        TestContext.Current.AddAttachment("sandbox-events.json", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(sandboxEvents), "application/json");
    }
}
