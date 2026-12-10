using System.Reflection;
using Zaldaryon.Pharos.Content;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Translations;
using Zaldaryon.Pharos.UI;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Scenarios;

/// <summary>One row of a scenario matrix: the test method's arguments, and why it is skipped, if it is.</summary>
internal sealed record ScenarioMatrixRow(object?[] Arguments, string? Skip = null);

/// <summary>
/// The rows of the Pharos matrix attributes, for the NUnit, MSTest and TUnit adapters, which wrap
/// them in their framework's own data source. The xUnit packages keep their own copies.
/// </summary>
internal static class ScenarioMatrixRows
{
    /// <summary>One row per value of a world, server or mod configuration matrix.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> Configuration(MethodInfo method, IReadOnlyList<string> values, string attribute)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (values.Count == 0) throw new ArgumentException($"[{attribute}] needs at least one value.");
        if (values.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException($"[{attribute}] values cannot be empty.");
        if (method.GetParameters() is not [{ ParameterType: var type }] || type != typeof(string))
            throw new ArgumentException($"[{attribute}] requires a test method with one string parameter.");
        return values.Select(value => new ScenarioMatrixRow([value])).ToList();
    }

    /// <summary>The destination of a mod configuration matrix: a filename inside <c>ModConfig</c>.</summary>
    public static string ModConfigDestination(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (Path.IsPathRooted(destination) || destination.Contains('/') || destination.Contains('\\') || destination is "." or "..")
            throw new ArgumentException("A mod config matrix destination must be a filename inside ModConfig, such as 'mymod.json'.", nameof(destination));
        return destination;
    }

    /// <summary>One row per client settings preset, or per <c>key:value</c> setting.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> ClientSettings(IReadOnlyList<string> presets, IEnumerable<string> skipPresets)
    {
        IEnumerable<ClientSettingsProfile> profiles = presets.Count == 0
            ? ClientSettingsProfile.Presets.Values
            : presets.Select(Profile);
        Dictionary<string, string> skips = SkipReasons(skipPresets);
        return profiles.Select(profile => new ScenarioMatrixRow([profile], skips.GetValueOrDefault(profile.Name))).ToList();
    }

    /// <summary>A pairwise-covering set of client settings profiles from a settings space type.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> ClientSettingsPairwise(Type spaceType)
    {
        ArgumentNullException.ThrowIfNull(spaceType);
        IClientSettingsSpace space = ClientSettingsSpaceFactory.Create(spaceType);
        return ClientSettingsPairwiseGenerator.Generate(space).Select(profile => new ScenarioMatrixRow([profile])).ToList();
    }

    /// <summary>One row per window size, or per size and GUI scale.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> WindowSizes(IReadOnlyList<string> sizes, IReadOnlyList<float> guiScales, IEnumerable<string> skipSizes)
    {
        if (sizes.Count == 0) throw new ArgumentException("[WindowSizes] needs at least one size, such as \"1280x720\".");
        Dictionary<string, string> skips = SkipReasons(skipSizes);
        List<ScenarioMatrixRow> rows = [];
        foreach (string size in sizes)
        {
            WindowLayout layout = WindowLayout.Parse(size);
            string? skip = skips.GetValueOrDefault($"{layout.Width}x{layout.Height}");
            if (guiScales.Count == 0)
            {
                rows.Add(new ScenarioMatrixRow([layout], skip));
                continue;
            }

            if (size.Contains('@')) throw new ArgumentException($"'{size}' has a GUI scale of its own: leave it out, or leave out GuiScales.");
            foreach (float scale in guiScales)
            {
                WindowLayout scaled = WindowLayout.Checked(layout.WithGuiScale(scale));
                string? scaleSkip = skips.TryGetValue($"{layout.Width}x{layout.Height}@{scale}", out string? reason) ? reason : skip;
                if (scaleSkip == null && scale >= 3f && (layout.Width < 1920 || layout.Height < 1080))
                {
                    scaleSkip = $"GUI scale {scale} requires at least 1920x1080";
                }

                rows.Add(new ScenarioMatrixRow([scaled], scaleSkip));
            }
        }

        return rows;
    }

    /// <summary>One row per role a command runs as.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> CommandPrivileges(MethodInfo method, string command, IReadOnlyList<string> roles, string? expected)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (roles.Count == 0) throw new ArgumentException("[CommandPrivilegeMatrix] needs at least one role.", nameof(roles));
        if (roles.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("A role of [CommandPrivilegeMatrix] cannot be empty.", nameof(roles));
        if (method.GetParameters() is not [{ ParameterType: var type }] || type != typeof(CommandPrivilegeCase))
            throw new ArgumentException("[CommandPrivilegeMatrix] requires a test method with one CommandPrivilegeCase parameter.");

        string[]? expectations = expected?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (expectations != null && expectations.Length > roles.Count)
            throw new ArgumentException($"[CommandPrivilegeMatrix] expects {expectations.Length} outcomes for {roles.Count} role(s).");
        return roles.Select((role, index) => new ScenarioMatrixRow(
            [new CommandPrivilegeCase(command, role, expectations != null && index < expectations.Length ? expectations[index] : null)])).ToList();
    }

    /// <summary>One row per language code given.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> Languages(MethodInfo method, IReadOnlyList<string> languages, string attribute)
    {
        LanguageCatalog.EnsureStringParameter(method, attribute);
        return LanguageCatalog.ValidateExplicitLanguages([.. languages]).Select(language => new ScenarioMatrixRow([language])).ToList();
    }

    /// <summary>One row per language the game ships, less the excluded ones.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> AllLanguages(MethodInfo method, bool includePseudoLong, string[] exclude, string attribute)
    {
        LanguageCatalog.EnsureStringParameter(method, attribute);
        return LanguageCatalog.SelectSweepLanguages(includePseudoLong, exclude).Select(language => new ScenarioMatrixRow([language])).ToList();
    }

    /// <summary>One row per asset code of a mod domain.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> ContentSweep(MethodInfo method, string domain, SweepSteps steps, string[] skipCodes, string[] variants)
    {
        ArgumentNullException.ThrowIfNull(method);
        Type testClass = method.ReflectedType ?? method.DeclaringType
            ?? throw new InvalidOperationException($"[ContentSweep] method {method.Name} has no declaring test class.");
        if (method.GetParameters() is not [{ ParameterType: var type }] || type != typeof(ContentCode))
            throw new InvalidOperationException($"[ContentSweep] method {testClass.FullName}.{method.Name} must have one ContentCode parameter.");
        return ContentSweepCatalog.DiscoverAssetCodes(testClass, domain, steps, skipCodes, variants)
            .Select(code => new ScenarioMatrixRow([code])).ToList();
    }

    /// <summary>One row per scheduled variant repeat for <c>[Variants]</c>.</summary>
    public static IReadOnlyList<ScenarioMatrixRow> Variants(MethodInfo method, Zaldaryon.Pharos.Variants.IVariantAttribute attribute)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(attribute);
        if (method.GetParameters() is not [{ ParameterType: var type }] || type != typeof(string))
        {
            throw new ArgumentException("[Variants] requires a test method with one string parameter.");
        }

        IReadOnlyList<string> names = Zaldaryon.Pharos.Variants.VariantResolver.ResolveNames(attribute);
        IReadOnlyList<(string Variant, int RepeatIndex)> schedule = Zaldaryon.Pharos.Variants.VariantSchedule.Build(names, attribute.Repeat, attribute.Interleave);
        return schedule.Select(entry => new ScenarioMatrixRow([entry.Variant])).ToList();
    }

    private static ClientSettingsProfile Profile(string entry)
    {
        int colon = entry.IndexOf(':');
        if (colon < 0) return ClientSettingsProfile.Preset(entry);
        string key = entry[..colon].Trim();
        string value = entry[(colon + 1)..].Trim();
        if (key.Length == 0 || value.Length == 0) throw new ArgumentException($"'{entry}' is not a setting written key:value, such as guiScale:1.5.", nameof(entry));
        return ClientSettingsProfile.Of(entry, (key, value));
    }

    // "key: reason" entries; an entry without both parts is ignored, as the xUnit packages do.
    private static Dictionary<string, string> SkipReasons(IEnumerable<string> entries)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in entries)
        {
            int colon = entry.IndexOf(':');
            if (colon <= 0) continue;
            string key = entry[..colon].Trim();
            string reason = entry[(colon + 1)..].Trim();
            if (key.Length > 0 && reason.Length > 0) result[key] = reason;
        }

        return result;
    }
}
