using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Variants;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>The running game instances and test-scoped cleanup for one scenario.</summary>
public sealed class ScenarioContext
{
    private readonly List<Func<CancellationToken, Task>> _cleanups = [];
    private readonly Func<CancellationToken, Task>? _rollbackAsync;
    private bool _disposed;
    private Exception? _cleanupFailure;

    internal ScenarioContext(
        EmbeddedServerHost? server,
        HeadlessClient? client,
        ClientServerLoopbackSession? session,
        Func<CancellationToken, Task>? rollbackAsync = null)
    {
        Server = server;
        Client = client;
        Session = session;
        _rollbackAsync = rollbackAsync;
    }

    /// <summary>The embedded server, when this scenario has one.</summary>
    public EmbeddedServerHost? Server { get; }

    /// <summary>The headless client, when this scenario has one.</summary>
    public HeadlessClient? Client { get; }

    /// <summary>The connected client-server session, when this scenario has one.</summary>
    public ClientServerLoopbackSession? Session { get; }

    /// <summary>
    /// Runs <paramref name="a"/> and <paramref name="b"/> <paramref name="repeat"/> times each on
    /// this scenario's host, interleaved with rollback between runs, and returns metric verdicts and
    /// behavioural diffs.
    /// </summary>
    public Task<VariantComparisonResult> CompareAsync(
        Func<Task> a,
        Func<Task> b,
        int repeat = 5,
        VariantCompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        VariantCompareOptions effective = (options ?? new VariantCompareOptions()) with
        {
            Server = options?.Server ?? Server,
            Client = options?.Client ?? Client,
            RollbackAsync = options?.RollbackAsync ?? _rollbackAsync,
        };
        return VariantComparison.CompareAsync(a, b, repeat, effective, cancellationToken);
    }

    /// <summary>
    /// Runs synchronous delegates <paramref name="a"/> and <paramref name="b"/> <paramref name="repeat"/>
    /// times each on this scenario's host, interleaved with rollback between runs.
    /// </summary>
    public Task<VariantComparisonResult> CompareAsync(
        Action a,
        Action b,
        int repeat = 5,
        VariantCompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return CompareAsync(() => { a(); return Task.CompletedTask; }, () => { b(); return Task.CompletedTask; }, repeat, options, cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="body"/> under <paramref name="variantA"/> and <paramref name="variantB"/>
    /// <paramref name="repeat"/> times each on this scenario's host, interleaved with rollback between runs.
    /// </summary>
    public Task<VariantComparisonResult> CompareAsync(
        IVariant variantA,
        IVariant variantB,
        Func<Task> body,
        int repeat = 5,
        VariantCompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        VariantCompareOptions effective = (options ?? new VariantCompareOptions()) with
        {
            Server = options?.Server ?? Server,
            Client = options?.Client ?? Client,
            RollbackAsync = options?.RollbackAsync ?? _rollbackAsync,
        };
        return VariantComparison.CompareAsync(variantA, variantB, body, repeat, effective, cancellationToken);
    }

    /// <summary>Registers test-scoped cleanup. Cleanups run once in reverse registration order, including when ApplyAsync fails.</summary>
    public void OnCleanup(Func<CancellationToken, Task> cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _cleanups.Add(cleanup);
    }

    /// <summary>Registers a short synchronous test-scoped cleanup. It runs on the game-owning thread and cannot be preempted if it blocks.</summary>
    public void OnCleanup(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        OnCleanup(_ => { cleanup(); return Task.CompletedTask; });
    }

    internal Task DisposeAsync() => DisposeAsync(CancellationToken.None);

    internal Task DisposeAsync(CancellationToken cancellationToken) => DisposeAsyncCore(cancellationToken);

    internal async Task DisposeAsync(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
        using CancellationTokenSource cancellation = new();
        // Fallback disposal should be bounded for async cleanup. Fixture-thread cleanup is
        // normally drained by the scenario invoker with its owner-thread pump.
        Task cleanup = DisposeAsyncCore(cancellation.Token);
        try
        {
            await cleanup.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            cancellation.Cancel();
            _ = cleanup.ContinueWith(
                static completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    private async Task DisposeAsyncCore(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            if (_cleanupFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_cleanupFailure).Throw();
            return;
        }
        _disposed = true;
        List<Exception> failures = [];
        for (int i = _cleanups.Count - 1; i >= 0; i--)
        {
            try { await _cleanups[i](cancellationToken); }
            catch (Exception ex) { failures.Add(ex); }
        }
        if (Server != null)
        {
            try { await Server.ResetPlotsAsync(cancellationToken); }
            catch (Exception ex) { failures.Add(ex); }
        }
        _cleanups.Clear();
        if (failures.Count == 1) _cleanupFailure = failures[0];
        else if (failures.Count > 1) _cleanupFailure = new AggregateException("Scenario environment cleanup failed.", failures);
        if (_cleanupFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_cleanupFailure).Throw();
    }
}

/// <summary>Applies reusable test state after the world baseline is ready and before the scenario body.</summary>
public interface ITestEnvironment
{
    /// <summary>Applies this environment for one scenario test.</summary>
    Task ApplyAsync(ScenarioContext context, CancellationToken cancellationToken);
}

/// <summary>Applies an <see cref="ITestEnvironment"/> to each scenario test in a class or method.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class TestEnvironmentAttribute : Attribute
{
    /// <summary>Creates an environment attribute.</summary>
    public TestEnvironmentAttribute(Type environmentType)
    {
        ArgumentNullException.ThrowIfNull(environmentType);
        if (!typeof(ITestEnvironment).IsAssignableFrom(environmentType) || environmentType.IsAbstract || environmentType.GetConstructor(Type.EmptyTypes) is null)
            throw new ArgumentException($"{environmentType.FullName} must be a concrete ITestEnvironment with a public parameterless constructor.", nameof(environmentType));
        EnvironmentType = environmentType;
    }

    /// <summary>The environment type created for each test.</summary>
    public Type EnvironmentType { get; }
}

internal static class ScenarioEnvironments
{
    public static async Task ApplyAsync(Type testClass, System.Reflection.MethodInfo? method, ScenarioContext context, CancellationToken cancellationToken)
    {
        Stack<Type> hierarchy = new();
        for (Type? type = testClass; type != null && type != typeof(object); type = type.BaseType) hierarchy.Push(type);
        foreach (Type type in hierarchy)
        foreach (TestEnvironmentAttribute attribute in type.GetCustomAttributes(typeof(TestEnvironmentAttribute), inherit: false).Cast<TestEnvironmentAttribute>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            ITestEnvironment environment = (ITestEnvironment)Activator.CreateInstance(attribute.EnvironmentType)!;
            await environment.ApplyAsync(context, cancellationToken);
        }

        if (method != null)
        foreach (TestEnvironmentAttribute attribute in method.GetCustomAttributes(typeof(TestEnvironmentAttribute), inherit: false).Cast<TestEnvironmentAttribute>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            ITestEnvironment environment = (ITestEnvironment)Activator.CreateInstance(attribute.EnvironmentType)!;
            await environment.ApplyAsync(context, cancellationToken);
        }
    }
}
