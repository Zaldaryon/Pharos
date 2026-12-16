# Ecology

`Server.Ecology` drives the game's bee hives, fishing pole, fruit trees, berry bushes and saplings.
These APIs advance native listeners and use native player interactions for catches and harvests.

## Seeded scenarios

Seed the server random stream and freeze the calendar before building fixtures. Place the blocks,
flowers and water the game expects, then set a climate override when the scenario needs a known
temperature. The drivers still use the game's listeners and random draws.

```csharp
Server.Random.Seed(4242);
Server.Calendar.Freeze();
```

## Bee hives

`Hive(pos).Read()` returns the placed hive block code, population, the last completed flower scan,
nearby hive count, and harvest state. `AdvanceAsync` advances the calendar and native hive listener
in bounded daily steps.

```csharp
BlockPos hivePos = new(10, 80, 10);
HiveFacade hive = Server.Ecology.Hive(hivePos);
HiveReading reading = await hive.AdvanceAsync(days: 20);

Assert.True(reading.NearbyFlowers >= 8);
Assert.True(reading.Harvestable);
```

`HarvestAsync(player)` breaks a harvestable player skep through the normal block breaking path and returns the honeycomb delivered to the player's inventory. The player must be connected, in range, in survival mode, and have inventory space. The method records
`ecology.honeycomb_per_hive_season` after a successful harvest. It does not harvest a beehive block.

## Fishing

`Fishing.CastAsync` loads bait into a hotbar pole, casts toward a reachable liquid block, observes the
bobber and reels through the server's held-item packets. The result includes the outcome, inventory
drops, landing position, waited ticks, simulated hours, and depletion before and after the catch.

```csharp
ServerTestPlayer player = alice;
int poleSlot = 0;
BlockPos water = new(10, 64, 10);
FishingResult result = await Server.Ecology.Fishing.CastAsync(
    player, poleSlot, water, "game:creature-earthworm", maxTicks: 1200);

Assert.Equal(FishingOutcome.Fish, result.Outcome);
Assert.True(result.DepletionAfter > result.DepletionBefore);
```

The pole and bait must be registered game items. The pond chunk must be loaded, the bait must match
the local fish, and the player needs an empty inventory slot. `maxTicks` is limited to 72,000 ticks.
The result can be `NoBite`, `Junk`, `Fish` or `LivingFish`. Each completed attempt records
`ecology.fish_per_hour`; successful fish catches also increment `ecology.fishing.catches`.
`Fishing.Depletion(pos)` reads the game's local depletion amount at a loaded pond position.

## Fruit trees

`FruitTree(pos).Read()` reports the root, registered tree type, root seasonal state, selected part's
foliage state and part type, and state progress. `AdvanceToAsync` advances the native root listener
until it reaches a named state or the day limit expires.

```csharp
BlockPos branchPos = new(10, 80, 10);
FruitTreeFacade tree = Server.Ecology.FruitTree(branchPos);
FruitTreeReading ripe = await tree.AdvanceToAsync("Ripe", maxDays: 180);

Assert.Equal("Ripe", ripe.State);
Assert.Equal("Ripe", ripe.FoliageState);
```

`HarvestAsync(player)` uses the timed native interaction on one ripe branch or foliage part.
`HarvestTreeAsync(player)` gathers all ripe, non-stem parts connected to that root and records one
`ecology.fruit_per_tree` sample after the whole pass succeeds. It scans up to 16 blocks horizontally and 16 blocks above the root, and loads the scan area plus a chunk of surrounding space. A tree that reaches the scan boundary fails before picking. If the player cannot reach every part, pass an `approach` callback that moves the player within picking range. The caller restores the player's position. If a later pick fails, earlier native harvests remain, and the method records no per-tree sample.

```csharp
ServerTestPlayer player = alice;
BlockPos branchPos = new(10, 80, 10);
FruitTreeFacade tree = Server.Ecology.FruitTree(branchPos);
int fruit = await tree.HarvestTreeAsync(player, async (part, ct) =>
{
    ct.ThrowIfCancellationRequested();
    await player.TeleportToAsync(part.X + 0.5, part.Y - 1, part.Z + 1.5);
});

Assert.True(fruit > 0);
```

## Berry bushes and saplings

`Bush(pos).Read()` returns the block variant, native stage, pruning state and remaining transition
hours. `GrowAsync` advances one day at a time until the block changes stage, such as `empty` to
`flowering` or `flowering` to `ripe`.

```csharp
BlockPos bushPos = new(10, 80, 10);
(BerryBushReading state, double days) = await Server.Ecology.Bush(bushPos).GrowAsync(maxDays: 90);

Assert.Equal("flowering", state.State);
Assert.InRange(days, 1, 90);
```

`Sapling(pos).Read()` returns the game's current stage and next growth deadline. `GrowAsync` advances
the native listener until a tree replaces the sapling or the day limit expires. It loads the area the
game checks for tree clearance, so growth can be slower than a simple calendar-only transition.

```csharp
BlockPos saplingPos = new(10, 80, 10);
(string grownBlock, double days) = await Server.Ecology.Sapling(saplingPos).GrowAsync(maxDays: 60);

Assert.StartsWith("game:log-grown-oak-", grownBlock, StringComparison.Ordinal);
Assert.InRange(days, 1, 60);
```

## Metrics and limits

- `ecology.honeycomb_per_hive_season` records honeycomb received from each successful skep harvest.
- `ecology.fish_per_hour` records catches per simulated hour for each completed fishing attempt.
- `ecology.fruit_per_tree` records total fruit received from each completed tree harvest pass.
- `ecology.honeycomb`, `ecology.fishing.catches` and `ecology.fruit` count delivered items or fish.
- Calendar advancement uses game time. Random growth and catch behavior follows the server's seeded
  game random stream. Climate, bait, water, flowers, player reach and inventory affect outcomes.
- Growth methods bound calendar advancement with `maxDays`. Fishing and timed player interactions
  bound work with server ticks. A fishing attempt that reaches its limit returns `NoBite` and records
  zero catches; a failed native interaction reports an error.
