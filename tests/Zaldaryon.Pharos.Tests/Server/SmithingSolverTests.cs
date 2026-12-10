using System.Reflection;
using System.Runtime.Loader;
using Vintagestory.API.Common;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Server;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>The smithing solver on the game's own anvil code, without a server.</summary>
public sealed class SmithingSolverTests
{
    private static readonly Lazy<SmithingSolver> s_solver = new(LoadSolver);

    [Fact]
    public void IngotStart_IsTheGamesSevenByTwoByThreeIngot()
    {
        byte[,,] start = s_solver.Value.IngotStart();

        Assert.Equal(SmithingSolver.IngotVoxels, Count(start, 1));
        Assert.Equal(1, start[4, 0, 6]);
        Assert.Equal(1, start[10, 1, 8]);
        Assert.Equal(0, start[11, 0, 6]);
        Assert.Equal(0, start[4, 2, 6]);
    }

    [Fact]
    public void Apply_RunsTheGamesStrokeOnACopy()
    {
        SmithingSolver solver = s_solver.Value;
        byte[,,] start = solver.IngotStart();

        byte[,,] hit = solver.Apply(start, new SmithingStep(SmithingOperation.Hit, 4, 1, 6));
        byte[,,] split = solver.Apply(start, new SmithingStep(SmithingOperation.Split, 4, 1, 6));

        Assert.Equal(SmithingSolver.IngotVoxels, Count(start, 1));
        Assert.Equal(SmithingSolver.IngotVoxels, Count(hit, 1));
        Assert.Equal(0, hit[4, 1, 6]);
        Assert.Equal(SmithingSolver.IngotVoxels - 1, Count(split, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.Apply(start, new SmithingStep(SmithingOperation.Hit, 16, 0, 0)));
    }

    [Fact]
    public void Solve_PlansAnAxeHeadThatReplaysOntoTheRecipe()
    {
        SmithingSolver solver = s_solver.Value;
        bool[,,] axe = Recipe(["#####____", "#########", "#########", "#########", "#####____"]);
        byte[,,] start = solver.IngotStart();

        SmithingSolution solution = solver.Solve(start, axe, new SmithingSolverOptions { IngotsAvailable = SmithingSolver.IngotAllowance(42, Count(axe)) });

        Assert.True(solution.Solved, solution.Describe());
        Assert.Equal(Count(axe), solution.RecipeVoxels);
        Assert.Equal(solution.StartMetalVoxels + solution.AddedMetalVoxels - Count(axe), solution.MetalLost);
        byte[,,] voxels = start;
        foreach (SmithingStep step in solution.Steps) voxels = solver.Apply(voxels, step);
        Assert.Empty(SmithingSolver.Compare(voxels, axe));
    }

    [Fact]
    public void Solve_AddsASecondIngotForAPlate()
    {
        SmithingSolver solver = s_solver.Value;
        bool[,,] plate = Recipe(Enumerable.Repeat("#########", 9).ToArray());

        SmithingSolution solution = solver.Solve(solver.IngotStart(), plate, new SmithingSolverOptions { IngotsAvailable = SmithingSolver.IngotAllowance(42, Count(plate)) });

        Assert.True(solution.Solved, solution.Describe());
        Assert.Equal(1, solution.IngotsAdded);
        Assert.Equal(SmithingSolver.IngotVoxels, solution.AddedMetalVoxels);
    }

    [Fact]
    public void Solve_ReportsARecipeWithMoreVoxelsThanTheMetalAsUnreachable()
    {
        SmithingSolver solver = s_solver.Value;
        bool[,,] plate = Recipe(Enumerable.Repeat("#########", 9).ToArray());

        SmithingSolution solution = solver.Solve(solver.IngotStart(), plate);

        Assert.Equal(SmithingOutcome.Unreachable, solution.Outcome);
        Assert.Contains("81", solution.Reason, StringComparison.Ordinal);
        Assert.Empty(solution.Steps);
    }

    [Fact]
    public void Solve_ReportsASearchThatRanOutOfBudgetAsNotFoundWithTheClosestState()
    {
        SmithingSolver solver = s_solver.Value;
        bool[,,] axe = Recipe(["#####____", "#########", "#########", "#########", "#####____"]);

        SmithingSolution solution = solver.Solve(solver.IngotStart(), axe, new SmithingSolverOptions { MaxSimulations = 20 });

        Assert.Equal(SmithingOutcome.NotFound, solution.Outcome);
        Assert.Contains("20 simulated strokes", solution.Reason, StringComparison.Ordinal);
        Assert.NotEmpty(solution.Difference);
    }

    [Theory]
    [InlineData(42, 42, 1)]
    [InlineData(42, 30, 1)]
    [InlineData(42, 81, 2)]
    [InlineData(42, 210, 5)]
    [InlineData(48, 42, 1)]
    public void IngotAllowance_CoversTheRecipeWithOneSpare(int startMetal, int recipeVoxels, int expected) =>
        Assert.Equal(expected, SmithingSolver.IngotAllowance(startMetal, recipeVoxels));

    private static SmithingSolver LoadSolver()
    {
        string game = HeadlessPlatformResolver.ResolveGamePath();
        Assembly? Resolve(AssemblyLoadContext context, AssemblyName requested)
        {
            foreach (string directory in new[] { game, Path.Combine(game, "Lib"), Path.Combine(game, "Mods") })
            {
                string candidate = Path.Combine(directory, requested.Name + ".dll");
                if (File.Exists(candidate)) return context.LoadFromAssemblyPath(candidate);
            }
            return null;
        }

        AssemblyLoadContext.Default.Resolving += Resolve;
        // Another test may hold a copy in its own load context, bound to another copy of the API;
        // the solver needs the one in the default context.
        if (DefaultSurvivalMod() is null)
            AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(game, "Mods", "VSSurvivalMod.dll"));
        return SmithingSolver.ForLoadedGame();
    }

    private static Assembly? DefaultSurvivalMod() =>
        AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == "VSSurvivalMod");

    private static Assembly SurvivalMod()
    {
        _ = s_solver.Value;
        return DefaultSurvivalMod()!;
    }

    /// <summary>A one-layer recipe's voxels, centred on the anvil the way the game centres a pattern.</summary>
    private static bool[,,] Recipe(string[] rows)
    {
        _ = s_solver.Value; // loads the survival mod, which holds the recipe type
        var recipe = (LayeredVoxelRecipe)Activator.CreateInstance(SurvivalMod().GetType("Vintagestory.GameContent.SmithingRecipe", throwOnError: true)!)!;
        recipe.Pattern = [rows];
        recipe.GenVoxels();
        return recipe.Voxels;
    }

    private static int Count(byte[,,] voxels, byte material)
    {
        int count = 0;
        foreach (byte voxel in voxels) if (voxel == material) count++;
        return count;
    }

    private static int Count(bool[,,] voxels)
    {
        int count = 0;
        foreach (bool voxel in voxels) if (voxel) count++;
        return count;
    }
}
