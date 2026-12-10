# Metallurgy

The metal chain of survival progression runs through five block entities: the bloomery, the
crucible in a firepit, the molds, the forge and the anvil. `Server.Metallurgy` drives each of them
the way a player does, and plays their clocks: the bloomery, the forge and the molds work on the
calendar, the crucible on the firepit's own seconds.

## Bloomery

`Server.Metallurgy.Bloomery(pos)` fills the bloomery through the game's own check, lights it, and
plays its ten-hour burn to the end. The bloomery lights only with a bloomery chimney on top.

```csharp
BloomeryFacade bloomery = Server.Metallurgy.Bloomery(pos);
bloomery.Put("game:nugget-hematite", 20).Put("game:charcoal", 4).Ignite();

(string Code, int Quantity)? bloom = await bloomery.RunAsync();
Assert.Equal(("game:ironbloom", 1), bloom);
```

An empty bloomery takes only a few pieces of ore at first and more once it holds some, as it does
for a player. `Put` adds a stack as several adds, each as large as the game allows, and throws when
the bloomery takes no more. `Add` adds from the player's active hotbar slot through the game's
`TryAdd`.

## Crucible and alloys

`Server.Metallurgy.Crucible(firepitPos)` is the crucible in the input slot of a firepit. It reads
the alloy the contents make, with the share each ingredient may take, and the temperature and time
the contents melt at. `SmeltAsync` plays the firepit until the contents are molten.

```csharp
CrucibleFacade crucible = Server.Metallurgy.Crucible(pos);
crucible.Firepit.Fill(FirepitSlot.Input, "game:crucible-blue-fired").Fill(FirepitSlot.Fuel, "game:charcoal", 8);
crucible.Put("game:nugget-nativecopper", 18).Put("game:nugget-cassiterite", 2);

AlloyMatch? alloy = crucible.MatchingAlloy;
Assert.Equal("game:ingot-tinbronze", alloy!.Output);

crucible.Firepit.IgniteWithTorch(player);
SmeltedMetal metal = await crucible.SmeltAsync(TimeSpan.FromMinutes(10));
```

`TakeOutput` moves the smelted crucible into the player's empty active hotbar slot, ready to pour.

## Pouring and molds

`Server.Metallurgy.PourAsync` holds the use button over a mold with the smelted crucible in hand.
The server runs the crucible's held interaction each tick, and after two thirds of a second each
step moves two units. `Mold(pos)` reads a tool mold or an ingot mold, `Cool` plays the calendar
until the metal hardens, and `TakeAsync` empties the mold with a use, as a player does.

```csharp
PourResult poured = await Server.Metallurgy.PourAsync(player, pos);
MoldFacade mold = Server.Metallurgy.Mold(pos);
mold.Cool(TimeSpan.FromHours(6));

IReadOnlyList<(string Code, int Quantity)> taken = await mold.TakeAsync(player);
```

## Forge

`Server.Metallurgy.Forge(pos)` takes fuel hotter than 1000 degrees and an ingot, a plate or a work
item, lights, and blows air in as a bellows does. `HeatAsync` plays the calendar until the work
item reaches a temperature.

```csharp
ForgeFacade forge = Server.Metallurgy.Forge(pos);
forge.AddFuel("game:charcoal", 4).PutWorkItem("game:ingot-copper").Ignite();

float temperature = await forge.HeatAsync(600, TimeSpan.FromHours(2));
```

## Anvil and the smithing solver

`Server.Metallurgy.Anvil(pos)` puts work on the anvil with shift and a use, selects a recipe with
the anvil's recipe packet, and smiths it with the solver's plan. The solver plans with the game's
own anvil code: each hit, upset and split it tries is the anvil's `OnHit`, `OnUpset` and `OnSplit`
on a copy of the voxels.

```csharp
AnvilFacade anvil = Server.Metallurgy.Anvil(pos);
await anvil.PutWorkItemAsync(player);
await anvil.SelectRecipeAsync(player, "game:axehead-copper");

SmithingResult result = await anvil.SmithAsync(player);
Assert.Contains(("game:axehead-copper", 1), result.Received);
```

`SmithAsync` works the plan with the hammer in the player's hotbar: a tool mode packet for hit,
upset or split, and an anvil stroke packet per voxel. An upset pushes towards a face of the
player's view, so the facade picks the mode that points the right way for the player's yaw. After
each stroke the server's voxels must equal the plan's, or the smithing stops with the voxels that
differ. When the plan needs more metal, the player puts another ingot of the work's metal on. Work
that cools below its working temperature is brought back to it in place, unless
`AnvilSmithOptions.KeepHot` is false. The facade checks the hammer has durability for every stroke
before the first.

`Server.Metallurgy.Solver` plans without a server too. `Solve` returns `Solved` with the steps,
`Unreachable` when the work and the ingots allowed hold too little metal for the recipe, and
`NotFound` when the search ran out of budget, with the closest state and the voxels that differ.

```csharp
AnvilFacade anvil = Server.Metallurgy.Anvil(pos);
SmithingSolution plan = Server.Metallurgy.Solver.Solve(anvil.Voxels, anvil.RecipeVoxels!);
```

## Checking every recipe

`PharosAssert.SmithingRecipesSolvable` plans every smithing recipe of a domain from its own
ingredient: a fresh ingot with as many more as the recipe needs and one spare, or the bloom or
blister steel the recipe asks for. Blooms and blister steel take their slag from the world's random
generator, so the assert seeds the host's generators first. It fails with each recipe that was not
solved, and tells a recipe with too little metal from one the search did not solve.

```csharp
SmithingSolvabilityReport report = PharosAssert.SmithingRecipesSolvable(Server, "game", seed: 309);
```

The assert records the strokes and the metal lost per recipe as `smithing.strokes.<output>` and
`smithing.metal_lost.<output>`, for balance work across a mod's recipes.

## Limits

- The facades put fuel, ore and work straight into the block entities' slots, except where a slot
  needs the player's hand: the anvil's work, the bloomery's `Add`, pouring and taking castings.
- `KeepHot` sets the work's temperature on the anvil instead of the forge round trip.
- The solver's search has a budget. It solves every vanilla recipe in 1.22.7 with the default
  budget, the slowest in about forty seconds.
- Several recipes can make the same output; `SelectRecipeAsync` picks the first the work matches.
