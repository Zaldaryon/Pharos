using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Server;

public sealed partial class EmbeddedServerHost
{
    /// <summary>Runs a seeded property against generated inputs and shrinks its first failure.</summary>
    /// <typeparam name="T">The generated input type.</typeparam>
    /// <param name="property">A stable property name, recorded in failure replay files.</param>
    /// <param name="generator">The bounded input generator and shrinker.</param>
    /// <param name="assertion">The assertion to run for each input.</param>
    /// <param name="options">Trial count, seed, reset callback, and replay settings.</param>
    /// <param name="cancellationToken">Cancels the run between generated and shrink cases.</param>
    /// <returns>A report after every generated input passes.</returns>
    /// <exception cref="PropertyTestFailedException">The property failed; its exception contains a replayable minimized input.</exception>
    public Task<PropertyTestReport> PropertyTestAsync<T>(
        string property,
        Gen<T> generator,
        Func<T, Task> assertion,
        PropertyTestOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assertion);
        return new PropertyTestRunner(this).RunAsync(property, generator, (value, _) => assertion(value), options, cancellationToken);
    }

    /// <summary>Runs a seeded property whose assertion observes the cancellation token.</summary>
    /// <typeparam name="T">The generated input type.</typeparam>
    /// <param name="property">A stable property name, recorded in failure replay files.</param>
    /// <param name="generator">The bounded input generator and shrinker.</param>
    /// <param name="assertion">The assertion to run for each input.</param>
    /// <param name="options">Trial count, seed, reset callback, and replay settings.</param>
    /// <param name="cancellationToken">Cancels the run between generated and shrink cases.</param>
    /// <returns>A report after every generated input passes.</returns>
    /// <exception cref="PropertyTestFailedException">The property failed; its exception contains a replayable minimized input.</exception>
    public Task<PropertyTestReport> PropertyTestCancellableAsync<T>(
        string property,
        Gen<T> generator,
        Func<T, CancellationToken, Task> assertion,
        PropertyTestOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new PropertyTestRunner(this).RunAsync(property, generator, assertion, options, cancellationToken);
}
