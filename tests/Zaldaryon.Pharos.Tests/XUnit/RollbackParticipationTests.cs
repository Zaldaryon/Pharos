using System.Text.RegularExpressions;
using System.Reflection;
using Vintagestory.API.Common;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.Tests.XUnit;

/// <summary>Isolation reports and the per-class log, before anything boots.</summary>
public class IsolationReportTests
{
    [Fact]
    public void Reports_DescribeThemselves()
    {
        Assert.Equal("rolled back (12 chunks, 3 listeners removed, 0 participants, 340 ms)", new IsolationReport(IsolationKind.RolledBack, null, 12, 3, TimeSpan.FromMilliseconds(340)).ToString());
        Assert.Equal("booted again: the client was disconnected (2000 ms)", new IsolationReport(IsolationKind.Restarted, "the client was disconnected", 0, 0, TimeSpan.FromSeconds(2)).ToString());
        Assert.Equal("booted (1500 ms)", new IsolationReport(IsolationKind.FirstBoot, null, 0, 0, TimeSpan.FromMilliseconds(1500)).ToString());
    }

    [Fact]
    public void TheLog_CarriesHowOneTestLeftTheHostsToTheNext()
    {
        Type testClass = typeof(LogSample);
        IsolationLog.Forget(testClass);

        Assert.Equal(IsolationKind.FirstBoot, IsolationLog.Prepared(testClass, reused: false, recycled: false, TimeSpan.FromSeconds(1)).Kind);

        IsolationReport rolledBack = new(IsolationKind.RolledBack, null, 4, 1, TimeSpan.FromMilliseconds(50));
        IsolationLog.Left(testClass, rolledBack, fallback: null, kept: true);
        Assert.Equal(rolledBack, IsolationLog.Prepared(testClass, reused: true, recycled: false, TimeSpan.Zero));

        IsolationLog.Left(testClass, null, "the client was disconnected");
        IsolationReport restarted = IsolationLog.Prepared(testClass, reused: false, recycled: false, TimeSpan.FromSeconds(2));
        Assert.Equal(IsolationKind.Restarted, restarted.Kind);
        Assert.Equal("the client was disconnected", restarted.Reason);

        IsolationLog.Left(testClass, rolledBack, fallback: null, kept: true);
        Assert.Equal("another test class used the pooled hosts in between", IsolationLog.Prepared(testClass, reused: false, recycled: false, TimeSpan.Zero).Reason);

        Assert.Equal("LogSample so far: 1 first boot, 2 booted again, 1 rolled back (the client was disconnected; another test class used the pooled hosts in between)", IsolationLog.Summary(testClass));
    }

    [Fact]
    public void CrossClassHostSharing_AllowsReuseWhenKeyMatches()
    {
        Type classA = typeof(LogSample);
        Type classB = typeof(OtherLogSample);
        IsolationLog.Forget(classA);
        IsolationLog.Forget(classB);

        FakeHost host = new();
        ScenarioHostPool.Return(classA, "key1", host);

        // Class B with matching key gets the pooled host from Class A
        FakeHost? taken = ScenarioHostPool.Take<FakeHost>(classB, "key1");
        Assert.Same(host, taken);
        Assert.False(host.Disposed);

        // Class A recorded rollback before returning host
        IsolationReport rolledBack = new(IsolationKind.RolledBack, null, 10, 2, TimeSpan.FromMilliseconds(42));
        IsolationLog.Left(classA, rolledBack, fallback: null, kept: true);

        // Class B prepares with reused: true and inherits the rollback report
        IsolationReport preparedB = IsolationLog.Prepared(classB, reused: true, recycled: false, TimeSpan.Zero);
        Assert.Equal(IsolationKind.RolledBack, preparedB.Kind);
        Assert.Equal(10, preparedB.ChunksRestored);
        Assert.Equal(2, preparedB.ListenersRemoved);

        // Mismatched key disposes host and returns null
        FakeHost host2 = new();
        ScenarioHostPool.Return(classB, "key1", host2);
        FakeHost? mismatch = ScenarioHostPool.Take<FakeHost>(classA, "key2");
        Assert.Null(mismatch);
        Assert.True(host2.Disposed);
    }

    [Fact]
    public void ATestsListeners_AreTheOnesCompiledIntoItsAssembly()
    {
        IReadOnlySet<System.Reflection.Assembly> assemblies = IsolationLog.TestAssemblies(typeof(LogSample));
        int captured = 0;
        Action<float> lambda = _ => captured++;

        Assert.Contains(typeof(IsolationReportTests).Assembly, assemblies);
        Assert.DoesNotContain(typeof(IsolationLog).Assembly, assemblies);
        Assert.True(ListenerWatermark.DeclaredIn(lambda, assemblies));
        Assert.False(ListenerWatermark.DeclaredIn(new Action<string>(Console.WriteLine), assemblies));
        Assert.True(ListenerWatermark.DeclaredIn(Delegate.Combine(new Action<string>(Console.WriteLine), new Action<string>(_ => captured++))!, assemblies));
    }

    private sealed class LogSample;
    private sealed class OtherLogSample;
    private sealed class FakeHost : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }
}

public class RollbackStateParticipantTests
{
    [Fact]
    public void ARegisteredParticipant_IsRestoredAndItsHashIsChecked()
    {
        ICoreAPI api = DispatchProxy.Create<ICoreAPI, EmptyApi>();
        TestParticipant participant = new("pharos-test:memory", "baseline");
        using IDisposable registration = RollbackStateParticipants.Register(api, participant);

        RollbackParticipantCheckpoint baseline = RollbackStateParticipants.Capture(api);
        participant.Value = "dirty";

        RollbackParticipantResult result = Assert.Single(baseline.RestoreAndVerify(api));

        Assert.Equal("pharos-test:memory", result.Name);
        Assert.Equal("restored", result.Status);
        Assert.Equal(result.BeforeHash, result.AfterHash);
        Assert.Equal("baseline", participant.Value);
    }

    [Fact]
    public void AParticipantThatDoesNotRestore_IsNamedAsAMismatch()
    {
        ICoreAPI api = DispatchProxy.Create<ICoreAPI, EmptyApi>();
        TestParticipant participant = new("pharos-test:stale", "baseline") { IgnoreRestore = true };
        using IDisposable registration = RollbackStateParticipants.Register(api, participant);

        RollbackParticipantCheckpoint baseline = RollbackStateParticipants.Capture(api);
        participant.Value = "dirty";

        RollbackParticipantResult result = Assert.Single(baseline.RestoreAndVerify(api));

        Assert.Equal("mismatch", result.Status);
        Assert.Equal("pharos-test:stale", result.Name);
        Assert.NotEqual(result.BeforeHash, result.AfterHash);
    }

    [Fact]
    public void ParticipantNames_AreUniquePerApi()
    {
        ICoreAPI api = DispatchProxy.Create<ICoreAPI, EmptyApi>();
        using IDisposable registration = RollbackStateParticipants.Register(api, new TestParticipant("pharos-test:unique", "one"));

        ArgumentException error = Assert.Throws<ArgumentException>(() => RollbackStateParticipants.Register(api, new TestParticipant("pharos-test:unique", "two")));

        Assert.Contains("already registered", error.Message);
    }

    private sealed class TestParticipant(string name, string value) : IRollbackStateParticipant
    {
        public string Name { get; } = name;
        public string Value { get; set; } = value;
        public bool IgnoreRestore { get; init; }
        public object? Capture(ICoreAPI api) => Value;
        public void Restore(ICoreAPI api, object? snapshot) { if (!IgnoreRestore) Value = (string)snapshot!; }
        public string StateHash(ICoreAPI api) => Value;
    }

    public class EmptyApi : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException("The fake API is only a registry key.");
    }
}

/// <summary>
/// Rollback events, listener removal and isolation reports on a real client-server pair. Every
/// test does the same, so whichever runs later checks what the ones before it left.
/// </summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods("TestMods/pharosclientmod")]
public partial class LiveClientServerRollbackParticipationTests : ClientServerScenarioBase
{
    private static int s_serverTicks, s_clientTicks, s_busCalls, s_restoredHooks;

    protected override HeadlessClientOptions ClientOptions => new() { BootMode = ClientBootMode.Engine, Width = 640, Height = 360 };

    protected override void OnRollbackRestored() => Interlocked.Increment(ref s_restoredHooks);

    [ClientServerScenario]
    public Task First() => LeavesNothingBehindAsync();

    [ClientServerScenario]
    public Task Second() => LeavesNothingBehindAsync();

    [ClientServerScenario]
    public Task Third() => LeavesNothingBehindAsync();

    private async Task LeavesNothingBehindAsync()
    {
        IsolationReport report = IsolationReport!;
        Assert.True(report.Kind is IsolationKind.FirstBoot or IsolationKind.RolledBack, report.ToString());

        (int serverCaptured, int serverRestored) = Counts((await ServerCommandAsync("/pharosrollbacks")));
        (int clientCaptured, int clientRestored) = Counts((await Client!.Commands.ExecuteSuccessAsync(".pharoscmd rollbacks")).Message);
        Assert.Equal(1, serverCaptured);
        Assert.Equal(1, clientCaptured);
        if (report.Kind == IsolationKind.RolledBack)
        {
            Assert.True(report.ListenersRemoved >= 3, report.ToString());
            Assert.True(serverRestored >= 1 && clientRestored >= 1, $"server {serverRestored}, client {clientRestored}");
            Assert.True(Volatile.Read(ref s_restoredHooks) >= 1);
        }

        // Nothing an earlier test registered still runs.
        int server = Volatile.Read(ref s_serverTicks), client = Volatile.Read(ref s_clientTicks), bus = Volatile.Read(ref s_busCalls);
        await Session!.StepFramesAsync(10);
        Server.RunOnGameThread(() => ((ICoreAPI)Server.Api).Event.PushEvent("pharos:test:ping"));
        Assert.Equal(server, Volatile.Read(ref s_serverTicks));
        Assert.Equal(client, Volatile.Read(ref s_clientTicks));
        Assert.Equal(bus, Volatile.Read(ref s_busCalls));

        // This test's own run until the rollback.
        Server.RunOnGameThread(() =>
        {
            ICoreAPI api = (ICoreAPI)Server.Api;
            api.Event.RegisterGameTickListener(_ => Interlocked.Increment(ref s_serverTicks), 0);
            api.Event.RegisterEventBusListener((string name, ref EnumHandling _, Vintagestory.API.Datastructures.IAttribute data) => Interlocked.Increment(ref s_busCalls), filterByEventName: "pharos:test:ping");
        });
        Client.RunOnClientThread(() => Client.Client.api.Event.RegisterGameTickListener(_ => Interlocked.Increment(ref s_clientTicks), 0));

        await Session.StepFramesAsync(10);
        Server.RunOnGameThread(() => ((ICoreAPI)Server.Api).Event.PushEvent("pharos:test:ping"));
        Assert.True(Volatile.Read(ref s_serverTicks) > server);
        Assert.True(Volatile.Read(ref s_clientTicks) > client);
        Assert.Equal(bus + 1, Volatile.Read(ref s_busCalls));
    }

    private Task<string?> ServerCommandAsync(string command)
    {
        TaskCompletionSource<string?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Server.RunOnGameThread(() => ((Vintagestory.API.Server.ICoreServerAPI)Server.Api).ChatCommands.ExecuteUnparsed(
            command,
            new TextCommandCallingArgs { Caller = ServerScenarioBase.ConsoleCaller() },
            result => done.TrySetResult(result.StatusMessage)));
        return done.Task;
    }

    private static (int Captured, int Restored) Counts(string? text)
    {
        Match match = CountsPattern().Match(text ?? "");
        Assert.True(match.Success, text);
        return (int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"captured=(\d+) restored=(\d+)")]
    private static partial Regex CountsPattern();
}

/// <summary>The same on a server scenario.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods("TestMods/pharosclientmod")]
public class LiveServerRollbackParticipationTests : ServerScenarioBase
{
    private static int s_ticks, s_restoredHooks;

    protected override void OnRollbackRestored() => Interlocked.Increment(ref s_restoredHooks);

    [ServerScenario]
    public Task First() => LeavesNothingBehindAsync();

    [ServerScenario]
    public Task Second() => LeavesNothingBehindAsync();

    private async Task LeavesNothingBehindAsync()
    {
        IsolationReport report = IsolationReport!;
        if (report.Kind == IsolationKind.RolledBack)
        {
            Assert.True(report.ListenersRemoved >= 1, report.ToString());
            Assert.True(Volatile.Read(ref s_restoredHooks) >= 1);
            Assert.Matches(@"captured=1 restored=[1-9]", (await ExecuteCommandAsync("/pharosrollbacks")).StatusMessage);
        }

        int before = Volatile.Read(ref s_ticks);
        for (int i = 0; i < 5; i++) Server.Tick();
        Assert.Equal(before, Volatile.Read(ref s_ticks));

        Server.RunOnGameThread(() => Api!.Event.RegisterGameTickListener(_ => Interlocked.Increment(ref s_ticks), 0));
        for (int i = 0; i < 5; i++) Server.Tick();
        Assert.True(Volatile.Read(ref s_ticks) > before);
    }
}

/// <summary>A class that wants every rollback to work, and a test that makes it impossible.</summary>
[Collection("Sequential")]
public class StrictIsolationTests
{
    [Fact]
    [Trait(PharosTraits.Category, PharosTraits.Live)]
    public async Task ATestWhoseWorldCannotBeRolledBack_FailsUnderStrictIsolation()
    {
        ScenarioRunnerHarness.RunResult result = await ScenarioRunnerHarness.RunAsync(typeof(Disconnects), nameof(Disconnects.DisconnectsTheClient));

        Assert.Equal(nameof(IsolationException), result.FailureType.Split('.').Last());
        Assert.Contains("the client was disconnected", result.FailureMessage);
    }

    [Fact]
    [Trait(PharosTraits.Category, PharosTraits.Live)]
    public async Task EachTestsOutput_SaysHowItWasIsolated()
    {
        ScenarioRunnerHarness.RunResult result = await ScenarioRunnerHarness.RunAsync(typeof(Quiet), nameof(Quiet.DoesNothing));

        string output = Assert.Single(result.Passed).Output;
        Assert.Contains("isolation: booted", output);
        Assert.Contains("after this test: rolled back", output);
        Assert.Contains("Quiet so far:", output);
    }

#pragma warning disable xUnit1000 // Samples are private so the real test run does not discover them.
    [ServerWorld(StrictIsolation = true)]
    private sealed class Disconnects : ClientServerScenarioBase
    {
        protected override HeadlessClientOptions ClientOptions => new() { BootMode = ClientBootMode.Engine, Width = 640, Height = 360 };

        [ClientServerScenario]
        public void DisconnectsTheClient() => Session!.Disconnect();
    }

    private sealed class Quiet : ServerScenarioBase
    {
        [ServerScenario]
        public void DoesNothing()
        {
        }
    }
#pragma warning restore xUnit1000
}
