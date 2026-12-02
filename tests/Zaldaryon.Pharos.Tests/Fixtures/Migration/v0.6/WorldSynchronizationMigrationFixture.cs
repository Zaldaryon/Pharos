// API calls are copied from v0.6.0 tests/Zaldaryon.Pharos.Tests/WorldSynchronizationTests.cs.
using System.Threading.Tasks;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Tests.MigrationCorpus;

public static class WorldSynchronizationMigrationFixture
{
    public static Task WaitForWorldCenterAsync(HeadlessClient client) =>
        client.WaitForWorldReady(radius: 0, maxFrames: 2);
}
