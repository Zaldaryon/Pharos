using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>The state of a bloomery.</summary>
/// <param name="Fuel">The code and quantity of the fuel, or null when there is none.</param>
/// <param name="Ore">The code and quantity of the ore, or null when there is none.</param>
/// <param name="Output">The code and quantity of the bloom, or null before the smelt.</param>
/// <param name="Burning">Whether the bloomery burns.</param>
/// <param name="BurnsUntilTotalDays">The calendar day the burn ends at, or 0 while it does not burn.</param>
public sealed record BloomeryState((string Code, int Quantity)? Fuel, (string Code, int Quantity)? Ore, (string Code, int Quantity)? Output, bool Burning, double BurnsUntilTotalDays);

/// <summary>Fills, lights and reads a bloomery, and runs its burn on the calendar.</summary>
public sealed class BloomeryFacade
{
    private const int FuelSlot = 0;
    private const int OreSlot = 1;
    private const int OutputSlot = 2;

    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal BloomeryFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos;
    }

    /// <summary>
    /// Puts ore or fuel into the bloomery, through the game's own check: ore with a melting point from 1000 to 1500
    /// degrees, or fuel that burns at 1200 degrees or more for more than 30 seconds, up to the bloomery's capacity.
    /// </summary>
    /// <param name="code">The item code, such as <c>game:nugget-hematite</c> or <c>game:charcoal</c>.</param>
    /// <param name="quantity">How many to put in.</param>
    /// <returns>This facade, so fills can chain.</returns>
    /// <exception cref="InvalidOperationException">The bloomery refuses the stack.</exception>
    public BloomeryFacade Put(string code, int quantity = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        _host.RunOnGameThread(() =>
        {
            object be = Block();
            CollectibleObject collectible = ProcessingDriver.CollectibleNamed(ServerApi.World, code);
            var probe = new ItemStack(collectible, 1);
            CombustibleProperties? burn = collectible.GetCombustibleProperties(ServerApi.World, probe, null);
            bool ore = burn?.SmeltedStack is not null && burn.MeltingPoint is >= 1000 and < 1500;
            InventoryBase inventory = (InventoryBase)GameMembers.Get(be, "bloomeryInv")!;
            ItemSlot slot = inventory[ore ? OreSlot : FuelSlot];
            // The bloomery's ore capacity follows the ore already in it, so an empty bloomery takes only a few pieces at
            // first, as it does for a player: the stack goes in as several adds, each as large as the game allows.
            int left = quantity;
            while (left > 0)
            {
                int add = left;
                while (add > 0 && !(bool)GameMembers.Call(be, "CanAdd", new ItemStack(collectible, add), add)!) add--;
                if (add == 0)
                {
                    throw new InvalidOperationException(
                        $"The bloomery refuses {code} after taking {quantity - left} of {quantity}: it burns, holds a bloom, is full, holds another kind, or {code} is neither bloomery ore nor fuel.");
                }
                if (slot.Empty) slot.Itemstack = new ItemStack(collectible, add);
                else slot.Itemstack.StackSize += add;
                left -= add;
            }
            ProcessingDriver.MarkSlot((BlockEntity)be, slot);
        });
        return this;
    }

    /// <summary>
    /// Adds from the player's active hotbar slot, as the game does when the player puts ore or fuel in by hand. Fuel
    /// is taken only up to what the ore needs.
    /// </summary>
    /// <param name="player">The joined player.</param>
    /// <param name="quantity">How many to add.</param>
    /// <returns>Whether the bloomery took anything.</returns>
    public bool Add(ServerTestPlayer player, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return _host.RunOnGameThread(() =>
        {
            IPlayer byPlayer = player.Player ?? throw new InvalidOperationException($"{player.PlayerUID} has not joined the server.");
            return (bool)GameMembers.Call(Block(), "TryAdd", byPlayer, quantity)!;
        });
    }

    /// <summary>
    /// Lights the bloomery as a player does with a firestarter or torch: the game lights it only with ore and fuel in
    /// the right ratio and a bloomery chimney on top, and then burns for ten game hours.
    /// </summary>
    /// <returns>This facade.</returns>
    /// <exception cref="InvalidOperationException">The bloomery does not light; the message says why.</exception>
    public BloomeryFacade Ignite()
    {
        _host.RunOnGameThread(() =>
        {
            object be = Block();
            if ((bool)GameMembers.Call(be, "TryIgnite")!) return;
            if (!(bool)GameMembers.Call(be, "CanIgnite")!)
                throw new InvalidOperationException("The bloomery cannot be lit: it needs ore and fuel in the right ratio, and must not burn already.");
            string above = ServerApi.World.BlockAccessor.GetBlock(_pos.UpCopy()).Code?.ToString() ?? "air";
            throw new InvalidOperationException($"The bloomery did not light: it needs a bloomery chimney on top, and has {above}.");
        });
        return this;
    }

    /// <summary>Reads the bloomery's fuel, ore, bloom and burn.</summary>
    public BloomeryState State => _host.RunOnGameThread(() =>
    {
        object be = Block();
        InventoryBase inventory = (InventoryBase)GameMembers.Get(be, "bloomeryInv")!;
        bool burning = (bool)GameMembers.Get(be, "IsBurning")!;
        return new BloomeryState(
            FirepitFacade.Describe(inventory[FuelSlot]),
            FirepitFacade.Describe(inventory[OreSlot]),
            FirepitFacade.Describe(inventory[OutputSlot]),
            burning,
            burning ? (double)GameMembers.Get(be, "burningUntilTotalDays")! : 0);
    });

    /// <summary>
    /// Plays the burn to its end: the bloomery smelts once the calendar passes the hour its burn ends at, so the
    /// calendar is advanced to just past that hour and the bloomery's tick listener is run.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The bloom, or null when the bloomery made none.</returns>
    /// <exception cref="InvalidOperationException">The bloomery does not burn.</exception>
    public async Task<(string Code, int Quantity)?> RunAsync(CancellationToken ct = default)
    {
        double now = _host.RunOnGameThread(() => ServerApi.World.Calendar.TotalDays);
        BloomeryState state = State;
        if (!state.Burning) throw new InvalidOperationException("The bloomery does not burn. Light it first.");
        TimeSpan left = TimeSpan.FromDays(state.BurnsUntilTotalDays - now) + TimeSpan.FromMinutes(1);
        if (left > TimeSpan.Zero) _host.Calendar.Advance(left);
        // Two listener periods guarantee the bloomery's check runs once, whatever its phase.
        await _host.TickListeners.FastForwardAsync(_pos, TimeSpan.FromMilliseconds(200), ct: ct).ConfigureAwait(false);
        return State.Output;
    }

    private ICoreServerAPI ServerApi => (ICoreServerAPI)_host.Server.Api;

    private object Block() => ServerApi.World.BlockAccessor.GetBlockEntity(_pos)
        ?? throw new InvalidOperationException($"There is no bloomery at {_pos}.");
}

/// <summary>One ingredient of an alloy recipe and the share of the alloy it may make up.</summary>
/// <param name="Code">The ingredient's code, such as <c>game:nugget-nativecopper</c>.</param>
/// <param name="MinRatio">The smallest share, from 0 to 1.</param>
/// <param name="MaxRatio">The largest share, from 0 to 1.</param>
public sealed record AlloyIngredient(string Code, float MinRatio, float MaxRatio);

/// <summary>An alloy the crucible's contents make.</summary>
/// <param name="Output">The alloy's ingot code, such as <c>game:ingot-tinbronze</c>.</param>
/// <param name="Ingredients">The alloy's ingredients and their allowed shares.</param>
/// <param name="Units">The units of metal the contents make; 100 units are one ingot.</param>
public sealed record AlloyMatch(string Output, IReadOnlyList<AlloyIngredient> Ingredients, int Units);

/// <summary>The molten metal in a smelted crucible.</summary>
/// <param name="Metal">The metal's ingot code.</param>
/// <param name="Units">The units of metal; 100 units are one ingot.</param>
/// <param name="Temperature">The crucible's temperature, in degrees Celsius.</param>
public sealed record SmeltedMetal(string Metal, int Units, float Temperature);

/// <summary>
/// A crucible in the input slot of a firepit: its ingredients, the alloy they make, and their smelting. The firepit's
/// fuel and lighting go through <see cref="ProcessingDriver.Firepit"/>.
/// </summary>
public sealed class CrucibleFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal CrucibleFacade(EmbeddedServerHost host, BlockPos firepitPos)
    {
        _host = host;
        _pos = firepitPos;
        Firepit = new FirepitFacade(host, firepitPos);
    }

    /// <summary>The firepit the crucible sits in, for its fuel, lighting and state.</summary>
    public FirepitFacade Firepit { get; }

    /// <summary>
    /// Puts ore, nuggets or ingots into the first empty slot of the crucible, as the player fills it in the firepit's
    /// dialog. A slot holds one kind; the crucible has four.
    /// </summary>
    /// <param name="code">The item code, such as <c>game:nugget-nativecopper</c>.</param>
    /// <param name="quantity">How many to put in.</param>
    /// <returns>This facade, so fills can chain.</returns>
    /// <exception cref="InvalidOperationException">The firepit holds no crucible, or the crucible is full.</exception>
    public CrucibleFacade Put(string code, int quantity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        _host.RunOnGameThread(() =>
        {
            ItemSlot[] slots = Slots();
            ItemSlot target = slots.FirstOrDefault(slot => slot.Empty)
                ?? throw new InvalidOperationException($"The crucible's {slots.Length} slots are full.");
            target.Itemstack = new ItemStack(ProcessingDriver.CollectibleNamed(ServerApi.World, code), quantity);
            target.MarkDirty();
            ProcessingDriver.SyncBlockEntity((BlockEntity)Block());
        });
        return this;
    }

    /// <summary>The code and quantity in each of the crucible's slots; null for an empty slot.</summary>
    public IReadOnlyList<(string Code, int Quantity)?> Contents => _host.RunOnGameThread(() =>
        (IReadOnlyList<(string Code, int Quantity)?>)Slots().Select(FirepitFacade.Describe).ToArray());

    /// <summary>The alloy the contents make, with each ingredient's allowed share, or null when they make no alloy.</summary>
    public AlloyMatch? MatchingAlloy => _host.RunOnGameThread(() =>
    {
        (CollectibleObject crucible, ISlotProvider provider) = Crucible();
        ItemStack?[] stacks = provider.Slots.Select(slot => slot.Itemstack).ToArray();
        object? alloy = GameMembers.Call((object)crucible, "GetMatchingAlloy", ServerApi.World, stacks);
        if (alloy is null) return null;
        JsonItemStack output = (JsonItemStack)GameMembers.Get(alloy, "Output")!;
        var ingredients = ((System.Collections.IEnumerable)GameMembers.Get(alloy, "Ingredients")!).Cast<object>()
            .Select(ingredient => new AlloyIngredient(
                ((AssetLocation)GameMembers.Get(ingredient, "Code")!).ToString(),
                (float)GameMembers.Get(ingredient, "MinRatio")!,
                (float)GameMembers.Get(ingredient, "MaxRatio")!))
            .ToArray();
        double total = (double)GameMembers.Call(alloy, "GetTotalOutputQuantity", stacks, true)!;
        return new AlloyMatch(output.ResolvedItemstack?.Collectible?.Code?.ToString() ?? output.Code?.ToString() ?? "?", ingredients, (int)Math.Round(total * 100));
    });

    /// <summary>Whether the contents can be smelted: an alloy, or a single metal that needs a crucible.</summary>
    public bool CanSmelt => _host.RunOnGameThread(() =>
    {
        (CollectibleObject crucible, ISlotProvider provider) = Crucible();
        return crucible.CanSmelt(ServerApi.World, provider, InputSlot().Itemstack, null);
    });

    /// <summary>The temperature the contents melt at, the highest of their melting points, in degrees Celsius.</summary>
    public float MeltingPoint => _host.RunOnGameThread(() =>
    {
        (CollectibleObject crucible, ISlotProvider provider) = Crucible();
        return crucible.GetMeltingPoint(ServerApi.World, provider, InputSlot());
    });

    /// <summary>How long the contents take to melt once they are hot enough, in seconds of firepit time.</summary>
    public float MeltingDuration => _host.RunOnGameThread(() =>
    {
        (CollectibleObject crucible, ISlotProvider provider) = Crucible();
        return crucible.GetMeltingDuration(ServerApi.World, provider, InputSlot());
    });

    /// <summary>The temperature of the contents, the coolest of them, in degrees Celsius.</summary>
    public float IngredientsTemperature => _host.RunOnGameThread(() =>
    {
        (CollectibleObject crucible, ISlotProvider provider) = Crucible();
        ItemStack?[] stacks = provider.Slots.Select(slot => slot.Itemstack).ToArray();
        return (float)GameMembers.Call((object)crucible, "GetIngredientsTemperature", ServerApi.World, stacks)!;
    });

    /// <summary>The molten metal in the firepit's output slot, or null before the smelt.</summary>
    public SmeltedMetal? Output => _host.RunOnGameThread(() =>
    {
        ItemStack? output = FirepitInventory()[(int)FirepitSlot.Output].Itemstack;
        return output is null ? null : MetallurgyDriver.DescribeSmelted(ServerApi.World, output);
    });

    /// <summary>
    /// Plays firepit time until the crucible's contents have smelted into molten metal in the firepit's output slot.
    /// The firepit must be lit, with fuel hot enough for the contents' melting point.
    /// </summary>
    /// <param name="maxSpan">The most firepit time to play.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The molten metal.</returns>
    /// <exception cref="InvalidOperationException">The contents did not smelt within the span; the message has the firepit's state.</exception>
    public async Task<SmeltedMetal> SmeltAsync(TimeSpan maxSpan, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSpan, TimeSpan.Zero);
        TimeSpan played = TimeSpan.Zero;
        TimeSpan step = TimeSpan.FromSeconds(10);
        while (played < maxSpan)
        {
            if (Output is { } done) return done;
            TimeSpan slice = maxSpan - played < step ? maxSpan - played : step;
            await Firepit.RunAsync(slice, ct).ConfigureAwait(false);
            played += slice;
        }

        if (Output is { } last) return last;
        FirepitState firepit = Firepit.State;
        throw new InvalidOperationException(
            $"The crucible did not smelt within {maxSpan}: the firepit is at {firepit.Temperature:0} °C (the contents melt at {MeltingPoint:0} °C), " +
            $"burning {firepit.Burning}, with {firepit.FuelBurnTimeLeft:0} s of fuel left, and the contents are at {IngredientsTemperature:0} °C.");
    }

    /// <summary>
    /// Takes the smelted crucible out of the firepit into the player's active hotbar slot, as the player takes it with
    /// the firepit's dialog. The slot must be empty.
    /// </summary>
    /// <param name="player">The joined player.</param>
    /// <exception cref="InvalidOperationException">There is no smelted crucible, or the player's active slot is not empty.</exception>
    public void TakeOutput(ServerTestPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _host.RunOnGameThread(() =>
        {
            IServerPlayer byPlayer = player.Player ?? throw new InvalidOperationException($"{player.PlayerUID} has not joined the server.");
            ItemSlot output = FirepitInventory()[(int)FirepitSlot.Output];
            if (output.Empty) throw new InvalidOperationException("The firepit's output slot is empty; the crucible has not smelted.");
            ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;
            if (!hand.Empty) throw new InvalidOperationException($"The player's active hotbar slot holds {hand.Itemstack.Collectible.Code}; it must be empty.");
            hand.Itemstack = output.TakeOutWhole();
            hand.MarkDirty();
            ProcessingDriver.MarkSlot((BlockEntity)Block(), output);
        });
    }

    private ICoreServerAPI ServerApi => (ICoreServerAPI)_host.Server.Api;

    private object Block() => ServerApi.World.BlockAccessor.GetBlockEntity(_pos)
        ?? throw new InvalidOperationException($"There is no firepit at {_pos}.");

    private InventoryBase FirepitInventory() => (InventoryBase)GameMembers.Get(Block(), "Inventory")!;

    private ItemSlot InputSlot() => FirepitInventory()[(int)FirepitSlot.Input];

    private ItemSlot[] Slots()
    {
        (_, ISlotProvider provider) = Crucible();
        return provider.Slots;
    }

    private (CollectibleObject Crucible, ISlotProvider Slots) Crucible()
    {
        InventoryBase inventory = FirepitInventory();
        CollectibleObject? crucible = inventory[(int)FirepitSlot.Input].Itemstack?.Collectible;
        if (crucible is null || crucible.GetType().Name != "BlockSmeltingContainer")
            throw new InvalidOperationException($"The firepit's input slot holds {crucible?.Code.ToString() ?? "nothing"}, not a crucible.");
        // The firepit's inventory shows the crucible's contents in its cooking slots and hands them to the crucible's
        // smelting code as their slot provider, as the firepit does when it smelts.
        if (inventory is not ISlotProvider provider || provider.Slots.Length == 0)
            throw new InvalidOperationException("The firepit exposes no slots for the crucible's contents.");
        return (crucible, provider);
    }
}

/// <summary>One side of a mold: a tool mold has one, an ingot mold two.</summary>
/// <param name="FillLevel">The units of metal in it.</param>
/// <param name="RequiredUnits">The units it takes to be full.</param>
/// <param name="Metal">The code of the metal in it, or null when it is empty.</param>
/// <param name="Temperature">The metal's temperature in degrees Celsius, or 0 when it is empty.</param>
/// <param name="IsHardened">Whether the metal has hardened enough to be taken out.</param>
/// <param name="Shattered">Whether the mold has shattered.</param>
public sealed record MoldSide(int FillLevel, int RequiredUnits, string? Metal, float Temperature, bool IsHardened, bool Shattered)
{
    /// <summary>Whether the side is full.</summary>
    public bool IsFull => FillLevel >= RequiredUnits;
}

/// <summary>The state of a tool mold or an ingot mold.</summary>
/// <param name="IsIngotMold">Whether it is an ingot mold, with a left and a right side.</param>
/// <param name="Sides">The mold's sides: one for a tool mold, left then right for an ingot mold.</param>
/// <param name="Output">The codes and quantities the mold gives once hardened and full, from the game's state-aware stacks.</param>
public sealed record MoldState(bool IsIngotMold, IReadOnlyList<MoldSide> Sides, IReadOnlyList<(string Code, int Quantity)> Output);

/// <summary>Reads a tool mold or an ingot mold, cools it on the calendar, and empties it as a player does.</summary>
public sealed class MoldFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal MoldFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos;
    }

    /// <summary>Reads the mold's fill, metal, temperature and hardness.</summary>
    public MoldState State => _host.RunOnGameThread(() =>
    {
        object be = Block();
        IWorldAccessor world = ServerApi.World;
        if (be.GetType().Name == "BlockEntityIngotMold")
        {
            MoldSide Side(ItemStack? contents, int fill, bool shattered) => new(
                fill, 100, contents?.Collectible.Code.ToString(), contents?.Collectible.GetTemperature(world, contents) ?? 0,
                contents is not null && IsHardened(world, contents), shattered);
            MoldSide left = Side((ItemStack?)GameMembers.Get(be, "ContentsLeft"), (int)GameMembers.Get(be, "FillLevelLeft")!, (bool)GameMembers.Get(be, "ShatteredLeft")!);
            MoldSide right = Side((ItemStack?)GameMembers.Get(be, "ContentsRight"), (int)GameMembers.Get(be, "FillLevelRight")!, (bool)GameMembers.Get(be, "ShatteredRight")!);
            ItemStack[] ingots = (ItemStack[]?)GameMembers.Call(be, "GetStateAwareMoldedStacks") ?? [];
            return new MoldState(true, [left, right], Stacks(ingots.Where(stack => stack.Collectible.Code.Path.StartsWith("ingot", StringComparison.Ordinal))));
        }

        ItemStack? metal = (ItemStack?)GameMembers.Get(be, "MetalContent");
        var side = new MoldSide(
            (int)GameMembers.Get(be, "FillLevel")!,
            (int)GameMembers.Get(be, "requiredUnits")!,
            metal?.Collectible.Code.ToString(),
            metal?.Collectible.GetTemperature(world, metal) ?? 0,
            (bool)GameMembers.Get(be, "IsHardened")!,
            (bool)GameMembers.Get(be, "Shattered")!);
        ItemStack[] molded = metal is null ? [] : (ItemStack[]?)GameMembers.Call(be, "GetMoldedStacks", metal) ?? [];
        return new MoldState(false, [side], Stacks(molded));
    });

    /// <summary>
    /// Plays calendar time until the metal in every filled side has hardened, in steps of a game minute. Molten metal
    /// cools in the mold as the calendar passes.
    /// </summary>
    /// <param name="maxSpan">The most game time to play.</param>
    /// <returns>The game time played.</returns>
    /// <exception cref="InvalidOperationException">The metal did not harden within the span.</exception>
    public TimeSpan Cool(TimeSpan maxSpan)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSpan, TimeSpan.Zero);
        TimeSpan played = TimeSpan.Zero;
        TimeSpan step = TimeSpan.FromMinutes(1);
        while (!Hardened(State))
        {
            if (played >= maxSpan)
            {
                MoldSide hottest = State.Sides.OrderByDescending(side => side.Temperature).First();
                throw new InvalidOperationException($"The metal did not harden within {maxSpan}; it is still at {hottest.Temperature:0} °C.");
            }
            _host.Calendar.Advance(step);
            played += step;
        }
        return played;
    }

    /// <summary>
    /// Takes the hardened casting out as the player does, with a use of the mold, and returns what the player received.
    /// </summary>
    /// <param name="player">The joined player, with a free hand and room in the inventory.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The codes and quantities the player received.</returns>
    /// <exception cref="InvalidOperationException">The server did not accept the use, or the player received nothing.</exception>
    public async Task<IReadOnlyList<(string Code, int Quantity)>> TakeAsync(ServerTestPlayer player, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        Dictionary<string, int> before = _host.RunOnGameThread(() => MetallurgyDriver.Inventory(player));
        // The mold hands the casting over as the use starts and ends the use there, so what the player received, not
        // whether the use stayed held, tells whether it worked.
        BotResult result = await player.Bot.UseBlockAsync(_pos, ct: ct).ConfigureAwait(false);
        IReadOnlyList<(string Code, int Quantity)> received = _host.RunOnGameThread(() => MetallurgyDriver.Received(before, MetallurgyDriver.Inventory(player)));
        if (received.Count == 0)
            throw new InvalidOperationException($"The player received nothing from the mold ({result.Error?.Message ?? result.Reason ?? "the use was accepted"}): {Describe(State)}");
        return received;
    }

    private static bool Hardened(MoldState state) =>
        state.Sides.Where(side => side.FillLevel > 0).All(side => side.IsHardened) && state.Sides.Any(side => side.FillLevel > 0);

    private static string Describe(MoldState state) => string.Join("; ", state.Sides.Select(side =>
        $"{side.FillLevel}/{side.RequiredUnits} units of {side.Metal ?? "nothing"} at {side.Temperature:0} °C, hardened {side.IsHardened}, shattered {side.Shattered}"));

    /// <summary>The game's test for hardened metal in a mold: below 30% of its melting point, as <c>IsHardened</c> does.</summary>
    private static bool IsHardened(IWorldAccessor world, ItemStack contents) =>
        contents.Collectible.GetTemperature(world, contents) < 0.3f * contents.Collectible.GetMeltingPoint(world, null, new DummySlot(contents));

    private static IReadOnlyList<(string Code, int Quantity)> Stacks(IEnumerable<ItemStack> stacks) =>
        stacks.Select(stack => (stack.Collectible.Code.ToString(), stack.StackSize)).ToArray();

    private ICoreServerAPI ServerApi => (ICoreServerAPI)_host.Server.Api;

    private object Block() => ServerApi.World.BlockAccessor.GetBlockEntity(_pos)
        ?? throw new InvalidOperationException($"There is no mold at {_pos}.");
}

/// <summary>The state of a forge.</summary>
/// <param name="FuelLevel">The fuel left, in pieces.</param>
/// <param name="Burning">Whether the forge burns.</param>
/// <param name="WorkItem">The code and quantity of what is heated, or null when nothing is.</param>
/// <param name="WorkItemTemperature">The heated item's temperature in degrees Celsius, or 0 when there is none.</param>
public sealed record ForgeState(float FuelLevel, bool Burning, (string Code, int Quantity)? WorkItem, float WorkItemTemperature);

/// <summary>Fuels, lights and reads a forge, and heats its work item on the calendar.</summary>
public sealed class ForgeFacade
{
    private const int WorkItemSlot = 0;
    private const int FuelSlot = 1;

    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal ForgeFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos;
    }

    /// <summary>Puts fuel into the forge. The game burns only fuel hotter than 1000 degrees, such as charcoal or coke.</summary>
    /// <param name="code">The fuel's code, such as <c>game:charcoal</c>.</param>
    /// <param name="quantity">How many pieces.</param>
    /// <returns>This facade, so fills can chain.</returns>
    /// <exception cref="InvalidOperationException">The item does not burn hot enough for a forge.</exception>
    public ForgeFacade AddFuel(string code, int quantity = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        _host.RunOnGameThread(() =>
        {
            var stack = new ItemStack(ProcessingDriver.CollectibleNamed(ServerApi.World, code), quantity);
            CombustibleProperties? burn = stack.Collectible.GetCombustibleProperties(ServerApi.World, stack, null);
            if (burn is null || burn.BurnTemperature <= 1000)
                throw new InvalidOperationException($"{code} burns at {burn?.BurnTemperature ?? 0} °C; a forge needs fuel hotter than 1000 °C.");
            Put(FuelSlot, stack);
        });
        return this;
    }

    /// <summary>
    /// Puts an ingot, a work item or a metal plate into the forge to be heated, as the game allows.
    /// </summary>
    /// <param name="code">The item's code, such as <c>game:ingot-copper</c>.</param>
    /// <param name="temperature">Its starting temperature in degrees Celsius, or null to leave it at the ambient temperature.</param>
    /// <returns>This facade.</returns>
    /// <exception cref="InvalidOperationException">The forge does not take the item.</exception>
    public ForgeFacade PutWorkItem(string code, float? temperature = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        _host.RunOnGameThread(() =>
        {
            var stack = new ItemStack(ProcessingDriver.CollectibleNamed(ServerApi.World, code), 1);
            string first = stack.Collectible.FirstCodePart();
            bool forgable = stack.Collectible.Attributes?.IsTrue("forgable") == true;
            if (first is not ("ingot" or "metalplate" or "workitem") && !forgable)
                throw new InvalidOperationException($"A forge heats ingots, metal plates, work items and forgable items, not {code}.");
            if (temperature is { } t) stack.Collectible.SetTemperature(ServerApi.World, stack, t, false);
            Put(WorkItemSlot, stack);
        });
        return this;
    }

    /// <summary>Lights the forge, as a player does with a firestarter or torch.</summary>
    /// <returns>This facade.</returns>
    /// <exception cref="InvalidOperationException">The forge has no fuel.</exception>
    public ForgeFacade Ignite()
    {
        _host.RunOnGameThread(() =>
        {
            object be = Block();
            if ((float)GameMembers.Get(be, "FuelLevel")! <= 0) throw new InvalidOperationException("The forge has no fuel to light.");
            GameMembers.Call(be, "TryIgnite");
        });
        return this;
    }

    /// <summary>Blows air into the forge, as a bellows does: the fire burns hotter and faster for a while.</summary>
    /// <param name="amount">How much air, as the game's bellows blow it.</param>
    /// <returns>This facade.</returns>
    public ForgeFacade BlowAir(float amount = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        _host.RunOnGameThread(() => GameMembers.Call(Block(), "BlowAirInto", amount, BlockFacing.NORTH));
        return this;
    }

    /// <summary>Reads the forge's fuel, fire and work item.</summary>
    public ForgeState State => _host.RunOnGameThread(() =>
    {
        object be = Block();
        ItemStack? work = ((InventoryBase)GameMembers.Get(be, "Inventory")!)[WorkItemSlot].Itemstack;
        return new ForgeState(
            (float)GameMembers.Get(be, "FuelLevel")!,
            (bool)GameMembers.Get(be, "IsBurning")!,
            work is null ? null : (work.Collectible.Code.ToString(), work.StackSize),
            work?.Collectible.GetTemperature(ServerApi.World, work) ?? 0);
    });

    /// <summary>
    /// Heats the work item until it reaches a temperature. The forge heats by the calendar hours that pass between its
    /// 200 ms ticks, so each step advances the calendar by three game minutes and runs the tick listener.
    /// </summary>
    /// <param name="temperature">The temperature to reach, in degrees Celsius.</param>
    /// <param name="maxSpan">The most game time to play.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The work item's temperature at the end.</returns>
    /// <exception cref="InvalidOperationException">The work item did not reach the temperature within the span.</exception>
    public async Task<float> HeatAsync(float temperature, TimeSpan maxSpan, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSpan, TimeSpan.Zero);
        TimeSpan step = TimeSpan.FromMinutes(3);
        TimeSpan played = TimeSpan.Zero;
        while (State.WorkItemTemperature < temperature)
        {
            if (played >= maxSpan)
            {
                ForgeState state = State;
                throw new InvalidOperationException($"The work item reached {state.WorkItemTemperature:0} °C, not {temperature:0} °C, within {maxSpan}; the forge burns {state.Burning} with {state.FuelLevel:0.0} fuel.");
            }
            _host.Calendar.Advance(step);
            await _host.TickListeners.FastForwardAsync(_pos, TimeSpan.FromMilliseconds(200), ct: ct).ConfigureAwait(false);
            played += step;
        }
        return State.WorkItemTemperature;
    }

    /// <summary>Takes the work item out as the player does, with a use of the forge, and returns what the player received.</summary>
    /// <param name="player">The joined player, with room in the inventory.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<IReadOnlyList<(string Code, int Quantity)>> TakeAsync(ServerTestPlayer player, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        Dictionary<string, int> before = _host.RunOnGameThread(() => MetallurgyDriver.Inventory(player));
        BotResult result = await player.Bot.UseBlockAsync(_pos, ct: ct).ConfigureAwait(false);
        IReadOnlyList<(string Code, int Quantity)> received = _host.RunOnGameThread(() => MetallurgyDriver.Received(before, MetallurgyDriver.Inventory(player)));
        if (received.Count == 0)
            throw new InvalidOperationException($"The player received nothing from the forge ({result.Error?.Message ?? result.Reason ?? "the use was accepted"}).");
        return received;
    }

    private void Put(int slotIndex, ItemStack stack)
    {
        object be = Block();
        ItemSlot slot = ((InventoryBase)GameMembers.Get(be, "Inventory")!)[slotIndex];
        if (slot.Empty) slot.Itemstack = stack;
        else if (slot.Itemstack.Collectible.Code.Equals(stack.Collectible.Code)) slot.Itemstack.StackSize += stack.StackSize;
        else throw new InvalidOperationException($"The forge's slot holds {slot.Itemstack.Collectible.Code}, not {stack.Collectible.Code}.");
        ProcessingDriver.MarkSlot((BlockEntity)be, slot);
    }

    private ICoreServerAPI ServerApi => (ICoreServerAPI)_host.Server.Api;

    private object Block() => ServerApi.World.BlockAccessor.GetBlockEntity(_pos)
        ?? throw new InvalidOperationException($"There is no forge at {_pos}.");
}

/// <summary>What one pour moved from a crucible into a mold.</summary>
/// <param name="UnitsPoured">The units of metal the mold received.</param>
/// <param name="UnitsLeft">The units left in the crucible.</param>
/// <param name="Mold">The mold after the pour.</param>
public sealed record PourResult(int UnitsPoured, int UnitsLeft, MoldState Mold);

/// <summary>
/// The metal chain of survival progression: bloomeries, crucibles and their alloys, pouring into molds, forges, and
/// anvils with a smithing solver.
/// </summary>
public sealed class MetallurgyDriver
{
    private readonly EmbeddedServerHost _host;
    private SmithingSolver? _solver;

    internal MetallurgyDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>A bloomery at a position.</summary>
    /// <param name="pos">The bloomery's position.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar)]
    public BloomeryFacade Bloomery(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return new BloomeryFacade(_host, pos.Copy());
    }

    /// <summary>The crucible in the input slot of the firepit at a position.</summary>
    /// <param name="firepitPos">The firepit's position.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public CrucibleFacade Crucible(BlockPos firepitPos)
    {
        ArgumentNullException.ThrowIfNull(firepitPos);
        return new CrucibleFacade(_host, firepitPos.Copy());
    }

    /// <summary>A tool mold or an ingot mold at a position.</summary>
    /// <param name="pos">The mold's position.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar)]
    public MoldFacade Mold(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return new MoldFacade(_host, pos.Copy());
    }

    /// <summary>A forge at a position.</summary>
    /// <param name="pos">The forge's position.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random)]
    public ForgeFacade Forge(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return new ForgeFacade(_host, pos.Copy());
    }

    /// <summary>An anvil at a position.</summary>
    /// <param name="pos">The anvil's position.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar)]
    public AnvilFacade Anvil(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return new AnvilFacade(_host, this, pos.Copy());
    }

    /// <summary>The smithing solver, backed by the running game's anvil code.</summary>
    public SmithingSolver Solver => _solver ??= SmithingSolver.ForLoadedGame();

    /// <summary>
    /// Pours the smelted crucible in the player's active hotbar slot into a mold, the way a player holds the use button
    /// over the mold: the server runs the crucible's held interaction each tick, and after two thirds of a second each
    /// step moves two units. The pour stops when the mold is full, the crucible is empty, or nothing more flows.
    /// </summary>
    /// <param name="player">The joined player holding the smelted crucible.</param>
    /// <param name="moldPos">The mold's position.</param>
    /// <param name="maxTicks">The most server ticks to hold the button for.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">The player does not hold a smelted crucible, or the mold took no metal.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar)]
    public async Task<PourResult> PourAsync(ServerTestPlayer player, BlockPos moldPos, int maxTicks = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(moldPos);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        MoldFacade mold = Mold(moldPos);
        int Held() => _host.RunOnGameThread(() =>
        {
            ItemStack? held = player.Player?.InventoryManager.ActiveHotbarSlot.Itemstack;
            return held?.Attributes.HasAttribute("output") == true ? held.Attributes.GetInt("units") : 0;
        });

        int start = Held();
        if (start <= 0) throw new InvalidOperationException("The player's active hotbar slot holds no smelted crucible with metal in it.");
        int startFill = mold.State.Sides.Sum(side => side.FillLevel);
        BotResult result = await player.Bot.UseHeldAsync(maxTicks, moldPos, ct: ct).ConfigureAwait(false);
        int left = Held();
        MoldState after = mold.State;
        int poured = after.Sides.Sum(side => side.FillLevel) - startFill;
        if (poured <= 0)
        {
            throw new InvalidOperationException(
                $"The mold took no metal ({result.Reason ?? result.Error?.Message ?? "the server accepted the use"}): " +
                string.Join("; ", after.Sides.Select(side => $"{side.FillLevel}/{side.RequiredUnits} of {side.Metal ?? "nothing"}, shattered {side.Shattered}")));
        }
        return new PourResult(poured, left, after);
    }

    internal static SmeltedMetal DescribeSmelted(IWorldAccessor world, ItemStack smelted)
    {
        ItemStack? metal = smelted.Attributes.GetItemstack("output");
        metal?.ResolveBlockOrItem(world);
        return new SmeltedMetal(
            metal?.Collectible.Code.ToString() ?? "unknown",
            smelted.Attributes.GetInt("units"),
            smelted.Collectible.GetTemperature(world, smelted));
    }

    internal static Dictionary<string, int> Inventory(ServerTestPlayer player)
    {
        IServerPlayer byPlayer = player.Player ?? throw new InvalidOperationException($"{player.PlayerUID} has not joined the server.");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (InventoryBase inventory in new[] { byPlayer.InventoryManager.GetHotbarInventory(), byPlayer.InventoryManager.GetOwnInventory(Vintagestory.API.Config.GlobalConstants.backpackInvClassName) })
        {
            if (inventory is null) continue;
            foreach (ItemSlot slot in inventory)
            {
                if (slot?.Itemstack is not { } stack) continue;
                string code = stack.Collectible.Code.ToString();
                counts[code] = counts.GetValueOrDefault(code) + stack.StackSize;
            }
        }
        return counts;
    }

    internal static IReadOnlyList<(string Code, int Quantity)> Received(Dictionary<string, int> before, Dictionary<string, int> after) =>
        after.Where(entry => entry.Value > before.GetValueOrDefault(entry.Key))
            .Select(entry => (entry.Key, entry.Value - before.GetValueOrDefault(entry.Key)))
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .ToArray();
}
