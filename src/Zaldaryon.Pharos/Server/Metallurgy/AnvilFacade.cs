using System.Collections;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>The state of an anvil.</summary>
/// <param name="WorkItem">The code of the work item on the anvil, or null when it is bare.</param>
/// <param name="Temperature">The work item's temperature in degrees Celsius, or 0 when there is none.</param>
/// <param name="CanWork">Whether the work item is hot enough to work: half its melting point or more.</param>
/// <param name="SelectedRecipeId">The selected recipe's id, or -1 when none is selected.</param>
/// <param name="SelectedRecipeOutput">The selected recipe's output code, or null.</param>
/// <param name="Rotation">The work's rotation on the anvil in degrees.</param>
/// <param name="MetalVoxels">How many metal voxels are on the anvil.</param>
/// <param name="SlagVoxels">How many slag voxels are on the anvil.</param>
public sealed record AnvilState(string? WorkItem, float Temperature, bool CanWork, int SelectedRecipeId, string? SelectedRecipeOutput, int Rotation, int MetalVoxels, int SlagVoxels);

/// <summary>A smithing recipe the work item on an anvil can make.</summary>
/// <param name="RecipeId">The recipe's id, as the anvil's recipe packet carries it.</param>
/// <param name="Output">The code of what the recipe makes.</param>
/// <param name="Quantity">How many it makes.</param>
public sealed record SmithingRecipeChoice(int RecipeId, string Output, int Quantity);

/// <summary>How <see cref="AnvilFacade.SmithAsync"/> works a piece.</summary>
public sealed record AnvilSmithOptions
{
    /// <summary>The solver's limits; the number of ingots it may add is counted from the player's inventory.</summary>
    public SmithingSolverOptions? Solver { get; init; }

    /// <summary>
    /// Whether to bring the work item back to its working temperature in place when it cools below it, instead of
    /// the forge round trip a player makes. When false, a work item too cold to work stops the smithing with an error.
    /// </summary>
    public bool KeepHot { get; init; } = true;

    /// <summary>The most server ticks to wait for each stroke to land.</summary>
    public int MaxTicksPerStroke { get; init; } = 4;
}

/// <summary>What one smithing on an anvil did.</summary>
/// <param name="Solution">The solver's plan.</param>
/// <param name="Received">The codes and quantities the player received when the work matched the recipe.</param>
/// <param name="Strokes">The hammer strokes the server took.</param>
/// <param name="IngotsAdded">The ingots put onto the work while it was shaped.</param>
/// <param name="Reheats">How many times the work item was brought back to its working temperature.</param>
/// <param name="HammerDurabilityUsed">The durability the hammer lost.</param>
public sealed record SmithingResult(SmithingSolution Solution, IReadOnlyList<(string Code, int Quantity)> Received, int Strokes, int IngotsAdded, int Reheats, int HammerDurabilityUsed);

/// <summary>
/// An anvil: puts work on it the way a player does, selects a recipe through the anvil's packet, and smiths with the
/// solver's plan, one hammer stroke packet at a time, checking the server's voxels against the plan after each.
/// </summary>
public sealed class AnvilFacade
{
    private const int SelectRecipePacket = 1001;
    private const int UseOverPacket = 1002;
    private const int HitMode = 0;
    private const int SplitMode = 5;

    private readonly EmbeddedServerHost _host;
    private readonly MetallurgyDriver _driver;
    private readonly BlockPos _pos;

    internal AnvilFacade(EmbeddedServerHost host, MetallurgyDriver driver, BlockPos pos)
    {
        _host = host;
        _driver = driver;
        _pos = pos;
    }

    /// <summary>Reads the anvil's work item, recipe and voxel counts.</summary>
    public AnvilState State => _host.RunOnGameThread(() =>
    {
        object be = Block();
        ItemStack? work = (ItemStack?)GameMembers.Get(be, "WorkItemStack");
        LayeredVoxelRecipe? recipe = (LayeredVoxelRecipe?)GameMembers.Get(be, "SelectedRecipe");
        byte[,,] voxels = (byte[,,])GameMembers.Get(be, "Voxels")!;
        int metal = 0;
        int slag = 0;
        foreach (byte voxel in voxels)
        {
            if (voxel == 1) metal++;
            else if (voxel == 2) slag++;
        }
        return new AnvilState(
            work?.Collectible.Code.ToString(),
            work?.Collectible.GetTemperature(ServerApi.World, work) ?? 0,
            (bool)GameMembers.Get(be, "CanWorkCurrent")!,
            (int)GameMembers.Get(be, "SelectedRecipeId")!,
            recipe?.Output.ResolvedItemstack?.Collectible.Code.ToString(),
            (int)GameMembers.Get(be, "rotation")!,
            metal,
            slag);
    });

    /// <summary>A copy of the anvil's voxels, 16 by 6 by 16: 0 empty, 1 metal, 2 slag.</summary>
    public byte[,,] Voxels => _host.RunOnGameThread(() => (byte[,,])((byte[,,])GameMembers.Get(Block(), "Voxels")!).Clone());

    /// <summary>The selected recipe's voxels in the work's rotation, as the anvil compares them, or null with no recipe.</summary>
    public bool[,,]? RecipeVoxels => _host.RunOnGameThread(() => (bool[,,]?)GameMembers.Get(Block(), "recipeVoxels"));

    /// <summary>The smithing recipes the work item on the anvil can make, or none when it is bare.</summary>
    public IReadOnlyList<SmithingRecipeChoice> MatchingRecipes => _host.RunOnGameThread(() =>
    {
        ItemStack? work = (ItemStack?)GameMembers.Get(Block(), "WorkItemStack");
        return work is null ? [] : Matching(work);
    });

    /// <summary>
    /// Puts the item in the player's active hotbar slot onto the anvil the way a player does: holding shift and using
    /// the anvil. The game takes an ingot, a work item or a bloom when the anvil's tier allows its metal, and selects the
    /// recipe itself when only one matches.
    /// </summary>
    /// <param name="player">The joined player holding the item.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The state after the put.</returns>
    /// <exception cref="InvalidOperationException">The anvil did not take the item; the message says what it holds.</exception>
    public async Task<AnvilState> PutWorkItemAsync(ServerTestPlayer player, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        (string? held, int heldCount) = _host.RunOnGameThread(() =>
        {
            ItemStack? stack = RequirePlayer(player).InventoryManager.ActiveHotbarSlot.Itemstack;
            return (stack?.Collectible.Code.ToString(), stack?.StackSize ?? 0);
        });
        if (held is null) throw new InvalidOperationException("The player's active hotbar slot is empty; hold the ingot or work item to put on the anvil.");
        int metalBefore = State.MetalVoxels;

        // The anvil takes the item as the use starts and ends the use there, so the item leaving the hand, not whether
        // the use stayed held, tells whether it worked.
        BotResult result;
        await Shift(player, true, ct).ConfigureAwait(false);
        try
        {
            result = await player.Bot.UseBlockAsync(_pos, ct: ct).ConfigureAwait(false);
        }
        finally
        {
            // Released even when the caller cancelled, so the player is not left holding shift.
            await Shift(player, false, CancellationToken.None).ConfigureAwait(false);
        }

        int heldAfter = _host.RunOnGameThread(() => RequirePlayer(player).InventoryManager.ActiveHotbarSlot.StackSize);
        AnvilState state = State;
        if (heldAfter >= heldCount || state.WorkItem is null)
        {
            throw new InvalidOperationException(
                $"The anvil did not take {held} ({result.Error?.Message ?? result.Reason ?? "the use was accepted"}): it holds {state.WorkItem ?? "nothing"} with {state.MetalVoxels} metal voxels (it had {metalBefore}). " +
                "The item must be hot enough to work, and the anvil's tier high enough for its metal.");
        }
        return state;
    }

    /// <summary>
    /// Selects the recipe that makes an output through the anvil's recipe packet, as the player picks it in the
    /// anvil's recipe dialog. The server accepts only a recipe the work item matches, and drops the work otherwise.
    /// </summary>
    /// <param name="player">The joined player.</param>
    /// <param name="output">The code of what to make, such as <c>game:axehead-copper</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The selected recipe.</returns>
    /// <exception cref="InvalidOperationException">No matching recipe makes the output, or the server did not select it.</exception>
    public async Task<SmithingRecipeChoice> SelectRecipeAsync(ServerTestPlayer player, string output, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentException.ThrowIfNullOrWhiteSpace(output);
        string wanted = output.Contains(':', StringComparison.Ordinal) ? output : "game:" + output;
        IReadOnlyList<SmithingRecipeChoice> matching = MatchingRecipes;
        SmithingRecipeChoice choice = matching.FirstOrDefault(recipe => recipe.Output == wanted)
            ?? throw new InvalidOperationException(
                $"No recipe for the work on the anvil makes {wanted}. It can make: {string.Join(", ", matching.Select(recipe => recipe.Output))}.");
        player.Bot.SendBlockEntityPacket(_pos, SelectRecipePacket, SerializerUtil.Serialize(choice.RecipeId));
        for (int tick = 0; tick < 4; tick++)
        {
            ct.ThrowIfCancellationRequested();
            _host.Tick();
            if (State.SelectedRecipeId == choice.RecipeId) return choice;
        }
        throw new InvalidOperationException($"The server did not select recipe {choice.RecipeId} ({choice.Output}); the anvil holds {State.WorkItem ?? "nothing"}.");
    }

    /// <summary>
    /// Smiths the work on the anvil into its selected recipe. The solver plans the strokes with the game's own anvil
    /// code, from the voxels on the server; the player then works them with the hammer in the hotbar: a tool mode
    /// packet for hit, upset or split, and an anvil stroke packet per voxel. After each stroke the server's voxels must
    /// equal the plan's, or the smithing stops with the difference. When the plan adds metal, the player puts another
    /// ingot of the work's metal on, as a player does.
    /// </summary>
    /// <param name="player">The joined player, with a hammer in the hotbar, and ingots for recipes that need more metal.</param>
    /// <param name="options">The solver's limits and the stroke options, or null for the defaults.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The plan, the strokes, and what the player received.</returns>
    /// <exception cref="InvalidOperationException">
    /// There is no work or recipe, the player has no hammer, the solver found no plan, or the server did something
    /// other than the plan.
    /// </exception>
    public async Task<SmithingResult> SmithAsync(ServerTestPlayer player, AnvilSmithOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        options ??= new AnvilSmithOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxTicksPerStroke);

        (byte[,,] start, bool[,,] recipe, string ingot, int ingots, int hammerSlot, string output) = _host.RunOnGameThread(() =>
        {
            object be = Block();
            ItemStack work = (ItemStack?)GameMembers.Get(be, "WorkItemStack")
                ?? throw new InvalidOperationException("There is no work on the anvil. Put an ingot or a work item on it first.");
            bool[,,] target = (bool[,,]?)GameMembers.Get(be, "recipeVoxels")
                ?? throw new InvalidOperationException("The anvil has no recipe selected. Select one first.");
            LayeredVoxelRecipe selected = (LayeredVoxelRecipe)GameMembers.Get(be, "SelectedRecipe")!;
            string metal = work.Collectible.Variant["metal"] ?? "";
            string ingotCode = $"game:ingot-{metal}";
            IServerPlayer byPlayer = RequirePlayer(player);
            IInventory hotbar = byPlayer.InventoryManager.GetHotbarInventory();
            int slot = -1;
            for (int i = 0; i < hotbar.Count; i++)
            {
                if (hotbar[i]?.Itemstack?.Collectible?.GetType().Name == "ItemHammer") { slot = i; break; }
            }
            if (slot < 0) throw new InvalidOperationException("The player has no hammer in the hotbar.");
            int ingotCount = MetallurgyDriver.Inventory(player).GetValueOrDefault(ingotCode);
            return ((byte[,,])((byte[,,])GameMembers.Get(be, "Voxels")!).Clone(), target, ingotCode, ingotCount, slot,
                selected.Output.ResolvedItemstack?.Collectible.Code.ToString() ?? "unknown");
        });

        int startMetal = 0;
        foreach (byte voxel in start) if (voxel == 1) startMetal++;
        int recipeCount = 0;
        foreach (bool voxel in recipe) if (voxel) recipeCount++;
        // The plan the assert checks is the plan smithed here: the same allowance, capped by the ingots the player has.
        SmithingSolverOptions solverOptions = (options.Solver ?? new SmithingSolverOptions()) with
        {
            IngotsAvailable = Math.Min(ingots, SmithingSolver.IngotAllowance(startMetal, recipeCount)),
        };
        SmithingSolver solver = _driver.Solver;
        SmithingSolution solution = solver.Solve(start, recipe, solverOptions);
        if (!solution.Solved) throw new InvalidOperationException($"The solver found no way to smith {output}: {solution.Describe()}");

        Dictionary<string, int> before = _host.RunOnGameThread(() => MetallurgyDriver.Inventory(player));
        int durabilityBefore = HammerDurability(player, hammerSlot);
        // Each stroke wears the hammer by one; a hammer that breaks part way would turn the rest into silent no-ops.
        if (durabilityBefore > 0 && durabilityBefore < solution.Hits)
            throw new InvalidOperationException($"The plan for {output} takes {solution.Hits} strokes and the hammer has {durabilityBefore} durability left.");
        await Select(player, hammerSlot, ct).ConfigureAwait(false);

        byte[,,] expected = start;
        int strokes = 0;
        int added = 0;
        int reheats = 0;
        int? mode = null;
        for (int index = 0; index < solution.Steps.Count; index++)
        {
            SmithingStep step = solution.Steps[index];
            bool last = index == solution.Steps.Count - 1;
            expected = solver.Apply(expected, step);
            if (step.Operation == SmithingOperation.AddIngot)
            {
                await AddIngot(player, ingot, hammerSlot, ct).ConfigureAwait(false);
                mode = null;
                added++;
                Verify(expected, step, index, last);
                continue;
            }

            if (!_host.RunOnGameThread(() => (bool)GameMembers.Get(Block(), "CanWorkCurrent")!))
            {
                if (!options.KeepHot) throw new InvalidOperationException($"The work cooled to {State.Temperature:0} °C before step {index + 1} ({step}); reheat it in a forge.");
                Reheat();
                reheats++;
            }

            int wantedMode = Mode(player, step);
            if (mode != wantedMode)
            {
                BotResult set = await player.Bot.SetToolModeAsync(wantedMode, _pos, ct: ct).ConfigureAwait(false);
                if (!set.Accepted) throw new InvalidOperationException($"The server did not set the hammer to mode {wantedMode}: {set.Reason ?? set.Error?.Message}");
                mode = wantedMode;
            }

            var data = new MemoryStream();
            using (var writer = new BinaryWriter(data))
            {
                writer.Write(step.X);
                writer.Write(step.Y);
                writer.Write(step.Z);
            }
            player.Bot.SendBlockEntityPacket(_pos, UseOverPacket, data.ToArray());
            strokes++;
            await Land(expected, step, index, last, options.MaxTicksPerStroke, ct).ConfigureAwait(false);
        }

        IReadOnlyList<(string Code, int Quantity)> received = _host.RunOnGameThread(() => MetallurgyDriver.Received(before, MetallurgyDriver.Inventory(player)));
        int used = durabilityBefore - HammerDurability(player, hammerSlot);
        // A series is keyed by its name alone, so the recipe is part of the name.
        Metrics.Metrics.Record($"smithing.strokes.{output}", strokes);
        Metrics.Metrics.Record($"smithing.metal_lost.{output}", solution.MetalLost);
        return new SmithingResult(solution, received, strokes, added, reheats, used);
    }

    /// <summary>
    /// The hammer mode for a step. An upset pushes towards a face of the player's view: the game turns the mode's
    /// direction by the player's yaw, so the mode is the one whose turned direction is the step's.
    /// </summary>
    private int Mode(ServerTestPlayer player, SmithingStep step)
    {
        if (step.Operation == SmithingOperation.Hit) return HitMode;
        if (step.Operation == SmithingOperation.Split) return SplitMode;
        float yaw = _host.RunOnGameThread(() => GameMath.Mod(RequirePlayer(player).Entity.Pos.Yaw, (float)Math.PI * 2f));
        BlockFacing[] modes = [BlockFacing.NORTH, BlockFacing.EAST, BlockFacing.SOUTH, BlockFacing.WEST];
        for (int i = 0; i < modes.Length; i++)
        {
            if (modes[i].FaceWhenRotatedBy(0f, yaw - (float)Math.PI, 0f) == step.Direction) return i + 1;
        }
        throw new InvalidOperationException($"No hammer mode upsets towards {step.Direction} at the player's yaw of {yaw:0.00} radians.");
    }

    private async Task Land(byte[,,] expected, SmithingStep step, int index, bool last, int maxTicks, CancellationToken ct)
    {
        for (int tick = 0; tick < maxTicks; tick++)
        {
            ct.ThrowIfCancellationRequested();
            _host.Tick();
            await Task.Delay(1, ct).ConfigureAwait(false);
            if (Matches(expected, last)) return;
        }
        Verify(expected, step, index, last);
    }

    private void Verify(byte[,,] expected, SmithingStep step, int index, bool last)
    {
        if (Matches(expected, last)) return;
        byte[,,] actual = Voxels;
        var text = new StringBuilder($"After step {index + 1} ({step}) the anvil's voxels differ from the plan:");
        int shown = 0;
        for (int x = 0; x < SmithingSolver.Width; x++)
        for (int y = 0; y < SmithingSolver.Height; y++)
        for (int z = 0; z < SmithingSolver.Width; z++)
        {
            if (actual[x, y, z] == expected[x, y, z]) continue;
            if (shown++ < 12) text.Append($" ({x},{y},{z}) is {actual[x, y, z]}, planned {expected[x, y, z]};");
        }
        AnvilState state = State;
        text.Append($" {shown} voxels in all. The work is at {state.Temperature:0} °C (workable {state.CanWork}).");
        throw new InvalidOperationException(text.ToString());
    }

    /// <summary>
    /// Whether the server holds the planned voxels. The last stroke finishes the work: the anvil hands the item over
    /// and clears its voxels, so a bare anvil is the plan's end.
    /// </summary>
    private bool Matches(byte[,,] expected, bool last) => _host.RunOnGameThread(() =>
    {
        object be = Block();
        if (last && GameMembers.Get(be, "WorkItemStack") is null) return true;
        byte[,,] actual = (byte[,,])GameMembers.Get(be, "Voxels")!;
        for (int x = 0; x < SmithingSolver.Width; x++)
        for (int y = 0; y < SmithingSolver.Height; y++)
        for (int z = 0; z < SmithingSolver.Width; z++)
        {
            if (actual[x, y, z] != expected[x, y, z]) return false;
        }
        return true;
    });

    private async Task AddIngot(ServerTestPlayer player, string ingot, int hammerSlot, CancellationToken ct)
    {
        int slot = _host.RunOnGameThread(() =>
        {
            IInventory hotbar = RequirePlayer(player).InventoryManager.GetHotbarInventory();
            for (int i = 0; i < hotbar.Count; i++)
            {
                if (hotbar[i]?.Itemstack?.Collectible?.Code?.ToString() == ingot) return i;
            }
            return -1;
        });
        if (slot < 0) throw new InvalidOperationException($"The plan adds an ingot, and the player has no {ingot} in the hotbar.");
        await Select(player, slot, ct).ConfigureAwait(false);
        Reheat(ingotSlot: slot, player: player);
        await PutWorkItemAsync(player, ct).ConfigureAwait(false);
        await Select(player, hammerSlot, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Brings the work, or the ingot in a hotbar slot, to the middle of its working range: above half its melting
    /// point, where the anvil works it, and below the melting point.
    /// </summary>
    private void Reheat(int? ingotSlot = null, ServerTestPlayer? player = null) => _host.RunOnGameThread(() =>
    {
        ItemStack? stack = ingotSlot is { } slot
            ? RequirePlayer(player!).InventoryManager.GetHotbarInventory()?[slot]?.Itemstack
            : (ItemStack?)GameMembers.Get(Block(), "WorkItemStack");
        if (stack is null) return;
        float melting = stack.Collectible.GetMeltingPoint(ServerApi.World, null, new DummySlot(stack));
        stack.Collectible.SetTemperature(ServerApi.World, stack, melting * 0.75f, false);
        if (ingotSlot is { } index) RequirePlayer(player!).InventoryManager.GetHotbarInventory()?[index]?.MarkDirty();
        else ((BlockEntity)Block()).MarkDirty();
    });

    private async Task Select(ServerTestPlayer player, int slot, CancellationToken ct)
    {
        if (_host.RunOnGameThread(() => RequirePlayer(player).InventoryManager.ActiveHotbarSlotNumber) == slot) return;
        BotResult result = await player.Bot.SelectSlotAsync(slot, ct: ct).ConfigureAwait(false);
        if (!result.Accepted) throw new InvalidOperationException($"The server did not select hotbar slot {slot}: {result.Reason ?? result.Error?.Message}");
    }

    /// <summary>Holds or releases the shift key, the modifier the anvil reads to put work on rather than take it off.</summary>
    private static async Task Shift(ServerTestPlayer player, bool down, CancellationToken ct)
    {
        BotResult result = await player.Bot.SetControlAsync(EnumEntityAction.ShiftKey, down, ct: ct).ConfigureAwait(false);
        if (!result.Accepted) throw new InvalidOperationException($"The server did not {(down ? "press" : "release")} the shift key: {result.Reason ?? result.Error?.Message}");
    }

    private int HammerDurability(ServerTestPlayer player, int slot) => _host.RunOnGameThread(() =>
    {
        ItemStack? hammer = RequirePlayer(player).InventoryManager.GetHotbarInventory()?[slot]?.Itemstack;
        return hammer?.Collectible.GetRemainingDurability(hammer) ?? 0;
    });

    private IReadOnlyList<SmithingRecipeChoice> Matching(ItemStack work)
    {
        object? recipes = GameMembers.Call((object)work.Collectible, "GetMatchingRecipes", work);
        return ((IEnumerable?)recipes ?? Array.Empty<LayeredVoxelRecipe>()).Cast<LayeredVoxelRecipe>()
            .Select(recipe => new SmithingRecipeChoice(
                recipe.RecipeId,
                recipe.Output.ResolvedItemstack?.Collectible.Code.ToString() ?? recipe.Output.Code.ToString(),
                recipe.Output.ResolvedItemstack?.StackSize ?? recipe.Output.Quantity))
            .ToArray();
    }

    private static IServerPlayer RequirePlayer(ServerTestPlayer player) =>
        player.Player ?? throw new InvalidOperationException($"{player.PlayerUID} has not joined the server.");

    private ICoreServerAPI ServerApi => (ICoreServerAPI)_host.Server.Api;

    private object Block() => ServerApi.World.BlockAccessor.GetBlockEntity(_pos)
        ?? throw new InvalidOperationException($"There is no anvil at {_pos}.");
}
