using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Zaldaryon.Pharos.Platform;

namespace Zaldaryon.Pharos.Mods;

/// <summary>
/// What one <see cref="ModLoader"/> did while it loaded and ran its mods. The observer fills it
/// through Harmony hooks, and <see cref="ModLoadReport"/> turns it into the public report.
/// </summary>
internal sealed class ModLoadTrace
{
    public EnumAppSide Side { get; set; } = EnumAppSide.Universal;
    public List<ModContainer> Containers { get; } = [];
    public List<ModSystem> InstantiatedSystems { get; } = [];
    public List<string> MissingDependencies { get; } = [];
    public List<SystemRunTrace> RunLog { get; } = [];
    public List<PhaseRunTrace> Phases { get; } = [];
    public List<PatchAttempt> Patches { get; } = [];
    public List<RegistryRegistrationTrace> Registrations { get; } = [];
    public List<CompatibilityCopy> Compatibility { get; } = [];
    public List<string> Notes { get; } = [];
    public int NextSequence { get; set; }
    public int NextPatchSequence { get; set; }
    public int NextRegistrationSequence { get; set; }
}

internal sealed record SystemRunTrace(
    int Sequence,
    ModSystem System,
    ModRunPhase Phase,
    double ElapsedMs,
    bool Succeeded);

internal sealed record PhaseRunTrace(ModRunPhase Phase, double ElapsedMs);

internal sealed record PatchAttempt(
    string Source,
    int Index,
    string Op,
    string? Target,
    string? Path,
    string? Side,
    PatchOutcome Outcome,
    string? Detail,
    int Sequence);

internal sealed record RegistryRegistrationTrace(
    string Kind,
    string Code,
    string? ModId,
    EnumAppSide Side,
    int Sequence);

internal sealed record CompatibilityCopy(
    string Path,
    string TargetMod,
    string ProviderMod,
    bool Replaced);

internal readonly record struct PatchCounters(int Applied, int NotFound, int Errors);

internal readonly record struct PatchMeta(
    string Op,
    string? Target,
    string? Path,
    string? Side);

/// <summary>
/// Installs the mod loading hooks once per process. They are no-ops until a loader has a trace, so
/// a client, a server, and a restarted host can share them. Call <see cref="Install"/> before the
/// first <c>ModLoader.LoadMods</c>.
/// </summary>
internal static class ModLoadObserver
{
    private static readonly object s_lock = new();
    private static readonly Harmony s_harmony = new("zaldaryon.pharos.mod-load");
    private static readonly Dictionary<MethodBase, string> s_registryHooks = [];
    private static readonly HashSet<Assembly> s_scannedRegistryAssemblies = [];
    private static readonly List<string> s_registryHookFailures = [];
    private static readonly List<string> s_extendedNotes = [];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModLoader, ModLoadTrace> s_traces = new();
    internal static event Action<ModLoadTrace, SystemRunTrace>? SystemPhaseCompleted;
    private static bool s_installed;
    private static bool s_extended;
    private static FieldInfo? s_jsonPatchFile;
    private static FieldInfo? s_jsonPatchPath;
    private static FieldInfo? s_jsonPatchOp;
    private static FieldInfo? s_jsonPatchSide;

    [ThreadStatic]
    private static ModLoadTrace? t_trace;

    [ThreadStatic]
    private static ModSystem? t_system;

    /// <summary>Patches the mod loader, once. Safe to call from every boot.</summary>
    public static void Install()
    {
        lock (s_lock)
        {
            if (s_installed) return;
            s_installed = true;

            MethodInfo? loadMods = AccessTools.Method(
                typeof(ModLoader),
                nameof(ModLoader.LoadMods),
                [typeof(List<ModContainer>), typeof(IEnumerable<string>)]);
            MethodInfo? loadModInfos = AccessTools.Method(typeof(ModLoader), nameof(ModLoader.LoadModInfos));
            MethodInfo? tryRun = AccessTools.Method(typeof(ModLoader), "TryRunModPhase");
            MethodInfo? runPhase = AccessTools.Method(
                typeof(ModLoader),
                nameof(ModLoader.RunModPhase),
                [typeof(List<ModSystem>).MakeByRefType(), typeof(ModRunPhase)]);

            if (loadMods == null || loadModInfos == null || tryRun == null || runPhase == null)
            {
                throw new MissingMethodException(
                    "This Vintage Story build does not expose ModLoader.LoadMods, TryRunModPhase and RunModPhase.");
            }

            s_harmony.Patch(
                loadModInfos,
                postfix: new HarmonyMethod(typeof(ModLoadObserver), nameof(AfterLoadModInfos)));
            s_harmony.Patch(loadMods, postfix: new HarmonyMethod(typeof(ModLoadObserver), nameof(AfterLoadMods)));
            s_harmony.Patch(
                tryRun,
                prefix: new HarmonyMethod(typeof(ModLoadObserver), nameof(BeforeTryRun)),
                postfix: new HarmonyMethod(typeof(ModLoadObserver), nameof(AfterTryRun)),
                finalizer: new HarmonyMethod(typeof(ModLoadObserver), nameof(FinallyTryRun)));
            s_harmony.Patch(
                runPhase,
                prefix: new HarmonyMethod(typeof(ModLoadObserver), nameof(BeforeRunPhase)),
                postfix: new HarmonyMethod(typeof(ModLoadObserver), nameof(AfterRunPhase)),
                finalizer: new HarmonyMethod(typeof(ModLoadObserver), nameof(FinallyRunPhase)));
        }
    }

    /// <summary>The trace for a loaded mod loader, or null when the loader never loaded mods.</summary>
    public static ModLoadTrace? TraceOf(IModLoader? loader) =>
        loader is ModLoader concrete && s_traces.TryGetValue(concrete, out ModLoadTrace? trace) ? trace : null;

    private static ModLoadTrace TraceFor(ModLoader loader)
    {
        if (!s_traces.TryGetValue(loader, out ModLoadTrace? trace))
        {
            trace = new ModLoadTrace();
            s_traces.Add(loader, trace);
        }

        return trace;
    }

    private static void AfterLoadModInfos(ModLoader __instance, List<ModContainer> __result)
    {
        ModLoadTrace trace = TraceFor(__instance);
        trace.Containers.Clear();
        trace.Containers.AddRange(__result);
        foreach (ModContainer mod in __result)
        {
            string? modId = mod.Info?.ModID;
            if (!string.IsNullOrWhiteSpace(modId))
                ModSandboxGuard.RegisterMod(mod.Assembly, modId);
        }
    }

    private static void AfterLoadMods(ModLoader __instance, List<ModContainer> mods)
    {
        ModLoadTrace trace = TraceFor(__instance);
        trace.Side = ReadSide(__instance);
        foreach (ModContainer mod in mods)
        {
            if (!trace.Containers.Any(existing => ReferenceEquals(existing, mod)))
            {
                trace.Containers.Add(mod);
            }
            string? modId = mod.Info?.ModID;
            if (!string.IsNullOrWhiteSpace(modId))
            {
                ModSandboxGuard.RegisterMod(mod.Assembly, modId);
                foreach (ModSystem system in mod.Systems)
                    ModSandboxGuard.RegisterMod(system.GetType().Assembly, modId);
            }
        }

        trace.InstantiatedSystems.Clear();
        trace.InstantiatedSystems.AddRange(__instance.Systems);
        trace.MissingDependencies.Clear();
        trace.MissingDependencies.AddRange(__instance.MissingDependencies);
        try
        {
            InstallExtendedHooks(trace);
        }
        catch (Exception exception)
        {
            AddExtendedNote(trace, $"Registry conflict inspection is incomplete: hook discovery failed ({exception.GetType().Name}).");
        }
    }

    private static EnumAppSide ReadSide(ModLoader loader)
    {
        FieldInfo? side = AccessTools.Field(typeof(ModLoader), "side");
        if (side?.GetValue(loader) is EnumAppSide sideValue) return sideValue;
        FieldInfo? api = AccessTools.Field(typeof(ModLoader), "api");
        if (api?.GetValue(loader) is ICoreAPI core) return core.Side;
        return EnumAppSide.Universal;
    }

    private static void InstallExtendedHooks(ModLoadTrace trace)
    {
        lock (s_lock) InstallExtendedHooksLocked(trace);
    }

    private static void InstallExtendedHooksLocked(ModLoadTrace trace)
    {
        if (s_extended)
        {
            trace.Notes.AddRange(s_extendedNotes);
            InstallRegistryHooks(trace);
            return;
        }
        s_extended = true;

        Type? patchLoader = AccessTools.TypeByName("Vintagestory.ServerMods.NoObf.ModJsonPatchLoader");
        MethodInfo? applyPatch = patchLoader == null ? null : AccessTools.Method(patchLoader, "ApplyPatch");
        MethodInfo? processPatch = patchLoader == null ? null : AccessTools.Method(patchLoader, "ProcessSinglePatch");
        Type? patchType = AccessTools.TypeByName("Vintagestory.ServerMods.NoObf.JsonPatch");
        if (applyPatch == null || patchType == null)
        {
            AddExtendedNote(trace, "JSON patch inspection is unavailable: the game's ModJsonPatchLoader was not loaded.");
        }
        else
        {
            s_jsonPatchFile = AccessTools.Field(patchType, "File");
            s_jsonPatchPath = AccessTools.Field(patchType, "Path");
            s_jsonPatchOp = AccessTools.Field(patchType, "Op");
            s_jsonPatchSide = AccessTools.Field(patchType, "Side");
            if (s_jsonPatchFile == null || s_jsonPatchPath == null || s_jsonPatchOp == null || s_jsonPatchSide == null)
                AddExtendedNote(trace, "JSON patch inspection is incomplete: patch metadata fields were unavailable.");
            try
            {
                s_harmony.Patch(
                    applyPatch,
                    prefix: new HarmonyMethod(typeof(ModLoadObserver), nameof(BeforeApplyPatch)),
                    postfix: new HarmonyMethod(typeof(ModLoadObserver), nameof(AfterApplyPatch)));
            }
            catch (Exception exception)
            {
                AddExtendedNote(trace, $"JSON patch inspection is unavailable: could not hook ApplyPatch ({exception.GetType().Name}).");
            }
            if (processPatch == null)
                AddExtendedNote(trace, "JSON patch inspection is incomplete: ProcessSinglePatch was not found.");
            else
            {
                try
                {
                    s_harmony.Patch(
                        processPatch,
                        prefix: new HarmonyMethod(typeof(ModLoadObserver), nameof(BeforeProcessPatch)),
                        postfix: new HarmonyMethod(typeof(ModLoadObserver), nameof(AfterProcessPatch)));
                }
                catch (Exception exception)
                {
                    AddExtendedNote(trace, $"JSON patch inspection is incomplete: could not hook ProcessSinglePatch ({exception.GetType().Name}).");
                }
            }
        }

        Type? compatibility = AccessTools.TypeByName("Vintagestory.ServerMods.ModCompatiblityUtil");
        MethodInfo? compatibilityAssets = compatibility == null ? null : AccessTools.Method(compatibility, "AssetsLoaded");
        if (compatibilityAssets == null)
        {
            AddExtendedNote(trace, "Compatibility asset inspection is unavailable: ModCompatiblityUtil was not loaded.");
        }
        else
        {
            try
            {
                s_harmony.Patch(
                    compatibilityAssets,
                    prefix: new HarmonyMethod(typeof(ModLoadObserver), nameof(BeforeCompatibilityAssets)));
            }
            catch (Exception exception)
            {
                AddExtendedNote(trace, $"Compatibility asset inspection is unavailable: could not hook AssetsLoaded ({exception.GetType().Name}).");
            }
        }

        InstallRegistryHooks(trace);
    }

    private static void AddExtendedNote(ModLoadTrace trace, string note)
    {
        lock (s_lock)
        {
            if (!s_extendedNotes.Contains(note, StringComparer.Ordinal)) s_extendedNotes.Add(note);
            if (!trace.Notes.Contains(note, StringComparer.Ordinal)) trace.Notes.Add(note);
        }
    }

    private static void BeforeRunPhase(ModLoader __instance, ModRunPhase __1, out RunPhaseState __state)
    {
        ModLoadTrace trace = TraceFor(__instance);
        __state = new RunPhaseState(t_trace, trace, Stopwatch.GetTimestamp(), __1);
        t_trace = trace;
    }

    private static void AfterRunPhase(RunPhaseState __state)
    {
        ModLoadTrace trace = __state.Trace;
        double elapsed = (Stopwatch.GetTimestamp() - __state.Started) * 1000.0 / Stopwatch.Frequency;
        trace.Phases.Add(new PhaseRunTrace(__state.Phase, elapsed));
        t_trace = __state.Previous;
    }

    private static Exception? FinallyRunPhase(Exception? __exception, RunPhaseState __state)
    {
        t_trace = __state.Previous;
        return __exception;
    }

    private static void BeforeTryRun(ModSystem __1, ModRunPhase __3, out TryRunState __state)
    {
        __state = new TryRunState(Stopwatch.GetTimestamp(), t_system);
        t_system = __1;
    }

    private static void AfterTryRun(ModSystem __1, ModRunPhase __3, bool __result, TryRunState __state)
    {
        ModLoadTrace? trace = t_trace;
        if (trace == null) return;
        double elapsed = (Stopwatch.GetTimestamp() - __state.Started) * 1000.0 / Stopwatch.Frequency;
        SystemRunTrace run = new(trace.NextSequence++, __1, __3, elapsed, __result);
        trace.RunLog.Add(run);
        try
        {
            SystemPhaseCompleted?.Invoke(trace, run);
        }
        catch (Exception exception)
        {
            trace.Notes.Add($"A lifecycle observer failed while recording mod system phase {__3}: {exception.GetType().Name}.");
        }
    }

    private static Exception? FinallyTryRun(Exception? __exception, TryRunState __state)
    {
        t_system = __state.Previous;
        return __exception;
    }

    private static void BeforeApplyPatch(
        int __0,
        AssetLocation __1,
        object? __2,
        ref int __3,
        ref int __4,
        ref int __5,
        out ApplyPatchState __state)
    {
        __state = new ApplyPatchState(
            new PatchCounters(__3, __4, __5),
            ReadPatchMeta(__2),
            __0,
            __1?.ToString() ?? "?",
            null,
            0);
    }

    private static void AfterApplyPatch(
        ref int __3,
        ref int __4,
        ref int __5,
        ApplyPatchState __state)
    {
        RecordPatchOutcome(__3, __4, __5, __state);
    }

    private static void BeforeProcessPatch(
        AssetLocation __0,
        object? __1,
        AssetLocation __2,
        int __3,
        ref int __4,
        ref int __5,
        ref int __6,
        out ApplyPatchState __state)
    {
        __state = new ApplyPatchState(
            new PatchCounters(__4, __5, __6),
            ReadPatchMeta(__1),
            __3,
            __2?.ToString() ?? "?",
            __0?.ToString(),
            t_trace?.Patches.Count ?? 0);
    }

    private static void AfterProcessPatch(
        ref int __4,
        ref int __5,
        ref int __6,
        ApplyPatchState __state)
    {
        ModLoadTrace? trace = t_trace;
        if (trace != null && trace.Patches.Count > __state.AttemptCount)
        {
            // A wildcard ProcessSinglePatch delegates to ApplyPatch once per target. Those
            // attempts are the per-target results; the outer call must not add a wildcard result.
            return;
        }

        RecordPatchOutcome(__4, __5, __6, __state);
    }

    private static void RecordPatchOutcome(int appliedNow, int notFoundNow, int errorsNow, ApplyPatchState state)
    {
        ModLoadTrace? trace = t_trace;
        if (trace == null) return;

        int applied = appliedNow - state.Before.Applied;
        int notFound = notFoundNow - state.Before.NotFound;
        int errors = errorsNow - state.Before.Errors;
        PatchOutcome? outcome = applied > 0 ? PatchOutcome.Applied
            : notFound > 0 ? PatchOutcome.NotFound
            : errors > 0 ? PatchOutcome.Error
            : null;
        if (outcome == null) return;

        PatchMeta meta = state.Meta;
        trace.Patches.Add(new PatchAttempt(
            state.Source,
            state.Index,
            meta.Op,
            state.Target ?? meta.Target,
            meta.Path,
            meta.Side,
            outcome.Value,
            null,
            trace.NextPatchSequence++));
    }

    private static void InstallRegistryHooks(ModLoadTrace trace)
    {
        trace.Notes.RemoveAll(note => note.StartsWith("Registry conflict inspection is incomplete:", StringComparison.Ordinal));
        (string Name, string Coverage)[] hooks = [
            ("RegisterBlock", "block"), ("RegisterItem", "item"), ("RegisterCraftingRecipe", "recipe-output"),
            ("RegisterEntityClass", "entity"),
            ("RegisterChannel", "channel-tcp"), ("RegisterUdpChannel", "channel-udp"),
        ];
        HashSet<string> available = s_registryHooks.Values.ToHashSet(StringComparer.Ordinal);
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!s_scannedRegistryAssemblies.Add(assembly)) continue;
            foreach (Type type in SafeTypes(assembly))
            {
                if (type.IsInterface || type.IsAbstract) continue;
                bool api = typeof(ICoreAPI).IsAssignableFrom(type)
                    || typeof(ICoreServerAPI).IsAssignableFrom(type)
                    || typeof(ICoreAPICommon).IsAssignableFrom(type)
                    || typeof(INetworkAPI).IsAssignableFrom(type);
                if (!api) continue;

                foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    (string Name, string Coverage) match = hooks.FirstOrDefault(item => method.Name.EndsWith(item.Name, StringComparison.Ordinal));
                    if (match.Name == null || !ValidRegistrationSignature(match.Name, method)) continue;
                    string hook = match.Name;
                    string coverage = match.Coverage;
                    if (s_registryHooks.ContainsKey(method))
                    {
                        available.Add(coverage);
                        continue;
                    }
                    try
                    {
                        s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(ModLoadObserver), RegistrationPrefix(hook)));
                        s_registryHooks.Add(method, coverage);
                        available.Add(coverage);
                    }
                    catch (Exception exception)
                    {
                        string note = $"Registry conflict inspection is incomplete: could not hook {type.FullName}.{method.Name} ({exception.GetType().Name}).";
                        if (!s_registryHookFailures.Contains(note, StringComparer.Ordinal)) s_registryHookFailures.Add(note);
                        trace.Notes.Add(note);
                    }
                }
            }
        }

        foreach (string note in s_registryHookFailures)
        {
            if (!trace.Notes.Contains(note, StringComparer.Ordinal)) trace.Notes.Add(note);
        }

        string[] expected = trace.Side == EnumAppSide.Client
            ? ["entity", "channel-tcp", "channel-udp"]
            : ["block", "item", "recipe-output", "entity", "channel-tcp", "channel-udp"];
        string[] missing = expected.Where(kind => !available.Contains(kind)).ToArray();
        if (missing.Length > 0)
            trace.Notes.Add($"Registry conflict inspection is incomplete: registration hooks unavailable for {string.Join(", ", missing)}.");
    }

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException exception) { return exception.Types.OfType<Type>(); }
        catch { return []; }
    }

    private static bool ValidRegistrationSignature(string hook, MethodInfo method)
    {
        ParameterInfo[] parameters = method.GetParameters();
        return hook switch
        {
            "RegisterBlock" => parameters is [{ ParameterType: var block }] && typeof(Block).IsAssignableFrom(block),
            "RegisterItem" => parameters is [{ ParameterType: var item }] && typeof(Item).IsAssignableFrom(item),
            "RegisterCraftingRecipe" => parameters is [{ ParameterType: var recipe }] && typeof(GridRecipe).IsAssignableFrom(recipe),
            "RegisterEntityClass" => parameters.Length == 2 && parameters[0].ParameterType == typeof(string) && parameters[1].ParameterType == typeof(EntityProperties),
            "RegisterChannel" or "RegisterUdpChannel" => parameters is [{ ParameterType: var channel }] && channel == typeof(string),
            _ => false,
        };
    }

    private static string RegistrationPrefix(string hook) => hook switch
    {
        "RegisterBlock" => nameof(BeforeRegisterBlock),
        "RegisterItem" => nameof(BeforeRegisterItem),
        "RegisterCraftingRecipe" => nameof(BeforeRegisterRecipe),
        "RegisterEntityClass" => nameof(BeforeRegisterEntityClass),
        "RegisterChannel" => nameof(BeforeRegisterTcpChannel),
        "RegisterUdpChannel" => nameof(BeforeRegisterUdpChannel),
        _ => throw new ArgumentOutOfRangeException(nameof(hook)),
    };

    private static void BeforeRegisterBlock(object __0) => RecordRegistration("block", ReadCode(__0), __0, codeDomainFirst: true);
    private static void BeforeRegisterItem(object __0) => RecordRegistration("item", ReadCode(__0), __0, codeDomainFirst: true);
    private static void BeforeRegisterRecipe(object __0) => RecordRegistration("recipe-output", ReadOutputCode(__0));
    private static void BeforeRegisterEntityClass(string __0, EntityProperties __1) =>
        RecordRegistration("entity", __1.Code?.ToString() ?? __0, codeDomainFirst: true);
    private static void BeforeRegisterTcpChannel(string __0) => RecordRegistration("channel-tcp", __0);
    private static void BeforeRegisterUdpChannel(string __0) => RecordRegistration("channel-udp", __0);

    private static string ReadCode(object value)
    {
        object? code = ReadObjectMember(value, "Code");
        return code?.ToString() ?? string.Empty;
    }

    private static string ReadOutputCode(object value)
    {
        object? output = ReadObjectMember(value, "Output");
        object? collectible = output == null ? null : ReadObjectMember(output, "Collectible");
        object? code = collectible == null ? null : ReadObjectMember(collectible, "Code");
        code ??= output == null ? null : ReadObjectMember(output, "Code");
        return code?.ToString() ?? string.Empty;
    }

    private static object? ReadObjectMember(object instance, string name)
    {
        Type type = instance.GetType();
        return AccessTools.Property(type, name)?.GetValue(instance) ?? AccessTools.Field(type, name)?.GetValue(instance);
    }

    private static void RecordRegistration(string kind, string? code, object? registeredObject = null, bool codeDomainFirst = false)
    {
        ModLoadTrace? trace = t_trace;
        if (trace == null || string.IsNullOrWhiteSpace(code)) return;
        string? assemblyModId = registeredObject == null ? null : ModIdOfAssembly(trace, registeredObject.GetType().Assembly);
        string? domainModId = codeDomainFirst ? ModIdOfCodeDomain(trace, code) : null;
        string? currentSystemModId = t_system?.Mod?.Info?.ModID;
        string? modId = assemblyModId ?? domainModId ?? currentSystemModId ?? ModIdOfCodeDomain(trace, code);
        trace.Registrations.Add(new RegistryRegistrationTrace(kind, code, modId, trace.Side, trace.NextRegistrationSequence++));
    }

    private static string? ModIdOfAssembly(ModLoadTrace trace, Assembly assembly)
    {
        foreach (ModContainer container in trace.Containers)
        {
            string? modId = container.Info?.ModID;
            if (string.IsNullOrWhiteSpace(modId)) continue;
            if (container.Assembly == assembly || container.Systems.Any(system => system.GetType().Assembly == assembly)) return modId;
        }
        return null;
    }

    private static string? ModIdOfCodeDomain(ModLoadTrace trace, string code)
    {
        int separator = code.IndexOf(':');
        if (separator <= 0) return null;
        string domain = code[..separator];
        return trace.Containers.Select(container => container.Info?.ModID)
            .FirstOrDefault(modId => modId?.Equals(domain, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static PatchMeta ReadPatchMeta(object? patch)
    {
        if (patch == null) return new PatchMeta("?", null, null, null);
        string op = s_jsonPatchOp?.GetValue(patch)?.ToString() ?? "?";
        string? target = (s_jsonPatchFile?.GetValue(patch) as AssetLocation)?.ToString();
        string? path = s_jsonPatchPath?.GetValue(patch) as string;
        object? sideValue = s_jsonPatchSide?.GetValue(patch);
        string? side = sideValue?.ToString();
        return new PatchMeta(op, target, path, side);
    }

    private static void BeforeCompatibilityAssets(ICoreAPI api)
    {
        ModLoadTrace? trace = t_trace;
        if (trace == null) return;

        foreach (Mod mod in api.ModLoader.Mods)
        {
            string? modId = mod.Info?.ModID;
            if (string.IsNullOrWhiteSpace(modId)) continue;

            string prefix = "compatibility/" + modId + "/";
            foreach (IAsset asset in api.Assets.GetManyInCategory("compatibility", modId + "/", null, true))
            {
                string path = asset.Location.Path;
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string targetPath = path[prefix.Length..];
                AssetLocation target = new(modId, targetPath);
                trace.Compatibility.Add(new CompatibilityCopy(
                    target.ToString(),
                    modId,
                    asset.Location.Domain,
                    api.Assets.AllAssets.ContainsKey(target)));
            }
        }
    }

    private readonly record struct RunPhaseState(
        ModLoadTrace? Previous,
        ModLoadTrace Trace,
        long Started,
        ModRunPhase Phase);

    private readonly record struct TryRunState(long Started, ModSystem? Previous);

    private readonly record struct ApplyPatchState(
        PatchCounters Before,
        PatchMeta Meta,
        int Index,
        string Source,
        string? Target,
        int AttemptCount);
}
