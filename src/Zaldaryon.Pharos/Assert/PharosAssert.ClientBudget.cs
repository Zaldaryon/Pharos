using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.Memory;
using Zaldaryon.Pharos.Performance;

namespace Zaldaryon.Pharos.Assertions;

public static partial class PharosAssert
{
    /// <summary>Checks a client measurement against explicit atlas, VRAM and GPU limits.</summary>
    public static void WithinBudget(FrameMeasurement measurement, VramSnapshot vram, ClientBudget budget, AtlasSnapshot? atlases = null)
    {
        ArgumentNullException.ThrowIfNull(budget);
        PerfBudgetResult[] failures = budget.Check(measurement, vram, atlases).Where(result => !result.Passed).ToArray();
        if (failures.Length != 0)
            throw new PharosAssertException(string.Join(Environment.NewLine, failures.Select(failure => failure.ToString())));
    }

    /// <summary>Checks the named budget in pharos-baselines.json for the measured client's testbed.</summary>
    public static void WithinBudget(FrameMeasurement measurement, VramSnapshot vram, string name, string path = "pharos-baselines.json", AtlasSnapshot? atlases = null) =>
        WithinBudget(measurement, vram, ClientBudget.Load(path, vram.Testbed, name), atlases);
}
