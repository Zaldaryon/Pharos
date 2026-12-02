// API calls are copied from v0.6.0 tests/Zaldaryon.Pharos.Tests/Inspection/ClientInspectionTests.cs.
using System;
using System.Threading.Tasks;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.MigrationCorpus;

public sealed class ClientInspectionMigrationFixture : ClientServerScenarioBase
{
    public Task WaitForHighlightAsync(Func<bool> arrived) =>
        Session!.StepUntilAsync(arrived, maxFrames: 300);

    public void RunOnServer(Action action) => ServerHost!.RunOnGameThread(action);
}
