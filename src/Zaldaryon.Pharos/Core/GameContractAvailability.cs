using System.Collections.Concurrent;

namespace Zaldaryon.Pharos.Core;

/// <summary>The verification state of a Pharos driver against one game version.</summary>
public enum GameContractAvailabilityStatus
{
    /// <summary>No contract check has recorded this driver and version.</summary>
    Unknown,

    /// <summary>All required contracts were found and no runtime failure was observed.</summary>
    Available,

    /// <summary>A required contract failed during preflight or at runtime.</summary>
    Unavailable,

    /// <summary>At least one dynamic lookup could not be verified.</summary>
    Unverified,
}

/// <summary>A runtime coverage entry for one Pharos driver and Vintage Story version.</summary>
public sealed class GameContractSurfaceAvailability
{
    internal GameContractSurfaceAvailability(
        string driver,
        string gameVersion,
        GameContractAvailabilityStatus status,
        IReadOnlyList<string> failures,
        IReadOnlyList<string> unresolvedLookups)
    {
        Driver = driver;
        GameVersion = gameVersion;
        Status = status;
        Available = status switch
        {
            GameContractAvailabilityStatus.Available => true,
            GameContractAvailabilityStatus.Unavailable => false,
            _ => null,
        };
        Failures = failures;
        UnresolvedLookups = unresolvedLookups;
    }

    /// <summary>The Pharos method that uses the game contract.</summary>
    public string Driver { get; }

    /// <summary>The loaded Vintage Story version.</summary>
    public string GameVersion { get; }

    /// <summary>Whether its reflected game-member contracts remain usable, or null when unknown.</summary>
    public bool? Available { get; }

    /// <summary>The driver's contract verification state.</summary>
    public GameContractAvailabilityStatus Status { get; }

    /// <summary>The contract failures observed for this driver.</summary>
    public IReadOnlyList<string> Failures { get; }

    /// <summary>Lookups that could not be checked against the game assemblies.</summary>
    public IReadOnlyList<string> UnresolvedLookups { get; }
}

/// <summary>Tracks driver surfaces disabled by game-member contract failures at runtime.</summary>
public static class GameContractAvailability
{
    private static readonly ConcurrentDictionary<(string Driver, string GameVersion), SurfaceState> s_surfaces = new();

    /// <summary>The recorded per-driver coverage matrix, ordered by game version and driver.</summary>
    public static IReadOnlyList<GameContractSurfaceAvailability> CoverageMatrix => s_surfaces
        // LINQ's ordered materialization can read Count and CopyTo separately on a live dictionary.
        // Take the ConcurrentDictionary's thread-safe snapshot before sorting.
        .ToArray()
        .OrderBy(pair => pair.Key.GameVersion, StringComparer.Ordinal)
        .ThenBy(pair => pair.Key.Driver, StringComparer.Ordinal)
        .Select(pair =>
        {
            lock (pair.Value)
            {
                return new GameContractSurfaceAvailability(
                    pair.Key.Driver,
                    pair.Key.GameVersion,
                    pair.Value.Status,
                    pair.Value.Failures.Keys.Order(StringComparer.Ordinal).ToArray(),
                    pair.Value.UnresolvedLookups.Keys.Order(StringComparer.Ordinal).ToArray());
            }
        })
        .ToArray();

    /// <summary>Gets a driver's recorded verification state, or <see cref="GameContractAvailabilityStatus.Unknown"/>.</summary>
    public static GameContractAvailabilityStatus GetStatus(string driver, string? gameVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driver);
        if (!s_surfaces.TryGetValue((driver, gameVersion ?? InstalledGame.Version), out SurfaceState? surface))
            return GameContractAvailabilityStatus.Unknown;
        lock (surface) return surface.Status;
    }

    internal static void MarkUnavailable(string driver, string gameVersion, string failure)
    {
        SurfaceState surface = s_surfaces.GetOrAdd((driver, gameVersion), static _ => new SurfaceState());
        lock (surface)
        {
            surface.Failures.TryAdd(failure, 0);
            surface.Status = GameContractAvailabilityStatus.Unavailable;
        }
    }

    internal static void RecordInspection(GameContractInspection inspection, string? gameVersion)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        string version = gameVersion ?? "unknown";
        Dictionary<string, List<GameContractFinding>> findingsByDriver = inspection.Findings
            .SelectMany(finding => finding.Contract.Drivers.Select(driver => (driver, finding)))
            .GroupBy(item => item.driver, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(item => item.finding).ToList(), StringComparer.Ordinal);
        Dictionary<string, List<string>> unresolvedByDriver = inspection.DynamicLookupSites
            .Select(site => (Index: site.LastIndexOf('|'), Site: site))
            .Where(item => item.Index > 0)
            .GroupBy(item => item.Site[..item.Index], StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => item.Site[(item.Index + 1)..]).Distinct(StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);

        foreach (string driver in findingsByDriver.Keys.Union(unresolvedByDriver.Keys, StringComparer.Ordinal))
        {
            SurfaceState surface = s_surfaces.GetOrAdd((driver, version), static _ => new SurfaceState());
            lock (surface)
            {
                if (surface.Status == GameContractAvailabilityStatus.Unavailable) continue;
                List<GameContractFinding> findings = findingsByDriver.GetValueOrDefault(driver, []);
                List<string> unresolved = unresolvedByDriver.GetValueOrDefault(driver, []);
                foreach (GameContractFinding finding in findings.Where(finding => finding.Contract.Required && !finding.Found))
                    surface.Failures.TryAdd($"{finding.Contract.TypeName}.{finding.Contract.MemberName}", 0);
                foreach (string lookup in unresolved) surface.UnresolvedLookups.TryAdd(lookup, 0);
                surface.Status = findings.Any(finding => finding.Contract.Required && !finding.Found)
                    ? GameContractAvailabilityStatus.Unavailable
                    : unresolved.Count > 0 ? GameContractAvailabilityStatus.Unverified : GameContractAvailabilityStatus.Available;
            }
        }
    }

    private sealed class SurfaceState
    {
        public GameContractAvailabilityStatus Status = GameContractAvailabilityStatus.Unknown;
        public ConcurrentDictionary<string, byte> Failures { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, byte> UnresolvedLookups { get; } = new(StringComparer.Ordinal);
    }
}
