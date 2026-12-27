# Block accessors and persistent world data

Use the real server accessors to test a mod that stages, caches, or batches block edits. The same edit is run against the same loaded region and the world is restored between variants and again on exit.

```csharp
var min = pos; // Select a loaded position in the scenario.
var max = min.AddCopy(1, 0, 1);
int blockId = Host!.Api.World.GetBlock(new AssetLocation("game:rock-granite")).BlockId;
var report = await AccessorContract.RunAsync(
    Host!, min, max, access => access.SetBlock(blockId, min), AccessorKind.All);
foreach (var difference in report.Differences)
    Console.WriteLine(difference);
```

The ordinary accessor is the reference. The report includes solid and fluid layer differences, block-entity trees, decor subpositions, block and sun light after the relight queue drains, observed placement callbacks and neighbour updates, staged block counts and IDs, native commit update counts, commit callbacks, history store/restore callbacks and counts and undo/redo discrepancies. Pass a joined `ClientServerLoopbackSession` to also check whether the visible client has matching layers, decors and block-entity presence within a frame budget. With no joined session this observation is null, not a pass.

The game defines different contracts for different accessors. For example, bulk minimal commits bypass the regular relight and BeforeCommit path (and may still invoke placement hooks), prefetch reads its initial cache, and the worldgen accessor does not synchronize loaded-chunk writes the way an ordinary server edit does. A difference is evidence to interpret against the mod's intended contract, not necessarily a bug in the engine. The worldgen row uses the real accessor's loaded-column fallback with generation workers paused; it does not substitute for testing a generation pass; loaded-column lighting and block-entity behavior can differ even after native scheduled light work is drained. Use the worldgen harness to exercise actual structure and terrain passes. The game's worldgen accessor does not honor dimension-adjusted positions, so use `AccessorKind.Runtime` for a non-main dimension.

Use trusted, bounded callback code: this is not a sandbox for arbitrary mod code. Keep the callback synchronous, confined to the supplied inclusive region, and do not store the accessor, manage its lifecycle, or manually advance time. The kit batches revertable edits, and calls native post-commit cleanup for removed fluid. Use a small loaded box within an isolated scenario. Changes in external mod state or asynchronous jobs that cannot be rolled back are outside this comparison's guarantees.

## Undo and redo

`Host.History.Edit` stages and commits through the revertable accessor. Its optional post-commit callback can initialize the newly created block entity before the native history captures its new tree for redo. `Undo(steps)` and `Redo(steps)` restore the engine's history states; attempts to move outside available history throw. An exception from the post-commit callback leaves the native edit committed and undoable; it does not roll it back. The history is discarded when the host restores a world snapshot.

## Persistent data layers

`Host.WorldData.Chunk(pos)`, `MapChunk(pos)`, `Region(pos)` and `Save` access each native persistence API. Reads and writes copy byte arrays, and `Get<T>` and `Set<T>` use the game's serializer. `Keys()` enumerates the stored keys. Map chunk and region data are shared column/region data, while chunk addresses include the dimension offset.

```csharp
var min = pos;
var max = min.AddCopy(1, 0, 1);
var data = Host!.WorldData;
var before = data.Snapshot(min, max);
data.Region(min).Set("mymod:counter", 42);
var diff = WorldData.Diff(before, data.Snapshot(min, max));
Assert.Contains("mymod:counter", diff.ChangedKeys);
```

Snapshots include the distinct loaded chunks, map chunks, map regions intersecting the box and the save game, with all stored keys, up to 64 MiB and 100,000 keys by default (use the explicit-limit overload for larger snapshots). The diff distinguishes added, removed and byte-changed keys by storage layer and coordinates, and distinguishes an empty value from an absent key. Quiesce external mod workers before capturing a snapshot; the driver runs on the server game thread, not in an application-wide transaction.

Inspect native decorations using `Host.Blocks.Decors(pos)`, which returns the subposition-to-block-ID map. `PharosAssert.NoOrphanDecors(Host, min, max)` fails on cells that have a decor but no solid host.
