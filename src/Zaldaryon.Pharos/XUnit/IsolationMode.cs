using System;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Specifies how test isolation is handled for client scenarios.
/// </summary>
[Obsolete("Use Isolation instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS062", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
public enum IsolationMode
{
    /// <summary>
    /// Tests share a single HeadlessClient instance across the test class.
    /// </summary>
    SharedClient = 0,

    /// <summary>
    /// State is rolled back between tests, but the client is reused.
    /// </summary>
    RollbackState = 1,

    /// <summary>
    /// Each test gets a fresh HeadlessClient instance.
    /// </summary>
    FreshClient = 2
}
