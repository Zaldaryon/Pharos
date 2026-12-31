# Writing Server Scenarios

This guide explains how to write server-side scenario tests using Pharos. A server scenario runs against a real Vintage Story server embedded in your test process, without any live game client.

## Basic Setup

### 1. Install the Package

```bash
dotnet add package Zaldaryon.Pharos.XUnit
```

### 2. Create a Server Scenario Class

Inherit from `ServerScenarioBase` and mark test methods with `[ServerScenario]`:

```csharp
using Zaldaryon.Pharos.XUnit;
using Xunit;

[ServerWorld(seed: 12345, playStyle: "creativebuilding", worldType: "superflat")]
public class BlockPlacementTests : ServerScenarioBase
{
    [ServerScenario]
    public void SetBlock_PlacesBlockAtPosition()
    {
        var pos = new BlockPos(10, 64, 10);
        this.SetBlock(pos, "game:soil-low-none");

        var block = this.GetBlock(pos);
        Assert.Contains("soil", block.Code.Path);
    }
}
```

## ServerScenarioBase

The base class provides access to the embedded server and its APIs.

### Building a Scene

`Scene` lets a test describe a small block arrangement as rows of characters. Load the chunks first: `Build` and `Assert` are synchronous and require every covered chunk to be loaded already. Columns map to X, rows map to increasing Z, and each additional layer maps to increasing Y. A dot means air.

```csharp
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.World;

[ServerScenario]
public async Task BuildAndCheckAWall()
{
    BlockPos origin = new(10, 80, 10);
    await Host!.EnsureChunksLoadedAsync(origin, origin.AddCopy(2, 0, 1));

    Dictionary<char, string> blocks = new()
    {
        ['S'] = "game:stone",
        ['W'] = "game:water-still-7",
    };
    string[] rows = ["SS.", ".W."];

    Scene.Build(Host, origin, blocks, rows);
    Scene.Assert(Host, origin, blocks, rows);
}
```

`Build` validates the whole layout and every block code before writing, so a typo does not leave a partially built scene. `Assert` reports the first mismatches and the total number of differing blocks.

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Host` | `EmbeddedServerHost` | The embedded server host with tick control |
| `Server` | `ServerMain` | Direct access to the vanilla server instance |
| `Api` | `ICoreServerAPI` | Vintage Story server API |

### Property-based testing

`Server.PropertyTestAsync` runs a bounded sequence of inputs against one property, then shrinks
the first failure. A root seed comes from `PropertyTestOptions.Seed` or the scenario's `[Seeded]`
seed. Pharos derives a separate deterministic random stream for each property name and trial, so
adding another property does not change the existing property's inputs.

```csharp
Gen<ItemStack> clay = Server.RunOnGameThread(() => Gen.Item(Server.Api, "game:clay-*", maxStackSize: 16));
Gen<InventorySlice> grid = Gen.GridArrangement(clay, maxItems: 9);

await Server.PropertyTestAsync(
    "crafting-grid",
    grid,
    arrangement =>
    {
        Assert.InRange(arrangement.Slots.Count, 0, 9);
        Assert.All(arrangement.Slots, stack => Assert.True(stack is null || stack.StackSize is >= 1 and <= 16));
        return Task.CompletedTask;
    },
    new PropertyTestOptions
    {
        Seed = 420,
        Trials = 100,
        MaxSize = 9,
        MaxShrinkAttempts = 500,
    });
```

Built-in generators include bounded integers, booleans, packet byte payloads, `BlockPos`, registered
`ItemStack` values, inventory slices, lists, and fixed choices. `Gen.Item` queries the live item
registry when it is created, so construct it on the game thread. The item and inventory codecs record
item code and stack count. They do not copy arbitrary stack attributes. Packet payloads are stored
as base64. `Gen.Create` supports custom values when the caller supplies a stable generator ID, an
ordered shrinker, and a JSON codec.

Each property evaluation receives a codec clone of its generated input. This prevents a callback
from changing the value that the shrinker or replay file will inspect. Pharos does not restore
arbitrary world or inventory state between evaluations. If a property mutates server state, provide
`PropertyTestOptions.ResetAsync`; Pharos calls it before every trial, shrink candidate, and replay
with that trial's seed. The callback must restore the same baseline each time, including any game
random state the property depends on. A property without a reset callback must be independent of
side effects from earlier evaluations. During replay, Pharos invokes the reset callback with the
recorded trial seed before checking environment compatibility, so a callback can restore the
recorded game random seed. Pharos records environment metadata after reset and before the assertion,
so random use in the assertion does not change the replay's baseline. Without a reset callback, the
current game random seed must match the replay. Keep callbacks sequential and use the server drivers
to access live server state.

The shrinker checks candidates in a stable order and reports whether no candidate emitted by that
generator still failed, within `MaxShrinkAttempts`. This is local minimality under that generator's
shrink relation, not a global minimum. Raw candidates, including duplicates, consume the budget.
Cancellation stops the run and propagates as cancellation rather than being reported as a property
failure.

On failure, the normal scenario artifact folder includes `property-replay.json`. It records the
property and generator IDs, seeds, trial and size settings, original and minimized inputs, accepted
shrink path, failure summaries, Pharos/game/world metadata, a hash of world configuration, and
state hashes. By default it hashes loaded entities and players. Add `StateHashParts.Blocks` and a
`StateRegion` to include a bounded block region. The artifact stores the configuration hash instead
of arbitrary configuration values. The generated inputs and exception messages are still written
to this file, so custom codecs and assertion messages should not contain secrets.

Load the artifact and pass it back through the same property to run the stored minimized input
directly, without generating new trials:

```csharp
PropertyReplay replay = PropertyReplay.Load(replayPath);
await Server.PropertyTestAsync(
    "crafting-grid",
    grid,
    arrangement => MyCraftingGridAssertionsAsync(arrangement),
    new PropertyTestOptions { Replay = replay });
```

The replay's property name, generator ID, and Pharos/game/world configuration, including the game
random seed, must match the current run. Set `AllowEnvironmentMismatch = true` only when replaying
against a different environment is intentional. Keep generator IDs stable when the codec and input
meaning remain compatible. `MyCraftingGridAssertionsAsync` is a helper supplied by the scenario.

### World Manipulation

```csharp
// Block access
void SetBlock(BlockPos pos, string blockCode);
void SetBlock(BlockPos pos, int blockId);
Block GetBlock(BlockPos pos);
BlockEntity? GetBlockEntity(BlockPos pos);

// Entity spawning
Entity SpawnEntity(string entityCode, Vec3d pos);
```

### Command Execution

```csharp
// Console caller
Task<CommandResult> ExecuteCommand(string command);
Task ExecuteSuccess(string command);  // asserts Ok == true

// Player caller
Task<CommandResult> ExecuteCommandAsPlayer(IServerTestPlayer player, string command);
Task ExecuteSuccessAsPlayer(IServerTestPlayer player, string command);
```

## Server lifecycle, threads, timers and tasks

`Host.Lifecycle.History` contains startup events recorded from server construction onward. Call `Record()` to create a disposable view that captures later events. `Phases` lists every server run phase and the callbacks registered through `IServerEventAPI.ServerRunPhase` that ran in that phase.

```csharp
using LifecycleLog log = Host!.Lifecycle.Record();

Assert.NotEmpty(Host.Lifecycle.Phases);
await Host.Lifecycle.AutosaveNowAsync();
Assert.Contains(log.Events, item =>
    item.Kind == LifecycleEvent.GameWorldSave && item.Handler?.Contains("MyBankSystem") == true);

Assert.True(await Host.Lifecycle.SuspendAsync());
Assert.True(Host.Lifecycle.IsSuspended);
await Host.Lifecycle.ResumeAsync();
Assert.False(Host.Lifecycle.IsSuspended);
```

`AutosaveNowAsync` runs the game's `autosavenow` command and fails if the command declines the save or no `GameWorldSave` event runs. `ShutdownAsync()` saves by default, stops and disposes the host, and returns the observed player, save, and mod-system-disposal events. `ShutdownReport.Events` distinguishes an intentional `PlayerLeave` from a forced `PlayerDisconnect`; `ShutdownReport.Order` presents either as `PlayerLeave` and omits the preliminary save so it shows the engine's shutdown sequence. Vintage Story runs mod `Dispose` before its final shutdown save. After shutdown, that host cannot run more scenarios. A sandboxed host can instead be replaced with `RestartAsync()` when the caller needs to keep working.

Lifecycle history and the task and timer inventories retain their entries for the host's lifetime. Use restart isolation when a long-running scenario would accumulate too many observations.

`Host.Threads.All` snapshots the server's registered threads. `PauseAsync(name)` and `ResumeAsync(name)` use the game's server thread APIs. A scenario can register its own `IAsyncServerSystem` with `Host.Api.Server.AddServerThread` and inspect or pause it through this driver.

`Host.MainThreadTasks.All` lists calls made through `IEventAPI.EnqueueMainThreadTask`, including the profiler code, handler and completion state. `DrainAsync(maxTicks)` advances at most that many ticks to finish the tasks that were pending when it started. Tasks queued by those callbacks remain visible and can be drained in a later call.

`Host.Timers.All` lists callbacks registered through `IServerEventAPI.Timer`. `FireAsync(id)` invokes a still-registered callback once on the game thread. Vintage Story schedules these timers with UTC time, so the virtual clock does not advance their normal wall-clock intervals. `FireAsync` provides an explicit deterministic trigger for tests. Lifecycle timestamps use the server's elapsed-time value and therefore follow its virtual clock when active.

For delayed callbacks registered with `Host.Api.Event.RegisterCallback`, the virtual clock advances the server elapsed time used by the game callback queue. This lets a scenario register the callback, step a known number of ticks, and assert when it runs.

### Event Waiters

All waiters advance simulation ticks deterministically, not real-time delays:

```csharp
Task WaitForChunkLoadedAsync(int cx, int cy, int cz, int maxTicks = 300);
Task<Entity> WaitForEntitySpawnAsync(string entityCode, double radius, Vec3d around, int maxTicks = 300);
Task WaitForConditionAsync(Func<bool> condition, int maxTicks = 300);
```

`Host.Events.Record(filter)` records the server's game events, such as blocks placed, entities
dying and players respawning, as typed records to assert on and wait for. See
[Game events](inspection-api.md#game-events-record-and-assert).

### Tick Based Assertions and Sequences

`SucceedWhenAsync` retries an assertion once per server tick and reports the last assertion
failure when its budget expires. Client scenarios poll once per deterministic frame. A sequence
uses that same clock and one total tick or frame budget:

```csharp
await SucceedWhenAsync(() => Assert.Equal("lit", GetBlock(lamp).Variant["state"]), maxTicks: 200);

await Sequence()
    .Then(() => SetBlock(lever, "game:lever-on"))
    .Idle(10)
    .WaitUntil(() => Assert.True(Door(doorPos).Open))
    .FailIf(() => Assert.True(Player.Vitals.Health < 10))
    .RunAsync(maxTicks: 400);
```

`FailIf` remains active through each later action and tick. Its assertion passing fails the
sequence. Only clock advances consume the sequence's single budget; `Then` and `FailIf` themselves
do not consume ticks or frames.

Call `PharosAssert.Skip(reason)` from a scenario body to report a runtime skip, for example when a
required mod is not loaded. Mark a slow manual check `[ClientScenario(Explicit = true)]` to skip it
by default. `pharos run --filter "FullyQualifiedName~MyScenario"` opts in for that name-filtered
run; `PHAROS_RUN_EXPLICIT=1` opts in for a direct test run. A broad filter such as
`Category=Live` does not opt explicit scenarios in. `pharos run` opts in only when the entire filter
is one positive `Name=`/`Name~` or `FullyQualifiedName=`/`FullyQualifiedName~` selector; negated,
combined, or parenthesized filters do not opt in. VSTest does not expose its filter to the scenario
runner, so a direct `dotnet test --filter` still needs `PHAROS_RUN_EXPLICIT=1` (or set the variable
explicitly in the process environment).

### Entities, AI and pathfinding

`Host.Entities` creates entities on the server game thread and waits on their lifecycle or position.
The existing `SpawnEntity` helper also creates and registers the entity on that thread.

```csharp
Entity wolf = await Host.Entities.SpawnAsync("game:wolf-male", pos, entity =>
    entity.WatchedAttributes.SetString("test-owner", "scenario"));

IReadOnlyList<string> active = Host.Entities.ActiveTasks(wolf);
Host.Entities.StartTask(wolf, "seekentity");
Host.Entities.StopTask(wolf, "seekentity");
Host.Entities.Notify(wolf, "pharos-test:alert", new object());
Host.Entities.Ignite(wolf);
Host.Entities.InLiquid(wolf, feetInLiquid: true, swimming: false);
Host.Entities.InLiquid(wolf, feetInLiquid: false, swimming: false);

await Host.Entities.WaitUntilAtAsync(wolf, Player.Entity!.Pos.XYZ, radius: 2, maxTicks: 600);
EntityDied death = await Host.Entities.WaitForDeathAsync(wolf, maxTicks: 600);
EntityDespawned despawn = await Host.Entities.WaitForDespawnAsync(wolf, maxTicks: 600);
```

`ActiveTasks` reports a configured task ID, or the task's registered code when its configuration
has no ID. `StartTask` and `StopTask` accept either value. If a task code matches more than one
configured task, give those tasks unique IDs in the entity definition before controlling them.
`StartTask` calls the task's game readiness predicate first and throws if it is not ready, such as
when a seek task has no target. It also throws when a game execution callback vetoes the start.
`SpawnAndKeepOnlyTaskAsync` keeps one configured task for later AI ticks. Vintage Story initializes
all configured tasks and calls their spawn hooks before Pharos removes the other tasks. It throws
if the code or ID does not select exactly one enabled task already configured for the entity.

Use `SpawnWithOnlyTaskAsync` when the entity's spawn hooks must also see only the selected task.
It clones the entity properties and behavior configuration, then gives the AI behavior one task
before the entity spawn hooks run. The original registry entry is not changed.

```csharp
Entity wolf = await Host.Entities.SpawnWithOnlyTaskAsync(
    "game:wolf-male",
    JsonObject.FromJson("""{"code":"seekentity","entityCodes":["player"],"priority":1.5,"seekingRange":20,"movespeed":0.035}"""),
    pos.ToVec3d());

Assert.Equal("seekentity", Assert.Single(Host.Entities.ActiveTasks(wolf)));
```

The JSON object is the complete configuration for the one task and must contain its registered
`code`. For the registry's programmatic `gotoentity` task, include the entity ID of a loaded target
as `targetEntityId`; the driver resolves that entity before spawning. Use `StartTask` when you need
to drive a ready task immediately, and `StopTask` to end it.

`Notify` broadcasts a key and payload to the entity's behaviors and AI tasks. `Ignite` invokes the
entity's game hook. `InLiquid` sets the bottom-of-hitbox and swimming flags independently and drives
the entry or exit hook when the contact state changes. It does not add or remove a liquid block from
the world, so use a real fluid block when a scenario needs to test physics.
All AI task access runs on the game thread.

`PathfindAsync(from, to, entityCode)` submits the request to Vintage Story's async pathfinding
system, using the entity type's collision box and configured AI creature type. If `from` and `to`
are in the same block, the result contains that position as a single waypoint. `PathfindResult.Found`
and `Waypoints` contain the result. When the game returns no route, `Reason` says that no route was
found. The game does not expose a more specific failure reason.

`CanSpawnAt(entityCode, pos)` checks the configured runtime light level, surface requirement,
climate, forestation, Y range, allowed inside block, support block, and aquatic habitat size. Its
climate check samples temperature and rainfall at the game's sea-level reference altitude, while
forestation uses the requested position. It reports the first failed check. This is a local
conditions check, not a full natural spawn round: it does not check spawn chance, group caps,
companion selection, entity collision, or distance from players.

## Lifecycle

`ServerScenarioBase` implements `IAsyncLifetime`. Before each test it boots an embedded server in a fresh sandbox from `WorldOptions`, which defaults to the class-level `[ServerWorld]`. It stages every `[ServerMods]` path from the class and the assembly into the sandbox's `Mods` folder first. After the test it stops the server, or keeps it for the next test (see below).

The server runs on its own game thread, as the real server does: boot, ticks and teardown all happen there. Test code that touches live server state should go through `Host.RunOnGameThread(...)`. The world helpers (`this.SetBlock`, `this.SpawnEntity`) and `ExecuteCommand` already do.

### Reusable world presets

`[ServerWorld(Preset = WorldPreset.SurvivalFlat)]` and `SurvivalStandardSmall` load immutable saves from the Pharos cache for the installed game version. Generate them once in a standalone process before running scenarios:

```bash
pharos fixture --preset survival-flat --game "$VINTAGE_STORY"
pharos fixture --preset survival-standard-small --game "$VINTAGE_STORY"
```

The cache defaults to the platform cache directory; set `PHAROS_CACHE` to choose another location. The generator stages an isolated sandbox and refuses to run while a client or server is active in that process. A cache miss in a scenario reports the generation command. Presets own seed, play style, world type, and world configuration; conflicting values, `SaveFile`, and `SaveFileLocation` are rejected. `SurvivalStandardSmall` verifies the resulting map dimensions before publishing its save. Cache generations are immutable and the current-generation pointer is replaced atomically.

Scenarios run one at a time, whatever the test collection layout. The game keeps process-wide static state, so two servers or clients cannot boot side by side in one process.

### Per-test environments

Use `[TestEnvironment(typeof(MyEnvironment))]` on a scenario class or test method to install reusable state after the host baseline and deterministic seed are ready. Base class environments run before derived class environments, then method environments. Pharos creates each environment object per test. Its `ApplyAsync(ScenarioContext, CancellationToken)` can register cleanup with `context.OnCleanup(...)`; cleanup runs once in reverse registration order, including when setup fails partway through. Keep synchronous cleanup callbacks short. Async environments that use a fixture-mode client should capture the scenario synchronization context across awaits; avoid `ConfigureAwait(false)` before client calls so those continuations stay on the GL-owning test thread. Async cleanup receives cancellation after the cleanup grace period and must observe it.

## Isolation Modes

Control how world state is managed between test methods with `[ServerWorld(Isolation = ...)]` or by overriding `WorldIsolation`:

| Mode | Behavior |
|------|----------|
| `Rollback` (default) | The server keeps running for the next test of the same class, and the world is put back in place as it was after boot. See [Rollback](#rollback). |
| `Restart` | Every test gets a freshly booted world. |
| `Recycle` | The server keeps running for the next test of the same class. Tests share state, which suits read-only tests. |

```csharp
[ServerWorld(seed: 42, Isolation = Isolation.Recycle)]
public class ReadOnlyTests : ServerScenarioBase { }
```

### Rollback

Right after boot, the scenario takes a `WorldSnapshot`. When a test ends, its test players leave and the snapshot is restored on the game thread, in place, without a restart.

What the snapshot holds:

- **Chunks:** every loaded chunk, including non-main dimensions, in the game's own save format (blocks, fluids, light, decor, block entities, the entities stored with the chunk, and mod data), plus the height maps of their map chunks. Chunks that load later are recorded as they were when they loaded.
- **Players:** the world and server data of every known player. For each connected player, also the entity's `WatchedAttributes` and `Attributes` trees, its stats exactly (every value, persistent or not, and each category's blend type), whether it is alive, its spawn point, game mode, inventories, position, mod data and runtime privileges.
- **Mod data:** the save game's (`SaveGame.StoreData`) and each map region's. Map regions that load later are recorded as they were when they loaded.
- **Calendar:** the time, its speed, and a freeze.
- **Weather:** each loaded region's cloud pattern, wind, weather event and snow accumulation, the precipitation override, and whether the weather changes on its own.
- **Server state:** world and server configuration, whitelist and ban lists and files, player groups and connected memberships, claims, PvP, reinforcements, and Pharos climate overrides.
- **Native mod caches:** entity ownership, fish depletion, per-player journal and lore discovery state, and the mechanical network graph. Their captured in-memory values are restored even when the save did not yet contain their data keys.
- **Mini dimensions:** each mini dimension registered with the server is restored with its chunk map, dirty chunks, position, selection state, and mass state. Mini dimensions created during a test are cleared and unregistered on rollback.
- **Temporal systems:** storm data and spawn bookkeeping, plus rifts including their sizes and next ID. Connected clients receive the restored storm and visible rifts.
- **Trader stock:** each loaded trader's in-memory inventory is restored with its stock and item references, alongside the trader entity and its chunk.
- **Registered participants:** a mod can add any other in-memory state surface on the server or client to the snapshot and have it restored and hash-checked.

What a restore does:

- **Unchanged chunks:** left alone.
- **Changed chunks:** swapped for their saved copy the way the game reloads a chunk from disk. Their entities are despawned, the saved ones are loaded with their original ids, and their block entities are initialized.
- **Players:** any player who joined after the snapshot is forgotten, so a later player of the same name starts fresh. A connected player is put back:
  - its health, satiety, body temperature, damage over time, character class, traits and every other key of its attribute trees, written into the live trees so the behaviours that hold a sub-tree keep holding the right one;
  - its stats and the health behaviour's max health modifiers;
  - its spawn point, role, permanent and runtime privileges, deaths, movement settings and mod data;
  - a player that died is revived the way the game respawns one, then given its saved state.

  Its client is sent the whole entity and its player data, and the rollback waits until the client sees the player alive or dead as the server does, with the server's health and no death dialog.
- **Mod data:** each key of the save game's and of each loaded map region's mod data is put back, removed if the snapshot did not have it. A region that changed is sent again to the clients that have it.
- **Server state and native mod caches:** the captured values are restored and checked under stable participant names. Ownership and journal updates, mechanical network removal and state packets, and weather state are sent to connected clients.
- **Calendar and weather:** put back before chunks, then sent to connected clients. Time can go backwards: a mod that keeps the time in memory resets on `pharos:rollback:restored`.
- **Temporal systems:** restored after the world and players, then sent to connected clients. Refusing `temporalStormData` or `rifts` in `WorldRestoreFilter` also keeps that system's live runtime state.
- **Background work:** Pharos waits for its tracked engine queues to become idle before and after the restore, so a pending lighting, chunk, random-tick, spawn or pathfinding job cannot write stale state after the rollback.

Not restored automatically: chunks first loaded after the snapshot and unloaded again, arbitrary state a mod has not registered, and C# event handlers a test added (such as `Api.Event.PlayerJoin += ...`). A chunk that unloads during a test is saved with its changes. A restore that fails leaves the next test a freshly booted server.

Pharos snapshots the native runtime systems it knows about and restores their cached fields as well as their save-game bytes. Arbitrary mod-owned state cannot be inferred from serialized world data; register it with `RollbackStateParticipants` so every strict rollback can restore it and report a named hash comparison. A mod can also handle `pharos:rollback:restored` for transient state it deliberately does not include in a snapshot. Regions load and generate on the chunk thread, which may write a region's mod data while it is recorded; a region caught that way is left out. A key stored with null counts as absent. A world save during a test, such as a player leaving, rewrites the game's own keys, which then count in `ModDataKeysRestored`. The weather system writes a region's mod data whenever that region's weather changes, so while the weather changes on its own, regions may be counted in `MapRegionsRestored` and sent again after every rollback.

The counters that order packets always keep their live value: `positionVersionNumber` and `onHurtCounter` in `WatchedAttributes`, `tick` and `tickDiff` in `Attributes`. The server config's temporary privileges (`GrantTemporaryPrivilege`) are restored. The server drops a stat category a test added, but the client keeps it, with the test's values, because a client only overwrites the categories the server sends: client code that reads such a stat still sees the test's modifier. Modifiers a test added to a category that existed at boot are put back on the client too. A respawn the client requested before the rollback, still in flight, can land after it.

### Opting keys out

A key a class wants to keep from test to test, such as lifetime statistics, is opted out by overriding a hook. A refused key keeps its live value, whether or not the snapshot had it:

```csharp
[ServerWorld(Isolation = Isolation.Rollback)]
public class EconomyTests : ClientServerScenarioBase
{
    // Save-game, map region and player mod data keys.
    protected override bool RestoreModData(string key) => key != "mymod:lifetimeStats";

    // Top-level keys of the joined player's WatchedAttributes and Attributes.
    protected override bool RestorePlayerAttribute(string key) => key != "mymod:reputation";
}
```

`ServerScenarioBase` has `RestoreModData` only: its test players leave before the rollback, so it never restores a connected player. Both hooks run on the server's game thread; a hook that throws fails the rollback. `EmbeddedServerHost.RestoreSnapshot(snapshot, new WorldRestoreFilter(modData, playerAttribute))` takes the same filters and returns a `WorldRestoreResult` with what it put back.

### Listeners a test leaves

Before the world is restored, the rollback removes what was added since the world was captured:

- tick listeners, delayed callbacks and event-bus listeners whose handler is the test's own: compiled into the test class's assembly or a base class's, lambdas and local functions included. Override `IsTestListener(Delegate)` to judge otherwise;
- every block-position delayed callback scheduled since, whoever scheduled it and in whatever chunk, such as water still spreading: it carries on a change the restore undoes.

Listeners the game or mods registered stay. A mod resets its own state on `pharos:rollback:restored`. Game event logs a test left open (`Host.Events.Record`) are closed before the rollback.

### Mods and rollbacks

Pharos fires two events on the server's event bus, on the game thread:

| Event | When |
|-------|------|
| `pharos:rollback:captured` (`RollbackEvents.Captured`) | Once, when the world is captured after boot. |
| `pharos:rollback:restored` (`RollbackEvents.Restored`) | After every rollback, before the next test starts. |

The data is a `TreeAttribute` with `test`, the test whose world was captured or rolled back, and, for `restored`, `chunks`, how many chunks were restored. A mod that caches world state listens for `restored` and reloads it:

```csharp
api.Event.RegisterEventBusListener((string name, ref EnumHandling handling, IAttribute data) =>
{
    if (name == "pharos:rollback:restored") myCache.Clear();
});
```

The scenario class gets the same through `OnRollbackCaptured()` and `OnRollbackRestored()`, which it can override. Listeners the class registers in `OnRollbackCaptured()` live as long as the server; the ones a test registers are removed by the next rollback, so a listener a test registers for `restored` is gone before the event fires. A handler or hook that throws fails the rollback, and the next test boots a fresh server. What the handlers log counts against the next test. Do not step the server from a handler.

### Registering mod-owned rollback state

Register state that is not stored in the world snapshot, such as a mod's cache, dimension manager,
network-channel view or work queue. A participant supplies an isolated snapshot, a restore operation
and a stable state string. Pharos restores and verifies it on every scenario rollback and includes
its name in `IsolationReport.Participants`:

```csharp
public sealed class EconomySystem : ModSystem
{
    private readonly Dictionary<string, int> _balances = [];
    private IDisposable? _rollback;

    public override void StartServerSide(ICoreServerAPI api)
    {
        _rollback = RollbackStateParticipants.Register(api, new EconomyRollback(_balances));
    }

    public override void Dispose() => _rollback?.Dispose();
}

public sealed class EconomyRollback(Dictionary<string, int> balances) : IRollbackStateParticipant
{
    public string Name => "mymod:economy";

    public object Capture(ICoreAPI api) => new Dictionary<string, int>(balances);

    public void Restore(ICoreAPI api, object? snapshot)
    {
        balances.Clear();
        foreach ((string player, int amount) in (Dictionary<string, int>)snapshot!) balances[player] = amount;
    }

    public string StateHash(ICoreAPI api) => string.Join("\n", balances.OrderBy(pair => pair.Key)
        .Select(pair => $"{pair.Key}:{pair.Value}"));
}
```

Register on the client API too when the client keeps a separate cache. A participant must be
registered before the rollback baseline is captured. `PharosAssert.RollsBackCleanly(host, dirty)`
uses the same built-in and registered state checks for a focused live regression test.

### Isolation report

`Isolation` tells a test how its server was made ready:

| `Kind` | Meaning |
|--------|---------|
| `FirstBoot` | The class's first test booted it. |
| `RolledBack` | The previous test's server was kept and its world rolled back. `ChunksRestored`, `PlayersRestored`, `ModDataKeysRestored`, `MapRegionsRestored`, `ListenersRemoved`, `DataFilesRestored` and `Duration` say what that took. |
| `Recycled` | The previous test's server was kept as it was. |
| `Restarted` | It was booted again. `Reason` says why when a rollback was expected: the previous test stopped the server or timed out, its rollback failed, or another class used the pooled server in between. |

Each test's output ends with how it was made ready, how it left the server, and a summary of the class so far:

```
isolation: rolled back (12 chunks, 1 player, 2 mod data keys, 1 map region, 3 listeners removed, 31 participants, 340 ms)
after this test: rolled back (4 chunks, 0 listeners removed, 0 participants, 120 ms)
MyTests so far: 1 first boot, 6 rolled back
```

A test's output shows in test explorers, in trx files, and in the console with `--logger "console;verbosity=detailed"`. `IsolationReport.Participants` lists the state surface names and their result; a failed test's `run.json` holds the report as `isolationReport`.

With `[ServerWorld(StrictIsolation = true)]` or an override of `StrictIsolation`, every rollback compares captured state hashes and fails with the names of any participants that differ. If the restore itself fails, the test also fails with an `IsolationException` naming why, instead of the next test quietly booting a fresh server. A test that timed out, or whose sandbox is kept for inspection, is not failed for it. In a client-server class that overrides `WaitForPlayerJoinOnInit` to false, nothing is ever rolled back, so `StrictIsolation` has no effect there.

The same works outside the scenario base:

```csharp
WorldSnapshot snapshot = host.TakeSnapshot();
// ... change the world ...
int restoredChunks = host.RestoreSnapshot(snapshot);
```

## Test Players

Join headless players into the server. Each one is a real multiplayer connection as far as the server can tell, with no rendering client behind it:

```csharp
[ServerScenario]
public async Task Player_CanReceiveItems()
{
    ServerTestPlayer player = await CreateTestPlayerAsync("TestPlayer");

    player.GiveItem("game:stick", 5);
    Assert.True(player.HasItem("game:stick", 5));

    player.GrantPrivilege("worldedit");
    await player.TeleportTo(100.0, 64.0, 100.0);
    await player.SayAsync("/time set day"); // runs as a command with the player as caller
}
```

A test player goes through the same join sequence as a real client, packet by packet:

1. Over an in-memory socket of its own, the player sends the login token query and its identification.
2. Once the server has spawned the player entity, the player sends the join request. The server answers it by setting up the inventories and streaming the world.
3. The player reports itself loaded and ready, which makes it a playing player.

So everything the server does for a real player also runs for a test player: the `PlayerJoin` and `PlayerNowPlaying` events, mods' join handlers, chunk sending, entity tracking and the playing-player count. A connection over an in-memory socket counts as local, so the server skips player verification and no auth server is involved.

Join as many players as a scenario needs. Each gets its own socket:

```csharp
var alice = await CreateTestPlayerAsync("Alice");
var bob = await CreateTestPlayerAsync("Bob");
Assert.Equal(2, Host.TestPlayers.Count);
```

`player.Disconnect()` sends the leave packet a quitting client sends. Players created in a test leave when the test ends, and the same name can join again. Outside a scenario, use `EmbeddedServerHost.JoinPlayerAsync`.

In a `ClientServerScenarioBase`, `CreateTestPlayerAsync` joins headless players next to the rendering client, which sees them as other players in the world.

A player counts as joined once it is playing and the server has sent it the chunk it stands in. The server only sends a client changes (blocks, particles, sounds) for chunks that client already has.

### Journals, books and signs

`player.Journal` reads that player's saved journal entries and discovered lore codes. `DiscoverAsync` calls the lore item's held-use hook for the active hotbar slot and returns the newly unlocked chapters:

```csharp
ServerTestPlayer alice = await CreateTestPlayerAsync("Alice");
ServerTestPlayer bob = await CreateTestPlayerAsync("Bob");
Item lore = Server.RunOnGameThread(() => Server.Api.World.Items.First(item => item.GetType().Name == "ItemRandomLore"));
alice.GiveItem(lore.Code.ToString());
ItemSlot loreSlot = Server.RunOnGameThread(() => alice.Player!.InventoryManager.ActiveHotbarSlot);
Server.RunOnGameThread(() =>
{
    loreSlot.Itemstack!.Attributes.SetString("category", "tobias");
    loreSlot.Itemstack.Attributes.SetString("discoveryCode", "return");
    loreSlot.Itemstack.Attributes["chapterIds"] = new IntArrayAttribute([0]);
});

LoreDiscoveryResult? discovered = await alice.Journal.DiscoverAsync(loreSlot);
Assert.Equal("return", discovered!.Code);
Assert.Contains(alice.Journal.Entries, entry => entry.Code == "return" && entry.Chapters.Count == 1);
Assert.DoesNotContain("return", bob.Journal.DiscoveredLoreCodes);
```

Book edits go through the server's `editablebook` message handler. The returned `BookTextSnapshot` has the title and page text the game stored; the current Survival handler truncates titles to 80 characters and combined page text to 80,000 characters. `ReadBook(slot)` reads the item state without opening a dialog.

```csharp
ServerTestPlayer alice = await CreateTestPlayerAsync("Alice");
Item book = Server.RunOnGameThread(() => Server.Api.World.Items.First(item =>
    item.GetType().Name == "ItemBook" && item.Attributes["editable"].AsBool(false)));
alice.GiveItem(book.Code.ToString());
ItemSlot bookSlot = Server.RunOnGameThread(() => alice.Player!.InventoryManager.ActiveHotbarSlot);
BookTextSnapshot saved = await Server.Text.WriteBookAsync(alice, bookSlot, "Field notes", ["north", "east"]);
Assert.Equal(["north", "east"], saved.Pages);
```

`Server.Text.Sign(position)` reads a sign's current text and font size. `WriteAsync(player, text)` sends the block entity packet on that player's connection, so the sign's own access checks still apply; it returns the text stored after the server handles the packet.

```csharp
ServerTestPlayer alice = await CreateTestPlayerAsync("Alice");
ServerTestPlayer bob = await CreateTestPlayerAsync("Bob");
Block sign = Server.Api.World.GetBlock(new AssetLocation("game:sign-ground-north"))!;
BlockPos signPos = alice.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0);
Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.SetBlock(sign.BlockId, signPos));
string stored = await Server.Text.Sign(signPos).WriteAsync(bob, "Keep out");
Assert.Equal("Keep out", stored);
```

### Clutter and bookshelf variants

`Server.Clutter.Types` lists the loaded block clutter, cluttered-bookshelf and standard-bookshelf variants. `PlaceAll(plot)` gives every variant its own cell and initializes its block entity attributes. The plot must have enough cells; it is restored when disposed.

```csharp
await using TestPlot plot = await Server.Plots.AllocateAsync(8, 8);
IReadOnlyList<ClutterPlacement> placed = Server.Clutter.PlaceAll(plot);
Assert.Equal(Server.Clutter.Types.Count, placed.Count);
```

### What a player received

`player.Received` records everything the server has sent that player, which is what a real client would have received and acted on. Every packet is counted by id, and these kinds are decoded:

```csharp
await alice.SayAsync("hello");
Assert.Contains(bob.Received.ChatMessages, m => m.Contains("hello"));

Entity hen = this.SpawnEntity("game:chicken-hen", nearAlice);
await Host.TickUntilAsync(() => alice.Received.KnowsEntity(hen.EntityId));

Assert.True(alice.Received.HasReceivedPlayerData(bob.PlayerUID));
Assert.NotEmpty(alice.Received.Particles);
Assert.Contains(alice.Received.Sounds, s => s.Name.Contains("planks"));
Assert.Equal(marked, alice.Received.HighlightedBlocks(slotId: 7));
Assert.Contains(alice.Received.BlockChanges, c => c.Position.Equals(pos));

// A mod's own network channel, deserialized by message type
var pings = Host.ModPackets<MyPing>(alice, "mymod");
```

| Member | Contents |
|--------|----------|
| `Chat`, `ChatMessages` | Chat lines, with group and chat type |
| `EntityArrivals`, `EntityDepartures`, `KnowsEntity`, `HasReceivedEntity` | Entities the server started or stopped tracking for the player |
| `PlayerData`, `HasReceivedPlayerData` | Player data about the player itself and about other players |
| `Particles`, `Sounds` | Particle spawns and sounds to play |
| `Highlights`, `HighlightedBlocks(slot)` | Block highlights per slot |
| `BlockChanges` | Block changes, single or batched |
| `ModPackets`, `ModPacketsOf<T>` | Mod channel packets |
| `IngameErrors`, `IngameDiscoveries` | In-game error and discovery messages |
| `CountsById`, `Total` | Every packet, counted by id |

`player.Received.Clear()` starts a fresh record.

### Headless player network

`player.Network` is the player's link to the server. `Configure` and `Run` degrade it like the engine client's
`NetworkDegradation`, `Sever` cuts the connection without a leave packet, and `RejoinAsync` joins the same player back under its
name and UID with its data. A headless player answers the server's pings; `Freeze` stops it reading and answering, and the server
times it out after the game's ping timeout of simulated time, so a virtual clock with one-second ticks counts it in ticks:

```csharp
using VirtualClock clock = Host!.UseVirtualClock(tickMs: 1000);
bob.Network.Freeze();
clock.Advance(TimeSpan.FromSeconds(160), TimeSpan.FromSeconds(1));
Assert.False(bob.IsConnected);
```

The engine client is not frozen this way: the game never times out a single-player client, and the engine client is one.

### Headless player actions

`player.Bot` sends the same client packets as the game client. The embedded server runs its normal
movement, block, inventory and entity interaction handlers, so permissions and mod callbacks still
apply. Every action returns a `BotResult`: `Accepted` reports the observed server-side result; for
entity actions, it means the matching attack or use event reached the bot's observer. Check entity
state separately when the effect depends on the entity or a mod handler. `Error` contains a new
in-game error from the server, and `Reason` describes a refusal without an in-game message.

```csharp
ServerTestPlayer bob = await CreateTestPlayerAsync("Bob");
BotResult walk = await bob.Bot.WalkToAsync(new Vec3d(12, 4, 10), maxTicks: 600);
Assert.True(walk.Accepted, walk.Error?.Code ?? walk.Reason);

BotResult selected = await bob.Bot.SelectSlotAsync(0);
BotResult broken = await bob.Bot.BreakBlockAsync(pos);
Assert.True(selected.Accepted, selected.Error?.Code ?? selected.Reason);
Assert.True(broken.Accepted, broken.Error?.Code ?? broken.Reason);

BotResult used = await bob.Bot.UseBlockAsync(chestPos);
IInventory chest = ((IBlockEntityContainer)GetBlockEntity(chestPos)!).Inventory;
IInventory hotbar = bob.Player!.InventoryManager.GetHotbarInventory();
BotResult moved = await bob.Bot.MoveSlotAsync(hotbar.InventoryID, 0, chest.InventoryID, 3, quantity: 1);
Assert.True(used.Accepted && moved.Accepted);
```

The bot can also place a block with `PlaceBlockAsync`, attack or use an entity with
`AttackEntityAsync` and `UseEntityAsync`, and press or release a control with `SetControlAsync`.
`WalkToAsync` sends position updates at 20 ticks per second, follows one straight line, and can
step up one block. It accepts speeds up to five blocks per second to keep each position step short,
and releases Forward if the walk is cancelled. `UseBlockAsync` sends both the start and stop
packets, so the player's hand-use control is clear when it returns. The bot does not find a route
around a taller wall or other obstruction. A block placement needs a block in the active hotbar
slot, and a container inventory must be opened before `MoveSlotAsync` can move items into it.

For deterministic multiplayer inputs, `EmbeddedServerHost.SameTick` submits queued TCP bot packets
before one server tick. For example, `QueuePlaceBlock` records the placement event on that controlled
tick; the asynchronous `PlaceBlockAsync` waits for network delivery and may be handled on a later tick.
`SameTick` rejects degraded links and UDP traffic, and its callback must stay synchronous.

### Engine-client entity interactions

In a `ClientServerScenarioBase`, `Session.Entities` aims the rendering client at an entity and sends
the engine's normal right-click entity interaction packet for its current selection. `UseAsync`
waits for the matching server interaction event. `maxFrames` covers both aiming and server event
confirmation. The embedded server processes its normal entity handlers, so the test can assert the
resulting mount state on both sides:

```csharp
Entity boat = this.SpawnEntity("game:boat-raft-aged", nearClient);
Assert.True(await Session!.Entities.UseAsync(boat));
Assert.True(await Session.StepUntilAsync(
    () => Session.Player.MountedOn?.Entity?.EntityId == boat.EntityId
        && ServerHost!.RunOnGameThread(() => ServerHost.Server.GetClientByPlayername(PlayerName)?.Entityplayer?.MountedOn?.Entity?.EntityId == boat.EntityId)));
```

### Player vitals

`player.Vitals` reads and changes the survival state the game keeps on the player entity: health, satiety and the five nutrient levels, oxygen, and body temperature and wetness. Every value comes from the game's own behaviour (`EntityBehaviorHealth`, `EntityBehaviorHunger`, `EntityBehaviorBreathe`, `EntityBehaviorBodyTemperature`), found by the name the game gives them, so nothing depends on the shape of the watched attribute trees.

```csharp
[ServerWorld(seed: 4242, playStyle: "surviveandbuild")]
public class HungerTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task Eating_RaisesSatietyAndTheProteinLevel()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("Alice");
        PlayerVitals vitals = player.Vitals;

        Assert.Equal(15, vitals.MaxHealth);
        Assert.Equal(1500, vitals.Saturation);

        // Only what is named changes, through the behaviour, so what the game derives updates.
        vitals.Set(health: 5, saturation: 300);
        Assert.Equal(5, vitals.Health);

        // Food feeds one nutrient level. The multiplier is the one a mod's food passes.
        vitals.ReceiveSaturation(250, EnumFoodCategory.Protein, nutritionGainMultiplier: 2f);
        Assert.Equal(200, vitals.Nutrition!.Protein);

        // Spending it, the way an attack or a health regeneration does, without waiting ten seconds.
        vitals.ConsumeSaturation(100);
    }
}
```

| Member | What it does |
|--------|--------------|
| `Read()` | A `VitalsReading` of every value at once |
| `Health`, `MaxHealth`, `BaseMaxHealth`, `MaxHealthModifiers`, `FutureHealth`, `HealthChangeRate`, `DamageOverTime` | The health behaviour |
| `Saturation`, `MaxSaturation`, `Nutrition` | The hunger behaviour, and `Nutrition` the five levels |
| `Oxygen`, `MaxOxygen`, `HasAir` | The breathe behaviour |
| `BodyTemperature`, `NormalBodyTemperature`, `Wetness` | The body temperature behaviour |
| `Set(health:, maxHealth:, saturation:, maxSaturation:, nutrition:, oxygen:, hasAir:, bodyTemperature:, wetness:)` | Changes what is named, and only that |
| `SetMaxHealthModifier(key, value)`, `RemoveMaxHealthModifier(key)` | What a trait or an armour piece adds to max health |
| `ConsumeSaturation(amount)` | Spends satiety the way the game does, scaled by the player's `hungerrate` |
| `ReceiveSaturation(amount, category, saturationLossDelay, nutritionGainMultiplier)` | Feeds the player the way an item does |
| `WaitForAsync(predicate, maxTicks)` | Ticks until a reading matches, and returns it |

`Read()` costs one walk of the entity's behaviours. Take one reading and keep it rather than reading again per assertion:

```csharp
VitalsReading before = vitals.Read();
Assert.Equal(15, before.MaxHealth);
Assert.Equal(1500, before.Saturation);
```

A few things the game does, worth knowing before a test asserts an exact value:

- **Max health is derived.** `Set(maxHealth:)` sets the base and lets the behaviour recompute, so the modifiers and the `maxhealthExtraPoints` stat still add to it. `SetMaxHealthModifier` is the same path a mod takes.
- **Health is clamped.** `Set(health:)` will not put the player above `MaxHealth` or below 0.
- **Hunger is skipped in creative and spectator mode.** The game neither drains satiety nor regenerates health from it there. Changing or spending hunger for such a player throws, rather than quietly doing nothing, because the value would not stick.
- **Satiety and health regeneration accumulate over game time.** For an exact value, drive the server with a [virtual clock](#virtual-clock) and read after a known number of ticks. `ConsumeSaturation` and `ReceiveSaturation` reach the same changes without waiting.
- **Body temperature follows the calendar.** It moves over game hours, so `Host.Calendar.Advance` moves it; see also [Calendar and Weather](#calendar-and-weather).

A world without the survival mod gives the player none of these behaviours. Every value reads as `null`, `vitals.IsAvailable` is false, and `Set` throws saying which behaviour is missing.

The client's copy of the same state is `Player.Vitals` in a `ClientServerScenarioBase` (see [Writing Client-Server Scenarios](writing-client-server-scenarios.md)), and `ClientServerAssert.VitalsSynced(Session, playerName)` compares the two.

### Damage, death and respawn

```csharp
[ServerWorld(seed: 4242, playStyle: "surviveandbuild")]
public class ArmorTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task AHit_GoesThroughTheModsArmor()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("Alice");
        Entity wolf = await Host!.SpawnEntityAsync("wolf-male", player.Position);

        await player.DamageAsync(10, DamageInfo.FromEntity(wolf, EnumDamageType.PiercingAttack));

        // The mod's armour took 5 off, and the health behaviour did the rest.
        Assert.Equal(10, player.Vitals.Health);
    }
}
```

`DamageAsync` goes through `Entity.ReceiveDamage`, so armour, resistances, invulnerability frames and every behaviour and mod hook run for a real hit. The `DamageInfo` says what happened:

| Member | What it decides |
|--------|-----------------|
| `Type` | Which armour resists it, such as `EnumDamageType.PiercingAttack` |
| `Kind` | What kind of thing caused it, such as `EnumDamageSource.Entity` |
| `Source`, `Cause` | The entity that hit, and the entity behind a projectile |
| `Tier` | The weapon tier, which decides how much armour gets through |
| `Knockback` | How hard the hit pushes the player |
| `OverTime(duration, ticks, effect)` | Spreads the damage out, the way a poison or a bleeding wound does |

Three things the game does, worth knowing before a test asserts an exact result:

- **A creative or spectator player takes no damage.** `EntityPlayer.ShouldReceiveDamage` refuses everything but healing in those modes, so the world's `playStyle` has to be `surviveandbuild`.
- **Damage over time is not instant.** With a `Duration` the health behaviour creates a damage-over-time effect and takes nothing off until its ticks come; `player.Vitals.DamageOverTime` lists what is running.
- **The game gives the player half a second of invulnerability after any hit**, so two hits in quick succession need a tick between them unless the `DamageInfo` asks to ignore invulnerability frames.

`KillAsync` ends the player the way `EntityPlayer.Die` does, with a death reason and `OnEntityDeath` fired, and without touching health. `RespawnAsync` sends the packet a real client sends when its player clicks Respawn on the death screen, and ticks until the player is alive again. A living player is refused rather than pretended: the server ignores the packet too.

In a `ClientServerScenarioBase`, kill the joined player with `ServerPlayer.DamageAsync(...)` and respawn it with `Player.Death.Respawn()`, which clicks the client's own button; see [Writing Client-Server Scenarios](writing-client-server-scenarios.md).

## Server Tick Control

`EmbeddedServerHost` exposes deterministic tick stepping:

```csharp
[ServerScenario]
public async Task EntityMovesToTarget()
{
    Entity entity = await Host.Entities.SpawnAsync("game:wolf-male", new Vec3d(0, 64, 0));
    Vec3d target = new(10, 64, 10);

    await Host.Entities.WaitUntilAtAsync(entity, target, radius: 1, maxTicks: 600);
}
```

## Virtual Clock

The server's time follows the wall clock by default: one `Tick()` moves it by however much real time passed, so anything that integrates `dt` depends on the machine's speed. That includes hunger, AI, a firepit's burn tick, fire spread and entity physics. `Host.UseVirtualClock` makes ticks drive the time instead:

```csharp
using VirtualClock clock = Host!.UseVirtualClock(tickMs: 50);
Host.Ticks(600);                              // exactly 30 simulated seconds
clock.Advance(TimeSpan.FromMinutes(2));       // ticks in steps of 250 ms or less
await Host.WaitForBackgroundWorkAsync();      // relight, random ticks, spawner, chunks, pathfinding idle
```

- **What follows the clock:**
  - which server systems run, and with what `dt`;
  - tick listeners and delayed callbacks;
  - `world.ElapsedMilliseconds`;
  - the server API's uptime;
  - the calendar, unless you pass `followCalendar: false`.

  Each `Tick()` moves the time by exactly `tickMs`. A tick in which the server does not run, because it is suspended, moves it by nothing.
- **Intervals:** a system or listener runs once *more* than its interval has passed, so with 50 ms ticks a 100 ms listener runs every 150 ms, each time with `dt = 0.15`. That is the same on every machine.
- **The first tick after the switch:** the simulated time starts where the server's time was. The first `dt` each system and listener gets still includes the real time since it last ran, which can be long, more than 0.4 s, after a slow setup. Every `dt` after that is exact.
- **Where the simulated time starts:** at the server's uptime, which is how long the host took to boot, so it differs between hosts. The game reads its uptime too: a creature that nobody attacked counts as attacked recently for the server's first 30 seconds, and the AI tasks of animals draw a different number of random values in that window. A seeded replay that compares two hosts therefore diverges when one boots in 27 seconds and the other in 31. Start the recording past the window: call `clock.Advance` when `clock.ElapsedMilliseconds` is below it, then `WaitForBackgroundWorkAsync`, because the ticks queue chunk work and lockstep takes a system over only when it is idle.
- **`Advance`:** each step is one tick with that `dt`, 250 ms or less by default (`maxStep` goes up to 1 s). Entity physics discards what it has to catch up on once it passes 0.4 s, so long steps lose physics time:
  - a 1 s step keeps only 0.2 s of it, losing about 80%;
  - a step near a multiple of 0.4 s keeps almost nothing.

  Hunger works in 10-second buckets. A `tickMs` above about 360 drops physics time the same way.
- **Server time in simulated seconds:** the clock is the server's single time, so these count simulated time too:
  - pings: a real TCP client that does not answer for 15 simulated seconds is kicked; in-memory clients never are;
  - autosave: every 300 simulated seconds;
  - the unloading of map regions: after 120 simulated seconds unused;
  - the AFK kick, when configured.
- **The calendar:** it moves `SpeedOfTime × CalendarSpeedMul` game seconds per simulated second while it runs, that is, while players are connected. Clients keep projecting their calendar on real time between the calendar packets the server sends, so freeze the calendar for an exact check of client and server calendars.
- **Background threads:** without lockstep, these keep their own clocks and run on real time:
  - relight;
  - random block ticks;
  - the creature spawner;
  - chunk loading and generation;
  - async pathfinding.

  What they do per simulated second therefore depends on the machine. `WaitForBackgroundWorkAsync` waits, without ticking or moving the clock, until each has an empty queue and has finished a whole pass since it last held work. Each wait takes at least one pass of every thread, so about half a second for the spawner's cycle. It throws `TimeoutException` naming the systems still busy after 30 seconds, scaled by `PHAROS_TIMEOUT_SCALE`; the message also says when the server is suspended or a thread was asked to pause (`ShouldPause`). What a pass hands to the game thread is done on the following ticks: random ticks to run, creatures to spawn, chunk columns loaded. It cannot be called on the game thread.
- **Lockstep background work:** a seeded scenario can move supported background systems onto virtual tick boundaries:

  ```csharp
  using VirtualClock clock = Host!.UseVirtualClock(tickMs: 50);
  using LockstepBackground background = Host.UseLockstepBackground(BackgroundSystems.All);
  Assert.Empty(background.Skipped); // Require this only when the scenario needs every selected system.
  Host.Ticks(200);
  ```

  `UseLockstepBackground` pauses the supported workers, runs one pass at the end of each virtual tick, and records the seed, tick size, taken-over systems, skipped systems and tick count in a failure's `run.json`. The spawner is driven on the game thread. When the server has no parallel world-generation workers, chunk generation advances one pass per tick so its game-thread completion callbacks run at the normal tick boundary. With parallel world-generation workers, Pharos reports chunks as skipped because it cannot schedule their stages deterministically. Check `TakenOver` and `Skipped`: unsupported or unavailable systems are reported with a reason. Dispose the scope before disposing the clock; disposing the clock also releases an active scope.
- **Disposing:** the server goes back to the wall clock, carrying on from the simulated time, so its time never goes backwards. A clock a test leaves in use ends with the test, before a rollback or a recycle. The server's time is never rolled back.
- **Failure artifacts:** a failure's `run.json` records the clock under `serverClock`.
- **Cost:** Pharos patches the server's time reads once per process, before anything boots, whether or not a test uses the clock. That takes about 0.4 s, and longer in a process where nothing has used Harmony yet. Without a clock, the patched reads return what the game's stopwatch says.

## Soak Tests

`Host.Simulate.DaysAsync(days, speed, monitor)` plays the server forward in game days on the virtual clock. The speed is the calendar's baseline time speed, the value `/time speed` sets. The game's default is 60, where one game day is 2880 seconds of server time. A run at speed 120 halves that, which is how the nightly `ThreeDays_NoLeaks` fits its budget, because a tick costs about 33 ms in that test. A day is the calendar's day, so the run ends on the first tick that reaches it, and a change of pace during the run, such as sleeping, is honored.

```csharp
[ServerScenario(TimeoutMs = 3_600_000), Soak]
public async Task ThreeDays_NoLeaks()
{
    await CreateTestPlayerAsync(PlayerNames.Next());
    SoakReport report = await Host!.Simulate.DaysAsync(3, speed: 120, monitor: m => m
        .EntitiesBelow(500)
        .ManagedMemoryGrowthBelow(64_000_000)
        .TickListenersStable()
        .TickMs.P99Below(50));

    report.SaveCsv(SoakReport.ArtifactPath("ThreeDays_NoLeaks.csv"));
}
```

The budgets gate the run or only report on it:

- Gating budgets fail the run at the first reading that breaks them. `EntitiesBelow`, `LoadedChunksBelow` and `TickListenersBelow` are checked at every sample. `ManagedMemoryGrowthBelow` and `TickListenersStable` are checked at checkpoints, after the background work is idle and the heap is collected. Growth is measured from the baseline, which is taken at the first checkpoint after the warm-up.
- Tick time budgets, `TickMs.P50Below` and `TickMs.P99Below`, are advisory. Wall-clock tick time depends on the machine, so a breach is recorded and written to the CSV, and it fails the run only when `PHAROS_SOAK_TIMING=enforce` is set.

Samples are taken each game hour, and checkpoints each game day. `SampleEvery`, `CheckpointEvery` and `WarmUp` on the monitor change them.

Random block ticks and the creature spawner run on their own threads, on real time. The report counts their finished passes (`RandomTickPasses`, `SpawnerPasses`) instead of driving them, so a run without a player shows none.

Opening a virtual clock costs the calendar its first 250 ms, which is 5 ticks at 50 ms. At speed 1440 one game day takes 2405 ticks rather than 2400. The cause is not isolated yet; the run still ends on the calendar's day.

A failed soak run keeps its readings in `soak.csv` and a `soak` summary in `run.json`, next to the failure. `SoakReport.ArtifactPath` returns a path under the failure artifact root, in the `soak` folder, which the nightly run uploads.

The soak tests run only in the nightly run and in a manual run with `soak` set. The quick lane and the full lane leave them out.

## Replay and State Hashes

A packet recording keeps the frame and the transport of each packet, so a replay delivers them in order.

- `RecordedSession.Load(path)` reads a recording, including the older ones that have no frames.
- `Host.Replay.ClientTrafficAsync(recording, asPlayer: "Alice")` sends the recorded client-to-server packets through a headless player's connection, one frame at a time, with the server ticking between frames. Positions are rewritten to the player's current position version, and a move of more than 128 blocks is skipped, because the server refuses it.
- `Client.Replay.ServerTrafficAsync(recording)` feeds the recorded server-to-client packets into the engine-mode client's network processor. It holds the link's live packets while it runs, and it refuses a fixture-mode client.

`Host.StateHash.Record(region, options)` hashes the chosen state after each tick until the recording is disposed. The parts are the blocks of a region (`Blocks`, which needs a region no larger than `MaxBlocks`), the loaded entities that are not players (`Entities`), and the players by player id (`Players`). Each part is folded with a stable hash, so two runs of the same state give the same hashes, and the recording saves to JSON with `Save`. `pharos diff a.json b.json` names the first tick where two recordings differ, with exit code 0 when they are identical, 1 when they diverge, and 2 when they cannot be compared.

Hashes repeat only when the scenario controls its timing and inputs. A virtual clock fixes each tick's length; `UseLockstepBackground` also moves supported background work onto tick boundaries and reseeds its random choices per tick. Without lockstep, the wall clock sets each tick's length and background threads such as random block ticks and the creature spawner run on real time, so state that depends on them can diverge between runs. Use the same world seed, mods, and input sequence in both runs. A recording's samples are taken after each tick's processing, so they cover what that tick did.

## Faults

`Host.Faults` injects server-side failures. Each fault lasts until it is disposed, and the scenario disposes the rest when it ends,
before the world is rolled back:

```csharp
using (Host!.Faults.SlowTicks(every: 4, delayMs: 500))
{
    // Every fourth tick takes 500 ms longer on the virtual clock.
}

using (Host.Faults.ThrowIn<MyModSystem>(nameof(MyModSystem.OnTick), times: 1))
{
    // The next call to OnTick throws InjectedFaultException; the server logs it and runs the next tick.
}

using (Host.Faults.FailSaves())
{
    // Each database write of a save on the game thread throws. The game logs some of these and the save completes; the chunk writes
    // escape the save, which then throws. The game's off-thread saves, which run on the chunk thread after a save, are not failed.
}

using (Host.Faults.DelayChunkLoads(ticks: 100))
{
    // A column requested now stays missing for 100 ticks.
}
```

`SlowTicks` needs a virtual clock, since a stretch on the wall clock cannot be checked deterministically. `ThrowIn` patches the
method the first time a fault names it, and the patch stays; an inlined method cannot be patched, so the target must be reached
through a delegate or a virtual call. `DelayChunkLoads` counts ticks, not time, and it is a lower bound: a load already under way
can still finish. `FailSaves` affects saves the test makes on the game thread, not the chunk thread's off-thread saves, so a chunk
those saves write is stored whatever the fault says. The game clears a chunk's dirty mark before it writes the chunk, so a chunk whose write
failed is left clean in memory. A later change marks that chunk dirty again, allowing a later save to write it to disk. However, if other chunks in the column were never previously saved, SQLite holds only a partial column; on restart, the engine discards any column with missing chunks and regenerates it from scratch. Scenarios that check later save recovery therefore save the world before the fault so all chunks in the column exist on disk.

## Calendar and Weather

`Host.WaitForNightSkipAsync` uses the game's eligibility rule: every online player in `Playing`
state except Spectators must be sleeping, and the calendar must advance by at least six in-game
minutes after all eligible players are asleep. Its `timeout` is a deterministic budget converted
at 20 server ticks per second. Use `WaitForNightSkipTicksAsync` to set that budget directly.

`Host.Calendar` reads and sets the world's calendar. The game's clock follows the wall clock: while players are connected it moves 30 game seconds per real second, and with nobody connected it stands still. A test that needs exact times freezes it first:

```csharp
Host!.Calendar.Freeze();
Host.Calendar.SetTime(hourOfDay: 22);           // the next 22:00
Host.Calendar.SetDate(year: 1, month: 7, day: 4); // keeps the time of day
Host.Calendar.Advance(TimeSpan.FromHours(30));  // at once, as /time add does
EnumSeason season = Host.Calendar.Season;          // at the spawn point
```

- Every change lands on a whole second and is sent to clients at once.
- `Freeze()` stops time on the server and its clients, as `/time stop` does in effect: hunger and health regeneration stop with it, weather transitions do not. `Unfreeze()` lets it run again; it does not undo `/time stop`, which stops time another way. `IsFrozen` is also true after `/time stop`.
- `Advance` jumps. Game systems that work from the time passed, such as crops and snow, catch up on their next update.
- `Month` runs from 1 to 12, `Year` from 0. `Season` is the season at the spawn point; `GetSeason(pos)` depends on latitude.

`Host.Weather` sets the weather, through the game's essentials mod, which every world loads:

```csharp
Host!.Weather.SetPattern("overcast");               // every loaded region
Host.Weather.SetWind("still", at: player.Entity!.Pos.AsBlockPos);
Host.Weather.SetPrecipitation(1);                  // world-wide, -1 to 1; null hands it back
Host.Weather.StopChanges();                        // no new patterns, winds or events
```

- The game simulates weather per map region and blends the four regions around a position, so `at` sets those four. Without it, every loaded region is set. Regions that load later start with weather of their own.
- `PatternAt(pos)` and `WindSpeedAt(pos)` read it back at once. `Patterns` and `Winds` list the codes; an unknown code throws, listing them.
- `StopChanges()` finishes any change under way and stops patterns, winds and weather events from changing on their own. Precipitation still follows the calendar: freeze the calendar or override precipitation to hold it too.

A rollback puts the calendar and the weather back as they were after boot.

## Mechanical networks

`Host.Mechanics.NetworkAt(pos)` returns a copy of the loaded network values and its nodes. Node torque, resistance and
gear ratio are sampled from the game's own network integration call. These values are null until the node takes part in
an integration; reading the snapshot does not call a device's torque method a second time.

The speed waiters advance server ticks and honor cancellation and a maximum tick budget. `SettleAsync` requires the
network to be fully loaded and counts consecutive server-tick samples within the supplied tolerance. Use a virtual
clock when the elapsed game time must be exact:

```csharp
using VirtualClock clock = Host!.UseVirtualClock(tickMs: 50);

MechanicalNetworkSnapshot running = await Host.Mechanics.WaitForSpeedAsync(
    quernPos, network => network.Speed > 0.1f, maxTicks: 600);
MechanicalNetworkSnapshot settled = await Host.Mechanics.SettleAsync(
    quernPos, maxTicks: 600, tolerance: 0.01f, stableTicks: 5);

MechanicalNodeSnapshot? gearbox = settled.MemberAt(gearboxPos);
Assert.NotNull(gearbox?.GearRatio);
Assert.NotNull(gearbox?.Torque);
Assert.NotNull(gearbox?.Resistance);

Host.Mechanics.Rebuild(quernPos);
Host.Mechanics.Break(axlePos);   // Removes and saves the block and its entity data.
Host.Mechanics.Rejoin(axlePos);  // Restores the block and rebuilds adjacent networks.
Host.Mechanics.RecordConsumerWork(quernPos, unitsCompleted);
```

`Break` and `Rejoin` use the server block accessor, so the game's node lifecycle handles network splits and merges.
`RecordConsumerWork` records the count supplied by the scenario under the consumer block code. The driver publishes
`mechanics.speed.reached`, `mechanics.speed.wait-ticks`, `mechanics.speed.settled`, `mechanics.settle.ticks`, and
`mechanics.consumer.work` through the scenario metrics collector.

For a connected client, `ClientServerAssert.MechanicalSpeedSynced(session, pos, tolerance)` checks the client network
identifier and its interpolated speed against the server network.

## Tick Listeners and Fast-Forward

`Host.TickListeners` lists the server's game tick listeners and delayed callbacks, the ones block entities do their work in, and runs the ones at a block position on simulated time:

```csharp
BlockPos pos = new(512000, 4, 512000);
var listeners = Host!.TickListeners.At(pos);
Assert.Contains(listeners, l => l.Mod == "mymod" && l.IntervalMs == 100);

FastForwardResult run = await Host.TickListeners.FastForwardAsync(pos, TimeSpan.FromMinutes(2), step: TimeSpan.FromMilliseconds(100));

Host.RunOnGameThread(() => Api!.World.BlockAccessor.SetBlock(0, pos));
PharosAssert.NoTickListenersAt(Host, pos);
```

### Listing

- `All()`, `Of(modId)`, `At(pos)`, `OfEntity(entityId)` and `OfType(type)` list listeners. `Callbacks()` and `CallbacksAt(pos)` list delayed callbacks.
- Each `ServerTickListenerInfo` gives:
  - `Id` and `IntervalMs`;
  - `Kind`: `Block` when it was registered with a position, as `BlockEntity.RegisterGameTickListener` does;
  - `Pos`: that position, or, for a plain listener, the position of the block entity its handler belongs to;
  - `Handler`, the type and method;
  - `Mod`, by the assembly of the object the handler is bound to;
  - `OwnerType`, that object's type: the block entity, a behavior, an entity;
  - `EntityId`, for an entity or one of its behaviors;
  - `SinceLastRunMs`, which is negative while an initial delay is pending;
  - `Manager`: the server has two event managers, and ids count up separately in each.
- Callbacks give `DueInMs` instead of the interval and the time since the last run.
- A vanilla firepit has four listeners:
  - `OnBurnTick` every 100 ms and `On500msTick` every 500 ms;
  - the 10 s inventory tick of `BlockEntityContainer`;
  - `onTick` of its `BEBehaviorTemperatureSensitive`, every 1900 to 2099 ms.

  `OfType` matches the first three.
- A lambda's target is a compiler-made closure, so its `Mod` comes from the closure's assembly. Its `OwnerType` is the closure, and `Pos` and `EntityId` stay null unless it captured nothing but `this`.

### Fast-forward

`FastForwardAsync(pos, span, step)` runs everything tied to `pos` (listeners and callbacks, block and plain, in both managers) for `span` of simulated time, at once, on the server's thread. A firepit cooks and a quern grinds as far as they would in that time, without waiting real seconds.

- **Steps.** `span` is cut to whole milliseconds. Simulated time moves `step` at a time. The last step is shorter if `span` is not a multiple of `step`. `step` is whole milliseconds, at least 1. By default it is the smallest interval at `pos`, or 50 ms when there are only callbacks.
- **When a listener runs.** Each step, a listener runs once if at least its interval has passed since it last ran, with `dt` the simulated time since then. When `step` divides the interval, `dt` is exactly the interval. The game itself waits for strictly more than the interval: on a 50 ms tick it runs a 100 ms listener every 150 ms. A fast-forward runs it every 100 ms.
- **Order.** Within a step, listeners run by interval, then id, across both kinds and both managers; the game runs plain listeners first, then block listeners, in list order. Due callbacks run after the listeners, by due time. Each callback is taken out before it runs, with `dt` the time it is late.
- **Errors.** As in the game, an error goes to the listener's error handler: a block entity's logs it, so read `Host.Logs`. A block listener whose handler throws keeps its last run time, so it is called again every step. A listener or callback with no error handler stops the run with its exception.
- **Changes during a run.** Handlers may register and unregister listeners and callbacks, or remove their own block:
  - a listener or callback registered at `pos` joins the run, with its initial delay;
  - one that is removed is not called again;
  - the run stops early once nothing is left at `pos`, and `Simulated` says how far it got.
- **Nesting.** A fast-forward inside a handler throws `InvalidOperationException`.
- **The result.** `Calls` counts calls per listener; `CallsTo(listener)` reads it. `CallbacksRun` counts callbacks.

#### How it fits with real time

A run starts every listener afresh, from now. The real time a listener was owed (less than one interval) is dropped, so a run is exact and repeatable.

The exception is a listener that has not run since the previous fast-forward: it carries on from where that run left it. So 60 s in one run and 30 s twice end in the same state, as long as each part is a whole number of steps.

Afterwards, every listener and callback is moved back to real time. The next tick owes a listener only what the run left over, not the span, and a callback with 4 s left still has 4 s left.

#### What it does not move

Only the listeners and callbacks at `pos` run. These stay where they were:
- `world.ElapsedMilliseconds`;
- the calendar;
- weather;
- every other block entity and system.

Handlers that measure time with them see none pass. Two examples:
- A quern drops a player who stopped turning it 1 s after their last turn, by `ElapsedMilliseconds`. Under a fast-forward it never drops them, and keeps grinding.
- A firepit turns from extinct to cold after 2 game hours, by the calendar. Move `Host.Calendar` for that.

#### Clients

In a client-server test, the client's copy of the block entity catches up when the server sends it, on the next `Host.Tick()`.

#### Randomness

Some block entities use the world's random numbers. A firepit's temperature behavior cools it in the rain, at random. Call `Host.Weather.SetPrecipitation(0)` and `Host.Calendar.Freeze()` when two runs must match.

### Leftover listeners

`PharosAssert.NoTickListenersAt(host, pos)` fails, listing them, while any listener or callback is still tied to `pos`. Breaking a block removes its block entity's listeners at once, so it can run right after.

Blocks also schedule callbacks of their own, such as liquid flow. Pass `includeCallbacks: false` to check listeners only.

## Seeded randomness

Almost all of the game's random numbers come from unseeded generators, such as `World.Rand`, the static generators behind drops and crop growth, and those that systems, blocks and entities hold. `[Seeded]` seeds them before each test it covers, so a test can assert exact outcomes and a failure can be replayed:

```text
[assembly: Seeded]                       // every scenario test in the assembly

[Seeded]                                 // a stable hash of each test's name
public class DropTests : ServerScenarioBase
{
    [ServerScenario, Seeded(1234)]       // a fixed seed
    public void Grass_DropsSeeds_Sometimes() { }
}
```

- Seeding is opt-in. A test that no `[Seeded]` covers keeps the game's own generators. `[assembly: Seeded]` gives every test the hash of its name by default.
- The nearest attribute wins: the test's, then the class's, then the assembly's.
- The seed of a hash is the same on every machine and every run. It is taken from the class's full name, the method and the theory arguments.
- The test's output starts with the seed, after the versions: `Random seed: 1234 ([Seeded] on the method). Replay it with PHAROS_RANDOM_SEED=1234.`
- A failure's `run.json` has `randomSeed` and `randomSeedSource`; see `docs/failure-artifacts.md`.
- `PHAROS_RANDOM_SEED=1234` replaces the seed of every test that `[Seeded]` covers. Run the one test with it to replay its failure.
- Only the scenario attributes read `[Seeded]`. Under a plain `[Fact]`, call `Host.Random.Seed(n)` yourself. It seeds the statics of the calling assembly too; `Seed(n, assemblies)` names more.

`Host.Random` does it by hand, at any time in a test:

```csharp
Host!.Random.Seed(42);                   // re-seeds, undoing the earlier seeding
int? seed = Host.Random.CurrentSeed;     // null while the game's own generators run
Host.Random.Restore();                   // the game's own generators again
IReadOnlyList<SeededRandom> seeded = Host.Random.Seeded;
Assert.Empty(Host.Random.Unseeded.Where(u => u.Assembly == typeof(MyMod).Assembly));
```

A seeding happens when the body starts, after the boot or the rollback, and is undone when the test ends, in every isolation mode. A reseed during the test adds a line to the test's output. In a client-server scenario, `SeedRandom(n)` reseeds both sides; `ServerHost.Random.Seed(n)` reseeds only the server and the statics.

What is seeded:

- every generator gets a stream of its own, derived from the seed and the generator's name, so one system drawing more does not shift another;
- `World.Rand` on each side (`ServerMain.rand`, `ClientMain.rand`): one stream per thread, named after the thread;
- the static generators of the game, of the side's mods and of the test assembly, such as `BlockDropItemStack.random` and `BlockEntityFastForwardGrowth.rand`. They are seeded in place, so every holder sees the seeded stream;
- the generators held by the side's systems, mod systems, blocks, items and their behaviours, loaded entities, block entities and their behaviours;
- the entities and block entities the side makes during the test. Each is seeded once, right after the game's call to its `AfterInitialized` or `Initialize` returns, so fields an override sets after calling the base method are covered too. Each is keyed by its code, where it is, and how many of it came before in the test, never by its entity id;
- `[ThreadStatic]` generators, such as `NatFloat`'s and the AI tasks', on the server's game thread and an engine-mode client's thread.

`Host.Random.Unseeded` lists what Pharos cannot seed, each entry with its `Assembly`:

- generators created inside methods with no seed, or with a seed taken from a clock (`Environment.TickCount`, `DateTime.Now`, a `Stopwatch`, `Guid.NewGuid`, `ElapsedMilliseconds`, `string.GetHashCode`);
- instance fields of objects Pharos does not reach, and fields set to a new generator after Pharos seeds them;
- `[ThreadStatic]` fields, which are seeded only on the game threads;
- anything a seeding failed on.

When a scenario reads this list, each source from a loaded mod is also written once as a warning in that scenario's output.

Pharos reads the code of the game and the mods once per process, when the first host boots. That takes about a second for the game. It patches, before the world ticks, the methods that initialize entities and block entities. Code it meets later, such as a mod loaded on a reconnect, is read at the next seeding.

Limits:

- **The draws become replayable, not the whole simulation.** Unless a virtual clock drives the server (see "Virtual Clock"), the server's tick length follows the wall clock, so how many draws a tick makes can change from run to run. Assert on what a seeded call produces, rather than on what many ticks add up to.
- **Work on other threads is reproducible in what it draws, but not in when it runs.** Examples are the random block ticks, chunk loading, and the client's particles. A static generator that several threads share, such as `BlockDropItemStack.random`, which the client and the server share in one process, interleaves in timing order.
- **Thread-pool threads and a fixture-mode client are not replayable.** Thread-pool threads have no name and share one stream per generator. A fixture-mode client runs on the test's own thread, so its `[ThreadStatic]` generators are listed in `Unseeded` rather than seeded.
- **Entities and block entities that a mod initializes through a non-virtual call, or by calling the base method directly, are not seeded when they are made.**
- **Pharos seeds the fields declared on the objects it reaches, not objects nested inside them.** It does not cover a generator that a mod copied somewhere else from a `ThreadLocal` that Pharos replaced.
- **A `Random` subclass that draws in methods of its own may keep state the seed does not reach.** Such generators carry a note in `Seeded`.

## Staging Server Mods

Use `[ServerMods]` to load mods before server boot:

```csharp
[ServerWorld(seed: 42)]
[ServerMods("path/to/mymod.zip")]
public class ModIntegrationTests : ServerScenarioBase
{
    [ServerScenario]
    public void ModRegistersItsBlocks()
    {
        var block = Server.Api.World.GetBlock(new AssetLocation("mymod:myblock"));
        Assert.NotNull(block);
    }
}
```

## Data Files

Use `[DataFiles]` to put a file, such as a mod's config, into the server's data folder before it boots. A `{{pharos:port:NAME}}` placeholder in it becomes a free port, which `DataFilePort("NAME")` reads back:

```csharp
[ServerMods("mods/mymod.zip")]
[DataFiles("Fixtures/mymod.json", To = "ModConfig/mymod.json", Side = EnumAppSide.Server)]
public class MyModConfigTests : ServerScenarioBase
{
    [ServerScenario]
    public void TheModListensOnItsPort()
    {
        using TcpClient tcp = new();
        tcp.Connect("127.0.0.1", DataFilePort("metrics"));
    }
}
```

A rollback puts changed data files back. See [Data files](data-files.md).

## Watchdog

Tests that wedge or run too long fail automatically. The default watchdog is 120 seconds. Override per scenario:

```csharp
[ServerWorld(seed: 1)]
public class QuickTests : ServerScenarioBase
{
    [ServerScenario(TimeoutMs = 30_000)]
    public void FastTest() { }
}
```

## Hostile and story encounters

Use `Server.Encounters` to inspect a live boss and wait for an actual AI task or phase. Erel and
Eidolon have different native states: an Eidolon starts dormant and its health threshold for
additional slam spawns is half health; Erel fights in either dimension and becomes annoyed when
defeated, without needing to die. `BossView.Read()` captures state, health, maximum health,
dimension, health-bar visibility, the running native attack tasks, and Erel's last attack time
in one game-thread read. Use `ChangeErelDimension(boss, dimension)` to exercise Erel's
actual dimension transition in an arena whose destination dimension is prepared.

Use a fresh, isolated arena for Erel, and prepare the terrain and players with the usual
server fixtures. The helper creates a native devastation location if none exists and registers
the spawned Erel with the game system so another is not spawned by the native manager.
`game:erel` and `game:eidolon` resolve to the corrupted Erel and immobilized Eidolon;
explicit native variant codes also work. The arena location persists for the lifetime of that
world. The helper does not force any attack to run. The generic entity driver can spawn
drifters, shivers, bells and bees, and `WaitForTaskAsync(entity, taskCode)` waits for native AI
tasks on them (such as `bellalarm`). Waits use a native virtual clock and a bounded tick budget.

A downed player is a dead player still within the native revival window, not a living player
with low health. Inspect it with `Server.Encounters.Downed(player)`. Equip the helper with a
native healing item that can revive (for example `game:poultice-linen-horsetail`), place the
helper in reach of the target and call `ReviveAsync(downed, helper)`. It uses the bot's actual
Ctrl and held-item packets with the target entity selection. The game determines the result
and consumes the item. For other creatures use `WoundPhase`, `HoursUntilRevival` and
`ReviveSimpleAsync` with a helper holding the required repair item.

For corpse return, place a native teleporter, record an actual player death elsewhere, respawn
the player, equip the required fuel and put the player's feet on the pad
(`Y + 0.125` for the vanilla block). `Server.Encounters.CorpseReturn.UseAsync(player, pos)`
uses the real block interaction to fuel it, delivers the native collision hook for a headless
player while its feet touch the pad, and waits for the native warmup and teleport. The returned
position is the actual arrival, not a configured destination.

Gliding is a client-side input path. Equip an actual glider in a backpack slot, use the real
client's Jump action while airborne in a client-server scenario, and inspect native movement
with `Server.Encounters.Gliding(ServerPlayer)`. The driver does not set a gliding control,
equip an item automatically or bypass the game.

## Travel and movable dimensions

The travel driver operates on placed vanilla devices. A link configures both native
teleporter locations; the game still decides when the movement occurs.

```csharp
Server.Teleport.Link(padA, padB);
BotResult trip = await bob.Bot.WalkIntoAsync(padA, maxTicks: 300);
Assert.True(trip.Accepted, trip.Reason);
Assert.Equal(padB, Server.Teleport.Target(padA));
```

The bot needs a clear, straight path to the pad, a living connected player and
a destination away from the entrance. It sends normal movement packets and
delivers the native collision callback only during contact. It does not send its
own teleport request. Broken static translocators require the normal repair
interactions: select metal parts (two consumed), then select temporal gears
(one consumed per interaction; the required count follows the player's traits).
`Server.Teleport.Translocator(pos).Read()` reports progress and the target;
`RepairAsync(player)` performs one interaction with the held item.
Once repaired, `Activate(target)` supplies an explicit ordinary-world destination
instead of requesting random world generation. Use `Unlink(pad)` to clear a teleporter.

`await bob.ChangeDimensionAsync(2)` switches the native player and waits for a
fresh packet containing the destination chunk, not only the dimension field.
Pharos creates an empty alternate-dimension column if needed, so prepare
terrain appropriate for the test. For pre-existing terrain, first use
`await Server.Teleport.LoadDimensionColumnAsync(cx, cz, dim)` to load the saved
column rather than creating an empty one. For new fixtures, use
`Server.Teleport.CreateDimensionColumn(cx, cz, dim)`, which never replaces a loaded
column. Dimension 1 is reserved for movable blocks.
For a real loopback client use `await Session!.ChangeDimensionAsync(2)`, which
also waits for its native world to load the destination. The vanilla dimension-switch
channel must be enabled at boot (for example, use `surviveandbuild` with
`loreContent: true` and `allowTimeswitch: true` in the scenario world configuration).
`ClientServerAssert.SameDimension(Session)` compares the actual client and server.

```csharp
int ship = Server.MiniDimensions.Create(
    [new MiniDimensionBlock(0, 0, 0, "game:rock-granite"),
     new MiniDimensionBlock(1, 0, 0, "game:rock-granite")],
    origin: deck);
Server.MiniDimensions.Move(ship, new Vec3d(0, 0, 10));
MiniDimensionState state = Server.MiniDimensions.Read(ship);
Assert.Equal(2, state.Blocks.Count);
```

The other overloads accept a loaded inclusive region (copied, not cut) or a
native `BlockSchematic`. Coordinates in the block list are local offsets from
the movable origin. Region copying does not transfer block entity inventories;
the schematic overload uses the native mini-dimension paste operation.
`Move` updates the server's native transform; it does not rewrite block data.
`ClientServerAssert.MiniDimensionSynced(Session, ship)` waits for the actual
block contents on the engine client (use it in `TryStepUntilAsync`). Vanilla chunk
packets don't carry a movable transform: a ship/elevator mod must sync its
own carrier entity or transform. Pass `includeOrigin: true` to also assert the
client native accessor origin after it has been synchronized by the mod.
World rollback restores previously loaded dimension chunks and native movable
state and removes newly created alternate chunks and mini dimensions.

### Structures, settlements, story locations and loot

Use a standard world with the appropriate world-generation settings and restart isolation when placing structures. `Server.Structures.Generated(area)` reads native map-region records intersecting the loaded area, including the definition, native schematic code, group, bounds and claim status. `PlaceAsync(code, pos, rotation)` loads the neighbouring columns and calls the native structure generator; rotation is a quarter turn in degrees, or `null` for native orientation selection. A rejected placement returns a reason rather than inventing a structure. `TryVillageAsync(code, pos)` invokes the native settlement generator and returns its actual registered parts.

`Server.Structures.Story.Locations` and `.Missing` read the story generator's registry. `Dungeons()` exposes the native dungeon locations (which represent plans; the native registry does not report completed chunk generation, so `Generated` is null). `PlanDungeon(code, pos, minTiles, maxTiles, seed)` runs the native tiled-dungeon planner against current structure obstacles without stamping blocks. To test generation rather than planning, load the chunks of a naturally registered dungeon in a standard world, then inspect the actual blocks and container contents. The native location bounds describe the underground plan; staircase and surface tasks may extend above that range. The live regression `DungeonGenerationLiveTests.NativeWorldgenMaterializesCompleteDungeon` loads both portions, checks every planned tile against the rotated schematic and native generated records, and reads imported block entities and container loot. It distinguishes fixed cells from climate-dependent layers, fluid simulation, generator-only metadata and the native deposit/cave-decoration post-pass.

`Server.Structures.Loot.Roll(vesselCode, rolls, seed)` calls the native vessel drop routine; the ItemStack overload resolves native stack or loot randomizers. Repeated rolls with the same seed and unchanged definitions are reproducible, and the driver restores the original random source and definition order. `Contents(pos)` reads copies of actual container stacks. `LootResolves` checks registered vessel and static stack-randomizer definitions, and the original stack mappings of schematic block entities. `MinDistanceRespected` compares generated records' centers with the configured group minimums; a multi-part settlement should instead be tested by trying placement at distinct anchors (the native records do not preserve the anchor).

Call `Server.Structures.Publish(area, key)` for count and density, or `LootDistribution.Publish(key)` for roll counts and an optional caller-supplied value per roll. None of these metrics infers the value of an item from its name.
