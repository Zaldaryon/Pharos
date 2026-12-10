# Feature Variants and In-Run Comparison

Pharos can compare feature variants inside one test run without rebuilding the project twice. Use `[Variants]` for theory rows across a shared pooled host, or `Scenario.CompareAsync` for in-test A/B comparisons with behavioural diffs.

## `[Variants]` theory rows

Decorate a scenario theory with `[Variants]` using either inline names or a `VariantSet` subclass.

```csharp
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Variants;
using Zaldaryon.Pharos.XUnit;

public sealed class PathfinderConfig
{
    public bool UseNewPathfinder { get; set; }
}

public sealed class PathfinderVariants : VariantSet
{
    public PathfinderVariants()
    {
        Add("old", new ConfigVariant<PathfinderConfig>("mymod.json", c => c.UseNewPathfinder = false));
        Add("new", new ConfigVariant<PathfinderConfig>("mymod.json", c => c.UseNewPathfinder = true));
    }
}

public sealed class PathfinderScenarioTests : ServerScenarioBase
{
    [ServerTheory]
    [CollectMetrics(Metric.Tick | Metric.World)]
    [Variants(typeof(PathfinderVariants), Repeat = 5, Interleave = true)]
    public Task Wolves_reach_the_player(string variant)
    {
        Metrics.Count("variant.seen", 1);
        return Task.CompletedTask;
    }
}
```

### Built-in variants

- `ConfigVariant<T>`: updates `ModConfig/<fileName>`, runs an optional reload callback, and restores the original file bytes on revert.
- `WorldConfigVariant`: sets a world config key before boot (keying the host pool on it) and updates `World.Config` when used inside `CompareAsync`.
- `ModSystemVariant`: disables a `ModSystem` via a Harmony prefix on `ModSystem.ShouldLoad(EnumAppSide)` on server, client, or both sides, keying the host pool when `requiresReboot` is true.
- `ModPresenceVariant`: boots with or without a staged mod so the total cost of the mod over vanilla can be measured.
- `DelegateVariant` or custom `IVariant`: implements `ApplyAsync` and `RevertAsync` directly.

## In-test comparison with `Scenario.CompareAsync`

Call `Scenario.CompareAsync` inside a scenario to run two delegates (or two `IVariant`s) interleaved with rollback between runs. The returned `VariantComparisonResult` provides per-metric rank verdicts, budget checks, and behavioural diffs (state hash, recorded events, entities, network channels, and optional golden frames).

```csharp
using Xunit;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Variants;
using Zaldaryon.Pharos.XUnit;

public sealed class ForgeComparisonTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task New_recipe_stays_within_budget()
    {
        VariantComparisonResult result = await Scenario.CompareAsync(
            a: () => Metrics.Count("forge.steps", 10, MetricDirection.LowerIsBetter),
            b: () => Metrics.Count("forge.steps", 10, MetricDirection.LowerIsBetter),
            repeat: 3);

        Assert.True(result.Metric("forge.steps").NotRegressed(MetricBudget.Percent(5)), result.ToMarkdown());
        Assert.Equal(EventDiff.None, result.Events.Except("mymod:slag-spawned"));
    }
}
```

## CLI and reports

Run `pharos compare --variants` against a test project or an existing `pharos-run.json` manifest to compare every recorded variant against the baseline variant:

```text
pharos compare tests/MyMod.Tests --variants --budgets pharos.compare.json --md variants.md
pharos compare pharos-run/pharos-run.json --variants --baseline-variant old
```

`pharos report` also groups variant rows by test method in both `report.html` and `report.md`.
