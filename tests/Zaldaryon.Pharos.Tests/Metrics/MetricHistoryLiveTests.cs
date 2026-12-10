using Xunit;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Metrics.History;
using Zaldaryon.Pharos.Performance;
using Zaldaryon.Pharos.XUnit;
using HistoryApi = Zaldaryon.Pharos.Metrics.History.History;

namespace Zaldaryon.Pharos.Tests.Metrics;

/// <summary>A window in a running scenario reads the series <c>pharos history add</c> writes for it.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public class MetricHistoryLiveTests : ServerScenarioBase
{
    [ServerScenario]
    [CollectMetrics(Version = 2)]
    public void Window_ReadsTheRunningTestsOwnSeries()
    {
        string root = Directory.CreateTempSubdirectory("pharos-history-live-").FullName;
        try
        {
            string own = $"{typeof(MetricHistoryLiveTests).FullName}.{nameof(Window_ReadsTheRunningTestsOwnSeries)}";
            new MetricHistoryStore(root).Append(
            [
                new MetricHistoryEntry { Metric = "live.count", Test = own, SeriesVersion = 2, Value = 3 },
                new MetricHistoryEntry { Metric = "live.count", Test = "Another.Test", SeriesVersion = 2, Value = 900 },
            ]);
            Zaldaryon.Pharos.Metrics.Metrics.Record("live.count", 3, MetricUnit.Count, MetricDirection.LowerIsBetter);

            PerfBudgetResult result = PerfBudget.CheckNoRegression("live.count", [3],
                HistoryApi.Last(20, seriesVersion: 2, storePath: root), clock: MetricClock.Exact);

            Assert.Equal(1, result.HistorySamples);
            Assert.Equal(PerfBudgetVerdict.Unchanged, result.Verdict);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
