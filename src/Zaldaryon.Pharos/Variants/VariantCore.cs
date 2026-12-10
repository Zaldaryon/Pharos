using System.Globalization;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Variants;

/// <summary>
/// A feature variant that can be applied before a scenario row and reverted afterwards,
/// or compared inside a single scenario with <see cref="VariantComparison"/>.
/// </summary>
public interface IVariant
{
    /// <summary>
    /// A stable key describing boot-time changes this variant requires, or null when the variant
    /// can share a pooled host with rollback between rows.
    /// </summary>
    string? BootKey => null;

    /// <summary>
    /// Configures pre-boot world settings, mod configs, mod presence, or disabled mod systems
    /// when a host is booted for this variant.
    /// </summary>
    /// <param name="context">The pre-boot configuration collector.</param>
    void ConfigureBoot(VariantBootContext context) { }

    /// <summary>Applies this variant to the running scenario before the test body executes.</summary>
    /// <param name="context">The running hosts and data paths for this scenario.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task ApplyAsync(VariantContext context, CancellationToken cancellationToken);

    /// <summary>Reverts this variant after the test body finishes, before rollback or host pooling.</summary>
    /// <param name="context">The running hosts and data paths for this scenario.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task RevertAsync(VariantContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Framework-neutral metadata interface implemented by <c>[Variants]</c> attributes in each
/// test framework adapter package.
/// </summary>
public interface IVariantAttribute
{
    /// <summary>The <see cref="VariantSet"/> type providing the variants, or null for inline names.</summary>
    Type? VariantSetType { get; }

    /// <summary>Inline variant names when no <see cref="VariantSetType"/> is specified.</summary>
    IReadOnlyList<string> InlineNames { get; }

    /// <summary>How many times each variant runs; at least 1.</summary>
    int Repeat { get; }

    /// <summary>
    /// Whether repeated runs interleave variants in balanced pairs (e.g. A, B, B, A) rather than
    /// running all repeats of one variant consecutively.
    /// </summary>
    bool Interleave { get; }
}

/// <summary>The running game hosts and data paths available while a variant applies or reverts.</summary>
public sealed class VariantContext
{
    /// <summary>Creates a variant execution context.</summary>
    public VariantContext(
        string name,
        EmbeddedServerHost? server = null,
        HeadlessClient? client = null,
        ClientServerLoopbackSession? session = null,
        string? serverDataPath = null,
        string? clientDataPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Server = server;
        Client = client;
        Session = session;
        ServerDataPath = serverDataPath ?? server?.DataPath;
        ClientDataPath = clientDataPath ?? client?.DataPath;
    }

    /// <summary>The name of the active variant row.</summary>
    public string Name { get; }

    /// <summary>The running embedded server, when this scenario has one.</summary>
    public EmbeddedServerHost? Server { get; }

    /// <summary>The running headless client, when this scenario has one.</summary>
    public HeadlessClient? Client { get; }

    /// <summary>The connected loopback session, when this scenario has one.</summary>
    public ClientServerLoopbackSession? Session { get; }

    /// <summary>The server's data directory, when available.</summary>
    public string? ServerDataPath { get; }

    /// <summary>The client's data directory, when available.</summary>
    public string? ClientDataPath { get; }
}

/// <summary>Collects pre-boot changes requested by an <see cref="IVariant"/>.</summary>
public sealed class VariantBootContext
{
    private readonly SortedDictionary<string, JToken> _worldConfig = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<StagedModConfig> _modConfigs = [];
    private readonly List<ModPresenceRule> _excludedMods = [];
    private readonly List<ModIncludeRule> _includedMods = [];
    private readonly List<DisabledModSystemRule> _disabledModSystems = [];

    /// <summary>Creates a pre-boot context for a named variant.</summary>
    public VariantBootContext(string variantName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(variantName);
        VariantName = variantName;
    }

    /// <summary>The variant name being configured.</summary>
    public string VariantName { get; }

    /// <summary>World configuration entries set by the variant.</summary>
    internal IReadOnlyDictionary<string, JToken> WorldConfig => _worldConfig;

    /// <summary>Mod config files staged into <c>ModConfig/</c> before boot.</summary>
    internal IReadOnlyList<StagedModConfig> ModConfigs => _modConfigs;

    /// <summary>Mod IDs or artifact names to exclude from staged mods before boot.</summary>
    internal IReadOnlyList<ModPresenceRule> ExcludedMods => _excludedMods;

    /// <summary>Additional mod paths to include before boot.</summary>
    internal IReadOnlyList<ModIncludeRule> IncludedMods => _includedMods;

    /// <summary>Mod systems disabled via Harmony <c>ShouldLoad</c> during boot.</summary>
    internal IReadOnlyList<DisabledModSystemRule> DisabledModSystems => _disabledModSystems;

    /// <summary>Sets a world configuration value applied before the server boots.</summary>
    public void SetWorldConfig(string key, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _worldConfig[key] = value is null ? JValue.CreateNull() : JToken.FromObject(value);
    }

    /// <summary>Stages a JSON mod configuration file under <c>ModConfig/</c> before boot.</summary>
    public void SetModConfigFile(string fileName, string json, EnumAppSide side = EnumAppSide.Universal)
    {
        string normalized = ModConfigPathValidator.ValidateRelativePath(fileName);
        ArgumentNullException.ThrowIfNull(json);
        _modConfigs.Add(new StagedModConfig(normalized, json, side));
    }

    /// <summary>Excludes a mod by mod ID or file/directory name from the sandbox before boot.</summary>
    public void ExcludeMod(string modIdOrName, EnumAppSide side = EnumAppSide.Universal)
    {
        string validated = ModPresenceValidator.ValidateSelector(modIdOrName);
        _excludedMods.Add(new ModPresenceRule(validated, side));
    }

    /// <summary>Includes an additional mod path in the sandbox before boot.</summary>
    public void IncludeMod(string modPath, EnumAppSide side = EnumAppSide.Universal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modPath);
        _includedMods.Add(new ModIncludeRule(modPath, side));
    }

    /// <summary>Disables a <see cref="ModSystem"/> by type name or full name on the specified side.</summary>
    public void DisableModSystem(string systemTypeOrName, EnumAppSide side = EnumAppSide.Universal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemTypeOrName);
        _disabledModSystems.Add(new DisabledModSystemRule(systemTypeOrName.Trim(), side));
    }

    internal void WriteStagedConfigs(string dataRoot, EnumAppSide side)
    {
        if (_modConfigs.Count == 0) return;
        string modConfigRoot = Path.GetFullPath(Path.Combine(dataRoot, "ModConfig"));
        foreach (StagedModConfig config in _modConfigs)
        {
            if (config.Side != EnumAppSide.Universal && config.Side != side) continue;
            string destination = ModConfigPathValidator.ResolveUnderModConfig(modConfigRoot, config.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, config.Json, Encoding.UTF8);
        }
    }

    internal IReadOnlyList<string> FilterMods(IReadOnlyList<string> mods, EnumAppSide side)
    {
        List<string> result = [];
        foreach (string mod in mods)
        {
            if (IsExcluded(mod, side)) continue;
            result.Add(mod);
        }

        foreach (ModIncludeRule include in _includedMods)
        {
            if (include.Side != EnumAppSide.Universal && include.Side != side) continue;
            if (!result.Contains(include.ModPath, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(include.ModPath);
            }
        }

        return result;
    }

    internal bool IsExcluded(string modPathOrId, EnumAppSide side)
    {
        foreach (ModPresenceRule rule in _excludedMods)
        {
            if (rule.Side != EnumAppSide.Universal && rule.Side != side) continue;
            if (ModPresenceValidator.MatchesMod(rule.Selector, modPathOrId)) return true;
        }

        return false;
    }

    internal sealed record StagedModConfig(string RelativePath, string Json, EnumAppSide Side);
    internal sealed record ModPresenceRule(string Selector, EnumAppSide Side);
    internal sealed record ModIncludeRule(string ModPath, EnumAppSide Side);
    internal sealed record DisabledModSystemRule(string SystemTypeOrName, EnumAppSide Side);
}

/// <summary>One named variant entry in a <see cref="VariantSet"/>.</summary>
/// <param name="Name">The variant's display and argument name.</param>
/// <param name="Variant">The variant implementation.</param>
public sealed record VariantEntry(string Name, IVariant Variant);

/// <summary>
/// Declares a named set of feature variants for a <c>[Variants(typeof(...))]</c> scenario.
/// </summary>
public abstract class VariantSet
{
    private readonly List<VariantEntry> _entries = [];
    private readonly Dictionary<string, IVariant> _byName = new(StringComparer.Ordinal);

    /// <summary>All declared variants in registration order.</summary>
    public IReadOnlyList<VariantEntry> Entries => _entries;

    /// <summary>Registers a named variant.</summary>
    /// <param name="name">The unique, non-empty variant name.</param>
    /// <param name="variant">The variant implementation.</param>
    /// <exception cref="ArgumentException">The name is blank or already registered.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="variant"/> is null.</exception>
    protected void Add(string name, IVariant variant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(variant);
        string trimmed = name.Trim();
        if (_byName.ContainsKey(trimmed))
        {
            throw new ArgumentException($"Variant '{trimmed}' is already registered in {GetType().Name}.", nameof(name));
        }

        _byName[trimmed] = variant;
        _entries.Add(new VariantEntry(trimmed, variant));
    }

    /// <summary>Resolves a variant by its registered name.</summary>
    /// <param name="name">The variant name.</param>
    /// <returns>The matching variant.</returns>
    /// <exception cref="KeyNotFoundException">No variant with <paramref name="name"/> exists.</exception>
    public IVariant Resolve(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _byName.TryGetValue(name, out IVariant? variant)
            ? variant
            : throw new KeyNotFoundException($"Variant '{name}' is not declared in {GetType().Name}. Declared variants: {string.Join(", ", _entries.Select(e => e.Name))}.");
    }
}

/// <summary>
/// Computes deterministic execution schedules for repeated variant rows.
/// </summary>
public static class VariantSchedule
{
    /// <summary>
    /// Expands <paramref name="variants"/> across <paramref name="repeat"/> iterations.
    /// When <paramref name="interleave"/> is true, even-indexed rounds run in forward order and
    /// odd-indexed rounds run in reverse order (e.g. A, B, B, A for two variants), balancing drift.
    /// </summary>
    public static IReadOnlyList<(string Variant, int RepeatIndex)> Build(
        IReadOnlyList<string> variants,
        int repeat = 1,
        bool interleave = true)
    {
        ArgumentNullException.ThrowIfNull(variants);
        if (variants.Count == 0) throw new ArgumentException("At least one variant is required.", nameof(variants));
        ArgumentOutOfRangeException.ThrowIfLessThan(repeat, 1);

        List<(string Variant, int RepeatIndex)> schedule = new(variants.Count * repeat);
        if (!interleave)
        {
            foreach (string variant in variants)
            {
                for (int iteration = 1; iteration <= repeat; iteration++)
                {
                    schedule.Add((variant, iteration));
                }
            }

            return schedule;
        }

        for (int iteration = 1; iteration <= repeat; iteration++)
        {
            bool reverse = iteration % 2 == 0;
            if (reverse)
            {
                for (int index = variants.Count - 1; index >= 0; index--)
                {
                    schedule.Add((variants[index], iteration));
                }
            }
            else
            {
                for (int index = 0; index < variants.Count; index++)
                {
                    schedule.Add((variants[index], iteration));
                }
            }
        }

        return schedule;
    }
}

internal sealed record ResolvedVariant(
    string Name,
    string? SetName,
    IVariant Variant,
    VariantBootContext BootContext)
{
    public string? PoolKey => Variant.BootKey is { Length: > 0 } bootKey ? $"variant:{bootKey}" : null;

    public IReadOnlyDictionary<string, string> ConfigurationEntries()
    {
        Dictionary<string, string> entries = new(StringComparer.Ordinal)
        {
            ["variant"] = Name,
        };
        if (!string.IsNullOrWhiteSpace(SetName))
        {
            entries["variant.set"] = SetName;
        }

        return entries;
    }
}

internal static class VariantResolver
{
    public static VariantSet CreateVariantSet(Type variantSetType)
    {
        ArgumentNullException.ThrowIfNull(variantSetType);
        if (!typeof(VariantSet).IsAssignableFrom(variantSetType)
            || variantSetType.IsAbstract
            || variantSetType.ContainsGenericParameters
            || variantSetType.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new ArgumentException(
                $"{variantSetType.FullName} must be a concrete non-generic VariantSet subclass with a public parameterless constructor.",
                nameof(variantSetType));
        }

        try
        {
            VariantSet set = (VariantSet)Activator.CreateInstance(variantSetType)!;
            if (set.Entries.Count == 0)
            {
                throw new ArgumentException($"{variantSetType.Name} must register at least one variant via Add(...).", nameof(variantSetType));
            }

            return set;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw new InvalidOperationException($"Failed to construct VariantSet '{variantSetType.Name}': {ex.InnerException.Message}", ex.InnerException);
        }
    }

    public static IReadOnlyList<string> ResolveNames(IVariantAttribute attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        if (attribute.Repeat < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attribute), attribute.Repeat, "[Variants] Repeat must be at least 1.");
        }

        if (attribute.VariantSetType != null)
        {
            VariantSet set = CreateVariantSet(attribute.VariantSetType);
            return [.. set.Entries.Select(entry => entry.Name)];
        }

        if (attribute.InlineNames.Count == 0)
        {
            throw new ArgumentException("[Variants] requires at least one variant name or a VariantSet type.");
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        List<string> names = new(attribute.InlineNames.Count);
        foreach (string raw in attribute.InlineNames)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ArgumentException("[Variants] variant names cannot be empty or whitespace.");
            }

            string trimmed = raw.Trim();
            if (!seen.Add(trimmed))
            {
                throw new ArgumentException($"[Variants] contains duplicate variant name '{trimmed}'.");
            }

            names.Add(trimmed);
        }

        return names;
    }

    public static ResolvedVariant? ResolveActive(ScenarioTestInfo? test)
    {
        MethodInfo? method = test?.Method;
        if (method == null) return null;

        IVariantAttribute[] attributes = [.. method.GetCustomAttributes(inherit: false).OfType<IVariantAttribute>()];
        if (attributes.Length == 0) return null;
        if (attributes.Length > 1)
        {
            throw new ArgumentException("A scenario method can declare only one [Variants] attribute.");
        }

        IVariantAttribute attribute = attributes[0];
        if (test!.MethodArguments is not [string selected])
        {
            throw new ArgumentException("[Variants] requires a test method with one string parameter.");
        }

        IVariant variant;
        string? setName = null;
        if (attribute.VariantSetType != null)
        {
            VariantSet set = CreateVariantSet(attribute.VariantSetType);
            setName = attribute.VariantSetType.Name;
            variant = set.Resolve(selected);
        }
        else
        {
            IReadOnlyList<string> names = ResolveNames(attribute);
            if (!names.Contains(selected, StringComparer.Ordinal))
            {
                throw new ArgumentException($"Variant '{selected}' is not declared by [Variants].");
            }

            variant = NoOpVariant.Instance;
        }

        VariantBootContext bootContext = new(selected);
        variant.ConfigureBoot(bootContext);
        return new ResolvedVariant(selected, setName, variant, bootContext);
    }
}

internal static class ModConfigPathValidator
{
    public static string ValidateRelativePath(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName.Contains('\0'))
        {
            throw new ArgumentException("A mod config path cannot contain null characters.", nameof(fileName));
        }

        if (Path.IsPathRooted(fileName))
        {
            throw new ArgumentException($"Mod config path '{fileName}' must be relative to ModConfig.", nameof(fileName));
        }

        string normalized = fileName.Replace('\\', '/');
        string[] parts = normalized.Split('/');
        if (parts.Any(part => part is "" or "." or ".."))
        {
            throw new ArgumentException($"Mod config path '{fileName}' cannot traverse outside ModConfig.", nameof(fileName));
        }

        return normalized;
    }

    public static string ResolveUnderModConfig(string modConfigRoot, string validatedRelativePath)
    {
        string fullRoot = Path.GetFullPath(modConfigRoot);
        string candidate = Path.GetFullPath(Path.Combine(fullRoot, validatedRelativePath.Replace('/', Path.DirectorySeparatorChar)));
        string relative = Path.GetRelativePath(fullRoot, candidate);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Mod config path '{validatedRelativePath}' escapes ModConfig.");
        }

        return candidate;
    }
}

internal static class ModPresenceValidator
{
    public static string ValidateSelector(string selector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selector);
        string trimmed = selector.Trim();
        if (trimmed.Contains('\0') || trimmed.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(trimmed))
        {
            throw new ArgumentException($"Mod selector '{selector}' must be a mod ID or file/folder name, not a traversal or rooted path.", nameof(selector));
        }

        return trimmed;
    }

    public static bool MatchesMod(string selector, string modPathOrId)
    {
        if (string.Equals(selector, modPathOrId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string fileName = Path.GetFileName(modPathOrId.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.Equals(selector, fileName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        if (string.Equals(selector, stem, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Check modinfo.json inside a directory mod when available.
        if (Directory.Exists(modPathOrId))
        {
            string modInfoPath = Path.Combine(modPathOrId, "modinfo.json");
            if (File.Exists(modInfoPath))
            {
                try
                {
                    JObject info = JObject.Parse(File.ReadAllText(modInfoPath));
                    string? modId = info.Properties()
                        .FirstOrDefault(p => p.Name.Equals("modid", StringComparison.OrdinalIgnoreCase))
                        ?.Value.Value<string>();
                    if (!string.IsNullOrWhiteSpace(modId) && string.Equals(selector, modId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    // Fall back to path-name matching only.
                }
            }
        }

        return false;
    }
}
