using System.Reflection;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>Known game distributions. Custom distributions use a string identifier.</summary>
[Flags]
public enum GameBuild
{
    /// <summary>Unmodified Vintage Story.</summary>
    Vanilla = 1,
    /// <summary>Optimum's patched distribution.</summary>
    Optimum = 2,
}

/// <summary>Runs a scenario only on one of the specified game builds.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class RequireBuildAttribute : Attribute
{
    internal IReadOnlyList<string> Builds { get; }

    /// <summary>Accepts a combination of known builds.</summary>
    public RequireBuildAttribute(GameBuild builds, params string[] alternatives)
    {
        if (builds == 0 || (builds & ~(GameBuild.Vanilla | GameBuild.Optimum)) != 0)
            throw new ArgumentException("Unknown game build flags.", nameof(builds));
        Builds = Enum.GetValues<GameBuild>().Where(build => builds.HasFlag(build))
            .Select(build => build.ToString().ToLowerInvariant()).Concat(alternatives.Select(GameBuildGate.Normalize)).ToArray();
    }

    /// <summary>Accepts a custom build identifier, or a list of identifiers.</summary>
    public RequireBuildAttribute(string build, params string[] alternatives)
        => Builds = new[] { build }.Concat(alternatives).Select(GameBuildGate.Normalize).ToArray();

    /// <summary>Why the test needs the selected build.</summary>
    public string? Reason { get; set; }
}

/// <summary>Identifies the current build and evaluates scenario build requirements.</summary>
public static class GameBuildGate
{
    /// <summary>The configured custom build identifier, when supplied, or detected vanilla/Optimum.</summary>
    public static string Loaded => Resolve(OptimumInstall.Loaded, Environment.GetEnvironmentVariable("PHAROS_GAME_BUILD"));

    internal static string Resolve(OptimumInfo? optimum, string? configured)
    {
        if (string.IsNullOrEmpty(configured)) return optimum == null ? "vanilla" : "optimum";
        string build = Normalize(configured);
        if ((build == "vanilla" && optimum != null) || (build == "optimum" && optimum == null))
            throw new OptimumGateConflictException($"PHAROS_GAME_BUILD={build} does not match the loaded game.");
        return build;
    }

    internal static string Normalize(string build)
    {
        if (string.IsNullOrEmpty(build) || build.Length > 64 ||
            !System.Text.RegularExpressions.Regex.IsMatch(build, @"\A[a-z0-9][a-z0-9_-]*\z"))
            throw new OptimumGateConflictException("Game build identifiers must contain only lowercase letters, digits, hyphens and underscores.");
        return build;
    }

    /// <summary>Returns the reason a scenario cannot run on the supplied build.</summary>
    public static string? SkipReasonFor(Type testClass, MethodInfo method, string build)
    {
        build = Normalize(build);
        RequireBuildAttribute[] attributes = method.GetCustomAttributes<RequireBuildAttribute>(inherit: true)
            .Concat(testClass.GetCustomAttributes<RequireBuildAttribute>(inherit: true)).ToArray();
        if (attributes.Length == 0) return null;
        var allowed = attributes[0].Builds.ToHashSet(StringComparer.Ordinal);
        foreach (RequireBuildAttribute requirement in attributes) allowed.IntersectWith(requirement.Builds);
        if (allowed.Count == 0)
            throw new OptimumGateConflictException("[RequireBuild] requirements have no common build.");
        return allowed.Contains(build) ? null :
            $"Requires game build {string.Join(", ", allowed.Order(StringComparer.Ordinal))}; this install is {build}." +
            string.Concat(attributes.Where(a => !string.IsNullOrEmpty(a.Reason)).Select(a => " " + a.Reason));
    }
}
