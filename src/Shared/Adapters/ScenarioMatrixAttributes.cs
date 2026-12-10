// Compiled into Zaldaryon.Pharos.NUnit, Zaldaryon.Pharos.MSTest and Zaldaryon.Pharos.TUnit: the
// Pharos matrix attributes, named as in the xUnit packages. Each package's ScenarioDataAttribute
// turns their rows into its framework's test cases.
using System.Reflection;
using Zaldaryon.Pharos.Content;
using Zaldaryon.Pharos.Scenarios;

#if PHAROS_NUNIT
namespace Zaldaryon.Pharos.NUnit;
#elif PHAROS_MSTEST
namespace Zaldaryon.Pharos.MSTest;
#elif PHAROS_TUNIT
namespace Zaldaryon.Pharos.TUnit;
#endif

/// <summary>Runs a server scenario once per world configuration value, given as its string argument.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class WorldConfigMatrixAttribute : ScenarioDataAttribute, IScenarioConfigurationMatrix
{
    /// <summary>Creates one row for each world configuration value.</summary>
    public WorldConfigMatrixAttribute(string key, params string[] values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        Values = Array.AsReadOnly((string[])values.Clone());
    }

    /// <inheritdoc />
    public ScenarioConfigurationMatrixKind Kind => ScenarioConfigurationMatrixKind.World;

    /// <summary>The world configuration key.</summary>
    public string Key { get; }

    /// <summary>The values supplied as the test's string argument.</summary>
    public IReadOnlyList<string> Values { get; }

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.Configuration(method, Values, nameof(WorldConfigMatrixAttribute));
}

/// <summary>Runs a server scenario once per server configuration value, given as its string argument.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ServerConfigMatrixAttribute : ScenarioDataAttribute, IScenarioConfigurationMatrix
{
    /// <summary>Creates one row for each server configuration value.</summary>
    public ServerConfigMatrixAttribute(string key, params string[] values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        Values = Array.AsReadOnly((string[])values.Clone());
    }

    /// <inheritdoc />
    public ScenarioConfigurationMatrixKind Kind => ScenarioConfigurationMatrixKind.Server;

    /// <summary>The property or field name on <c>Vintagestory.Server.ServerConfig</c>.</summary>
    public string Key { get; }

    /// <summary>The values supplied as the test's string argument.</summary>
    public IReadOnlyList<string> Values { get; }

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.Configuration(method, Values, nameof(ServerConfigMatrixAttribute));
}

/// <summary>Runs a scenario once per mod configuration fixture, given as its string argument.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ModConfigMatrixAttribute : ScenarioDataAttribute, IScenarioConfigurationMatrix
{
    /// <summary>Creates one row for each config fixture copied to <paramref name="destination"/>.</summary>
    public ModConfigMatrixAttribute(string destination, params string[] values)
    {
        Key = ScenarioMatrixRows.ModConfigDestination(destination);
        Values = Array.AsReadOnly((string[])values.Clone());
    }

    /// <inheritdoc />
    public ScenarioConfigurationMatrixKind Kind => ScenarioConfigurationMatrixKind.Mod;

    /// <summary>The destination filename inside <c>ModConfig</c>.</summary>
    public string Key { get; }

    /// <summary>The source config fixtures supplied as the test's string argument.</summary>
    public IReadOnlyList<string> Values { get; }

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.Configuration(method, Values, nameof(ModConfigMatrixAttribute));
}

/// <summary>
/// Runs a client scenario once per client settings preset, or per <c>key:value</c> setting, given
/// as its <see cref="Core.ClientSettingsProfile"/> argument. With no presets, every preset runs.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ClientSettingsMatrixAttribute(params string[] presets) : ScenarioDataAttribute
{
    /// <summary>The presets or <c>key:value</c> settings, one row each.</summary>
    public IReadOnlyList<string> PresetNames { get; } = presets;

    /// <summary>Presets to skip, written <c>name: reason</c>.</summary>
    public string[] SkipPresets { get; set; } = [];

    internal override bool CanSkip => true;

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.ClientSettings(PresetNames, SkipPresets);
}

/// <summary>
/// Runs a client scenario once per profile of a pairwise-covering set of client settings, from a
/// settings space type, given as its <see cref="Core.ClientSettingsProfile"/> argument.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ClientSettingsPairwiseAttribute(Type spaceType) : ScenarioDataAttribute
{
    /// <summary>The type that declares the settings and their values.</summary>
    public Type SpaceType { get; } = spaceType ?? throw new ArgumentNullException(nameof(spaceType));

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method)
    {
        if (method.GetCustomAttribute<WindowSizesAttribute>() != null)
        {
            throw new ArgumentException(
                "[WindowSizes] and [ClientSettingsPairwise] cannot be combined on one test: their rows are not combined. " +
                "Use [WindowSizes] on a separate test for window layouts.");
        }

        return ScenarioMatrixRows.ClientSettingsPairwise(SpaceType);
    }
}

/// <summary>
/// Runs a client scenario once per window size, such as <c>"1280x720"</c> or <c>"1280x720@1.5"</c>,
/// given as its <see cref="UI.WindowLayout"/> argument.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class WindowSizesAttribute(params string[] sizes) : ScenarioDataAttribute
{
    /// <summary>The window sizes, one row each.</summary>
    public IReadOnlyList<string> Sizes { get; } = sizes;

    /// <summary>GUI scales to run each size at; a size then may not carry a scale of its own.</summary>
    public float[] GuiScales { get; set; } = [];

    /// <summary>Sizes to skip, written <c>1280x720: reason</c> or <c>1280x720@1.5: reason</c>.</summary>
    public string[] SkipSizes { get; set; } = [];

    internal override bool CanSkip => true;

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method)
    {
        if (method.GetCustomAttribute<ClientSettingsMatrixAttribute>() != null)
        {
            throw new ArgumentException(
                "[WindowSizes] and [ClientSettingsMatrix] cannot be combined on one test: their rows are not combined. " +
                "Give the GUI scales to [WindowSizes] with GuiScales, or write them as \"1280x720@1.5\".");
        }

        return ScenarioMatrixRows.WindowSizes(Sizes, GuiScales, SkipSizes);
    }
}

/// <summary>
/// Runs a server scenario once per role a command runs as, given as its
/// <see cref="XUnit.CommandPrivilegeCase"/> argument.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class CommandPrivilegeMatrixAttribute : ScenarioDataAttribute
{
    /// <summary>Creates one row per role.</summary>
    public CommandPrivilegeMatrixAttribute(string command, params string[] roles)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        Command = command;
        Roles = Array.AsReadOnly((string[])roles.Clone());
    }

    /// <summary>The command line every row runs.</summary>
    public string Command { get; }

    /// <summary>The role codes, one row each.</summary>
    public IReadOnlyList<string> Roles { get; }

    /// <summary>
    /// What each role should get, in the order of the roles: <c>allowed</c> or <c>denied</c>. A row
    /// without an expectation records the outcome only.
    /// </summary>
    public string? Expected { get; set; }

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.CommandPrivileges(method, Command, Roles, Expected);
}

/// <summary>Runs a scenario once per language code given, as its string argument.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class LanguagesAttribute(params string[] languages) : ScenarioDataAttribute
{
    /// <summary>The language codes, one row each.</summary>
    public IReadOnlyList<string> Languages { get; } = languages;

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.Languages(method, Languages, nameof(LanguagesAttribute));
}

/// <summary>Runs a scenario once per language the game ships, as its string argument.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class AllLanguagesAttribute : ScenarioDataAttribute
{
    /// <summary>Whether to add the pseudo-language that lengthens every string.</summary>
    public bool IncludePseudoLong { get; set; }

    /// <summary>Language codes to leave out.</summary>
    public string[] Exclude { get; set; } = [];

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.AllLanguages(method, IncludePseudoLong, Exclude, nameof(AllLanguagesAttribute));
}

/// <summary>Runs a scenario once per asset code of a mod domain, as its <see cref="ContentCode"/> argument.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ContentSweepAttribute(string domain) : ScenarioDataAttribute
{
    /// <summary>The mod domain whose assets are swept.</summary>
    public string Domain { get; } = string.IsNullOrWhiteSpace(domain)
        ? throw new ArgumentException("A mod domain is required.", nameof(domain))
        : domain;

    /// <summary>Which steps each asset goes through.</summary>
    public SweepSteps Steps { get; set; } = SweepSteps.All;

    /// <summary>Code globs to leave out of the rows, such as <c>mymod:debugblock-*</c>.</summary>
    public string[] SkipCodes { get; set; } = [];

    /// <summary>Variant selectors to include, written as <c>key=value</c> pairs; empty includes every variant.</summary>
    public string[] Variants { get; set; } = [];

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.ContentSweep(method, Domain, Steps, SkipCodes, Variants);
}

/// <summary>
/// Runs a scenario once per feature variant, optionally repeated and interleaved, on a shared
/// pooled host with rollback between rows.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class VariantsAttribute : ScenarioDataAttribute, Zaldaryon.Pharos.Variants.IVariantAttribute
{
    /// <summary>Creates one row for each inline variant name.</summary>
    public VariantsAttribute(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        InlineNames = Array.AsReadOnly((string[])names.Clone());
    }

    /// <summary>Creates rows from a <see cref="Zaldaryon.Pharos.Variants.VariantSet"/> type.</summary>
    public VariantsAttribute(Type variantSetType)
    {
        VariantSetType = variantSetType ?? throw new ArgumentNullException(nameof(variantSetType));
        InlineNames = [];
    }

    /// <inheritdoc />
    public Type? VariantSetType { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> InlineNames { get; }

    /// <summary>How many times each variant runs; at least 1.</summary>
    public int Repeat { get; set; } = 1;

    /// <summary>Whether repeated rows interleave variants in balanced pairs (default: true).</summary>
    public bool Interleave { get; set; } = true;

    internal override IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method) =>
        ScenarioMatrixRows.Variants(method, this);
}
