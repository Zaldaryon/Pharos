# Inspection API Reference

Pharos provides several inspection classes that expose the client's rendering internals to test code. Each inspector targets a specific subsystem and uses Harmony patches or reflection to capture state without modifying the game's behavior.

## Client internals: renderers, tick listeners, particles and highlights

These read an engine-mode client's own registries while it plays: what a mod registered, and
what it does frame by frame. A fixture-mode client runs none of it, and these throw
`InvalidOperationException` there. Each record names the mod its code belongs to, by the
assembly the code is in. The game's own content counts as its mods' (`essentials`, `survival`,
`creative`). `null` means the engine's own systems, or a helper of the game's API that a mod uses,
such as a block entity's animation renderer.

### Renderers

```csharp
RendererInfo mine = Assert.Single(Client.Renderers.Of("mymod"));
Assert.Equal(EnumRenderStage.Opaque, mine.Stage);
Assert.Equal(30, await Client.Renderers.CountCallsAsync(mine, frames: 30));
```

- **Listing.** `All()`, `Of(modId)` and `At(stage)` list renderers in the order the game calls
  them. Each `RendererInfo` gives:
  - `Stage`, `Index`, `RenderOrder` and `RenderRange`;
  - `ProfilingName`, the name the mod registered it with;
  - `TypeName`: for a `DummyRenderer`, the type and method of its action;
  - `Mod`.
- **Counting.** `CountCallsAsync(renderer, frames)` and `CountCallsAsync(frames)` (every renderer)
  step the frames, the whole session's in a client-server test, and count each stage the game
  runs.
- **Conditional stages.** Some stages do not run every frame:
  - `Ortho` stops while the GUI is hidden;
  - `OIT` needs the transparent pass on;
  - the shadow stages need shadows on;
  - nothing renders before the player and the blocks around them have loaded.

### Tick listeners and callbacks

```csharp
TickListenerInfo listener = Assert.Single(Client.TickListeners.Of("mymod"));
Assert.Equal(50, listener.IntervalMs);
int calls = await Client.TickListeners.CountCallsAsync(listener, frames: 120);
```

- **Listing.** `All()`, `Of(modId)` and `Callbacks()` list plain and block listeners and delayed
  callbacks. Each gives its id, its interval or time left (`DueInMs`), its block position, its
  handler (type and method) and its mod.
- **Timing.** The client runs a listener once its interval has passed on its own clock, which
  follows real time, not the frames' `dt`: how many calls some frames make depends on how long
  they take. Assert against what the mod counted over the same frames, or that there was at
  least one call.
- **Counting.** `CountCallsAsync(frames)` counts every listener at once. While a count runs, each
  listener's handler is wrapped and `All()` still shows the original.
- **The server's.** `Host.TickListeners` lists the server's listeners and fast-forwards the ones at
  a block position; see `docs/writing-server-scenarios.md`.

### Particles

```csharp
using (ParticleCapture capture = Client.Particles.Capture())
{
    await Client.Commands.ExecuteSuccessAsync(".mymod sparks");
    await Session.StepFramesAsync(2);
    SpawnedParticles sparks = Assert.Single(capture.Spawned, p => p.Color == SparkColor);
    Assert.Equal(EnumParticleModel.Quad, sparks.Model);
}
Assert.True(Client.Particles.Alive(EnumParticleModel.Quad) > 0);
```

- **Alive.** `Alive(model)` counts the particles alive on the main thread and the particle thread
  together, from the pools' own lists, so it is current whether or not particles render.
- **Capture.** `Capture()` records each spawn while it is open: from the mod, from the server,
  block breaking, entities and weather.
  - Ambient particles spawn all the time: filter `Spawned` by type, color or position, or pass
    `includeOffThread: false` to leave out the particle thread's.
  - A spawn is recorded when its pool takes it, with what the pool took (`Spawned`), which can
    be fewer than asked when the particle setting limits them.
  - Each `SpawnedParticles` gives the provider type, requesting mod (or `null` when the caller is
    engine code), whether it requested async spawning, whether the pool ran it on the particle
    thread, the client frame when an async request was queued during capture (or when the pool
    accepted other calls), and the number accepted. Async requests can be processed later than the
    frame in which they were requested.
  - `Properties` contains the min/max values actually assigned to the accepted particles: position,
    velocity, size, life, gravity, color channels and evolution settings. These are copied from the
    created particles. Pharos does not call provider getters again, because they can consume random
    values and change the game's behavior. `Position`, `Quantity`, `Color`, `LifeLength` and `Size`
    retain the configured minimum values for `SimpleParticleProperties` for compatibility; use
    `Properties` for emitted values.
  - `limit` caps how many spawns are kept; `Truncated` says when it cut some.
- **Seeded capture.** In a `[Seeded]` scenario, `Capture(seeded: true)` records that scenario's
  client seed and fails if no Pharos client seed is active. This records test context; async
  scheduling and the engine's separate particle-pool random generator are still governed by the
  game.
- **Async usage.** `Async` reports alive particles and the nominal admission threshold in off-thread
  pools, plus off-thread spawn calls the pool accepted zero particles for. The engine checks that
  threshold once per request, so a large burst can exceed it; the physical pool size is the hard
  ceiling. A zero result can also come from fractional random quantities, not just a full pool. It
  does not count partially accepted calls as dropped. `includeOffThread: false` excludes those calls
  from a capture.
- **Budgets.** `PharosAssert.ParticlesWithin(capture, maxPerFrame, maxAlive)` checks accepted count
  per observed frame and the peak alive count sampled during the capture. It requires at least one
  completed client-frame sample and refuses truncated data. For async spawns, the frame is when the
  request was queued when capture was already active; a request that was already queued when capture
  opened uses the frame when the pool processes it.
- **Block decals.** `Client.Decals.Active` copies active block-breaking decals, including position,
  stage, the vanilla crack texture when the block uses the default decal hooks, age since the last
  stage change, and block domain. Custom decal hooks and per-vertex stages have no reliably inferred
  single texture, so `Texture` is null for them.
  `WaitForDecalAsync(pos)` advances frames until a decal appears at that position. Vintage Story
  1.22.7 does not retain a decal face, timer lifetime or creator mod; those snapshot fields are
  `null`. Multi-stage block decals also have no single texture name.

### Highlights

```csharp
ClientHighlight marked = Client.Highlights(slot: 9)!;
Assert.Equal(expectedBlocks, marked.Positions);
```

- **Reading.** `Highlights(slot)` gives the blocks a slot highlights, with their colors (empty for
  the game's default), mode, shape and scale. That covers the server's highlight packets and the
  client's own `HighlightBlocks`.
- **Empty and cleared slots.** It returns null for a slot nothing highlighted in. A cleared slot,
  from either side, has no positions.
- **Slots.** `HighlightSlots()` lists the slots.

## Game events: record and assert

`host.Events.Record(filter)` and `client.Events.Record(filter)` listen to the game's own events
and return a log. The log holds typed records in firing order, each with the tick or frame it
fired at. The game fires its events synchronously on its game thread, so the order is exact.

```csharp
using ServerEventLog log = ServerHost!.Events.Record(ServerEvents.Blocks | ServerEvents.Entities);
await Session!.Blocks.PlaceAsync(ground, BlockFacing.UP, "mymod:lamp");
BlockPlaced placed = Assert.Single(log.BlockPlaced);
Assert.Equal("mymod:lamp", placed.Stack?.Collectible.Code.ToString());
EntityDied died = await log.WaitForAsync<EntityDied>(e => e.Code?.Path == "wolf-male");
PharosAssert.EventOrder(log, typeof(BlockPlaced), EventMatch.Of<EntityDied>(e => e.EntityId == wolfId));
```

In a server scenario the host is `Host`; in a client-server scenario it is `ServerHost`.
`BlockPlaced.Stack` is null when the player's active slot was empty, hence the `?.` above.

### What is recorded

| Record | Event | Side | Main fields |
|---|---|---|---|
| `BlockPlaced` | `DidPlaceBlock` | server | `Player`, `OldBlockId`, `Selection`, `Pos`, `Stack` |
| `BlockBroken` | `DidBreakBlock` | server | `Player`, `OldBlockId`, `Selection`, `Pos` |
| `BlockUsed` | `DidUseBlock` | server | `Player`, `Selection`, `Pos` |
| `PlayerDied` | `PlayerDeath` | server | `Player`, `Source` |
| `PlayerRespawned` | `PlayerRespawn` | server | `Player` |
| `GameModeChanged` | `PlayerSwitchGameMode` | server | `Player`, `Mode` |
| `ActiveSlotChanged` | `AfterActiveSlotChanged` | server | `Player`, `FromSlot`, `ToSlot` |
| `EntityInteracted` | `OnPlayerInteractEntity` | server | `Entity`, `Player`, `Stack`, `HitPosition`, `Mode` |
| `EntitySpawnAttempted` | `OnTrySpawnEntity` | server | `Properties`, `Code`, `Position`, `HerdId`, `OnGameThread` |
| `ChunkColumnLoaded` | `ChunkColumnLoaded` | server | `ChunkX`, `ChunkZ`, `ChunkCount` |
| `ChunkColumnUnloaded` | `ChunkColumnUnloaded` | server | `ChunkX`, `ChunkY`, `ChunkZ` |
| `WorldSaved` | `GameWorldSave` | server | |
| `EntitySpawned` | `OnEntitySpawn` | both | `Entity` |
| `EntityDied` | `OnEntityDeath` | both | `Entity`, `Source` |
| `EntityDespawned` | `OnEntityDespawn` | both | `Entity`, `Reason` |
| `EntityMounted`, `EntityUnmounted` | `EntityMounted`, `EntityUnmounted` | both | `Rider`, `Seat` |
| `MapRegionLoaded` | `MapRegionLoaded` | both | `RegionX`, `RegionZ`, `Region` |

Every record has:
- `Index`: its place in the log, from 0;
- `Side`;
- `Step`: the host's `TickCount` on the server, or the client's `FrameController.TotalFrames`.

An event fired while a tick runs carries the count from before that tick. Entity records also keep
`EntityId` and `Code` as they were, so a test can match an entity that is gone.

- **Filters.** `ServerEvents` and `ClientEvents` have one flag per event and the groups `Blocks`,
  `Players`, `Entities`, `Chunks` and `All` (the default). Only the chosen events are listened to.
- **Copies and live objects.** Item stacks, block selections and coordinates are copied when the
  event fires. Players, entities, seats, damage sources and map regions are the game's live objects.
- **When the game fires them.** The game's timing affects what a log sees:
  - `DidPlaceBlock` and the other block events fire for what a client asks for, not for blocks
    set through a block accessor.
  - `BlockPlaced.Stack` is the active slot's stack after the placement, so in survival its size is
    already one less.
  - `PlayerDeath` comes on the tick after the player's entity died, after its `EntityDied`.
  - `PlayerRespawn` fires for every respawn request, also one the game ignores because the player
    is alive, but not once the world's `playerlives` are used up. The game may move and revive the player later, once the spawn point's chunks have
    loaded: wait for `Player.Entity.Alive`.
  - `ChunkColumnUnloaded` fires once per column (Y 0) when nobody is near it, once per chunk from
    `WorldManager.UnloadChunkColumn`, and once per loaded chunk at shutdown.
  - The client records `EntitySpawned` for an entity spawned while it is in the world. One it gets
    with a chunk, such as one spawned while it is still loading the world after a join, comes as
    loaded, which is not recorded.
  - The vanilla client rarely runs `Die`, so a client log seldom has `EntityDied`. It has the
    despawn.
- **Outcomes stay the game's.** The log listens after the handlers registered before it and never
  changes an outcome. `OnTrySpawnEntity` stops at the first handler that refuses, so a log cannot
  see a spawn that an earlier handler refused, nor whether a later one refuses. An interaction an
  earlier handler stopped with `PreventSubsequent` is not recorded.
- **Not recorded.** The events that can cancel something (`CanUseBlock`, `CanPlaceOrBreakBlock`,
  `BreakBlock`, `BeforeActiveSlotChanged`, `HandInteract`), joins, leaves, chat, `OnEntityLoaded`,
  `MapRegionUnloaded`, `ChunkDirty`, and client-only events such as `IClientEventAPI.PlayerDeath`.

### Reading and waiting

- `All`, `Of<T>()` and the typed lists (`log.BlockPlaced`, `log.EntityDied`, ...) return copies.
  They can be read while the game adds records. `Count`, `Clear()` and `Mark()` help bracket a step.
  After `Clear()`, indexes go on counting.
- `WaitForAsync<T>(predicate, since, maxTicks)` (server) and `WaitForAsync<T>(predicate, since,
  maxFrames)` (client) step until the log holds a matching `T`, and return the earliest one.
  - By default the whole log counts, so an event that fired before the call, during
    `PlaceAsync` for example, is found. This differs from `ModNetwork`'s waits, which count from
    the call. Pass `since: log.Mark()` to count only what comes after.
  - A server log inside a client-server session steps the whole session, so the client keeps up.
    Otherwise it ticks the host. With several sessions on one server, the last one made is the
    one stepped; once its client is disposed, the host alone ticks. A client log steps the session
    or the client's frame.
  - It throws `TimeoutException` with the records listed, or `ObjectDisposedException` when
    nothing matches and the log is disposed or its server or client is gone.
- `PharosAssert.EventOrder(log, first, rest...)` checks that the expected records come in that order,
  with any others between. An expectation is a record type (`typeof(BlockPlaced)`) or an
  `EventMatch`: `EventMatch.Of<T>(predicate)` or `EventMatch.Where(predicate, description)`. It
  also takes a list of records, such as `log.All.Where(...)`.

### Threads and cleanup

- Subscribing and unsubscribing run on the side's game thread. Recording takes a lock.
  `OnTrySpawnEntity` also fires on the world generation thread; such a record has
  `OnGameThread` false, and its place among the others is not exact.
- A handler never throws into the game. If building a record fails, every read of the log from
  then on throws it; `Clear()` does not reset it.
- Dispose the log (`using`) to stop listening; the records stay readable. A log a test leaves open
  is closed when the scenario ends, before the players leave and before the world is rolled back.
  The rollback's own listener cleanup does not cover these handlers, which belong to Pharos.
- A client log follows the client across a reconnect.

## Items: tooltips and icons

`client.Items` gives an engine-mode client's items. It covers stacks by code, the tooltips the game
builds for them, and their GUI icons, rendered as the game's own `.exponepng` renders them.

```csharp
ItemStack sword = client.Items.Stack("mymod:sword-iron");
Assert.Contains("Durability: 500 / 500", client.Items.Tooltip(sword).Lines);
GoldenImageAssertion.Assert(client.Items.RenderIcon(sword, 64), "Goldens/sword-iron.png");
```

- **`Stack(code, quantity, type)`** finds the item or block with the code. The domain is "game"
  when the code has none. When an item and a block share a code, `type` picks one.
- **`Tooltip(stack, extendedInfo)`** builds the tooltip as the game does: the stack's name as
  `Title`, and the description its collectible builds (`GetHeldItemInfo`) as `Text`.
  - `PlainText` and `Lines` give the description without its markup.
  - `extendedInfo` adds the lines the game shows with extended debug info on, such as the code.
  - The caller's stack is not changed.
- **`RenderIcon(stack, size)`** renders the stack's GUI icon into an offscreen framebuffer and
  returns a `FramebufferSnapshot`.
  - The icon is rendered in the GUI pass of a frame, so each call advances the client by one
    frame.
  - It is drawn at GUI scale 1, whatever the client's setting.
  - The frame's GL state and matrices are put back afterwards.
  - It throws when the stack has no GUI model.
- **`RenderIcons(domain)`** renders every block and item of a domain that is in a creative
  inventory tab (all of them with `creativeOnly: false`), up to 256 per frame.
- **`SaveIcons(domain, directory)`** writes each one to `block/<path>.png` or `item/<path>.png`,
  for making golden images.

The pixels are the framebuffer's, top row first, RGBA. Opaque and fully transparent pixels match
the game's export at GUI scale 1. Edges blended over the transparent background do not match it byte for byte,
so make goldens with `SaveIcons` or `RenderIcon`, not with `.exponepng`.

## Frame measurements

`Session.MeasureFramesAsync(frames)` steps a client-server session and measures it; `Client.MeasureFramesAsync(frames)` measures a client on its own. Engine mode only.

```csharp
await Session.StepFramesAsync(30);                       // warm up: the first frames compile code
FrameMeasurement before = await Session.MeasureFramesAsync(300);
await Client.Commands.ExecuteSuccessAsync(".mymod effects on");
FrameMeasurement with = await Session.MeasureFramesAsync(300);
Assert.True(with.Median - before.Median < TimeSpan.FromMilliseconds(2), with.ToString());
```

A `FrameMeasurement` gives:

- **`Work`.** The client's work in each frame, as wall-clock time on the client thread, in a `TimingStats`: min, median, P95, P99, max, mean, total, and every sample. `Median`, `P95` and the rest are on the measurement too.
  - Percentiles take the nearest rank, so P99 of fewer than 100 frames is the slowest.
  - Pharos steps frames itself, so there is no idle wait to leave out.
- **Where the time went.**
  - `Stages`: each render stage's time per frame, with the frames it ran in.
  - `Renderers`: each renderer's time per frame and calls, mods' and the engine's; `Of(modId)` filters them.
  - `GameTick`: the client's tick listeners.
  - `MainThreadTasks`: queued client-thread work, Pharos's and the game's, received packets among it.
  - `Other`: input, GUI, culling, and what lies between the stages.
- **Allocations.**
  - `AllocatedBytes` and `AllocatedBytesPerFrame` count the client thread only.
  - `ProcessAllocatedBytes` covers every thread.
  - The `Gen0`, `Gen1` and `Gen2` collection counts are the process's.
- **`ServerTicks`.** In a session measurement, the embedded server's work per tick and what its thread allocated. Ticks while the server is suspended (as during an autosave) are left out of the times and counted in `SuspendedTicks`.
  - Each tick is timed up to where the server sleeps out the rest of it, so its 33 ms tick rate is not counted.
  - It is null for `Client.MeasureFramesAsync`.

What the times leave out:
- work on other threads: chunk tessellation, the network thread, async particles;
- the GPU: GL calls return before drawing is done, so a renderer is charged for submitting its work, and one that waits on the GPU can be charged for the renderers before it.

The hooks change nothing the game does, and record nothing outside a measurement.

### A CI gate

Prefer comparing two measurements in the same run, as above: both run on the same machine. For a checked-in baseline, `FrameBaseline` uses the baselines file `pharos benchmark` uses:

```csharp
FrameMeasurement measured = await Session.MeasureFramesAsync(300);
FrameBaseline.Assert(measured, "pharos-baselines.json", "mymod.village.alloc", FrameStat.AllocatedBytesPerFrame, tolerance: 0.10);
FrameBaseline.Assert(measured, "pharos-baselines.json", "mymod.village.median", FrameStat.Median, tolerance: 0.50);
```

- **Writing baselines.** Run once with `PHAROS_UPDATE_BASELINES=1` to write the measured values. Other keys in the file are kept.
- **Choosing a stat.** Allocations per frame hardly vary between machines, so they suit a tight tolerance. Times need a generous one, and a baseline written on a machine like the one that checks it.
- **Several writers.** Updates take a lock other processes see, so parallel workers can update one file. `pharos benchmark --update-baselines` keeps the keys it does not own.

## Client graphics budgets

On an engine-mode client, `Client.Atlases.Snapshot()` reads the native block, item and
entity atlas managers on the client thread. Each class reports `Pages`, `PageDetails`,
`FillRatio`, `BytesByDomain` and `TexturesByDomain`. Page fill is the union of the
texture rectangles reported by the game, divided by page pixels. It excludes packing gaps,
mipmaps and driver overhead. Baked composites, variants and tiles have their baked asset codes;
textures without a resolvable asset name are counted under `unattributed`. An aliased asset
can appear under multiple domains, so do not add domain totals to estimate total page storage.
`RuntimeAtlasesCreated` counts GL texture names created through the game's runtime atlas
creation path since boot, including pages later discarded.

`Client.Memory.Vram()` samples live GL object storage in the owning context. It reports
`TotalBytes`, `BytesByKind` (buffers, textures and renderbuffers) and `BytesByMod`
(the first loaded mod in the resource creation stack, otherwise `unattributed`). The
tracker starts before the engine's first GL calls and follows creation, binding and deletion.
The snapshot reads buffer sizes, texture mip and face dimensions, compression and component
sizes, and renderbuffer sizes and samples; it restores the previous bindings. These are
logical allocated bytes, not physical resident VRAM: driver padding, shared driver allocations
and native calls outside the observed OpenTK bindings are not covered. Buffer textures alias
buffer storage and are not double-counted. For resource names whose target cannot be identified,
`UnmeasuredObjects` reports incomplete coverage rather than claiming zero bytes. A configured
VRAM budget refuses incomplete measurements.

Call `await Session.MeasureFramesAsync(300, gpu: true)` (or
`Client.MeasureFramesAsync(300, gpu: true)`) for GPU timestamp pairs in addition to the
existing CPU timing. `FrameMeasurement.Gpu` is null when not requested or when the driver does
not provide timestamp counters. Its `Work`, `Stages` and `Renderers` use the same sample
window as CPU timing. Stage intervals include their renderers; do not sum them with renderer
intervals. Query names are allocated before the window, read after it and released even following
cancellation. Very large windows are rejected rather than allocating unlimited queries. Timestamp
intervals can include GPU queue/driver effects and are noisy, especially on software renderers.
Do not use llvmpipe timings to infer hardware GPU throughput.

`PharosAssert.WithinBudget(measurement, Client.Memory.Vram(), "mymod.village")`
looks up a named limit in `pharos-baselines.json` using the measured testbed key.
Use `PHAROS_TESTBED` to set an explicit identity consistently with metric history.
There is no fallback from another testbed. Example configuration (illustrative thresholds,
not calibrated project limits):

```json
{
  "clientBudgets": {
    "linux-x64-mesa-llvmpipe": {
      "mymod.village": {
        "atlasPages": 12,
        "atlasFill": 0.95,
        "vramMb": 512,
        "gpuMsP95": 50
      }
    }
  }
}
```

`atlasPages` limits total pages, `atlasFill` the busiest page's occupied fraction,
`vramMb` logical storage in MiB, and `gpuMsP95` the frame's GPU P95 in milliseconds.
All limits are optional individually, but an empty budget is invalid. Supply
`Client.Atlases.Snapshot()` explicitly to the assertion if using the CPU-only frame
measurement and testing only atlas/storage limits. A missing required sample, invalid
limit or mismatched testbed fails the assertion instead of silently passing.
The repository starts with an empty client budget map until calibrated workloads supply limits.

`Metric.Gl` records final atlas and storage metrics in scenario results. GPU timing is opt-in
and automatically publishes its samples into the active metrics collector. The live
`LiveClientBudgetTests` exercise native atlas allocation, GL storage allocation and resizing,
mod ownership and real driver timestamp queries.

## GlCommandProxy



Records OpenGL draw and buffer commands executed during a frame.

### Purpose

Count draw calls, multi-draw calls, indirect draws, buffer allocations, and VAO allocations. Use this to verify that rendering optimizations reduce draw call counts or detect unexpected allocations during steady-state rendering.

### Key Methods

| Method | Returns | Description |
|--------|---------|-------------|
| `Enable()` | void | Installs Harmony patches to start recording |
| `Disable()` | void | Removes patches and stops recording |
| `Reset()` | void | Zeros all counters without changing enabled state |
| `Snapshot()` | `GlCommandRecord` | Returns an immutable snapshot of current counts |

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `IsEnabled` | bool | True if patches are installed and recording |

### GlCommandRecord Fields

| Field | Description |
|-------|-------------|
| `DrawCalls` | glDrawArrays, glDrawElements, and instanced variants |
| `MultiDrawCalls` | glMultiDrawArrays, glMultiDrawElements |
| `IndirectDrawCalls` | glMultiDrawArraysIndirect, glMultiDrawElementsIndirect |
| `BufferAllocations`, `BufferDeletions` | Buffers created and deleted, one per id |
| `VertexArrayAllocations`, `VertexArrayDeletions` | Vertex arrays created and deleted |
| `TextureAllocations`, `TextureDeletions` | Textures created and deleted |
| `FramebufferAllocations`, `FramebufferDeletions` | Framebuffers created and deleted |
| `RenderbufferAllocations`, `RenderbufferDeletions` | Renderbuffers created and deleted |
| `TotalDrawCalls` | Sum of all draw call types |

Objects are counted by hooks installed before anything boots, so a call the runtime compiled early is seen too. `GlResourceLeakDetector` uses these counts for buffers, vertex arrays, textures, framebuffers and renderbuffers.

### Example

```csharp
public class DrawCallTests : ClientScenarioBase
{
    [ClientScenario]
    public void SteadyStateHasNoBatching()
    {
        var proxy = new GlCommandProxy();
        proxy.Enable();
        
        // Let the client stabilize
        FrameController!.Frames(60);
        
        proxy.Reset();
        FrameController.Frames(10);
        var record = proxy.Snapshot();
        
        proxy.Disable();
        
        Assert.True(record.IndirectDrawCalls > 0, "Expected indirect draw calls");
        Assert.Equal(0, record.BufferAllocations);
    }
}
```

## CullingInspector

Queries per-frame frustum culling state to identify which chunks are visible, frustum-culled, or occlusion-culled.

### Purpose

Verify that frustum and occlusion culling work correctly. Check that chunks outside the camera frustum are not drawn. Detect regressions where culling stops working.

### Key Methods

| Method | Returns | Description |
|--------|---------|-------------|
| `Snapshot()` | `CullingSnapshot` | Captures current visible/culled chunk lists |
| `GetFrustumPlanes()` | `IReadOnlyList<FrustumPlane>` | Returns the six frustum plane equations |

### CullingSnapshot Fields

| Field | Type | Description |
|-------|------|-------------|
| `VisibleChunks` | `IReadOnlyList<ChunkPos>` | Chunks inside the frustum |
| `CulledChunks` | `IReadOnlyList<ChunkPos>` | Chunks outside the frustum |
| `OcclusionCulledChunks` | `IReadOnlyList<ChunkPos>` | Chunks in frustum but hidden by cave culling |
| `FrustumPlanes` | `IReadOnlyList<FrustumPlane>` | The six frustum planes |
| `TestCount` | int | Number of chunks tested |
| `TotalChunks` | int | Total chunks in the world map |

### Example

```csharp
public class CullingTests : ClientScenarioBase
{
    [ClientScenario]
    public void ChunksOutsideFrustumAreCulled()
    {
        var inspector = new CullingInspector(Client!.ClientMain);
        
        // Position camera looking at specific area
        Player!.SetPosition(0, 100, 0);
        Player.LookAt(32, 64, 32);
        FrameController!.Frames(30);
        
        var snapshot = inspector.Snapshot();
        
        Assert.True(snapshot.CulledChunks.Count > 0, "Expected some chunks to be culled");
        Assert.True(snapshot.VisibleChunks.Count > 0, "Expected some chunks to be visible");
    }
}
```

## MemoryInspector

Tracks mesh pool state and allocation counts for MeshData and ItemRenderInfo objects.

### Purpose

Detect memory leaks and verify that mesh pooling works. Confirm that steady-state rendering does not allocate new MeshData objects. Measure pool hit/miss rates.

### Key Methods

| Method | Returns | Description |
|--------|---------|-------------|
| `Enable()` | void | Installs allocation tracking patches |
| `Disable()` | void | Removes patches |
| `Reset()` | void | Zeros counters |
| `PoolSnapshot()` | `MeshPoolSnapshot` | Captures pool sizes and hit/miss counts |
| `AllocationSnapshot()` | `AllocationSnapshot` | Captures type allocation counts |
| `MeasureAllocations(Action)` | long | Measures bytes allocated by an action |

### OpenGL objects a test leaves behind

`client.Memory.TrackGlResources()` records every buffer, vertex array, texture, framebuffer and renderbuffer the client creates and deletes, by id, until it is disposed. `PharosAssert.NoGlLeaks(scope, kinds)` fails when some of them were created and not deleted:

```csharp
using GlResourceScope scope = Client!.Memory.TrackGlResources(new() { CaptureStacks = true });
for (int i = 0; i < 10; i++)
{
    await Client.Hotkeys.TriggerAsync("mymod:openpanel");
    await Session!.StepFramesAsync(5);
    await Client.Hotkeys.TriggerAsync("mymod:openpanel");
}
PharosAssert.NoGlLeaks(scope, GlResourceKind.VertexArray | GlResourceKind.Texture);
```

- **What the report holds.** `scope.Report(kinds)` lists each object left with its kind, id, the frame it was created in and, with `CaptureStacks` (or `PHAROS_GL_STACKS=1`), the code that created it. A reused id counts as a new object.
- **What is left out:**
  - objects the engine keeps for good: the textures of its block, item and entity texture sets, and its framebuffers with their textures;
  - deletions of objects created before the scope;
  - calls on other threads than the client's.
- **What the engine makes lazily.** It also creates objects for good the first time it draws something: an item's icon, a stack-size label, a dialog's textures. Open and close a dialog once before the scope, or create the objects in one call on the client thread with no frame between, so that only the test's own objects are counted.
- **Forms not tracked.** The `[Out]` array and pointer forms of `GL.Gen*`, such as `GenTextures(n, int[])`, cannot be hooked; neither the game nor its API calls them. `Gen*()`, `Gen*s(n, out id)` and every `Delete*` form are tracked. Deleting an object made through an untracked form counts as deleting one made before the scope.
- **One client at a time.** One client's objects are tracked at a time.
- **When the hooks fail.** If OpenGL object creation cannot be hooked, the client still boots and `TrackGlResources` throws with the reason.

### MeshPoolSnapshot Fields

| Field | Type | Description |
|-------|------|-------------|
| `SmallPoolSize` | int | Small mesh pool count |
| `MediumPoolSize` | int | Medium mesh pool count |
| `LargePoolSize` | int | Large mesh pool count |
| `PendingRecycleCount` | int | Meshes awaiting return to pool |
| `Hits` | long | Pool requests satisfied from pool |
| `Misses` | long | Pool requests that allocated new |

### AllocationSnapshot Fields

| Field | Type | Description |
|-------|------|-------------|
| `ItemRenderInfoAllocations` | long | ItemRenderInfo constructor calls |
| `MeshDataAllocations` | long | MeshData constructor calls |

### Example

```csharp
public class AllocationTests : ClientScenarioBase
{
    [ClientScenario]
    public void SteadyStateHasNoAllocations()
    {
        var inspector = new MemoryInspector();
        inspector.Enable();
        
        // Warm up
        FrameController!.Frames(120);
        
        inspector.Reset();
        long bytes = MemoryInspector.MeasureAllocations(() =>
        {
            FrameController.Frames(60);
        });
        
        var allocs = inspector.AllocationSnapshot();
        inspector.Disable();
        
        Assert.Equal(0, allocs.MeshDataAllocations);
        Assert.True(bytes < 1024, $"Allocated {bytes} bytes during steady state");
    }
}
```

## ShaderInspector

Intercepts shader uniform uploads and texture bindings to detect redundant state changes.

### Purpose

Find shader uniform uploads that send the same value repeatedly. Verify that texture bindings are correct. Debug shader state issues.

### Key Methods

| Method | Returns | Description |
|--------|---------|-------------|
| `Enable()` | void | Installs shader interception patches |
| `Disable()` | void | Removes patches |
| `Reset()` | void | Clears recorded state |
| `Snapshot(int programId)` | `ShaderSnapshot` | Returns uniforms for a specific program |
| `GetRedundantUploadCount()` | int | Count of duplicate uniform uploads |

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `ActiveProgram` | `ShaderProgramBase?` | Currently bound shader program |
| `BoundTextures` | `IReadOnlyDictionary<int, int>` | Texture unit to texture ID mapping |

### Example

```csharp
public class ShaderTests : ClientScenarioBase
{
    [ClientScenario]
    public void NoRedundantUniformUploads()
    {
        var inspector = new ShaderInspector();
        inspector.Enable();
        
        FrameController!.Frames(60);
        
        int redundant = inspector.GetRedundantUploadCount();
        inspector.Disable();
        
        Assert.True(redundant < 100, $"Found {redundant} redundant uniform uploads");
    }
}
```

## FramebufferSnapshot

### Region-aware golden images

Use PharosAssert.MatchesGolden for a named baseline. Goldens live under Goldens/ by default, or under the directory in PHAROS_GOLDENS. Names are relative paths without a platform suffix. Pharos checks <name>.<platform>.png first, then <name>.png; platforms are linux, windows, and macos. If a generic fallback fails, PHAROS_UPDATE_GOLDENS=1 writes the actual frame to the platform-specific path and leaves the generic file intact. Missing goldens are created at the platform-specific path. The update writes a temporary PNG beside the target and renames it into place. Decode and filesystem errors remain failures.

    PharosAssert.MatchesGolden(
        Client!.CaptureFrame(),
        "lantern-lit",
        new GoldenImageOptions
        {
            Regions = [new(600, 300, 400, 300)],
            Masks = [new(0, 0, 120, 36)], // for a clock at the top-left
            LocalTolerance = 0.08,
            GlobalTolerance = 0.002,
            Metric = GoldenImageMetric.Perceptual,
        });

An empty Regions list compares the full frame. Rectangles use pixel coordinates with a top-left origin and positive width and height. Overlapping regions count each pixel once; masks are removed from their union and from the denominator. A pixel fails when its normalized error is greater than LocalTolerance. The image passes when the fraction of failed pixels is at most GlobalTolerance, so equality at either limit passes.

Rgb uses the maximum normalized RGB channel difference. Perceptual uses CIEDE2000 color difference in CIELAB, normalized by 100. Both compare straight-alpha sRGB after compositing color over black, and also compare alpha as a normalized byte difference. The per-pixel error is the larger of color and alpha error. Masks and rectangles are validated before comparing.

On a golden comparison failure, Pharos saves detached golden-<name>-<n>-actual.png, expected and heatmap PNGs when an expected image was available, and a text summary beside the scenario's regular failure artifacts. A missing golden produces an actual image only. The expected artifact is never fabricated from the actual frame.

Captures and compares framebuffer pixel data for visual regression testing.

### Purpose

Read back rendered pixels for visual diff tests. Save screenshots during test execution. Compare rendered output against baseline images.

### Construction

Capture from the headless framebuffer after a frame step:

```csharp
var snapshot = Client!.Framebuffer.Capture();
```

Load from a PNG file:

```csharp
var baseline = FramebufferSnapshot.FromFile("baseline.png");
```

### Key Methods

| Method | Returns | Description |
|--------|---------|-------------|
| `GetPixel(x, y)` | `(byte R, byte G, byte B, byte A)` | Reads a single pixel |
| `SaveToPng(path)` | void | Saves the snapshot as PNG |
| `Compare(other, tolerance)` | `FramebufferComparisonResult` | Pixel-level comparison |

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `RawRgba` | `byte[]` | Raw RGBA pixel data, top-down |
| `Width` | int | Framebuffer width in pixels |
| `Height` | int | Framebuffer height in pixels |

### FramebufferComparisonResult Fields

| Field | Type | Description |
|-------|------|-------------|
| `MeanDiff` | float | Average difference across all pixels (0 to 1) |
| `MaxDiff` | float | Maximum single-channel difference (0 to 1) |
| `DiffPixelCount` | int | Pixels exceeding tolerance |
| `TotalPixels` | int | Total pixels compared |
| `Tolerance` | float | Tolerance used for comparison |

### Example

```csharp
public class VisualRegressionTests : ClientScenarioBase
{
    [ClientScenario]
    public void RenderedFrameMatchesBaseline()
    {
        Player!.SetPosition(0, 100, 0);
        Player.LookAt(0, 64, 100);
        FrameController!.Frames(60);
        
        var snapshot = Client!.Framebuffer.Capture();
        var baseline = FramebufferSnapshot.FromFile("baselines/view-north.png");
        
        var result = snapshot.Compare(baseline, tolerance: 0.02f);
        
        if (result.DiffPixelCount > 0)
        {
            snapshot.SaveToPng("artifacts/view-north-actual.png");
        }
        
        Assert.True(result.DiffPixelCount < 100, 
            $"Visual regression: {result.DiffPixelCount} pixels differ");
    }
}
```

## Block accessor contracts and world data

Compare the native server accessors, inspect undo and redo, and read or diff persistent chunk, map chunk, region and save data. See [Block accessors and persistent world data](accessor-contracts.md).

## Chunk tessellation, shapes and LOD

In an engine-mode client-server scenario, first synchronize a server block change to the
client, then wait for a fresh native tessellation and upload. Capture is opt-in, for one
position at a time, including fluids and decor owned by that cell.

```csharp
await Client.Tessellation.WaitForRetessellationAsync(pos);
BlockTessellationSnapshot mesh = Client.Tessellation.MeshAt(pos);
Assert.True(mesh.VertexCount > 0);
Assert.Contains(EnumChunkRenderPass.Opaque, mesh.RenderPasses);
Assert.All(mesh.Probe.Calls, call => Assert.Null(call.Exception));
```

Each immutable snapshot has a monotonic capture version. Its parts contain chunk-local
vertices, local triangle indices, atlas UVs, the native render pass and LOD pool, and
packed climate/season color-map data (decode with `ColorMapData`). Atlas sub-IDs and asset
names are attributed from the UV triangles on each atlas page. Shared rectangles retain
their asset aliases, and ambiguous or non-atlas UVs have no unique sub-ID; an empty
mesh is valid for an empty or occluded block. Retessellation advances frames rather than
sleeping for an assumed upload duration. Cancellation and timeout abandon the capture;
the inspector retains at most eight snapshots of successfully captured positions.

`mesh.Probe.Calls` records actual block entity and block entity behavior overrides:
declaring and concrete types, thread IDs, whether each was off the client thread, handled
results, and thrown exceptions, including those swallowed by the native tessellator.

```csharp
ShapeReport report = await Client.Tessellation.ShapeReportAsync("mymod");
PharosAssert.NoMissingShapes(report);
PharosAssert.NoMissingTextures(report);
```

The shape sweep uses the joined client's registered models, loaded shape cache, texture
sources, atlas and native tessellator, including item and inventory shapes, alternates,
overlays, and LOD shapes. Each model reports declared enabled faces and their atlas
lookups, texture lookups made during tessellation, vertex/index counts, and load or
tessellation errors. Native missing-asset diagnostics also catch missing texture files
baked into fallback atlas slots.

Both xUnit adapters support `[LodBias(0.2f, 1f)]` on client theories. Apply the row's
bias using the live settings driver, then advance a frame and inspect the pools for
a distance:

```csharp
float bias = 0.2f; // or receive the value from a LodBias theory row
using IDisposable restore = Client.Settings.Apply(
    ClientSettingsProfile.Of("lod", ("lodBias", bias), ("lodBiasFar", bias)));
await Client.Tessellation.WaitForRetessellationAsync(pos);
BlockTessellationSnapshot near = Client.Tessellation.MeshAt(pos, 0);
BlockTessellationSnapshot far = Client.Tessellation.MeshAt(pos, 80);
```

Distance is the horizontal distance to the chunk bounding sphere as used by the native
culler. `LodPools` lists the selected native pools; the result is not a screenshot or a
visibility test (frustum, occlusion and the camera's actual position are not simulated).
