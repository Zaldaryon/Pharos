# Pottery and firing

`EmbeddedServerHost.Firing` drives pottery kilns, beehive kilns and charcoal pits through Vintage Story's server objects. Keep the relevant chunks loaded and build the native block layout before advancing a kiln.

## Pit kiln

Place solid support under the kiln, solid blocks on its four horizontal sides and leave headroom. `BuildAsync` creates or fills the ground storage at the requested position, places the raw pottery there, then uses the game's interactions for each material stage. The player hotbar is restored afterward.

```csharp
BlockPos pos = new(0, 100, 0);
PitKilnFacade kiln = Server.Firing.PitKiln(pos);
await kiln.BuildAsync(player, ["game:bowl-blue-raw"], straw: 10, firewood: 4);

Assert.True(kiln.IsComplete);
Assert.True(kiln.CanIgnite);

kiln.Ignite();
IReadOnlyList<ItemStack> fired = await kiln.FireAsync();
```

`FireAsync` advances the game calendar past the native burn deadline and runs the block listener that exchanges the kiln for ground storage. It returns independent copies of the fired stacks. `Output` returns copies of the last completed firing. A successful firing records `firing.items_per_firing` once.

## Beehive kiln

Place the `game:doorkiln-*` block through `TryPlaceBlock` so the game assigns an orientation and initializes its listener. Build the oriented multiblock around the door and keep its nine heat-source positions supplied with burning ground storage or coal piles. The door must stay closed while heat is recorded.

```csharp
BlockPos doorPos = new(0, 100, 0);
BeehiveKilnFacade kiln = Server.Firing.BeehiveKiln(doorPos);
StructureCheck structure = kiln.Structure;
Assert.True(structure.Complete, string.Join(", ", structure.Missing.Select(missing => missing.Pos)));

double hours = await kiln.HeatAsync(TimeSpan.FromHours(1));
```

`Orientation` reports the door's horizontal direction. `Structure` reports each missing or incorrect block. `HeatAsync` advances the calendar in hourly slices and runs the door listener after each slice. The first update with burning fuel establishes the game's timing baseline; a later interval records the accumulated heat in `TotalHoursHeatReceived`.

## Charcoal pit

Place firewood around a `game:charcoalpit` block and seal its outer boundary. `Ignite` starts the native warm-up. `FinishAsync` runs the warm-up listener and the sealed burn deadline; if a leak is present, it throws with the boundary positions to repair.

```csharp
BlockPos pitPos = new(0, 100, 0);
CharcoalPitFacade pit = Server.Firing.CharcoalPit(pitPos);
pit.Ignite();
CharcoalPitResult result = await pit.FinishAsync();

Assert.True(result.FirewoodLogs > 0);
Assert.True(result.Charcoal > 0);
```

The game's random yield can vary by run. `CharcoalPitResult` reports the consumed firewood, charcoal units and `CharcoalPerLog`; a completed conversion records `firing.charcoal_per_log` once.

## Multiblock diagnostics

`Server.Multiblocks.Check` copies the supplied definition before applying its orientation, so the caller's `MultiblockStructure` remains unchanged. The result distinguishes air from an incorrect block and includes each world position and expected code.

```csharp
MultiblockStructure structure = new();
BlockPos controlPos = new(0, 100, 0);
StructureCheck check = Server.Multiblocks.Check(structure, controlPos, "north");
foreach (StructureMismatch mismatch in check.Missing)
    Console.WriteLine($"{mismatch.Pos}: expected {mismatch.Expected}, found {mismatch.Actual ?? "air"}");
```

`PharosAssert.MultiblockForwards(Server, partPos)` checks that an interaction on a multiblock part reaches its control block or `IMultiBlockInteract` receiver with the expected selection and offset. It needs one connected player. The assertion intercepts and skips the receiver method body, so it does not perform the control block's action.
