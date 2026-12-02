// Kept from the v0.6-era xUnit v2 surface to guard namespace and lifetime migration.
using System.Threading.Tasks;
using Xunit.Abstractions;

namespace Zaldaryon.Pharos.Tests.MigrationCorpus;

public sealed class XunitV2MigrationFixture(ITestOutputHelper output) : Xunit.IAsyncLifetime
{
    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => Task.FromException(new System.InvalidOperationException());
}
