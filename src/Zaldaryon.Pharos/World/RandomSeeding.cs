using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Util;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.World;

/// <summary>The stream each generator gets from a test's seed.</summary>
internal static class RandomStreams
{
    /// <summary>
    /// The seed of the generator <paramref name="key"/> names, from the test's seed: SplitMix64
    /// over the seed and the key's hash, so two generators never share a stream and one drawing
    /// more never shifts another.
    /// </summary>
    public static int Mix(int seed, string key)
    {
        ulong z = ((ulong)(uint)seed * 0x9E3779B97F4A7C15UL) ^ SeededAttribute.Fnv64(key);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (int)(z ^ (z >> 32));
    }

    /// <summary>The key of a per-thread stream: the generator's, then the thread's name.</summary>
    public static string PerThread(string key) => key + "@" + (Thread.CurrentThread.Name ?? "unnamed");
}

/// <summary>
/// Re-seeds a <see cref="Random"/> where it is, by giving it the state of a new generator with
/// the seed: every holder of the instance sees the seeded stream, and putting the old state back
/// undoes it.
/// </summary>
internal static class RandomReseeder
{
    private static readonly FieldInfo? s_impl = typeof(Random).GetField("_impl", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly ConstructorInfo? s_derivedImpl = typeof(Random).GetNestedType("CompatDerivedImpl", BindingFlags.NonPublic)
        ?.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, [typeof(Random), typeof(int)]);

    private static readonly string[] s_drawMethods = ["Next", "NextDouble", "Sample", "NextBytes", "NextInt64", "NextSingle"];

    /// <summary>Whether this runtime's <see cref="Random"/> can be re-seeded in place.</summary>
    public static bool Available => s_impl != null && s_derivedImpl != null;

    /// <summary>
    /// Gives <paramref name="random"/> the stream of <paramref name="seed"/> and returns its old
    /// state, or null when this runtime does not allow it.
    /// </summary>
    public static object? Reseed(Random random, int seed)
    {
        if (!Available) return null;
        try
        {
            object? impl = random.GetType() == typeof(Random)
                ? s_impl!.GetValue(new Random(seed))
                : s_derivedImpl!.Invoke([random, seed]);
            if (impl == null) return null;
            object? old = s_impl!.GetValue(random);
            s_impl.SetValue(random, impl);
            return old;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Puts back the state <see cref="Reseed"/> returned.</summary>
    public static void Put(Random random, object state) => s_impl?.SetValue(random, state);

    /// <summary>
    /// For a subclass that draws in methods of its own, which may keep state the seed does not
    /// reach, the note that says so; null otherwise.
    /// </summary>
    public static string? OverrideNote(Type type)
    {
        if (type == typeof(Random) || type == typeof(ThreadSafeRandom)) return null;
        string[] overridden = [.. type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => s_drawMethods.Contains(m.Name) && m.DeclaringType != typeof(Random) && m.GetBaseDefinition().DeclaringType == typeof(Random))
            .Select(m => m.Name)
            .Distinct()];
        return overridden.Length == 0 ? null : $"{type.Name} overrides {string.Join(", ", overridden)}: state of its own may not follow the seed";
    }
}

/// <summary>What one seeding did and how to undo it.</summary>
internal sealed class SeedingLog
{
    private readonly object _lock = new();
    private readonly List<Action> _undo = [];
    private readonly List<Action> _undoOnThread = [];
    private readonly Dictionary<(string Member, string How), (int Count, string? Note)> _seeded = [];
    private readonly List<UnseededRandom> _failed = [];

    /// <summary>Records an undo: <paramref name="onThread"/> when it must run on the side's game thread.</summary>
    public void Undo(Action undo, bool onThread = false)
    {
        lock (_lock) (onThread ? _undoOnThread : _undo).Add(undo);
    }

    public void Seeded(string member, string how, string? note)
    {
        lock (_lock)
        {
            _seeded.TryGetValue((member, how), out (int Count, string? Note) entry);
            _seeded[(member, how)] = (entry.Count + 1, entry.Note ?? note);
        }
    }

    public void Failed(UnseededRandom unseeded)
    {
        lock (_lock)
        {
            if (!_failed.Contains(unseeded)) _failed.Add(unseeded);
        }
    }

    public IReadOnlyList<SeededRandom> SeededList()
    {
        lock (_lock) return [.. _seeded.Select(e => new SeededRandom(e.Key.Member, e.Key.How, e.Value.Count, e.Value.Note)).OrderBy(s => s.Member, StringComparer.Ordinal)];
    }

    public IReadOnlyList<UnseededRandom> FailedList()
    {
        lock (_lock) return [.. _failed];
    }

    /// <summary>Takes the undos, newest first: those that run anywhere, then those for the game thread.</summary>
    public (Action[] Anywhere, Action[] OnThread) TakeUndo()
    {
        lock (_lock)
        {
            Action[] anywhere = [.. Enumerable.Reverse(_undo)];
            Action[] onThread = [.. Enumerable.Reverse(_undoOnThread)];
            _undo.Clear();
            _undoOnThread.Clear();
            return (anywhere, onThread);
        }
    }

    /// <summary>Runs every undo that runs anywhere, here, and returns the ones for the game thread.</summary>
    public Action[] UndoHere()
    {
        (Action[] anywhere, Action[] onThread) = TakeUndo();
        List<Exception> errors = [];
        foreach (Action undo in anywhere)
        {
            try
            {
                undo();
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        if (errors.Count > 0) throw new AggregateException("Pharos could not put back every random generator.", errors);
        return onThread;
    }
}

/// <summary>Seeds the fields that hold random generators.</summary>
internal static class RandomFields
{
    /// <summary>
    /// Seeds the generator <paramref name="field"/> holds on <paramref name="target"/> (null for a
    /// static) with the stream of <paramref name="key"/>. <paramref name="fillNull"/> sets a null
    /// <c>[ThreadStatic]</c> field to a seeded generator, on the calling thread.
    /// </summary>
    public static void Seed(FieldInfo field, object? target, string key, int seed, SeedingLog log, bool fillNull = false)
    {
        string member = RandomCode.Member(field);
        Assembly assembly = field.DeclaringType?.Assembly ?? typeof(RandomFields).Assembly;
        bool threadStatic = field.IsStatic && field.IsDefined(typeof(ThreadStaticAttribute));
        object? value;
        try
        {
            value = field.GetValue(target);
        }
        catch (Exception ex)
        {
            log.Failed(new UnseededRandom(member, $"could not be read: {ex.GetType().Name}", assembly));
            return;
        }

        if (field.FieldType == typeof(ThreadLocal<Random>))
        {
            if (field.IsStatic && field.IsInitOnly)
            {
                log.Failed(new UnseededRandom(member, "a static readonly ThreadLocal<Random>, which cannot be replaced", assembly));
                return;
            }

            // Never disposed: the game's other threads may still be inside Value when the original
            // is put back. The finalizer collects it.
            ThreadLocal<Random> perThread = new(() => new Random(RandomStreams.Mix(seed, RandomStreams.PerThread(key))));
            field.SetValue(target, perThread);
            log.Undo(() => field.SetValue(target, value));
            log.Seeded(member, "per thread", null);
            return;
        }

        int streamSeed = RandomStreams.Mix(seed, key);
        if (value is Random random)
        {
            if (RandomReseeder.Reseed(random, streamSeed) is { } old)
            {
                if (threadStatic)
                {
                    Thread owner = Thread.CurrentThread;
                    log.Undo(() => RandomSeeding.UndoOnThread(owner, () => RandomReseeder.Put(random, old)), onThread: true);
                }
                else
                {
                    log.Undo(() => RandomReseeder.Put(random, old));
                }

                log.Seeded(member, threadStatic ? "in place, on the game thread" : "in place", RandomReseeder.OverrideNote(random.GetType()));
                return;
            }

            // The runtime does not allow it: a new generator of the same type, if the field can take one.
            if (field.IsStatic && field.IsInitOnly)
            {
                log.Failed(new UnseededRandom(member, "a static readonly field, and this runtime's Random cannot be re-seeded in place", assembly));
                return;
            }

            if (Create(random.GetType(), streamSeed) is not { } replacement)
            {
                log.Failed(new UnseededRandom(member, $"{random.GetType().Name} has no constructor that takes a seed", assembly));
                return;
            }

            field.SetValue(target, replacement);
            if (threadStatic)
            {
                Thread owner = Thread.CurrentThread;
                log.Undo(() => RandomSeeding.UndoOnThread(owner, () => field.SetValue(target, value)), onThread: true);
            }
            else
            {
                log.Undo(() => field.SetValue(target, value));
            }

            log.Seeded(member, "replaced", RandomReseeder.OverrideNote(random.GetType()));
            return;
        }

        if (value == null && threadStatic && fillNull)
        {
            if (Create(field.FieldType, streamSeed) is not { } created)
            {
                log.Failed(new UnseededRandom(member, $"{field.FieldType.Name} has no constructor that takes a seed", assembly));
                return;
            }

            field.SetValue(null, created);
            Thread owner = Thread.CurrentThread;
            log.Undo(() => RandomSeeding.UndoOnThread(owner, () => field.SetValue(null, null)), onThread: true);
            log.Seeded(member, "set, on the game thread", null);
        }
    }

    /// <summary>Seeds every random instance field of <paramref name="target"/>, each under <paramref name="key"/> and its name.</summary>
    public static void SeedObject(object target, string key, int seed, SeedingLog log)
    {
        foreach (FieldInfo field in RandomCode.InstanceFields(target.GetType()))
        {
            Seed(field, target, $"{key}:{RandomCode.Member(field)}", seed, log);
        }
    }

    private static Random? Create(Type type, int seed)
    {
        if (type == typeof(Random)) return new Random(seed);
        if (type.IsAbstract || type.GetConstructor([typeof(int)]) is not { } ctor) return null;
        return (Random)ctor.Invoke([seed]);
    }
}

/// <summary>
/// The process-wide static generators, seeded for one owner at a time: client and server share
/// them in one process, so whoever seeded them last owns them, and only the owner, or the
/// scenario's teardown, puts them back.
/// </summary>
internal static class StaticRandomSeeding
{
    private static readonly object s_lock = new();
    private static object? s_owner;
    private static SeedingLog? s_log;
    private static int? s_seed;

    /// <summary>Who seeded the static generators, or null while the game's own run.</summary>
    public static object? Owner
    {
        get
        {
            lock (s_lock) return s_owner;
        }
    }

    /// <summary>The seed of the static generators, or null.</summary>
    public static int? Seed
    {
        get
        {
            lock (s_lock) return s_seed;
        }
    }

    /// <summary>What the static seeding did, or null.</summary>
    public static SeedingLog? Log
    {
        get
        {
            lock (s_lock) return s_log;
        }
    }

    /// <summary>Seeds the static generators of <paramref name="assemblies"/> for <paramref name="owner"/>, undoing an earlier seeding first.</summary>
    public static void SeedFor(object owner, int seed, IEnumerable<Assembly> assemblies)
    {
        List<RandomCode.StaticFieldSet> sets = [.. assemblies.Distinct().Select(RandomCode.StaticFields)];
        SeedFields(owner, seed, sets.SelectMany(f => f.Shared), sets.SelectMany(f => f.Unseedable));
    }

    /// <summary>Seeds <paramref name="fields"/>, static fields with one value for the process, for <paramref name="owner"/>.</summary>
    internal static void SeedFields(object owner, int seed, IEnumerable<FieldInfo> fields, IEnumerable<UnseededRandom>? unseedable = null)
    {
        lock (s_lock)
        {
            RestoreLocked();
            SeedingLog log = new();
            foreach (FieldInfo field in fields.Distinct())
            {
                RandomFields.Seed(field, null, "static:" + RandomCode.Member(field), seed, log);
            }

            foreach (UnseededRandom unseeded in unseedable ?? []) log.Failed(unseeded);
            s_owner = owner;
            s_log = log;
            s_seed = seed;
        }
    }

    /// <summary>Puts the static generators back if <paramref name="owner"/> seeded them.</summary>
    public static void Release(object owner)
    {
        lock (s_lock)
        {
            if (ReferenceEquals(s_owner, owner)) RestoreLocked();
        }
    }

    /// <summary>Puts the static generators back, whoever seeded them.</summary>
    public static void RestoreAll()
    {
        lock (s_lock) RestoreLocked();
    }

    private static void RestoreLocked()
    {
        SeedingLog? log = s_log;
        s_owner = null;
        s_log = null;
        s_seed = null;
        log?.UndoHere();
    }
}

/// <summary>
/// The seeding of one side while it is active: seeds the entities and block entities the side
/// makes after <see cref="GameRandom.Seed"/>, each keyed by what it is and where, and how many of
/// it came before in this seeding, never by its entity id, which depends on the tests before.
/// </summary>
internal sealed class SideSeeding(string side, int seed, SeedingLog log)
{
    private readonly Dictionary<string, int> _counts = [];
    private readonly ThreadLocal<Dictionary<string, int>> _randomCounts = new(static () => []);
    private readonly ThreadLocal<HashSet<FieldInfo>> _threadStaticSeeded = new(static () => []);
    private readonly ConditionalWeakTable<object, HashSet<FieldInfo>> _seededObjectFields = [];
    private readonly ConditionalWeakTable<object, Lazy<string>> _randomObjectKeys = [];

    // What this seeding already seeded: a block entity whose Initialize runs again, as some do, keeps its stream.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _seen = [];

    private bool FirstTime(object target)
    {
        lock (_seen) return _seen.TryAdd(target, target);
    }

    public string Side { get; } = side;
    public int SeedValue { get; } = seed;
    public SeedingLog Log { get; } = log;
    public int? OwnerThreadId { get; private set; }

    public void SetOwnerThread()
    {
        OwnerThreadId = Environment.CurrentManagedThreadId;
        RandomSeeding.AssociateCurrentThread(this);
    }

    private string Next(string key)
    {
        lock (_counts)
        {
            _counts.TryGetValue(key, out int count);
            _counts[key] = count + 1;
            return $"{key}#{count}";
        }
    }

    /// <summary>A deterministic, per-thread stream key for local Random instances created by vanilla code.</summary>
    public string NextRandomStream(string member)
    {
        Dictionary<string, int> counts = _randomCounts.Value!;
        string thread = Thread.CurrentThread.Name ?? "unnamed";
        string key = $"{member}@{thread}";
        counts.TryGetValue(key, out int count);
        counts[key] = count + 1;
        return $"code:{key}#{count}";
    }

    /// <summary>Seeds a thread-static field once on the current accessing thread.</summary>
    public void SeedThreadStatic(FieldInfo field)
    {
        if (!_threadStaticSeeded.Value!.Add(field)) return;
        RandomFields.Seed(field, null, RandomStreams.PerThread("static:" + RandomCode.Member(field)), seed, log, fillNull: true);
    }

    /// <summary>Seeds an instance field once on the first method that can read or write it.</summary>
    public void SeedInstanceField(object target, FieldInfo field)
    {
        HashSet<FieldInfo> fields = _seededObjectFields.GetValue(target, static _ => []);
        lock (fields)
        {
            if (fields.Contains(field)) return;
            object? value = field.GetValue(target);
            if (value is not Random && value is not ThreadLocal<Random>) return;
            RandomFields.Seed(field, target, $"{RandomObjectKey(target)}:{RandomCode.Member(field)}", seed, log);
            fields.Add(field);
        }
    }

    /// <summary>Seeds the random fields on an object once for this active seed.</summary>
    public void SeedObject(object target, string key)
    {
        key = RandomObjectKey(target, key);
        RandomSeeding.AssociateObjectSide(target, this);
        HashSet<FieldInfo> seeded = _seededObjectFields.GetValue(target, static _ => []);
        foreach (FieldInfo field in RandomCode.InstanceFields(target.GetType()))
        {
            lock (seeded)
            {
                if (seeded.Add(field)) RandomFields.Seed(field, target, $"{key}:{RandomCode.Member(field)}", seed, log);
            }
        }
    }

    private string RandomObjectKey(object target) => RandomObjectKey(target, initialKey: null);

    private string RandomObjectKey(object target, string? initialKey) => _randomObjectKeys.GetValue(target, value =>
        new Lazy<string>(() => initialKey ?? Next($"{Side}:instance:{value.GetType().FullName}"), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    public void SeedEntity(Entity entity)
    {
        if (!FirstTime(entity)) return;
        string key = Next($"{Side}:entity:{entity.Code}");
        SeedObject(entity, key);
        if (entity.SidedProperties?.Behaviors is { } behaviors)
        {
            for (int i = 0; i < behaviors.Count; i++)
            {
                if (behaviors[i] is { } behavior) SeedObject(behavior, $"{key}/{i}");
            }
        }
    }

    public void SeedBlockEntity(BlockEntity blockEntity)
    {
        if (!FirstTime(blockEntity)) return;
        string key = Next($"{Side}:be:{blockEntity.Block?.Code}@{blockEntity.Pos?.X},{blockEntity.Pos?.Y},{blockEntity.Pos?.Z}");
        SeedObject(blockEntity, key);
        if (blockEntity.Behaviors is { } behaviors)
        {
            for (int i = 0; i < behaviors.Count; i++)
            {
                if (behaviors[i] is { } behavior) SeedObject(behavior, $"{key}/{i}");
            }
        }
    }
}

/// <summary>
/// Seeds the game's random generators: the hooks that seed objects made during a test, and the
/// scenario-level seeding the scenario base classes use.
/// </summary>
internal static class RandomSeeding
{
    private const string HarmonyId = "zaldaryon.pharos.random";
    private static readonly Harmony s_harmony = new(HarmonyId);
    private static readonly object s_patchLock = new();
    private static readonly HashSet<MethodBase> s_patched = [];
    private static readonly HashSet<MethodBase> s_randomCreationAttempts = [];
    private static readonly HashSet<MethodBase> s_randomCreationPatched = [];
    private static readonly HashSet<MethodBase> s_threadStaticAttempts = [];
    private static readonly HashSet<MethodBase> s_threadStaticPatched = [];
    private static readonly Dictionary<FieldInfo, HashSet<MethodBase>> s_threadStaticAccessors = [];
    private static readonly ConcurrentDictionary<MethodBase, FieldInfo[]> s_threadStaticFieldsByMethod = new();
    private static readonly HashSet<MethodBase> s_instanceAccessAttempts = [];
    private static readonly HashSet<MethodBase> s_instanceAccessPatched = [];
    private static readonly Dictionary<FieldInfo, HashSet<MethodBase>> s_instanceFieldAccessors = [];
    private static readonly ConcurrentDictionary<MethodBase, FieldInfo[]> s_instanceFieldsByMethod = new();
    private static readonly ConditionalWeakTable<Thread, System.Collections.Concurrent.ConcurrentQueue<Action>> s_threadRestores = [];
    private static readonly ConditionalWeakTable<object, SideSeeding> s_objectSides = [];
    private static readonly AsyncLocal<WeakReference<SideSeeding>?> s_threadSide = new();
    private static readonly List<UnseededRandom> s_patchFailures = [];

    private static volatile SideSeeding? s_server;
    private static volatile SideSeeding? s_client;

    internal static void AssociateObjectSide(object target, SideSeeding seeding)
    {
        lock (s_patchLock)
        {
            s_objectSides.Remove(target);
            s_objectSides.Add(target, seeding);
        }
    }

    internal static void AssociateCurrentThread(SideSeeding seeding) => s_threadSide.Value = new WeakReference<SideSeeding>(seeding);

    /// <summary>
    /// The output notes of the scenario test running now, captured on the test's flow when its
    /// body starts: a reseed from inside <c>RunOnGameThread</c> still reaches them.
    /// </summary>
    internal static volatile IsolationLog.Notes? Notes;

    /// <summary>The active seeded scenario's client seed, when one is running.</summary>
    internal static int? ActiveClientSeed => s_client?.SeedValue;

    /// <summary>The initializers Pharos could not patch.</summary>
    public static IReadOnlyList<UnseededRandom> PatchFailures
    {
        get
        {
            lock (s_patchLock) return [.. s_patchFailures];
        }
    }

    /// <summary>Makes <paramref name="seeding"/> seed what its side makes from now on, or stops it (null).</summary>
    public static void Activate(EnumAppSide side, SideSeeding? seeding)
    {
        if (side == EnumAppSide.Server) s_server = seeding;
        else s_client = seeding;
    }

    /// <summary>
    /// Patches the methods of <paramref name="assemblies"/> that initialize block entities and
    /// entities, once each, so what they make during a seeded test is seeded. Hosts call it when
    /// they boot, before the world ticks; a seeding calls it again for mods loaded since.
    /// </summary>
    public static void Hook(IEnumerable<Assembly> assemblies, IEnumerable<Assembly>? deterministicRandomAssemblies = null)
    {
        HashSet<Assembly> deterministic = [.. deterministicRandomAssemblies ?? []];
        lock (s_patchLock)
        {
            foreach (Assembly assembly in assemblies.Distinct())
            {
                RandomCode.Facts facts = RandomCode.FactsOf(assembly);
                foreach (RandomCode.ThreadStaticAccessSite site in facts.ThreadStaticAccesses)
                {
                    if (!s_threadStaticAccessors.TryGetValue(site.Field, out HashSet<MethodBase>? accessors))
                    {
                        accessors = [];
                        s_threadStaticAccessors.Add(site.Field, accessors);
                    }

                    accessors.Add(site.Method);
                }

                foreach (IGrouping<MethodBase, RandomCode.ThreadStaticAccessSite> group in facts.ThreadStaticAccesses.GroupBy(site => site.Method))
                {
                    s_threadStaticFieldsByMethod.TryAdd(group.Key, [.. group.Select(site => site.Field).Distinct()]);
                }

                foreach (RandomCode.InstanceRandomAccessSite site in facts.InstanceRandomAccesses)
                {
                    if (!s_instanceFieldAccessors.TryGetValue(site.Field, out HashSet<MethodBase>? accessors))
                    {
                        accessors = [];
                        s_instanceFieldAccessors.Add(site.Field, accessors);
                    }

                    accessors.Add(site.Method);
                }

                foreach (IGrouping<MethodBase, RandomCode.InstanceRandomAccessSite> group in facts.InstanceRandomAccesses.GroupBy(site => site.Method))
                {
                    s_instanceFieldsByMethod.TryAdd(group.Key, [.. group.Select(site => site.Field).Distinct()]);
                }

                if (deterministic.Contains(assembly))
                {
                    foreach (MethodBase method in facts.RandomCreations.Where(site => site.IsLocalValue)
                        .Select(site => site.Method).Distinct())
                    {
                        if (!s_randomCreationAttempts.Add(method)) continue;
                        try
                        {
                            s_harmony.Patch(method, transpiler: new HarmonyMethod(typeof(RandomSeeding), nameof(SeedRandomCreations)) { priority = Priority.Last });
                            s_randomCreationPatched.Add(method);
                        }
                        catch (Exception ex)
                        {
                            s_patchFailures.Add(new UnseededRandom(RandomCode.Member(method), $"an unseeded Random creation could not be replaced: {ex.Message}", assembly));
                        }
                    }

                    foreach (MethodBase method in facts.ThreadStaticAccesses.Select(site => site.Method).Distinct())
                    {
                        if (!s_threadStaticAttempts.Add(method)) continue;
                        try
                        {
                            s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(RandomSeeding), nameof(SeedThreadStaticsBeforeAccess)));
                            s_threadStaticPatched.Add(method);
                        }
                        catch (Exception ex)
                        {
                            s_patchFailures.Add(new UnseededRandom(RandomCode.Member(method), $"a thread-static Random access could not be seeded: {ex.Message}", assembly));
                        }
                    }

                    foreach (MethodBase method in facts.InstanceRandomAccesses.Select(site => site.Method).Distinct())
                    {
                        if (!s_instanceAccessAttempts.Add(method)) continue;
                        try
                        {
                            s_harmony.Patch(method,
                                transpiler: new HarmonyMethod(typeof(RandomSeeding), nameof(SeedInstanceRandomFieldAccesses)) { priority = Priority.Last });
                            s_instanceAccessPatched.Add(method);
                        }
                        catch (Exception ex)
                        {
                            s_patchFailures.Add(new UnseededRandom(RandomCode.Member(method), $"an instance Random access could not be seeded: {ex.Message}", assembly));
                        }
                    }
                }

                foreach (MethodBase method in facts.Initializers)
                {
                    if (!s_patched.Add(method)) continue;
                    try
                    {
                        // Last, so other transpilers still find the game's own calls.
                        s_harmony.Patch(method, transpiler: new HarmonyMethod(typeof(RandomSeeding), nameof(SeedAfterInitializing)) { priority = Priority.Last });
                    }
                    catch (Exception ex)
                    {
                        s_patchFailures.Add(new UnseededRandom(RandomCode.Member(method), $"what it initializes during a test is not seeded: {ex.Message}", assembly));
                    }
                }
            }
        }
    }

    /// <summary>Whether every local unseeded Random creation in this finding is patched.</summary>
    public static bool RandomCreationWasSeeded(UnseededRandom source)
    {
        RandomCode.RandomCreationSite[] sites = [.. RandomCode.FactsOf(source.Assembly).RandomCreations
            .Where(site => string.Equals(site.Member, source.Member, StringComparison.Ordinal))];
        if (sites.Length == 0) return false;

        if (sites.All(site => site.IsLocalValue))
        {
            lock (s_patchLock)
            {
                if (sites.All(site => s_randomCreationPatched.Contains(site.Method))) return true;
            }
        }

        if (!source.Reason.StartsWith("sets ", StringComparison.Ordinal)) return false;
        const string assignment = " to a new ";
        int start = "sets ".Length;
        int end = source.Reason.IndexOf(assignment, start, StringComparison.Ordinal);
        if (end <= start) return false;

        string fieldName = source.Reason[start..end];
        FieldInfo? field = RandomCode.StaticFields(source.Assembly).PerThread
            .FirstOrDefault(candidate => string.Equals(RandomCode.Member(candidate), fieldName, StringComparison.Ordinal));
        SideSeeding? active = ActiveFor(sites[0].Method);
        return field != null && active != null && ThreadStaticWasSeeded(field, active.Log.SeededList());
    }

    /// <summary>Whether the current seed reaches a thread-static field on the accessing thread.</summary>
    public static bool ThreadStaticWasSeeded(FieldInfo field, IReadOnlyList<SeededRandom> seeded)
    {
        if (!seeded.Any(item => string.Equals(item.Member, RandomCode.Member(field), StringComparison.Ordinal))) return false;
        lock (s_patchLock)
        {
            return s_threadStaticAccessors.TryGetValue(field, out HashSet<MethodBase>? methods)
                && methods.Count > 0
                && methods.All(method => s_threadStaticPatched.Contains(method));
        }
    }

    /// <summary>Whether every IL access to this instance field is patched to seed it before use.</summary>
    public static bool InstanceFieldWasSeeded(UnseededRandom source)
    {
        if (!string.Equals(source.Reason, "an instance field of an object Pharos does not reach", StringComparison.Ordinal)) return false;
        FieldInfo? field = RandomCode.FactsOf(source.Assembly).InstanceRandomAccesses
            .Select(site => site.Field)
            .FirstOrDefault(candidate => string.Equals(RandomCode.Member(candidate), source.Member, StringComparison.Ordinal));
        if (field?.DeclaringType?.IsValueType != false) return false;

        lock (s_patchLock)
        {
            return s_instanceFieldAccessors.TryGetValue(field, out HashSet<MethodBase>? methods)
                && methods.Count > 0
                && methods.All(method => s_instanceAccessPatched.Contains(method));
        }
    }

    private static void SeedThreadStaticsBeforeAccess(MethodBase __originalMethod)
    {
        Thread thread = Thread.CurrentThread;
        DrainThreadRestores(thread);
        SideSeeding? active = ActiveFor(__originalMethod);
        if (active == null)
        {
            if (HasAmbiguousActiveSide(__originalMethod.DeclaringType?.Namespace))
            {
                AddPatchFailure(new UnseededRandom(RandomCode.Member(__originalMethod), "a thread-static Random was accessed without a server or client side context", __originalMethod.Module.Assembly));
            }

            return;
        }

        if (!s_threadStaticFieldsByMethod.TryGetValue(__originalMethod, out FieldInfo[]? fields)) return;

        try
        {
            foreach (FieldInfo field in fields) active.SeedThreadStatic(field);
        }
        catch (Exception ex)
        {
            AddPatchFailure(new UnseededRandom(RandomCode.Member(__originalMethod), $"a thread-static Random could not be seeded on this thread: {ex.Message}", __originalMethod.Module.Assembly));
        }
    }

    private static SideSeeding? ActiveFor(MethodBase method)
    {
        return ActiveForNamespace(method.DeclaringType?.Namespace);
    }

    private static SideSeeding? ActiveForNamespace(string? ns, object? context = null)
    {
        SideSeeding? server = s_server;
        SideSeeding? client = s_client;
        if (context != null && ActiveForObject(context, server, client) is { } objectSide) return objectSide;

        if (IsClientNamespace(ns))
        {
            return client;
        }

        if (IsServerNamespace(ns))
        {
            return server;
        }

        // Explicit namespaces beat inherited context; a shared namespace with no captured side cannot safely choose between active seeds.
        if (s_threadSide.Value?.TryGetTarget(out SideSeeding? threadSide) == true &&
            (ReferenceEquals(threadSide, server) || ReferenceEquals(threadSide, client))) return threadSide;

        int threadId = Environment.CurrentManagedThreadId;
        if (server?.OwnerThreadId == threadId) return server;
        if (client?.OwnerThreadId == threadId) return client;

        if (server != null && client != null) return null;
        return server ?? client;
    }

    private static bool HasAmbiguousActiveSide(string? ns) => s_server != null && s_client != null &&
        !IsClientNamespace(ns) && !IsServerNamespace(ns);

    private static bool IsClientNamespace(string? ns) =>
        ns == "Vintagestory.Client" || ns?.StartsWith("Vintagestory.Client.", StringComparison.Ordinal) == true ||
        ns == "Vintagestory.API.Client" || ns?.StartsWith("Vintagestory.API.Client.", StringComparison.Ordinal) == true;

    private static bool IsServerNamespace(string? ns) =>
        ns == "Vintagestory.Server" || ns?.StartsWith("Vintagestory.Server.", StringComparison.Ordinal) == true ||
        ns == "Vintagestory.API.Server" || ns?.StartsWith("Vintagestory.API.Server.", StringComparison.Ordinal) == true;

    private static SideSeeding? ActiveForObject(object target, SideSeeding? server, SideSeeding? client)
    {
        if (s_objectSides.TryGetValue(target, out SideSeeding? side) && (ReferenceEquals(side, server) || ReferenceEquals(side, client)))
        {
            return side;
        }

        Type type = target.GetType();
        if (!type.IsValueType && !type.Name.StartsWith('<') && !type.IsDefined(typeof(CompilerGeneratedAttribute))) return null;

        foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            object? value;
            try
            {
                value = field.GetValue(target);
            }
            catch (Exception)
            {
                continue;
            }

            if (value != null && s_objectSides.TryGetValue(value, out side) &&
                (ReferenceEquals(side, server) || ReferenceEquals(side, client))) return side;
        }

        return null;
    }

    /// <summary>Executes now when already on the owning thread, otherwise defers until its next patched access.</summary>
    internal static void UndoOnThread(Thread owner, Action undo)
    {
        if (ReferenceEquals(Thread.CurrentThread, owner))
        {
            undo();
            return;
        }

        s_threadRestores.GetValue(owner, static _ => new()).Enqueue(undo);
    }

    private static void DrainThreadRestores(Thread thread)
    {
        if (!s_threadRestores.TryGetValue(thread, out System.Collections.Concurrent.ConcurrentQueue<Action>? pending)) return;
        while (pending.TryDequeue(out Action? undo))
        {
            try
            {
                undo();
            }
            catch (Exception ex)
            {
                AddPatchFailure(new UnseededRandom("thread-static Random restore", $"a thread's previous random state could not be restored: {ex.Message}", typeof(RandomSeeding).Assembly));
            }
        }
    }

    private static IEnumerable<CodeInstruction> SeedRandomCreations(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        RandomCode.RandomCreationSite[] sites = [.. RandomCode.FactsOf(__originalMethod.Module.Assembly).RandomCreations
            .Where(site => site.Method == __originalMethod && site.IsLocalValue)];
        if (sites.Length == 0) return instructions;

        Dictionary<int, RandomCode.RandomCreationSite> replacements = sites.ToDictionary(site => site.Ordinal);
        List<CodeInstruction> result = [];
        int ordinal = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.opcode != OpCodes.Newobj || instruction.operand is not ConstructorInfo ctor ||
                ctor.DeclaringType is not { } created || !typeof(Random).IsAssignableFrom(created))
            {
                result.Add(instruction);
                continue;
            }

            if (!replacements.TryGetValue(ordinal++, out RandomCode.RandomCreationSite? site))
            {
                result.Add(instruction);
                continue;
            }

            Type[] parameters = ctor.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
            if (parameters.Length > 1 || (parameters.Length == 1 && parameters[0] != typeof(int)))
                throw new InvalidOperationException($"The Random constructor {ctor} has an unsupported signature.");

            if (parameters.Length == 0)
            {
                CodeInstruction key = new(OpCodes.Ldstr, site.Member);
                CodeInstruction side = new(OpCodes.Ldstr, site.Method.DeclaringType?.Namespace ?? "");
                key.MoveLabelsFrom(instruction);
                key.MoveBlocksFrom(instruction);
                result.Add(key);
                result.Add(side);
                AddRandomCreationContext(result, site.Method);
                AddRandomCreationSourceType(result, site.Method);
                result.Add(new CodeInstruction(OpCodes.Call, RandomFactory(typeof(string), typeof(string), typeof(object), typeof(Type)).MakeGenericMethod(created)));
            }
            else
            {
                CodeInstruction key = new(OpCodes.Ldstr, site.Member);
                CodeInstruction side = new(OpCodes.Ldstr, site.Method.DeclaringType?.Namespace ?? "");
                key.MoveLabelsFrom(instruction);
                key.MoveBlocksFrom(instruction);
                result.Add(key);
                result.Add(side);
                AddRandomCreationContext(result, site.Method);
                AddRandomCreationSourceType(result, site.Method);
                result.Add(new CodeInstruction(OpCodes.Call, RandomFactory(typeof(int), typeof(string), typeof(string), typeof(object), typeof(Type)).MakeGenericMethod(created)));
            }
        }

        return result;
    }

    private static void AddRandomCreationContext(List<CodeInstruction> instructions, MethodBase method)
    {
        if (method.IsStatic || method is ConstructorInfo)
        {
            instructions.Add(new CodeInstruction(OpCodes.Ldnull));
            return;
        }

        instructions.Add(new CodeInstruction(OpCodes.Ldarg_0));
        if (method.DeclaringType?.IsValueType == true)
        {
            // Value-type instance methods receive `this` as a managed pointer. Box it before passing
            // the context to the factory so the rewritten IL remains verifier-valid.
            instructions.Add(new CodeInstruction(OpCodes.Box, method.DeclaringType));
        }
    }

    private static void AddRandomCreationSourceType(List<CodeInstruction> instructions, MethodBase method)
    {
        Type sourceType = method.DeclaringType ?? throw new InvalidOperationException($"{method} has no declaring type.");
        instructions.Add(new CodeInstruction(OpCodes.Ldtoken, sourceType));
        instructions.Add(new CodeInstruction(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!));
    }

    private static IEnumerable<CodeInstruction> SeedInstanceRandomFieldAccesses(
        IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase __originalMethod)
    {
        if (!s_instanceFieldsByMethod.TryGetValue(__originalMethod, out FieldInfo[]? fields)) return instructions;
        HashSet<FieldInfo> assignedFields = [.. fields.Where(field => field.DeclaringType?.IsValueType == false)];
        if (assignedFields.Count == 0) return instructions;

        MethodInfo seedField = typeof(RandomSeeding).GetMethod(
            nameof(SeedInstanceRandomField), BindingFlags.Static | BindingFlags.NonPublic)!;
        List<CodeInstruction> result = [];
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.operand is not FieldInfo field || !assignedFields.Contains(field))
            {
                result.Add(instruction);
                continue;
            }

            Type targetType = field.DeclaringType!;
            if (instruction.opcode is var load && (load == OpCodes.Ldfld || load == OpCodes.Ldflda))
            {
                CodeInstruction duplicateTarget = new(OpCodes.Dup);
                duplicateTarget.MoveLabelsFrom(instruction);
                duplicateTarget.MoveBlocksFrom(instruction);
                result.Add(duplicateTarget);
                result.Add(new CodeInstruction(OpCodes.Ldtoken, field));
                result.Add(new CodeInstruction(OpCodes.Ldtoken, targetType));
                result.Add(new CodeInstruction(OpCodes.Call, seedField));
                result.Add(instruction);
            }
            else if (instruction.opcode == OpCodes.Stfld)
            {
                LocalBuilder value = generator.DeclareLocal(field.FieldType);
                LocalBuilder target = generator.DeclareLocal(targetType);
                CodeInstruction storeValue = new(OpCodes.Stloc, value);
                storeValue.MoveLabelsFrom(instruction);
                storeValue.MoveBlocksFrom(instruction);
                result.Add(storeValue);
                result.Add(new CodeInstruction(OpCodes.Stloc, target));
                result.Add(new CodeInstruction(OpCodes.Ldloc, target));
                result.Add(new CodeInstruction(OpCodes.Ldloc, value));
                result.Add(instruction);
                result.Add(new CodeInstruction(OpCodes.Ldloc, target));
                result.Add(new CodeInstruction(OpCodes.Ldtoken, field));
                result.Add(new CodeInstruction(OpCodes.Ldtoken, targetType));
                result.Add(new CodeInstruction(OpCodes.Call, seedField));
            }
            else
            {
                result.Add(instruction);
            }
        }

        return result;
    }

    private static void SeedInstanceRandomField(
        object target, RuntimeFieldHandle fieldHandle, RuntimeTypeHandle declaringTypeHandle)
    {
        FieldInfo field = FieldInfo.GetFieldFromHandle(fieldHandle, declaringTypeHandle);
        SideSeeding? active = ActiveForNamespace(field.DeclaringType?.Namespace, target);
        if (active == null && HasAmbiguousActiveSide(field.DeclaringType?.Namespace))
        {
            AddPatchFailure(new UnseededRandom(RandomCode.Member(field), "an instance Random field was accessed without a server or client side context", field.Module.Assembly));
        }

        active?.SeedInstanceField(target, field);
    }

    private static MethodInfo RandomFactory(params Type[] parameters) => typeof(RandomSeeding)
        .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
        .Single(method => method.Name == nameof(CreateRandom) && method.IsGenericMethodDefinition &&
            method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters));

    private static T CreateRandom<T>(string member, string declaringNamespace, object? context, Type sourceType) where T : Random =>
        (T)CreateRandomCore(typeof(T), null, member, declaringNamespace, context, sourceType.Assembly);

    private static T CreateRandom<T>(int originalSeed, string member, string declaringNamespace, object? context, Type sourceType) where T : Random =>
        (T)CreateRandomCore(typeof(T), originalSeed, member, declaringNamespace, context, sourceType.Assembly);

    private static Random CreateRandomCore(Type type, int? originalSeed, string member, string declaringNamespace, object? context, Assembly sourceAssembly)
    {
        SideSeeding? active = ActiveForNamespace(declaringNamespace, context);
        if (active == null && HasAmbiguousActiveSide(declaringNamespace))
        {
            AddPatchFailure(new UnseededRandom(member, "a local Random was created without a server or client side context", sourceAssembly));
        }

        int? seed = active == null ? originalSeed : RandomStreams.Mix(active.SeedValue, active.NextRandomStream(member));
        ConstructorInfo? constructor = seed.HasValue
            ? type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, [typeof(int)])
            : originalSeed.HasValue
                ? type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, [typeof(int)])
                : type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes);

        if (constructor == null)
        {
            AddPatchFailure(new UnseededRandom(member, $"{type.Name} has no constructor that takes {(seed.HasValue ? "a seed" : "the original arguments")}", sourceAssembly));
            return (Random)Activator.CreateInstance(type)!;
        }

        object?[]? arguments = seed.HasValue ? [seed.Value] : originalSeed.HasValue ? [originalSeed.Value] : null;
        return (Random)constructor.Invoke(arguments);
    }

    private static void AddPatchFailure(UnseededRandom source)
    {
        lock (s_patchLock)
        {
            if (!s_patchFailures.Contains(source)) s_patchFailures.Add(source);
        }
    }

    private static SideSeeding? Active(ICoreAPI? api) => api?.Side switch
    {
        EnumAppSide.Server => s_server,
        EnumAppSide.Client => s_client,
        _ => null,
    };

    // After each blockEntity.Initialize(api) and entity.AfterInitialized(spawn) call, which stays
    // as it is, the object is passed to a seeding call: its argument and the object go through
    // locals so the call keeps its stack.
    private static IEnumerable<CodeInstruction> SeedAfterInitializing(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        MethodInfo blockEntityReady = typeof(RandomSeeding).GetMethod(nameof(BlockEntityReady), BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo entityReady = typeof(RandomSeeding).GetMethod(nameof(EntityReady), BindingFlags.Static | BindingFlags.NonPublic)!;
        CodeInstruction? previous = null;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Callvirt && previous?.opcode != OpCodes.Constrained
                && instruction.operand is MethodInfo called && RandomCode.SeededAfter(called) is { } definition)
            {
                Type argumentType = definition.GetParameters()[0].ParameterType;
                LocalBuilder argument = generator.DeclareLocal(argumentType);
                LocalBuilder target = generator.DeclareLocal(definition.DeclaringType!);
                CodeInstruction first = new(OpCodes.Stloc, argument);
                first.MoveLabelsFrom(instruction);
                first.MoveBlocksFrom(instruction);
                yield return first;
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Stloc, target);
                yield return new CodeInstruction(OpCodes.Ldloc, argument);
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Ldloc, target);
                yield return new CodeInstruction(OpCodes.Call, definition == RandomCode.BlockEntityInitialize ? blockEntityReady : entityReady);
            }
            else
            {
                yield return instruction;
            }

            previous = instruction;
        }
    }

    private static void BlockEntityReady(BlockEntity blockEntity)
    {
        try
        {
            Active(blockEntity.Api)?.SeedBlockEntity(blockEntity);
        }
        catch (Exception)
        {
            // Seeding never breaks the game.
        }
    }

    private static void EntityReady(Entity entity)
    {
        try
        {
            Active(entity.Api)?.SeedEntity(entity);
        }
        catch (Exception)
        {
            // Seeding never breaks the game.
        }
    }

    /// <summary>
    /// Seeds a scenario's server and client with <paramref name="seed"/>: the static generators
    /// once, for <paramref name="owner"/>, then each side.
    /// </summary>
    public static void SeedScenario(object owner, int seed, string source, GameRandom? server, GameRandom? client)
    {
        IEnumerable<Assembly> assemblies = (server?.Assemblies() ?? []).Concat(client?.Assemblies() ?? []);
        StaticRandomSeeding.SeedFor(owner, seed, assemblies);
        server?.SeedSide(seed, source);
        client?.SeedSide(seed, source);
    }

    /// <summary>
    /// Puts back every generator a scenario seeded: the statics, whoever seeded them, then each
    /// side. Throws what failed, after trying everything.
    /// </summary>
    public static void EndScenario(GameRandom? server, GameRandom? client)
    {
        List<Exception> errors = [];

        // The statics first: they belong to the whole process and need no game thread.
        try
        {
            StaticRandomSeeding.RestoreAll();
        }
        catch (Exception ex)
        {
            errors.Add(ex);
        }

        foreach (GameRandom? side in new[] { server, client })
        {
            try
            {
                side?.Restore();
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        Notes = null;
        if (errors.Count == 1) throw errors[0];
        if (errors.Count > 1) throw new AggregateException(errors);
    }

    /// <summary>
    /// For a test body left running: stops seeding new objects and puts the static generators
    /// back, without touching the hosts' threads.
    /// </summary>
    public static void Abandon()
    {
        s_server = null;
        s_client = null;
        Notes = null;
        try
        {
            StaticRandomSeeding.RestoreAll();
        }
        catch (Exception)
        {
            // The process is given up anyway.
        }
    }

    /// <summary>The assemblies whose static generators a side seeds, besides its mods.</summary>
    public static IEnumerable<Assembly> CoreAssemblies()
    {
        yield return typeof(ICoreAPI).Assembly;
        yield return typeof(Vintagestory.Server.ServerMain).Assembly;
        if (ScenarioTestInfo.Current?.TestClass.Assembly is { } tests) yield return tests;
    }

    /// <summary>The game's API and server assemblies, without the current test assembly.</summary>
    public static IEnumerable<Assembly> CoreGameAssemblies()
    {
        yield return typeof(ICoreAPI).Assembly;
        yield return typeof(Vintagestory.Server.ServerMain).Assembly;
    }

    /// <summary>Whether a mod's assembly is one Pharos seeds: not Pharos's own.</summary>
    public static bool Scanned(Assembly assembly) =>
        assembly.GetName().Name is { } name && !name.StartsWith("Zaldaryon.Pharos", StringComparison.Ordinal) && !assembly.IsDynamic;
}
