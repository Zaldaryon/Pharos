using System;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Represents the overhead of an isolation operation for diagnostics and benchmarking.
/// </summary>
public readonly struct IsolationOverhead
{
    /// <summary>
    /// The wall-clock duration of the isolation operation.
    /// </summary>
    public TimeSpan Duration { get; init; }

    /// <summary>
    /// The isolation mode that was applied.
    /// </summary>
    public Isolation Mode { get; init; }

    /// <summary>
    /// Legacy isolation mode.
    /// </summary>
    [Obsolete("Use Mode instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS063", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public IsolationMode IsolationMode => Mode.ToIsolationMode();

    /// <summary>
    /// A zero-overhead sentinel value for SharedClient mode.
    /// </summary>
    public static IsolationOverhead Zero => new() { Duration = TimeSpan.Zero, Mode = Isolation.Recycle };
}
