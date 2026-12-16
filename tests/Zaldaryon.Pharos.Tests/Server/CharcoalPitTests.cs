using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using PharosMetrics = Zaldaryon.Pharos.Metrics.Metrics;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class CharcoalPitTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task CharcoalPit_SealedFirewoodConvertsAndReportsItsOutput()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos control = player.Entity!.Pos.AsBlockPos.AddCopy(5, 0, 0);
        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int z = -1; z <= 1; z++)
                    Server.SetBlock(control.AddCopy(x, y, z), "game:rock-granite");
            }
        }
        Server.SetBlock(control.AddCopy(0, -2, 0), "game:rock-granite");
        BlockPos storage = control.DownCopy();
        Server.SetBlock(storage, "game:groundstorage");
        Server.SetBlock(control, "game:charcoalpit");
        Assert.True(Server.Inventories.GroundStorage(storage).Fill(0, "game:firewood", 32));

        CharcoalPitFacade pit = Server.Firing.CharcoalPit(control);
        Assert.False(pit.Lit);
        Assert.Equal(11, pit.MaxSize);

        pit.Ignite();
        Assert.True(pit.Lit);

        CharcoalPitResult result = await pit.FinishAsync();
        Assert.Same(result, await pit.FinishAsync());

        Assert.Equal(32, result.FirewoodLogs);
        Assert.InRange(result.Charcoal, 4, 8);
        Assert.Equal((double)result.Charcoal / result.FirewoodLogs, result.CharcoalPerLog);
        Block output = Server.GetBlock(storage);
        Assert.StartsWith("game:charcoalpile-", output.Code.ToString(), StringComparison.Ordinal);
        Assert.Equal(result.Charcoal, int.Parse(output.Variant["amount"]));
        Assert.NotEqual("game:charcoalpit", Server.GetBlock(control).Code.ToString());
        IReadOnlyDictionary<string, Zaldaryon.Pharos.Metrics.MetricSeries> metrics = PharosMetrics.Current!.Snapshot();
        Assert.Equal(1, metrics["firing.charcoal_per_log"].Count);
        Assert.Equal(result.CharcoalPerLog, metrics["firing.charcoal_per_log"].Value);

        Server.SetBlock(storage, "game:groundstorage");
        Server.SetBlock(control, "game:charcoalpit");
        Assert.True(Server.Inventories.GroundStorage(storage).Fill(0, "game:firewood", 16));

        pit.Ignite();
        CharcoalPitResult second = await pit.FinishAsync();

        Assert.Equal(16, second.FirewoodLogs);
        Assert.True(second.Charcoal > 0);
        Assert.Equal(second.Charcoal, int.Parse(Server.GetBlock(storage).Variant["amount"]));
        metrics = PharosMetrics.Current!.Snapshot();
        Assert.Equal(2, metrics["firing.charcoal_per_log"].Count);
        Zaldaryon.Pharos.Metrics.MetricSeries series = metrics["firing.charcoal_per_log"];
        Assert.Equal(new[] { result.CharcoalPerLog, second.CharcoalPerLog }, series.Samples.ToArray());
        Assert.Equal((result.CharcoalPerLog + second.CharcoalPerLog) / 2, series.Value);
    }
}
