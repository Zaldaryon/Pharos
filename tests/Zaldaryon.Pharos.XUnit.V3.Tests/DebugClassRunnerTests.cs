using System.Globalization;
using Xunit;
using Zaldaryon.Pharos.Cli.ParallelRuns;

namespace Zaldaryon.Pharos.XUnit.V3.Tests;

[CollectionDefinition("DebugClassRunnerV3", DisableParallelization = true)]
public sealed class DebugClassRunnerV3Collection;

[Collection("DebugClassRunnerV3")]
public sealed class DebugClassV3Probe
{
    public const string PidPathVariable = "PHAROS_DEBUG_CLASS_V3_PID_PATH";

    [Fact]
    public void WritesTheCurrentProcessIdWhenRunForDebugging()
    {
        string? path = Environment.GetEnvironmentVariable(PidPathVariable);
        if (path != null) File.WriteAllText(path, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
    }
}

[Collection("DebugClassRunnerV3")]
public sealed class DebugClassV3OtherProbe
{
    public const string PathVariable = "PHAROS_DEBUG_CLASS_V3_OTHER_PATH";

    [Fact]
    public void WritesAMarkerWhenRun()
    {
        string? path = Environment.GetEnvironmentVariable(PathVariable);
        if (path != null) File.WriteAllText(path, "ran");
    }
}

[Collection("DebugClassRunnerV3")]
public sealed class DebugClassV3RunnerTests : IDisposable
{
    private readonly string results = Path.Combine(Path.GetTempPath(), "pharos-debug-v3-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(results, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public async Task DebugClass_RunsOnlyTheNamedClassInTheCurrentProcess()
    {
        Directory.CreateDirectory(results);
        string pidPath = Path.Combine(results, "debug-class-pid.txt");
        string otherPath = Path.Combine(results, "debug-class-other.txt");
        string? oldPidPath = Environment.GetEnvironmentVariable(DebugClassV3Probe.PidPathVariable);
        string? oldOtherPath = Environment.GetEnvironmentVariable(DebugClassV3OtherProbe.PathVariable);
        Environment.SetEnvironmentVariable(DebugClassV3Probe.PidPathVariable, pidPath);
        Environment.SetEnvironmentVariable(DebugClassV3OtherProbe.PathVariable, otherPath);
        try
        {
            RunOptions options = new()
            {
                Target = typeof(DebugClassV3Probe).Assembly.Location,
                DebugClass = typeof(DebugClassV3Probe).FullName,
                ResultsDirectory = "pharos-run",
                Xvfb = XvfbMode.Never,
            };
            StringWriter stdout = new();
            StringWriter stderr = new();

            int exit = await RunCommand.RunAsync(options, stdout, stderr, CancellationToken.None);

            Assert.True(exit == RunCommand.ExitPassed, $"exit: {exit}\nstdout: {stdout}\nstderr: {stderr}");
            Assert.Equal(Environment.ProcessId.ToString(CultureInfo.InvariantCulture), File.ReadAllText(pidPath));
            Assert.False(File.Exists(otherPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DebugClassV3Probe.PidPathVariable, oldPidPath);
            Environment.SetEnvironmentVariable(DebugClassV3OtherProbe.PathVariable, oldOtherPath);
        }
    }
}
