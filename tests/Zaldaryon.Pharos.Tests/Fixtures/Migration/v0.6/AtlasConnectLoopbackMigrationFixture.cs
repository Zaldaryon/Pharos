// API call is copied from v0.6.0 tests/Zaldaryon.Pharos.Tests/Server/LoopbackNetworkTests.cs.
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Tests.MigrationCorpus;

public static class AtlasConnectLoopbackMigrationFixture
{
    public static ClientServerLoopbackSession Connect(HeadlessClient client, AtlasServerHost host) =>
        client.ConnectLoopback(host, "LegacyPilot");
}
