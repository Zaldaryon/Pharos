using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>What one smithing step does, as the hammer's tool modes and the player's hands do on the anvil.</summary>
public enum SmithingOperation
{
    /// <summary>A plain hit: the voxel and its metal neighbours are pushed down and outward.</summary>
    Hit,

    /// <summary>An upset: the voxel is pushed one voxel towards a direction, or up onto the voxel there.</summary>
    Upset,

    /// <summary>A split: the voxel is cut off and lost as slag. A slag voxel takes its slag neighbours with it.</summary>
    Split,

    /// <summary>Another hot ingot of the same metal is put on the work, which adds its 42 voxels on top of the work's middle.</summary>
    AddIngot,
}

/// <summary>One step of a smithing plan: an operation on a voxel of the anvil's 16 by 6 by 16 grid.</summary>
/// <param name="Operation">The operation.</param>
/// <param name="X">The voxel's x, from 0 to 15. Zero for <see cref="SmithingOperation.AddIngot"/>.</param>
/// <param name="Y">The voxel's layer, from 0 to 5. Zero for <see cref="SmithingOperation.AddIngot"/>.</param>
/// <param name="Z">The voxel's z, from 0 to 15. Zero for <see cref="SmithingOperation.AddIngot"/>.</param>
/// <param name="Direction">For an upset, the horizontal direction the voxel is pushed towards; null for the other operations.</param>
public readonly record struct SmithingStep(SmithingOperation Operation, int X, int Y, int Z, BlockFacing? Direction = null)
{
    /// <summary>The step that puts another ingot on the work.</summary>
    public static SmithingStep AddIngot { get; } = new(SmithingOperation.AddIngot, 0, 0, 0);

    /// <inheritdoc />
    public override string ToString() => Operation switch
    {
        SmithingOperation.Upset => $"Upset ({X},{Y},{Z}) towards {Direction?.Code}",
        SmithingOperation.AddIngot => "Add an ingot",
        _ => $"{Operation} ({X},{Y},{Z})",
    };
}

/// <summary>A voxel whose content differs from the one a recipe wants.</summary>
/// <param name="X">The voxel's x.</param>
/// <param name="Y">The voxel's layer.</param>
/// <param name="Z">The voxel's z.</param>
/// <param name="Wanted">Whether the recipe wants metal there.</param>
/// <param name="Actual">What the voxel holds: 0 empty, 1 metal, 2 slag.</param>
public readonly record struct VoxelDifference(int X, int Y, int Z, bool Wanted, byte Actual);

/// <summary>Whether a smithing plan reached its recipe, and if not, why.</summary>
public enum SmithingOutcome
{
    /// <summary>The plan reaches the recipe exactly.</summary>
    Solved,

    /// <summary>
    /// The recipe cannot be reached from this start: there is less metal than the recipe needs, even with every
    /// ingot that may still be added. Hammering never adds metal.
    /// </summary>
    Unreachable,

    /// <summary>The search ran out of its stroke or simulation budget before it found a plan. A larger budget may find one.</summary>
    NotFound,
}

/// <summary>A smithing plan from a start of voxels to a recipe's voxels, or the reason there is none.</summary>
public sealed class SmithingSolution
{
    internal SmithingSolution(SmithingOutcome outcome, IReadOnlyList<SmithingStep> steps, int startMetal, int addedMetal, int recipeVoxels, IReadOnlyList<VoxelDifference> difference, string? reason, int simulations)
    {
        Outcome = outcome;
        Steps = steps;
        StartMetalVoxels = startMetal;
        AddedMetalVoxels = addedMetal;
        RecipeVoxels = recipeVoxels;
        Difference = difference;
        Reason = reason;
        Simulations = simulations;
    }

    /// <summary>Whether the plan reaches the recipe, cannot reach it, or was not found within the search budget.</summary>
    public SmithingOutcome Outcome { get; }

    /// <summary>Whether the plan reaches the recipe exactly.</summary>
    public bool Solved => Outcome == SmithingOutcome.Solved;

    /// <summary>The steps of the plan, in order, or the best partial plan the search found when it is not solved.</summary>
    public IReadOnlyList<SmithingStep> Steps { get; }

    /// <summary>How many hammer strokes the plan needs: every step but the added ingots.</summary>
    public int Hits => Steps.Count(step => step.Operation != SmithingOperation.AddIngot);

    /// <summary>How many more ingots the plan puts on the work.</summary>
    public int IngotsAdded => Steps.Count(step => step.Operation == SmithingOperation.AddIngot);

    /// <summary>The metal voxels on the anvil at the start.</summary>
    public int StartMetalVoxels { get; }

    /// <summary>The metal voxels the added ingots bring.</summary>
    public int AddedMetalVoxels { get; }

    /// <summary>The metal voxels of the recipe.</summary>
    public int RecipeVoxels { get; }

    /// <summary>The metal voxels the plan cuts off and loses, the slag of the work. Zero when the plan is not solved.</summary>
    public int MetalLost => Solved ? StartMetalVoxels + AddedMetalVoxels - RecipeVoxels : 0;

    /// <summary>The voxels that still differ from the recipe where the plan stops. Empty when the plan is solved.</summary>
    public IReadOnlyList<VoxelDifference> Difference { get; }

    /// <summary>Why the recipe was not reached, or null when it was.</summary>
    public string? Reason { get; }

    /// <summary>How many strokes the solver simulated while it searched.</summary>
    public int Simulations { get; }

    /// <summary>A short description of the plan or of the remaining difference, for test failure messages.</summary>
    public string Describe()
    {
        if (Solved)
        {
            string added = IngotsAdded > 0 ? $" and {IngotsAdded} added ingots" : "";
            return $"Solved in {Hits} strokes{added}; {MetalLost} of {StartMetalVoxels + AddedMetalVoxels} metal voxels lost as slag.";
        }

        var text = new StringBuilder($"{(Outcome == SmithingOutcome.Unreachable ? "Unreachable" : "No plan found")}: {Reason} {Difference.Count} voxels differ from the recipe.");
        foreach (VoxelDifference d in Difference.Take(24))
        {
            text.Append(Environment.NewLine).Append($"  ({d.X},{d.Y},{d.Z}) wants {(d.Wanted ? "metal" : "nothing")}, holds {(d.Actual switch { 0 => "nothing", 1 => "metal", _ => "slag" })}");
        }
        if (Difference.Count > 24) text.Append(Environment.NewLine).Append($"  ... and {Difference.Count - 24} more.");
        return text.ToString();
    }
}

/// <summary>Limits on the smithing solver's search, and the ingots it may add.</summary>
public sealed record SmithingSolverOptions
{
    /// <summary>The most steps a plan may have.</summary>
    public int MaxSteps { get; init; } = 600;

    /// <summary>
    /// The most strokes the solver simulates in one pass. When the work runs short of movable metal and another ingot
    /// is allowed, a second pass from that ingot gets the same budget again.
    /// </summary>
    public int MaxSimulations { get; init; } = 3_000_000;

    /// <summary>How many of the best next states each expanded state keeps for later.</summary>
    public int BranchingLimit { get; init; } = 24;

    /// <summary>
    /// How many more ingots of the same metal the plan may put on the work, as a player does for a recipe larger than
    /// one ingot. An ingot is added while the work has less metal than the recipe, or when the work is stuck with too
    /// little metal it can still move, and only when its 42 voxels fit whole. <see cref="SmithingSolver.IngotAllowance"/>
    /// gives the count Pharos uses.
    /// </summary>
    public int IngotsAvailable { get; init; }
}

/// <summary>
/// Plans hits, upsets and splits that turn the voxels on an anvil into a smithing recipe's voxels. Each stroke is
/// simulated with the game's own anvil code (<c>BlockEntityAnvil.OnHit</c>, <c>OnUpset</c> and <c>OnSplit</c>, and
/// <c>ItemIngot.AddVoxelsFromIngot</c> for an added ingot), so a plan follows the installed game's rules exactly. The
/// search moves metal until every recipe voxel is covered, then splits off the excess. A solver is not thread safe;
/// create one per thread.
/// </summary>
public sealed class SmithingSolver
{
    /// <summary>The width of the anvil's voxel grid.</summary>
    public const int Width = 16;

    /// <summary>The height of the anvil's voxel grid, in layers.</summary>
    public const int Height = 6;

    /// <summary>The metal voxels of one ingot, as the game places it on the anvil.</summary>
    public const int IngotVoxels = 42;

    private const int Cells = Width * Height * Width;
    private static readonly BlockFacing[] s_horizontals = [BlockFacing.NORTH, BlockFacing.EAST, BlockFacing.SOUTH, BlockFacing.WEST];

    private readonly AnvilSimulator _simulator;
    private readonly byte[,,] _scratch = new byte[Width, Height, Width];

    private SmithingSolver(AnvilSimulator simulator) => _simulator = simulator;

    /// <summary>
    /// A solver backed by the loaded game's anvil. The survival mod must be loaded in the process, as it is once a
    /// Pharos server has started.
    /// </summary>
    /// <exception cref="InvalidOperationException">The survival mod's anvil is not loaded.</exception>
    public static SmithingSolver ForLoadedGame() => new(AnvilSimulator.Create());

    /// <summary>The voxels the game creates for one ingot put on an empty anvil.</summary>
    public byte[,,] IngotStart()
    {
        byte[,,] voxels = new byte[Width, Height, Width];
        _simulator.CreateIngot(ref voxels);
        return voxels;
    }

    /// <summary>The voxels of a blister steel ingot on a bare anvil, its slag placed by the world's random generator.</summary>
    internal byte[,,] BlisterSteelStart(ICoreAPI api)
    {
        var voxels = new byte[Width, Height, Width];
        _simulator.CreateBlisterSteel(api, ref voxels);
        return voxels;
    }

    /// <summary>
    /// The ingots Pharos lets a plan add to work: enough to cover the recipe's voxels, and one more for work whose metal
    /// gets walled into a hole of the recipe, such as the middle of a hub.
    /// </summary>
    /// <param name="startMetal">The metal voxels on the anvil before the first stroke.</param>
    /// <param name="recipeVoxels">The recipe's voxel count.</param>
    public static int IngotAllowance(int startMetal, int recipeVoxels) =>
        Math.Max(0, (int)Math.Ceiling((recipeVoxels - startMetal) / (double)IngotVoxels)) + 1;

    /// <summary>Applies one step to a copy of the voxels with the game's code and returns the result.</summary>
    /// <param name="voxels">The voxels before the step, as the anvil holds them.</param>
    /// <param name="step">The step.</param>
    public byte[,,] Apply(byte[,,] voxels, SmithingStep step)
    {
        ArgumentNullException.ThrowIfNull(voxels);
        RequireGrid(voxels);
        RequireInside(step);
        byte[,,] copy = (byte[,,])voxels.Clone();
        _simulator.Apply(ref copy, step);
        return copy;
    }

    /// <summary>Plans steps from the voxels on an anvil to a recipe's voxels.</summary>
    /// <param name="start">The voxels on the anvil, 16 by 6 by 16: 0 empty, 1 metal, 2 slag.</param>
    /// <param name="recipe">The recipe's voxels in the anvil's orientation, 16 by layers by 16, as the anvil compares them.</param>
    /// <param name="options">Search limits and ingots that may be added, or null for the defaults.</param>
    public SmithingSolution Solve(byte[,,] start, bool[,,] recipe, SmithingSolverOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(recipe);
        RequireGrid(start);
        if (recipe.GetLength(0) != Width || recipe.GetLength(2) != Width || recipe.GetLength(1) < 1)
            throw new ArgumentException("The recipe's voxels must be 16 by layers by 16.", nameof(recipe));
        options ??= new SmithingSolverOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.IngotsAvailable, nameof(options));

        bool[] target = new bool[Cells];
        int layers = Math.Min(Height, recipe.GetLength(1));
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < layers; y++)
                for (int z = 0; z < Width; z++)
                    target[Index(x, y, z)] = recipe[x, y, z];
        int recipeVoxels = target.Count(wanted => wanted);
        byte[] state = Flatten(start);
        int startMetal = Metal(state);

        if (startMetal + options.IngotsAvailable * IngotVoxels < recipeVoxels)
        {
            return Result(SmithingOutcome.Unreachable, [], startMetal, 0, recipeVoxels, state, target,
                $"The work holds {startMetal} metal voxels and {options.IngotsAvailable} more ingots bring {options.IngotsAvailable * IngotVoxels}, but the recipe needs {recipeVoxels}; hammering never adds metal.", 0);
        }

        // No single weighting finds every plan, so a few search strategies share the budget in turn: breadth-leaning
        // passes find short plans for most recipes, and passes that press on along plateaus find the rest. For work that
        // needs more ingots, one family makes room for the next ingot before it shapes, the other shapes as it goes.
        // A third family adds the next ingot only once the spare metal is used up, as a player flattens one ingot before
        // the next goes on, so the new metal does not bury the middle of the work.
        // The ingot strategies matter only for work that has less metal than the recipe; an ingot allowed beyond that
        // waits for the continuation below.
        (bool DeepFirst, IngotTiming Timing)[] strategies = options.IngotsAvailable > 0 && startMetal < recipeVoxels
            ? [(false, IngotTiming.RoomFirst), (true, IngotTiming.RoomFirst), (false, IngotTiming.Late), (true, IngotTiming.Late), (false, IngotTiming.WhenItFits), (true, IngotTiming.WhenItFits)]
            : [(false, IngotTiming.WhenItFits), (true, IngotTiming.WhenItFits)];
        Search.Node? covered = null;
        Search.Node? best = null;
        string? failure = null;
        int simulations = 0;
        for (int s = 0; s < strategies.Length && covered is null; s++)
        {
            int budget = (options.MaxSimulations - simulations) / (strategies.Length - s);
            var search = new Search(this, target, recipeVoxels, options, strategies[s].DeepFirst, strategies[s].Timing, budget);
            covered = search.Cover(state, out failure);
            simulations += search.Simulations;
            if (best is null || search.Best.Uncovered < best.Uncovered) best = search.Best;
        }

        List<SmithingStep> steps;
        byte[] working;
        int added;
        if (covered is not null)
        {
            steps = covered.Path();
            working = covered.State;
            added = covered.Ingots * IngotVoxels;
        }
        else
        {
            // The closest state can hold enough metal and still be stuck: metal walled into a hole of the recipe, such as
            // the middle of a hub, cannot be moved out, and the recipe voxels left over need more than can move. When
            // the options allow another ingot, it goes on there, and the strategies run once more from that state with
            // their own budget, as a player adds metal to work that ran short.
            byte[] more = best!.Ingots < options.IngotsAvailable ? Simulate(best.State, SmithingStep.AddIngot) : best.State;
            if (best.Ingots >= options.IngotsAvailable || Metal(more) != Metal(best.State) + IngotVoxels)
                return Result(SmithingOutcome.NotFound, best.Path(), startMetal, best.Ingots * IngotVoxels, recipeVoxels, best.State, target, failure!, simulations);

            int ingotsLeft = options.IngotsAvailable - best.Ingots - 1;
            Search.Node? resumed = null;
            Search.Node? closest = null;
            string? resumedFailure = null;
            int resumedSimulations = 0;
            for (int s = 0; s < strategies.Length && resumed is null; s++)
            {
                int budget = (options.MaxSimulations - resumedSimulations) / (strategies.Length - s);
                var search = new Search(this, target, recipeVoxels, options with { IngotsAvailable = ingotsLeft }, strategies[s].DeepFirst, strategies[s].Timing, budget);
                resumed = search.Cover(more, out resumedFailure);
                resumedSimulations += search.Simulations;
                if (closest is null || search.Best.Uncovered < closest.Uncovered) closest = search.Best;
            }
            simulations += resumedSimulations;

            List<SmithingStep> prefix = best.Path();
            prefix.Add(SmithingStep.AddIngot);
            Search.Node end = resumed ?? closest!;
            prefix.AddRange(end.Path());
            int addedBoth = (best.Ingots + 1 + end.Ingots) * IngotVoxels;
            if (resumed is null)
            {
                return Result(SmithingOutcome.NotFound, prefix, startMetal, addedBoth, recipeVoxels, end.State, target,
                    $"{failure} Another ingot at that state did not help either: {resumedFailure}", simulations);
            }
            steps = prefix;
            working = resumed.State;
            added = addedBoth;
        }
        // Every recipe voxel holds metal now, so cutting off whatever is outside the recipe finishes the piece.
        for (int i = 0; i < Cells; i++)
        {
            if (target[i] || working[i] == 0) continue;
            (int x, int y, int z) = Coordinates(i);
            var cut = new SmithingStep(SmithingOperation.Split, x, y, z);
            byte[] next = Simulate(working, cut);
            if (Covered(next, target) < Covered(working, target))
                return Result(SmithingOutcome.NotFound, steps, startMetal, added, recipeVoxels, working, target, $"Splitting ({x},{y},{z}) would cut a recipe voxel.", simulations);
            steps.Add(cut);
            working = next;
        }

        steps = Compact(state, steps, target, ref simulations);
        working = state;
        foreach (SmithingStep step in steps) working = Simulate(working, step);
        if (steps.Count > options.MaxSteps)
            return Result(SmithingOutcome.NotFound, steps, startMetal, added, recipeVoxels, working, target, $"The plan needs {steps.Count} steps, more than {options.MaxSteps}.", simulations);
        if (!Matches(working, target))
            return Result(SmithingOutcome.NotFound, steps, startMetal, added, recipeVoxels, working, target, "The voxels did not settle into the recipe after the excess was split off.", simulations);
        return new SmithingSolution(SmithingOutcome.Solved, steps, startMetal, added, recipeVoxels, [], null, simulations);
    }

    /// <summary>
    /// Drops steps the plan does not need: a step whose removal still leaves the recipe exactly, every later step
    /// simulated again from the changed state, is left out. Added ingots are kept, since the metal they bring is counted.
    /// </summary>
    private List<SmithingStep> Compact(byte[] start, List<SmithingStep> steps, bool[] target, ref int simulations)
    {
        var kept = new List<SmithingStep>(steps);
        for (int i = kept.Count - 1; i >= 0; i--)
        {
            if (kept[i].Operation == SmithingOperation.AddIngot) continue;
            byte[] state = start;
            bool wholeIngots = true;
            for (int j = 0; j < kept.Count && wholeIngots; j++)
            {
                if (j == i) continue;
                int before = kept[j].Operation == SmithingOperation.AddIngot ? Metal(state) : 0;
                state = Simulate(state, kept[j]);
                simulations++;
                // An ingot that no longer fits whole would lose metal, or be refused by the game when nothing fits.
                if (kept[j].Operation == SmithingOperation.AddIngot && Metal(state) != before + IngotVoxels) wholeIngots = false;
            }
            if (wholeIngots && Matches(state, target)) kept.RemoveAt(i);
        }
        return kept;
    }

    /// <summary>The voxels that differ between a state of the anvil and a recipe.</summary>
    /// <param name="voxels">The anvil's voxels, 16 by 6 by 16.</param>
    /// <param name="recipe">The recipe's voxels, 16 by layers by 16.</param>
    public static IReadOnlyList<VoxelDifference> Compare(byte[,,] voxels, bool[,,] recipe)
    {
        ArgumentNullException.ThrowIfNull(voxels);
        ArgumentNullException.ThrowIfNull(recipe);
        RequireGrid(voxels);
        var differences = new List<VoxelDifference>();
        int layers = Math.Min(Height, recipe.GetLength(1));
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                for (int z = 0; z < Width; z++)
                {
                    bool wanted = y < layers && recipe[x, y, z];
                    byte actual = voxels[x, y, z];
                    if (wanted != (actual == 1)) differences.Add(new VoxelDifference(x, y, z, wanted, actual));
                }
        return differences;
    }

    private static SmithingSolution Result(SmithingOutcome outcome, IReadOnlyList<SmithingStep> steps, int startMetal, int added, int recipeVoxels, byte[] state, bool[] target, string reason, int simulations)
    {
        var differences = new List<VoxelDifference>();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                for (int z = 0; z < Width; z++)
                {
                    int i = Index(x, y, z);
                    if (target[i] != (state[i] == 1)) differences.Add(new VoxelDifference(x, y, z, target[i], state[i]));
                }
        return new SmithingSolution(outcome, steps.ToArray(), startMetal, added, recipeVoxels, differences, reason, simulations);
    }

    private byte[] Simulate(byte[] state, SmithingStep step)
    {
        // The game's methods work on a byte[16,6,16]; its memory is the same row-major layout as the flat state.
        byte[,,] grid = _scratch;
        Buffer.BlockCopy(state, 0, grid, 0, Cells);
        _simulator.Apply(ref grid, step);
        byte[] next = new byte[Cells];
        Buffer.BlockCopy(grid, 0, next, 0, Cells);
        return next;
    }

    private static int Metal(byte[] state)
    {
        int metal = 0;
        foreach (byte voxel in state)
            if (voxel == 1) metal++;
        return metal;
    }

    private static bool Matches(byte[] state, bool[] target)
    {
        for (int i = 0; i < Cells; i++)
            if (target[i] != (state[i] == 1)) return false;
        return true;
    }

    private static int Covered(byte[] state, bool[] target)
    {
        int covered = 0;
        for (int i = 0; i < Cells; i++)
            if (target[i] && state[i] == 1) covered++;
        return covered;
    }

    /// <summary>The flat index of a voxel, in the row-major order of the game's <c>byte[16,6,16]</c>.</summary>
    internal static int Index(int x, int y, int z) => (x * Height + y) * Width + z;

    internal static (int X, int Y, int Z) Coordinates(int index) => (index / (Height * Width), index / Width % Height, index % Width);

    private static byte[] Flatten(byte[,,] grid)
    {
        byte[] flat = new byte[Cells];
        Buffer.BlockCopy(grid, 0, flat, 0, Cells);
        return flat;
    }

    private static void RequireGrid(byte[,,] voxels)
    {
        if (voxels.GetLength(0) != Width || voxels.GetLength(1) != Height || voxels.GetLength(2) != Width)
            throw new ArgumentException("The anvil's voxels must be 16 by 6 by 16.", nameof(voxels));
    }

    internal static void RequireInside(SmithingStep step)
    {
        if (step.Operation == SmithingOperation.AddIngot) return;
        if (step.X is < 0 or >= Width || step.Y is < 0 or >= Height || step.Z is < 0 or >= Width)
            throw new ArgumentOutOfRangeException(nameof(step), step, "The voxel is outside the anvil's 16 by 6 by 16 grid.");
        if (step.Operation == SmithingOperation.Upset && (step.Direction is null || !step.Direction.IsHorizontal))
            throw new ArgumentException("An upset needs a horizontal direction.", nameof(step));
    }

    private enum IngotTiming
    {
        WhenItFits,
        RoomFirst,
        Late,
    }

    /// <summary>
    /// The shaping search, a best-first search over voxel states. A state's score is how much work is left to cover every
    /// recipe voxel: each uncovered recipe voxel counts heavily, each empty cell under an uncovered voxel counts as a
    /// support still to build, and each uncovered voxel is matched to its own movable spare metal voxel, nearest pairs
    /// first, to estimate how far the metal still has to travel. The search always expands the best state it has seen,
    /// so it backs out of a dead end instead of stopping there.
    /// </summary>
    private sealed class Search
    {
        private const int UncoveredWeight = 64;
        private const int SupportWeight = 24;
        private const int GroundPenalty = 2;
        private const int Unreached = 24;
        private const int ShortfallPenalty = 1 << 22;
        private const int RoomWeight = 4096;
        private const int IngotWeight = 1 << 19;
        private const int LateIngotSpare = 4;

        // Where ItemIngot.AddVoxelsFromIngot puts an ingot's voxels: 7 by 3 columns, two voxels each.
        private const int IngotX = 4;
        private const int IngotZ = 6;
        private const int IngotLength = 7;
        private const int IngotDepth = 3;

        private readonly SmithingSolver _solver;
        private readonly bool[] _target;
        private readonly int _recipeVoxels;
        private readonly SmithingSolverOptions _options;
        private readonly List<int> _spares = [];
        private readonly List<int> _holes = [];
        private readonly List<long> _pairs = [];
        private readonly HashSet<int> _usedHoles = [];
        private readonly HashSet<int> _usedSpares = [];
        private readonly List<Node> _children = [];

        public Search(SmithingSolver solver, bool[] target, int recipeVoxels, SmithingSolverOptions options, bool deepFirst, IngotTiming timing, int budget)
        {
            _timing = timing;
            _solver = solver;
            _target = target;
            _recipeVoxels = recipeVoxels;
            _options = options;
            _deepFirst = deepFirst;
            _budget = budget;
        }

        private readonly bool _deepFirst;
        private readonly IngotTiming _timing;
        private readonly int _budget;

        public int Simulations { get; private set; }

        public Node Best { get; private set; } = null!;

        public Node? Cover(byte[] start, out string? failure)
        {
            var open = new PriorityQueue<Node, (int Score, int Depth)>();
            // Among equal scores the deep-first pass expands the deeper state, so it presses on along a plateau instead of widening it.
            var seen = new HashSet<byte[]>(StateComparer.Instance);
            Node root = Score(start, null, null, 0);
            Best = root;
            open.Enqueue(root, (root.Score, 0));
            seen.Add(start);
            while (open.TryDequeue(out Node? node, out _))
            {
                if (node.Uncovered == 0)
                {
                    failure = null;
                    return node;
                }
                if (Simulations >= _budget)
                {
                    failure = $"No plan covered the recipe within {_options.MaxSimulations} simulated strokes. {Describe(Best)}";
                    return null;
                }
                if (node.Depth >= _options.MaxSteps) continue;

                _children.Clear();
                int metal = Metal(node.State);
                if (node.Ingots < _options.IngotsAvailable && metal < _recipeVoxels && (_timing != IngotTiming.Late || Spare(node.State) < LateIngotSpare))
                {
                    // Another ingot goes on only whole: the game would accept a partial one and lose the rest of its metal.
                    byte[] added = _solver.Simulate(node.State, SmithingStep.AddIngot);
                    Simulations++;
                    if (Metal(added) == metal + IngotVoxels && seen.Add(added)) _children.Add(Score(added, SmithingStep.AddIngot, node, node.Ingots + 1));
                }

                foreach (SmithingStep step in Candidates(node.State))
                {
                    byte[] next = _solver.Simulate(node.State, step);
                    Simulations++;
                    if (!seen.Add(next)) continue;
                    _children.Add(Score(next, step, node, node.Ingots));
                }

                _children.Sort(static (a, b) => a.Score.CompareTo(b.Score));
                foreach (Node child in _children.Take(_options.BranchingLimit))
                {
                    if (child.Score < Best.Score) Best = child;
                    open.Enqueue(child, (child.Score, _deepFirst ? -child.Depth : child.Depth));
                }
            }

            failure = $"Every reachable state within {_options.MaxSteps} steps was tried. {Describe(Best)}";
            return null;
        }

        private string Describe(Node node)
        {
            int spare = 0;
            int movable = 0;
            for (int i = 0; i < Cells; i++)
            {
                if (_target[i] || node.State[i] != 1) continue;
                spare++;
                if (IsTop(node.State, i)) movable++;
            }
            return $"At the closest state {node.Uncovered} recipe voxels are uncovered, with {spare} spare metal voxels of which {movable} can still be moved.";
        }

        private int Spare(byte[] state)
        {
            int spare = 0;
            for (int i = 0; i < Cells; i++)
                if (state[i] == 1 && !_target[i]) spare++;
            return spare;
        }

        private static bool IsTop(byte[] state, int i)
        {
            (int x, int y, int z) = Coordinates(i);
            for (int above = y + 1; above < Height; above++)
                if (state[Index(x, above, z)] != 0) return false;
            return true;
        }

        private IEnumerable<SmithingStep> Candidates(byte[] state)
        {
            for (int x = 0; x < Width; x++)
            {
                for (int z = 0; z < Width; z++)
                {
                    int top = -1;
                    for (int y = Height - 1; y >= 0; y--)
                    {
                        if (state[Index(x, y, z)] != 0)
                        {
                            top = y;
                            break;
                        }
                    }
                    if (top < 0) continue;

                    // Only slag is cut while the metal is shaped: every spare metal voxel may still be needed as a bridge
                    // or a support, and the excess is cut off once the recipe is covered.
                    for (int y = 0; y <= top; y++)
                        if (state[Index(x, y, z)] == 2) yield return new SmithingStep(SmithingOperation.Split, x, y, z);

                    if (state[Index(x, top, z)] != 1) continue;
                    if (top > 0) yield return new SmithingStep(SmithingOperation.Hit, x, top, z);
                    foreach (BlockFacing facing in s_horizontals) yield return new SmithingStep(SmithingOperation.Upset, x, top, z, facing);
                }
            }
        }

        private Node Score(byte[] state, SmithingStep? step, Node? parent, int ingots)
        {
            // Spare metal moves only from the top of its column, and metal on the ground first has to be pushed up onto
            // a neighbour. Each uncovered recipe voxel is matched to its own spare voxel, nearest pairs first, so the score
            // sees when many recipe voxels wait for the same few spares: an earth mover's distance, approximated greedily.
            _spares.Clear();
            _holes.Clear();
            for (int x = 0; x < Width; x++)
            {
                for (int z = 0; z < Width; z++)
                {
                    for (int y = Height - 1; y >= 0; y--)
                    {
                        int i = Index(x, y, z);
                        if (state[i] == 0) continue;
                        if (state[i] == 1 && !_target[i]) _spares.Add(i);
                        break;
                    }
                }
            }

            int uncovered = 0;
            int unsupported = 0;
            int stray = 0;
            for (int i = 0; i < Cells; i++)
            {
                if (_target[i])
                {
                    if (state[i] == 1) continue;
                    uncovered++;
                    _holes.Add(i);
                    // Metal only slides or climbs onto a voxel that has something under it, so a recipe voxel above an
                    // empty cell first needs a support there. The support is cut off again once the recipe is covered.
                    for (int below = i - Width; below >= 0 && below / (Height * Width) == i / (Height * Width) && state[below] == 0; below -= Width) unsupported++;
                }
                else if (state[i] != 0)
                {
                    stray++;
                }
            }

            // Spare metal still to come from ingots that may be added counts as available in the middle of the anvil.
            int pending = _options.IngotsAvailable - ingots;
            int metal = Metal(state);
            bool needsIngot = _timing == IngotTiming.RoomFirst && metal < _recipeVoxels && pending > 0;

            _pairs.Clear();
            foreach (int hole in _holes)
            {
                (int hx, int hy, int hz) = Coordinates(hole);
                foreach (int spare in _spares)
                {
                    (int sx, int sy, int sz) = Coordinates(spare);
                    int distance = Math.Abs(hx - sx) + Math.Abs(hz - sz) + Math.Abs(hy - sy) + (sy == 0 ? GroundPenalty : 0);
                    _pairs.Add(((long)distance << 32) | ((long)hole << 16) | (uint)spare);
                }
            }
            _pairs.Sort();
            _usedHoles.Clear();
            _usedSpares.Clear();
            int travel = 0;
            int matched = 0;
            foreach (long pair in _pairs)
            {
                int hole = (int)((pair >> 16) & 0xFFFF);
                int spare = (int)(pair & 0xFFFF);
                if (_usedHoles.Contains(hole) || _usedSpares.Contains(spare)) continue;
                _usedHoles.Add(hole);
                _usedSpares.Add(spare);
                travel += (int)(pair >> 32);
                if (++matched == _holes.Count) break;
            }
            // A recipe voxel no movable spare can reach waits for buried metal to be uncovered, or for another ingot.
            travel += (_holes.Count - matched) * Unreached;

            int score = uncovered * UncoveredWeight + unsupported * SupportWeight + travel * 4 + stray;
            if (needsIngot)
            {
                // The work needs another ingot, which goes on only when every column of the ingot's footprint has room for
                // two more voxels, so until then the score counts the voxels still in the way of the next ingot.
                int blocking = 0;
                for (int x = IngotX; x < IngotX + IngotLength; x++)
                    for (int z = IngotZ; z < IngotZ + IngotDepth; z++)
                    {
                        int free = 0;
                        for (int y = 0; y < Height; y++)
                            if (state[Index(x, y, z)] == 0) free++;
                        blocking += Math.Max(0, 2 - free);
                    }
                // Room for the ingot comes first: all the metal goes on the anvil before the shaping matters.
                // Each ingot still to add outweighs any room it takes, so putting one on always beats waiting.
                int ingotsNeeded = (_recipeVoxels - metal + IngotVoxels - 1) / IngotVoxels;
                score = ShortfallPenalty + ingotsNeeded * IngotWeight + blocking * RoomWeight + score / 8;
            }
            return new Node(state, score, uncovered, step, parent, parent is null ? 0 : parent.Depth + 1, ingots);
        }

        public sealed class Node
        {
            public Node(byte[] state, int score, int uncovered, SmithingStep? step, Node? parent, int depth, int ingots)
            {
                State = state;
                Score = score;
                Uncovered = uncovered;
                Step = step;
                Parent = parent;
                Depth = depth;
                Ingots = ingots;
            }

            public byte[] State { get; }

            public int Score { get; }

            public int Uncovered { get; }

            public SmithingStep? Step { get; }

            public Node? Parent { get; }

            public int Depth { get; }

            public int Ingots { get; }

            public List<SmithingStep> Path()
            {
                var steps = new List<SmithingStep>(Depth);
                for (Node? node = this; node?.Step is { } step; node = node.Parent) steps.Add(step);
                steps.Reverse();
                return steps;
            }
        }

        private sealed class StateComparer : IEqualityComparer<byte[]>
        {
            public static StateComparer Instance { get; } = new();

            public bool Equals(byte[]? x, byte[]? y) => x.AsSpan().SequenceEqual(y);

            public int GetHashCode(byte[] obj)
            {
                var hash = new HashCode();
                hash.AddBytes(obj);
                return hash.ToHashCode();
            }
        }
    }
}

/// <summary>
/// Runs the game's anvil strokes on a scratch anvil that is never placed in a world. The game's <c>OnHit</c>,
/// <c>OnUpset</c> and <c>OnSplit</c> read and write only the anvil's <c>Voxels</c> array, so a scratch instance whose
/// array is swapped in before each stroke behaves exactly as a placed anvil does. An added ingot goes through the game's
/// static <c>ItemIngot.AddVoxelsFromIngot</c>.
/// </summary>
internal sealed class AnvilSimulator
{
    private const string AnvilTypeName = "Vintagestory.GameContent.BlockEntityAnvil";
    private const string IngotTypeName = "Vintagestory.GameContent.ItemIngot";

    private delegate int AddIngotVoxels(ref byte[,,] voxels);

    private delegate void CreateIngotVoxels(object? api, ref byte[,,] voxels, bool isBlisterSteel);

    private readonly object _anvil;
    private readonly FieldInfo _voxels;
    private readonly Action<object, Vec3i> _hit;
    private readonly Action<object, Vec3i, BlockFacing> _upset;
    private readonly Action<object, Vec3i> _split;
    private readonly AddIngotVoxels _addIngot;
    private readonly CreateIngotVoxels _createIngot;

    private AnvilSimulator(object anvil, FieldInfo voxels, Action<object, Vec3i> hit, Action<object, Vec3i, BlockFacing> upset, Action<object, Vec3i> split, AddIngotVoxels addIngot, CreateIngotVoxels createIngot)
    {
        _anvil = anvil;
        _voxels = voxels;
        _hit = hit;
        _upset = upset;
        _split = split;
        _addIngot = addIngot;
        _createIngot = createIngot;
    }

    public static AnvilSimulator Create()
    {
        Type anvil = SurvivalType(AnvilTypeName)
            ?? throw new InvalidOperationException($"The survival mod's {AnvilTypeName} is not loaded, so smithing cannot be simulated.");
        Type ingot = anvil.Assembly.GetType(IngotTypeName)
            ?? throw new InvalidOperationException($"The survival mod's {IngotTypeName} is not loaded, so smithing cannot be simulated.");
        FieldInfo voxels = AccessTools.Field(anvil, "Voxels")
            ?? throw Core.GameContractException.Missing(anvil, "Voxels");
        MethodInfo hit = AccessTools.Method(anvil, "OnHit", [typeof(Vec3i)])
            ?? throw Core.GameContractException.Missing(anvil, "OnHit");
        MethodInfo upset = AccessTools.Method(anvil, "OnUpset", [typeof(Vec3i), typeof(BlockFacing)])
            ?? throw Core.GameContractException.Missing(anvil, "OnUpset");
        MethodInfo split = AccessTools.Method(anvil, "OnSplit", [typeof(Vec3i)])
            ?? throw Core.GameContractException.Missing(anvil, "OnSplit");
        MethodInfo addVoxels = AccessTools.Method(ingot, "AddVoxelsFromIngot", [typeof(byte[,,]).MakeByRefType()])
            ?? throw Core.GameContractException.Missing(ingot, "AddVoxelsFromIngot");
        MethodInfo createVoxels = AccessTools.Method(ingot, "CreateVoxelsFromIngot")
            ?? throw Core.GameContractException.Missing(ingot, "CreateVoxelsFromIngot");

        // The constructor would build a block entity's renderer state; the strokes need only the voxel array.
        object scratch = RuntimeHelpers.GetUninitializedObject(anvil);
        return new AnvilSimulator(
            scratch,
            voxels,
            Instance<Action<object, Vec3i>>(anvil, hit),
            Instance<Action<object, Vec3i, BlockFacing>>(anvil, upset),
            Instance<Action<object, Vec3i>>(anvil, split),
            addVoxels.CreateDelegate<AddIngotVoxels>(),
            Static<CreateIngotVoxels>(createVoxels));
    }

    // A process can hold more than one copy of the survival mod, for example one loaded for
    // inspection against another copy of the API. Only a copy bound to this API's Vec3i can run.
    private static Type? SurvivalType(string name)
    {
        Type? first = null;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? type;
            try
            {
                type = assembly.GetType(name, throwOnError: false);
            }
            catch (Exception)
            {
                continue;
            }

            if (type is null) continue;
            first ??= type;
            if (AccessTools.Method(type, "OnHit", [typeof(Vec3i)]) is not null) return type;
        }

        return first;
    }

    public void CreateIngot(ref byte[,,] voxels) => _createIngot(null, ref voxels, false);

    /// <summary>Blister steel scatters slag through the ingot with the world's random generator.</summary>
    public void CreateBlisterSteel(object api, ref byte[,,] voxels) => _createIngot(api, ref voxels, true);

    public void Apply(ref byte[,,] voxels, SmithingStep step)
    {
        if (step.Operation == SmithingOperation.AddIngot)
        {
            _addIngot(ref voxels);
            return;
        }

        _voxels.SetValue(_anvil, voxels);
        var at = new Vec3i(step.X, step.Y, step.Z);
        switch (step.Operation)
        {
            case SmithingOperation.Hit:
                _hit(_anvil, at);
                break;
            case SmithingOperation.Upset:
                _upset(_anvil, at, step.Direction!);
                break;
            case SmithingOperation.Split:
                _split(_anvil, at);
                break;
        }
    }

    private static TDelegate Instance<TDelegate>(Type owner, MethodInfo method) where TDelegate : Delegate
    {
        ParameterExpression target = Expression.Parameter(typeof(object), "anvil");
        ParameterExpression[] arguments = method.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
        MethodCallExpression call = Expression.Call(Expression.Convert(target, owner), method, arguments);
        return Expression.Lambda<TDelegate>(call, [target, .. arguments]).Compile();
    }

    private static TDelegate Static<TDelegate>(MethodInfo method) where TDelegate : Delegate
    {
        // CreateVoxelsFromIngot takes the game's ICoreAPI first; only blister steel reads it, so plain ingots pass null.
        ParameterInfo[] parameters = method.GetParameters();
        ParameterExpression api = Expression.Parameter(typeof(object), "api");
        ParameterExpression voxels = Expression.Parameter(typeof(byte[,,]).MakeByRefType(), "voxels");
        ParameterExpression blister = Expression.Parameter(typeof(bool), "isBlisterSteel");
        MethodCallExpression call = Expression.Call(method, Expression.Convert(api, parameters[0].ParameterType), voxels, blister);
        return Expression.Lambda<TDelegate>(call, api, voxels, blister).Compile();
    }
}
