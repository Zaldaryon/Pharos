using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>Builds a pit kiln through its material stages, lights it and reads the fired items.</summary>
public sealed class PitKilnFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;
    private ItemStack[]? _output;
    private Dictionary<string, int>? _expectedOutput;
    private string? _playerUid;

    internal PitKilnFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos.Copy();
    }

    /// <summary>Whether the native pit-kiln entity has completed every construction stage.</summary>
    public bool IsComplete => _host.RunOnGameThread(() => Kiln() is { } be && (bool)GameMembers.Get(be, "IsComplete")!);

    /// <summary>Whether the native pit kiln can be lit in its current environment.</summary>
    public bool CanIgnite => _host.RunOnGameThread(() => Kiln() is { } be && (bool)GameMembers.Get(be, "CanIgnite")!);

    /// <summary>Whether the native pit kiln is burning.</summary>
    public bool Lit => _host.RunOnGameThread(() => Kiln() is { } be && (bool)GameMembers.Get(be, "Lit")!);

    /// <summary>The calendar hour when the current firing ends, or zero when no pit kiln is burning.</summary>
    public double BurningUntilTotalHours => _host.RunOnGameThread(() =>
        Kiln() is { } be && (bool)GameMembers.Get(be, "Lit")!
            ? (double)GameMembers.Get(be, "BurningUntilTotalHours")!
            : 0);

    /// <summary>The fired stacks produced by <see cref="FireAsync(CancellationToken)"/>, as independent copies.</summary>
    public IReadOnlyList<ItemStack> Output => _host.RunOnGameThread(() =>
        Array.AsReadOnly((_output ?? []).Select(stack => stack.Clone()).ToArray()));

    /// <summary>
    /// Creates or fills the ground storage at this position, then builds the kiln one native stage at a time.
    /// Inputs are supplied as scenario materials; the player's active hotbar stack is restored afterward.
    /// </summary>
    /// <param name="player">The joined player used for the kiln's native placement and building interactions.</param>
    /// <param name="contents">One to four fireable raw item or block codes to place in the storage.</param>
    /// <param name="straw">The available quantity of <c>game:drygrass</c>.</param>
    /// <param name="firewood">The available quantity of <c>game:firewood</c>.</param>
    /// <param name="sticks">The available quantity of <c>game:stick</c>.</param>
    /// <param name="ct">Cancellation token checked between construction stages.</param>
    /// <exception cref="InvalidOperationException">The player, position, contents or environment cannot build this kiln.</exception>
    [TimeDomain(TimeDomain.None)]
    public Task BuildAsync(
        ServerTestPlayer player,
        IReadOnlyList<string> contents,
        int straw,
        int firewood,
        int sticks = 8,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(contents);
        ArgumentOutOfRangeException.ThrowIfNegative(straw);
        ArgumentOutOfRangeException.ThrowIfNegative(firewood);
        ArgumentOutOfRangeException.ThrowIfNegative(sticks);
        if (straw < 2) throw new ArgumentOutOfRangeException(nameof(straw), "The first pit-kiln stage needs two units of game:drygrass.");
        if (contents.Count is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(contents), "A pit kiln holds one to four raw items.");
        if (contents.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Content codes must not be blank.", nameof(contents));

        ct.ThrowIfCancellationRequested();
        _host.RunOnGameThread(() => BuildOnGameThread(player, contents, straw, sticks, firewood, ct));
        return Task.CompletedTask;
    }

    /// <summary>Lights a complete pit kiln using the game's own ignition path.</summary>
    /// <returns>This facade.</returns>
    /// <exception cref="InvalidOperationException">There is no complete, valid, unlit pit kiln at this position.</exception>
    [TimeDomain(TimeDomain.Calendar)]
    public PitKilnFacade Ignite()
    {
        _host.RunOnGameThread(() =>
        {
            object kiln = Kiln() ?? throw new InvalidOperationException($"There is no pit kiln at {_pos}.");
            if (!(bool)GameMembers.Get(kiln, "CanIgnite")!)
                throw new InvalidOperationException($"The pit kiln at {_pos} is incomplete, burning already, or its surroundings are invalid.");

            _expectedOutput = ExpectedFiredOutput(kiln);
            if (_expectedOutput.Count == 0)
                throw new InvalidOperationException($"The pit kiln at {_pos} contains no fireable items that produce output.");

            IPlayer? player = _playerUid is null
                ? _host.AllOnlinePlayers.FirstOrDefault()
                : _host.AllOnlinePlayers.FirstOrDefault(candidate => candidate.PlayerUID == _playerUid);
            GameMembers.Call(kiln, "TryIgnite", player);
            if (!(bool)GameMembers.Get(kiln, "Lit")!) throw new InvalidOperationException("The pit kiln did not start burning.");
        });
        return this;
    }

    /// <summary>
    /// Advances the calendar past the firing deadline and runs the kiln's native burn listener until it converts
    /// back to ground storage.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The fired stacks, or an empty list if the raw items did not produce output.</returns>
    /// <exception cref="InvalidOperationException">The pit kiln is not burning, does not finish, or returns items that do not match its expected fired output.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar)]
    public async Task<IReadOnlyList<ItemStack>> FireAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        double deadline = _host.RunOnGameThread(() =>
        {
            object kiln = Kiln() ?? throw new InvalidOperationException($"There is no pit kiln at {_pos}.");
            if (!(bool)GameMembers.Get(kiln, "Lit")!) throw new InvalidOperationException("The pit kiln is not burning. Call Ignite first.");
            return (double)GameMembers.Get(kiln, "BurningUntilTotalHours")!;
        });

        double now = _host.RunOnGameThread(() => ServerApi.World.Calendar.TotalHours);
        double hours = Math.Max(0, deadline - now) + (1d / 60d);
        _host.Calendar.Advance(TimeSpan.FromHours(hours));
        await _host.TickListeners.FastForwardAsync(_pos, TimeSpan.FromMilliseconds(200), ct: ct).ConfigureAwait(false);

        ItemStack[] output = _host.RunOnGameThread(() =>
        {
            BlockEntity? be = ServerApi.World.BlockAccessor.GetBlockEntity(_pos);
            if (be is null || !be.GetType().Name.Contains("GroundStorage", StringComparison.Ordinal))
                throw new InvalidOperationException($"The pit kiln at {_pos} did not finish firing; its native block is {ServerApi.World.BlockAccessor.GetBlock(_pos).Code}.");

            InventoryBase inventory = (InventoryBase)GameMembers.Get(be, "Inventory")!;
            return inventory.Take(4).Where(slot => !slot.Empty).Select(slot => slot.Itemstack!.Clone()).ToArray();
        });

        Dictionary<string, int> actualOutput = CountStacks(output);
        if (_expectedOutput is null || !_expectedOutput.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .SequenceEqual(actualOutput.OrderBy(pair => pair.Key, StringComparer.Ordinal)))
        {
            throw new InvalidOperationException(
                $"The pit kiln at {_pos} finished without firing its input. Expected [{Describe(_expectedOutput)}], found [{Describe(actualOutput)}]. Check the kiln structure and its raw contents.");
        }

        _output = output;
        long fired = output.Sum(stack => (long)stack.StackSize);
        Zaldaryon.Pharos.Metrics.Metrics.Count("firing.items_per_firing", fired, Zaldaryon.Pharos.Metrics.MetricDirection.HigherIsBetter);
        return Output;
    }

    private Dictionary<string, int> ExpectedFiredOutput(object kiln)
    {
        InventoryBase inventory = (InventoryBase)GameMembers.Get(kiln, "Inventory")!;
        Dictionary<string, int> expected = new(StringComparer.Ordinal);
        foreach (ItemSlot slot in inventory.Take(4))
        {
            if (slot.Empty) continue;

            ItemStack input = slot.Itemstack!;
            CombustibleProperties? combustible = input.Collectible.GetCombustibleProperties(ServerApi.World, input, null);
            ItemStack? product = combustible?.SmeltedStack?.ResolvedItemstack;
            if (combustible is null || !string.Equals(combustible.SmeltingType.ToString(), "Fire", StringComparison.Ordinal)
                || product is null || combustible.SmeltedRatio <= 0)
            {
                throw new InvalidOperationException($"The pit kiln input {input.Collectible.Code} at {_pos} has no valid fire output.");
            }

            int quantity = input.StackSize / combustible.SmeltedRatio;
            if (quantity <= 0)
                throw new InvalidOperationException($"The pit kiln input {input.Collectible.Code} at {_pos} does not meet its fire-output ratio of {combustible.SmeltedRatio}.");

            string code = product.Collectible.Code.ToString();
            expected[code] = expected.GetValueOrDefault(code) + quantity;
        }

        return expected;
    }

    private static Dictionary<string, int> CountStacks(IEnumerable<ItemStack> stacks)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (ItemStack stack in stacks)
        {
            string code = stack.Collectible.Code.ToString();
            counts[code] = counts.GetValueOrDefault(code) + stack.StackSize;
        }

        return counts;
    }

    private static string Describe(IReadOnlyDictionary<string, int>? stacks) => stacks is null
        ? "not captured"
        : string.Join(", ", stacks.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key} x{pair.Value}"));

    private void BuildOnGameThread(ServerTestPlayer testPlayer, IReadOnlyList<string> contents, int straw, int sticks, int firewood, CancellationToken ct)
    {
        IPlayer player = testPlayer.Player ?? throw new InvalidOperationException($"{testPlayer.PlayerUID} has not joined the server.");
        ItemStack[] contentStacks = contents.Select(code =>
        {
            CollectibleObject collectible = ProcessingDriver.CollectibleNamed(ServerApi.World, code);
            ItemStack stack = new(collectible, 1);
            CombustibleProperties? burn = collectible.GetCombustibleProperties(ServerApi.World, stack, null);
            if (burn?.SmeltedStack?.ResolvedItemstack is null || !string.Equals(burn.SmeltingType.ToString(), "Fire", StringComparison.Ordinal))
                throw new InvalidOperationException($"{code} is not a fireable raw item or block.");
            return stack;
        }).ToArray();
        BlockEntity? starting = ServerApi.World.BlockAccessor.GetBlockEntity(_pos);
        string existingCode = ServerApi.World.BlockAccessor.GetBlock(_pos).Code.ToString();
        if (starting is not null && !starting.GetType().Name.Contains("GroundStorage", StringComparison.Ordinal))
            throw new InvalidOperationException($"Cannot build a pit kiln over {existingCode} at {_pos}.");

        InventoryBase inventory;
        if (starting is null)
        {
            if (existingCode != "game:air") throw new InvalidOperationException($"Cannot build a pit kiln over {existingCode} at {_pos}.");
            Block storage = ServerApi.World.GetBlock(new AssetLocation("game:groundstorage"))!;
            if (storage.Id == 0) throw new InvalidOperationException("The game:groundstorage block is not registered.");
            ServerApi.World.BlockAccessor.SetBlock(storage.Id, _pos);
            starting = ServerApi.World.BlockAccessor.GetBlockEntity(_pos)
                ?? throw new InvalidOperationException($"Ground storage did not initialize at {_pos}.");
            inventory = (InventoryBase)GameMembers.Get(starting, "Inventory")!;
            if (inventory.Take(4).Any(slot => !slot.Empty)) throw new InvalidOperationException("New ground storage is not empty.");
            for (int i = 0; i < contentStacks.Length; i++)
            {
                inventory[i].Itemstack = contentStacks[i];
                ProcessingDriver.MarkSlot(starting, inventory[i]);
            }
            GameMembers.Call(starting, "DetermineStorageProperties", (object?)null);
        }
        else
        {
            inventory = (InventoryBase)GameMembers.Get(starting, "Inventory")!;
            string[] actual = inventory.Take(4).Where(slot => !slot.Empty).Select(slot => slot.Itemstack!.Collectible.Code.ToString()).ToArray();
            if (!actual.SequenceEqual(contents, StringComparer.Ordinal))
                throw new InvalidOperationException($"Ground storage at {_pos} contains [{string.Join(", ", actual)}], not [{string.Join(", ", contents)}].");
        }

        ItemSlot hand = player.InventoryManager.ActiveHotbarSlot;
        ItemStack? previousHand = hand.Itemstack?.Clone();
        bool previousShift = player.Entity?.Controls.ShiftKey ?? false;
        bool previousCtrl = player.Entity?.Controls.CtrlKey ?? false;
        try
        {
            _playerUid = player.PlayerUID;
            _output = null;
            _expectedOutput = null;
            int strawLeft = straw;
            int sticksLeft = sticks;
            int firewoodLeft = firewood;
            ItemStack firstGrass = new(ProcessingDriver.CollectibleNamed(ServerApi.World, "game:drygrass"), 2);
            if (strawLeft < firstGrass.StackSize)
                throw new InvalidOperationException($"The first pit-kiln stage needs {firstGrass.StackSize} game:drygrass; {strawLeft} supplied.");
            hand.Itemstack = firstGrass;
            hand.MarkDirty();

            Block block = ServerApi.World.GetBlock(new AssetLocation("game:pitkiln"))!;
            bool created = (bool)GameMembers.Call(block, "TryCreateKiln", ServerApi.World, player, _pos)!;
            if (!created) throw new InvalidOperationException($"The pit kiln could not be created at {_pos}; check the floor, surrounding blocks, liquid and headroom.");
            strawLeft -= firstGrass.StackSize;

            object kiln = Kiln() ?? throw new InvalidOperationException($"The pit kiln entity did not initialize at {_pos}.");
            BlockSelection selection = new(_pos.Copy(), BlockFacing.UP, block);
            int stageNumber = 1;
            while (!(bool)GameMembers.Get(kiln, "IsComplete")!)
            {
                ct.ThrowIfCancellationRequested();
                object stage = GameMembers.Get(kiln, "NextBuildStage")!;
                IEnumerable materials = (IEnumerable)GameMembers.Get(stage, "Materials")!;
                ItemStack? selected = null;
                int needed = 0;
                foreach (object material in materials)
                {
                    ItemStack required = ((ItemStack)GameMembers.Get(material, "ItemStack")!).Clone();
                    string code = required.Collectible.Code.ToString();
                    int available = code switch
                    {
                        "game:drygrass" => strawLeft,
                        "game:stick" => sticksLeft,
                        "game:firewood" => firewoodLeft,
                        _ => 0,
                    };
                    if (available < required.StackSize) continue;
                    selected = required;
                    needed = required.StackSize;
                    break;
                }

                if (selected is null)
                {
                    string options = string.Join(", ", materials.Cast<object>().Select(material =>
                    {
                        ItemStack required = (ItemStack)GameMembers.Get(material, "ItemStack")!;
                        return $"{required.StackSize} {required.Collectible.Code}";
                    }));
                    throw new InvalidOperationException($"Pit-kiln build stage {stageNumber} needs one of [{options}], but the supplied straw, sticks or firewood is insufficient.");
                }

                hand.Itemstack = selected;
                hand.MarkDirty();
                string selectedCode = selected.Collectible.Code.ToString();
                bool handled = block.OnBlockInteractStart(ServerApi.World, player, selection);
                if (!hand.Empty)
                    throw new InvalidOperationException($"Pit-kiln build stage {stageNumber} did not consume its {selectedCode}.");
                if (selectedCode == "game:drygrass") strawLeft -= needed;
                else if (selectedCode == "game:stick") sticksLeft -= needed;
                else if (selectedCode == "game:firewood") firewoodLeft -= needed;
                _ = handled; // The game can consume a stage while returning false; inventory and native state are authoritative.
                stageNumber++;
            }
        }
        finally
        {
            hand.Itemstack = previousHand;
            hand.MarkDirty();
            if (player.Entity is { } entity)
            {
                entity.Controls.ShiftKey = previousShift;
                entity.Controls.CtrlKey = previousCtrl;
            }
            if (ServerApi.World.BlockAccessor.GetBlockEntity(_pos) is { } current)
                ProcessingDriver.SyncBlockEntity(current);
        }
    }

    private object? Kiln() => _host.RunOnGameThread(() =>
    {
        BlockEntity? be = ServerApi.World.BlockAccessor.GetBlockEntity(_pos);
        return be?.GetType().Name == "BlockEntityPitKiln" ? be : null;
    });

    private ICoreServerAPI ServerApi => (ICoreServerAPI)_host.Server.Api;
}
