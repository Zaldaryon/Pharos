using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Vintagestory.API.Common;

namespace Zaldaryon.Pharos.Variants;

/// <summary>A variant that performs no changes, used for baseline rows or inline variant names.</summary>
public sealed class NoOpVariant : IVariant
{
    /// <summary>The shared no-op variant instance.</summary>
    public static NoOpVariant Instance { get; } = new();

    private NoOpVariant() { }

    /// <inheritdoc />
    public Task ApplyAsync(VariantContext context, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task RevertAsync(VariantContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>A custom <see cref="IVariant"/> backed by apply and optional revert delegates.</summary>
public sealed class DelegateVariant : IVariant
{
    private readonly System.Func<VariantContext, CancellationToken, Task> _apply;
    private readonly System.Func<VariantContext, CancellationToken, Task>? _revert;

    /// <summary>Creates a delegate-backed variant.</summary>
    public DelegateVariant(
        System.Func<VariantContext, CancellationToken, Task> apply,
        System.Func<VariantContext, CancellationToken, Task>? revert = null,
        string? bootKey = null)
    {
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _revert = revert;
        BootKey = bootKey;
    }

    /// <inheritdoc />
    public string? BootKey { get; }

    /// <inheritdoc />
    public Task ApplyAsync(VariantContext context, CancellationToken cancellationToken) => _apply(context, cancellationToken);

    /// <inheritdoc />
    public Task RevertAsync(VariantContext context, CancellationToken cancellationToken) =>
        _revert != null ? _revert(context, cancellationToken) : Task.CompletedTask;
}

/// <summary>
/// A variant that mutates a typed mod configuration JSON file under <c>ModConfig/</c>, invokes an
/// optional reload callback, and restores the original file contents on revert.
/// </summary>
/// <typeparam name="T">The mod configuration POCO type.</typeparam>
public sealed class ConfigVariant<T> : IVariant where T : class, new()
{
    private readonly string _fileName;
    private readonly Action<T> _configure;
    private readonly EnumAppSide _side;
    private readonly System.Func<VariantContext, T, CancellationToken, Task>? _onReloadAsync;
    private readonly Dictionary<string, byte[]?> _originals = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    /// <summary>Creates a mod config variant that edits <c>ModConfig/<paramref name="fileName"/></c>.</summary>
    public ConfigVariant(
        string fileName,
        Action<T> configure,
        EnumAppSide side = EnumAppSide.Universal,
        System.Func<VariantContext, T, CancellationToken, Task>? onReloadAsync = null)
    {
        _fileName = ModConfigPathValidator.ValidateRelativePath(fileName);
        _configure = configure ?? throw new ArgumentNullException(nameof(configure));
        _side = side;
        _onReloadAsync = onReloadAsync;
    }

    /// <summary>The relative path inside <c>ModConfig/</c>.</summary>
    public string FileName => _fileName;

    /// <summary>Which side's <c>ModConfig/</c> directory this variant modifies.</summary>
    public EnumAppSide Side => _side;

    /// <inheritdoc />
    public async Task ApplyAsync(VariantContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        List<string> roots = TargetDataRoots(context);
        T? lastConfig = null;
        foreach (string dataRoot in roots)
        {
            string modConfigRoot = Path.Combine(dataRoot, "ModConfig");
            string filePath = ModConfigPathValidator.ResolveUnderModConfig(modConfigRoot, _fileName);

            byte[]? original = File.Exists(filePath) ? await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false) : null;
            lock (_lock)
            {
                _originals.TryAdd(filePath, original);
            }

            T config = original != null
                ? JsonConvert.DeserializeObject<T>(Encoding.UTF8.GetString(original)) ?? new T()
                : new T();
            _configure(config);
            lastConfig = config;

            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            string serialized = JsonConvert.SerializeObject(config, Formatting.Indented);
            string temp = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temp, serialized, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                File.Move(temp, filePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        if (lastConfig == null)
        {
            lastConfig = new T();
            _configure(lastConfig);
        }

        if (_onReloadAsync != null)
        {
            await _onReloadAsync(context, lastConfig, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task RevertAsync(VariantContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        List<KeyValuePair<string, byte[]?>> snapshots;
        lock (_lock)
        {
            snapshots = [.. _originals];
            _originals.Clear();
        }

        T? restored = null;
        foreach ((string filePath, byte[]? original) in snapshots)
        {
            if (original == null)
            {
                if (File.Exists(filePath)) File.Delete(filePath);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                await File.WriteAllBytesAsync(filePath, original, cancellationToken).ConfigureAwait(false);
                restored ??= JsonConvert.DeserializeObject<T>(Encoding.UTF8.GetString(original)) ?? new T();
            }
        }

        if (_onReloadAsync != null)
        {
            await _onReloadAsync(context, restored ?? new T(), cancellationToken).ConfigureAwait(false);
        }
    }

    private List<string> TargetDataRoots(VariantContext context)
    {
        List<string> roots = [];
        if (_side is EnumAppSide.Universal or EnumAppSide.Server && !string.IsNullOrWhiteSpace(context.ServerDataPath))
        {
            roots.Add(context.ServerDataPath);
        }

        if (_side is EnumAppSide.Universal or EnumAppSide.Client && !string.IsNullOrWhiteSpace(context.ClientDataPath))
        {
            if (!roots.Contains(context.ClientDataPath, StringComparer.OrdinalIgnoreCase))
            {
                roots.Add(context.ClientDataPath);
            }
        }

        return roots;
    }
}

/// <summary>
/// A variant that sets a world configuration value before boot (causing host pooling to key on it)
/// and updates live <c>WorldConfig</c> when applied inside an already-booted scenario.
/// </summary>
public sealed class WorldConfigVariant : IVariant
{
    private readonly string _key;
    private readonly object? _value;
    private readonly string _serializedValue;
    private bool _hadPrevious;
    private string? _previousString;

    /// <summary>Creates a world configuration variant.</summary>
    public WorldConfigVariant(string key, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _key = key.Trim();
        _value = value;
        _serializedValue = JsonConvert.SerializeObject(value);
        BootKey = $"world:{_key}={_serializedValue}";
    }

    /// <summary>The world configuration key.</summary>
    public string Key => _key;

    /// <summary>The configured value.</summary>
    public object? Value => _value;

    /// <inheritdoc />
    public string? BootKey { get; }

    /// <inheritdoc />
    public void ConfigureBoot(VariantBootContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.SetWorldConfig(_key, _value);
    }

    /// <inheritdoc />
    public Task ApplyAsync(VariantContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Server is { IsRunning: true } server)
        {
            server.RunOnGameThread(() =>
            {
                Vintagestory.API.Datastructures.ITreeAttribute worldConfig = server.Api.World.Config;
                _hadPrevious = worldConfig.HasAttribute(_key);
                _previousString = _hadPrevious ? worldConfig.GetAsString(_key) : null;
                ApplyTreeValue(worldConfig, _key, _value);
            });
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RevertAsync(VariantContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Server is { IsRunning: true } server)
        {
            server.RunOnGameThread(() =>
            {
                Vintagestory.API.Datastructures.ITreeAttribute worldConfig = server.Api.World.Config;
                if (!_hadPrevious)
                {
                    worldConfig.RemoveAttribute(_key);
                }
                else if (_previousString != null)
                {
                    worldConfig.SetString(_key, _previousString);
                }
            });
        }

        return Task.CompletedTask;
    }

    private static void ApplyTreeValue(Vintagestory.API.Datastructures.ITreeAttribute config, string key, object? value)
    {
        switch (value)
        {
            case null:
                config.RemoveAttribute(key);
                break;
            case bool b:
                config.SetBool(key, b);
                break;
            case int i:
                config.SetInt(key, i);
                break;
            case long l:
                config.SetLong(key, l);
                break;
            case float f:
                config.SetFloat(key, f);
                break;
            case double d:
                config.SetDouble(key, d);
                break;
            default:
                config.SetString(key, value.ToString() ?? "");
                break;
        }
    }
}

/// <summary>
/// A variant that disables a <see cref="ModSystem"/> via a Harmony prefix on
/// <see cref="ModSystem.ShouldLoad(EnumAppSide)"/>. Host pooling keys on it when
/// <see cref="RequiresReboot"/> is true.
/// </summary>
public sealed class ModSystemVariant : IVariant
{
    private IDisposable? _activeScope;

    /// <summary>Creates a variant targeting a mod system by type name or full type name.</summary>
    public ModSystemVariant(
        string systemTypeOrName,
        bool enabled = false,
        EnumAppSide side = EnumAppSide.Universal,
        bool requiresReboot = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemTypeOrName);
        SystemTypeOrName = systemTypeOrName.Trim();
        Enabled = enabled;
        Side = side;
        RequiresReboot = requiresReboot;
        BootKey = !enabled && requiresReboot ? $"modsystem:{side}:{SystemTypeOrName}" : null;
    }

    /// <summary>Creates a variant that disables <typeparamref name="TSystem"/>.</summary>
    public static ModSystemVariant Disable<TSystem>(EnumAppSide side = EnumAppSide.Universal, bool requiresReboot = true)
        where TSystem : ModSystem =>
        new(typeof(TSystem).FullName ?? typeof(TSystem).Name, enabled: false, side: side, requiresReboot: requiresReboot);

    /// <summary>Creates a variant that keeps <typeparamref name="TSystem"/> enabled.</summary>
    public static ModSystemVariant Enable<TSystem>(EnumAppSide side = EnumAppSide.Universal)
        where TSystem : ModSystem =>
        new(typeof(TSystem).FullName ?? typeof(TSystem).Name, enabled: true, side: side, requiresReboot: false);

    /// <summary>The target <see cref="ModSystem"/> type name or full name.</summary>
    public string SystemTypeOrName { get; }

    /// <summary>Whether the target system is enabled in this variant.</summary>
    public bool Enabled { get; }

    /// <summary>Which side this variant applies to.</summary>
    public EnumAppSide Side { get; }

    /// <summary>Whether disabling this system requires a fresh host boot.</summary>
    public bool RequiresReboot { get; }

    /// <inheritdoc />
    public string? BootKey { get; }

    /// <inheritdoc />
    public void ConfigureBoot(VariantBootContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Enabled)
        {
            context.DisableModSystem(SystemTypeOrName, Side);
        }
    }

    /// <inheritdoc />
    public Task ApplyAsync(VariantContext context, CancellationToken cancellationToken)
    {
        if (!Enabled && !RequiresReboot)
        {
            _activeScope = ModSystemVariantHooks.Activate([new VariantBootContext.DisabledModSystemRule(SystemTypeOrName, Side)]);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RevertAsync(VariantContext context, CancellationToken cancellationToken)
    {
        _activeScope?.Dispose();
        _activeScope = null;
        return Task.CompletedTask;
    }
}

/// <summary>
/// A variant that controls whether a mod is present or absent when the host boots, so the full
/// cost and behavioural delta of a mod over vanilla can be measured in one run.
/// </summary>
public sealed class ModPresenceVariant : IVariant
{
    /// <summary>Creates a mod presence variant.</summary>
    /// <param name="modIdOrPath">The mod ID, file/folder name (when absent), or path (when present).</param>
    /// <param name="present">True to keep/include the mod; false to exclude it before boot.</param>
    /// <param name="side">Which side the presence rule applies to.</param>
    public ModPresenceVariant(string modIdOrPath, bool present = true, EnumAppSide side = EnumAppSide.Universal)
    {
        ModIdOrPath = present
            ? (!string.IsNullOrWhiteSpace(modIdOrPath) ? modIdOrPath.Trim() : throw new ArgumentException("Mod ID or path cannot be empty.", nameof(modIdOrPath)))
            : ModPresenceValidator.ValidateSelector(modIdOrPath);
        Present = present;
        Side = side;
        BootKey = $"modpresence:{side}:{ModIdOrPath}:{(present ? "present" : "absent")}";
    }

    /// <summary>Creates a variant that excludes the named mod before boot.</summary>
    public static ModPresenceVariant Absent(string modIdOrName, EnumAppSide side = EnumAppSide.Universal) =>
        new(modIdOrName, present: false, side: side);

    /// <summary>Creates a variant that keeps or includes the named mod before boot.</summary>
    public static ModPresenceVariant PresentMod(string modIdOrPath, EnumAppSide side = EnumAppSide.Universal) =>
        new(modIdOrPath, present: true, side: side);

    /// <summary>The mod ID, filename, or path.</summary>
    public string ModIdOrPath { get; }

    /// <summary>Whether the mod is present in this variant.</summary>
    public bool Present { get; }

    /// <summary>Which side this presence rule applies to.</summary>
    public EnumAppSide Side { get; }

    /// <inheritdoc />
    public string? BootKey { get; }

    /// <inheritdoc />
    public void ConfigureBoot(VariantBootContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Present)
        {
            context.ExcludeMod(ModIdOrPath, Side);
        }
        else if (File.Exists(ModIdOrPath) || Directory.Exists(ModIdOrPath))
        {
            context.IncludeMod(ModIdOrPath, Side);
        }
    }

    /// <inheritdoc />
    public Task ApplyAsync(VariantContext context, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task RevertAsync(VariantContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Thread-safe, leak-proof Harmony prefix manager for <see cref="ModSystem.ShouldLoad(EnumAppSide)"/>.
/// </summary>
internal static class ModSystemVariantHooks
{
    private const string HarmonyId = "zaldaryon.pharos.variants.modsystem";
    private static readonly object s_lock = new();
    private static readonly List<RuleHandle> s_handles = [];
    private static Harmony? s_harmony;
    private static bool s_patched;
    private static volatile VariantBootContext.DisabledModSystemRule[] s_activeRules = [];

    public static IDisposable Activate(IReadOnlyList<VariantBootContext.DisabledModSystemRule> rules)
    {
        if (rules.Count == 0) return EmptyDisposable.Instance;

        RuleHandle handle = new([.. rules]);
        lock (s_lock)
        {
            EnsurePatched();
            s_handles.Add(handle);
            RebuildSnapshotLocked();
        }

        return handle;
    }

    /// <summary>Clears all active mod-system filters (called when a host is poisoned or cleared).</summary>
    public static void ClearAll()
    {
        lock (s_lock)
        {
            s_handles.Clear();
            s_activeRules = [];
        }
    }

    /// <summary>Evaluates whether a system with the given type and side is currently disabled.</summary>
    internal static bool IsDisabled(Type systemType, EnumAppSide side)
    {
        VariantBootContext.DisabledModSystemRule[] rules = s_activeRules;
        if (rules.Length == 0) return false;

        string fullName = systemType.FullName ?? systemType.Name;
        string shortName = systemType.Name;
        foreach (VariantBootContext.DisabledModSystemRule rule in rules)
        {
            if (rule.Side != EnumAppSide.Universal && rule.Side != side) continue;
            if (string.Equals(rule.SystemTypeOrName, fullName, StringComparison.Ordinal)
                || string.Equals(rule.SystemTypeOrName, shortName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void EnsurePatched()
    {
        if (s_patched) return;
        MethodInfo? shouldLoad = typeof(ModSystem).GetMethod(nameof(ModSystem.ShouldLoad), [typeof(EnumAppSide)]);
        if (shouldLoad == null) return;

        s_harmony ??= new Harmony(HarmonyId);
        s_harmony.Patch(shouldLoad, prefix: new HarmonyMethod(typeof(ModSystemVariantHooks), nameof(ShouldLoadPrefix)));
        s_patched = true;
    }

    private static bool ShouldLoadPrefix(ModSystem __instance, EnumAppSide forSide, ref bool __result)
    {
        if (__instance == null) return true;
        if (IsDisabled(__instance.GetType(), forSide))
        {
            __result = false;
            return false;
        }

        return true;
    }

    private static void RebuildSnapshotLocked()
    {
        if (s_handles.Count == 0)
        {
            s_activeRules = [];
            return;
        }

        List<VariantBootContext.DisabledModSystemRule> all = [];
        foreach (RuleHandle handle in s_handles)
        {
            all.AddRange(handle.Rules);
        }

        s_activeRules = [.. all];
    }

    private static void Remove(RuleHandle handle)
    {
        lock (s_lock)
        {
            s_handles.Remove(handle);
            RebuildSnapshotLocked();
        }
    }

    private sealed class RuleHandle(VariantBootContext.DisabledModSystemRule[] rules) : IDisposable
    {
        private int _disposed;

        public VariantBootContext.DisabledModSystemRule[] Rules { get; } = rules;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Remove(this);
            }
        }
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Instance = new();
        public void Dispose() { }
    }
}
