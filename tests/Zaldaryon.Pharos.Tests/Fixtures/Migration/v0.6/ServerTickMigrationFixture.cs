// API calls are copied from v0.6.0 tests/Zaldaryon.Pharos.Tests/Server/ReceivedPacketsTests.cs.
using System;
using System.Threading.Tasks;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.MigrationCorpus;

[ServerWorld(Isolation = WorldIsolation.Restart)]
public sealed class ServerTickMigrationFixture : ServerScenarioBase
{
    public Task WaitForPacketAsync(Func<bool> received) =>
        Host!.TickUntilAsync(received, maxTicks: 300);
}
