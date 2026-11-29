using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Tests.Scenarios;

public sealed class ScenarioAttemptEntryTests
{
    [Fact]
    public void SandboxEvents_KeepTheExistingSixValueConstructorAndDeconstruction()
    {
        IReadOnlyList<string> artifacts = ["artifacts"];
        ScenarioAttemptEntry entry = new(1, "body", "Passed", 0.5, null, artifacts)
        {
            SandboxEvents = [new SandboxEvent("test", "mod", "file write", "/outside", false)],
        };

        var (number, phase, outcome, duration, failure, artifactDirectories) = entry;

        Assert.Equal(1, number);
        Assert.Equal("body", phase);
        Assert.Equal("Passed", outcome);
        Assert.Equal(0.5, duration);
        Assert.Null(failure);
        Assert.Same(artifacts, artifactDirectories);
        Assert.Single(entry.SandboxEvents!);
        Assert.NotNull(typeof(ScenarioAttemptEntry).GetConstructor(
            [typeof(int), typeof(string), typeof(string), typeof(double), typeof(string), typeof(IReadOnlyList<string>)]));
    }
}
