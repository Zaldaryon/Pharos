using System.Collections;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Assertions;

/// <summary>How one smithing recipe fared in <see cref="PharosAssert.SmithingRecipesSolvable"/>.</summary>
/// <param name="Output">The code of what the recipe makes.</param>
/// <param name="Ingredient">The code of the work the recipe starts from, such as <c>game:ingot-copper</c>.</param>
/// <param name="Start">How the start was made: an ingot, a seeded bloom, or seeded blister steel.</param>
/// <param name="IngotsAvailable">The ingots the solver could add to the start, from <see cref="SmithingSolver.IngotAllowance"/>.</param>
/// <param name="Solution">The solver's answer.</param>
public sealed record SmithingRecipeReport(string Output, string Ingredient, string Start, int IngotsAvailable, SmithingSolution Solution);

/// <summary>The solver's answer for every smithing recipe of a domain.</summary>
/// <param name="Recipes">One report per recipe, in the registry's order.</param>
public sealed record SmithingSolvabilityReport(IReadOnlyList<SmithingRecipeReport> Recipes)
{
    /// <summary>The recipes the solver found a plan for.</summary>
    public IEnumerable<SmithingRecipeReport> Solved => Recipes.Where(recipe => recipe.Solution.Solved);

    /// <summary>The recipes with too little metal to cover them, whatever the strokes: a balance problem in the recipe.</summary>
    public IEnumerable<SmithingRecipeReport> Unreachable => Recipes.Where(recipe => recipe.Solution.Outcome == SmithingOutcome.Unreachable);

    /// <summary>The recipes the search did not solve within its budget: the recipe may still be solvable by hand.</summary>
    public IEnumerable<SmithingRecipeReport> NotFound => Recipes.Where(recipe => recipe.Solution.Outcome == SmithingOutcome.NotFound);
}

public static partial class PharosAssert
{
    private const string RecipeRegistryType = "Vintagestory.GameContent.RecipeRegistrySystem";
    private const string MissingIngredient = "no item matches the ingredient";

    /// <summary>
    /// Asserts that every smithing recipe of a domain can be smithed from its own ingredient: the solver plans each
    /// recipe with the game's anvil code from a fresh ingot of the recipe's metal, adding as many more ingots as the
    /// recipe's voxels need and one spare for metal the recipe walls in, or from the bloom or blister steel the recipe
    /// asks for. Blooms and blister steel take
    /// their slag from the world's random generator, so <paramref name="seed"/> seeds the host's generators first and
    /// the starts are the same on every run. Records the hammer strokes and the metal lost per recipe as metrics named
    /// <c>smithing.strokes.&lt;output&gt;</c> and <c>smithing.metal_lost.&lt;output&gt;</c>.
    /// </summary>
    /// <param name="host">The running server.</param>
    /// <param name="domain">The output domain to check, such as <c>game</c> or a mod id.</param>
    /// <param name="seed">The seed for random starts, or null to leave the host's generators as they are.</param>
    /// <param name="options">The solver's limits, or null for the defaults; the ingots each recipe may add are set per recipe.</param>
    /// <returns>The report for every recipe of the domain.</returns>
    /// <exception cref="PharosAssertException">
    /// The domain has no smithing recipes, or a recipe was not solved; the message tells a recipe with too little metal
    /// from one the search did not solve.
    /// </exception>
    public static SmithingSolvabilityReport SmithingRecipesSolvable(EmbeddedServerHost host, string domain = "game", int? seed = 1, SmithingSolverOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        if (seed is { } value) host.Random.Seed(value);

        SmithingSolver solver = host.Metallurgy.Solver;
        List<(string Output, string Ingredient, string Start, bool[,,] Voxels, byte[,,] Begin, int Ingots)> work = host.RunOnGameThread(() =>
        {
            var api = (ICoreServerAPI)host.Server.Api;
            object registry = api.ModLoader.GetModSystem(RecipeRegistryType)
                ?? throw new PharosAssertException($"The game's {RecipeRegistryType} is not loaded, so there are no smithing recipes.");
            var found = new List<(string, string, string, bool[,,], byte[,,], int)>();
            foreach (LayeredVoxelRecipe recipe in ((IEnumerable)GameMembers.Get(registry, "SmithingRecipes")!).Cast<LayeredVoxelRecipe>())
            {
                ItemStack? output = recipe.Output.ResolvedItemstack;
                if (output is null || output.Collectible.Code.Domain != domain) continue;
                Item? ingredient = api.World.Items.FirstOrDefault(item => item?.Code is not null && recipe.Ingredient?.SatisfiesAsIngredient(new ItemStack(item)) == true);
                string ingredientCode = ingredient?.Code?.ToString() ?? recipe.Ingredient?.Code?.ToString() ?? "?";
                (string start, byte[,,] begin, bool ingot) = Start(solver, api, ingredient);
                int needed = 0;
                foreach (bool voxel in recipe.Voxels) if (voxel) needed++;
                int startMetal = 0;
                foreach (byte voxel in begin) if (voxel == 1) startMetal++;
                // Ingots of the recipe's metal go onto ingot work only: a bloom or blister steel takes none.
                int extra = ingot ? SmithingSolver.IngotAllowance(startMetal, needed) : 0;
                found.Add((output.Collectible.Code.ToString(), ingredientCode, start, recipe.Voxels, begin, extra));
            }
            return found;
        });
        if (work.Count == 0) throw new PharosAssertException($"The domain '{domain}' has no smithing recipes.");

        // The game registers a recipe per metal from one pattern, so the solutions are shared by pattern and start.
        var solved = new Dictionary<string, SmithingSolution>(StringComparer.Ordinal);
        var reports = new List<SmithingRecipeReport>(work.Count);
        foreach ((string output, string ingredient, string start, bool[,,] voxels, byte[,,] begin, int ingots) in work)
        {
            if (start == MissingIngredient)
            {
                reports.Add(new SmithingRecipeReport(output, ingredient, start, 0, new SmithingSolution(
                    SmithingOutcome.NotFound, [], 0, 0, 0, [], $"No loaded item matches the recipe's ingredient {ingredient}.", 0)));
                continue;
            }

            string key = $"{Key(voxels)}|{Key(begin)}|{ingots}";
            if (!solved.TryGetValue(key, out SmithingSolution? solution))
            {
                SmithingSolverOptions recipeOptions = (options ?? new SmithingSolverOptions()) with { IngotsAvailable = ingots };
                solution = solver.Solve(begin, voxels, recipeOptions);
                solved[key] = solution;
            }
            reports.Add(new SmithingRecipeReport(output, ingredient, start, ingots, solution));
            if (!solution.Solved) continue;
            // A series is keyed by its name alone, so the recipe is part of the name.
            Metrics.Metrics.Record($"smithing.strokes.{output}", solution.Hits);
            Metrics.Metrics.Record($"smithing.metal_lost.{output}", solution.MetalLost);
        }

        var report = new SmithingSolvabilityReport(reports);
        SmithingRecipeReport[] failed = reports.Where(recipe => !recipe.Solution.Solved).ToArray();
        if (failed.Length == 0) return report;

        var message = new StringBuilder($"{failed.Length} of {reports.Count} smithing recipes in '{domain}' were not solved:");
        foreach (SmithingRecipeReport recipe in failed)
        {
            string kind = recipe.Solution.Outcome == SmithingOutcome.Unreachable ? "too little metal" : "no plan found";
            message.Append(Environment.NewLine).Append($"  {recipe.Output} from {recipe.Ingredient} ({recipe.Start}, {recipe.IngotsAvailable} more ingots): {kind}. {recipe.Solution.Reason}");
        }
        throw new PharosAssertException(message.ToString());
    }

    private static string Key(Array voxels)
    {
        var text = new StringBuilder(voxels.Length);
        foreach (object voxel in voxels) text.Append(voxel is true ? '1' : voxel is false ? '0' : (char)('0' + (byte)voxel));
        return text.ToString();
    }

    private static (string Start, byte[,,] Voxels, bool Ingot) Start(SmithingSolver solver, ICoreServerAPI api, Item? ingredient)
    {
        if (ingredient is null) return (MissingIngredient, new byte[SmithingSolver.Width, SmithingSolver.Height, SmithingSolver.Width], false);
        switch (ingredient.GetType().Name)
        {
            case "ItemIronBloom":
            {
                var voxels = new byte[SmithingSolver.Width, SmithingSolver.Height, SmithingSolver.Width];
                object?[] args = [voxels];
                GameMembers.Call((object)ingredient, "CreateVoxelsFromIronBloom", args);
                return ("a bloom from the world's random generator", (byte[,,])args[0]!, false);
            }
            case "ItemIngot" when (bool)GameMembers.Get((object)ingredient, "isBlisterSteel")!:
                return ("blister steel from the world's random generator", solver.BlisterSteelStart(api), false);
            default:
                return ("an ingot", solver.IngotStart(), true);
        }
    }
}
