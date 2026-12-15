using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerWorld(seed: 4242, playStyle: "creativebuilding", worldType: "superflat", Isolation = Isolation.Restart)]
public sealed class ServerLifecycleLiveTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task BootSuspendResumeAndAutosave_AreRecorded()
    {
        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);
        Assert.NotEmpty(Server.Lifecycle.Phases);
        Assert.Equal(Server.Api.Server.CurrentRunPhase, Server.Lifecycle.CurrentRunPhase);
        Assert.Contains(Server.Lifecycle.History, item => item.Kind is LifecycleEvent.SaveGameCreated or LifecycleEvent.SaveGameLoaded);

        int delayedCallbackRuns = 0;
        long callbackId = 0;
        using LifecycleLog log = Server.Lifecycle.Record();
        Assert.True(await Server.Lifecycle.SuspendAsync());
        Assert.True(Server.Lifecycle.IsSuspended);
        Server.RunOnGameThread(() => callbackId = Api.Event.RegisterCallback(
            _ => Interlocked.Increment(ref delayedCallbackRuns),
            millisecondDelay: 50,
            permittedWhilePaused: true));
        await Server.Lifecycle.ResumeAsync();
        Assert.False(Server.Lifecycle.IsSuspended);
        Server.Ticks(2);
        Assert.Equal(1, delayedCallbackRuns);
        Server.RunOnGameThread(() => Api.Event.UnregisterCallback(callbackId));

        await Server.Lifecycle.AutosaveNowAsync();

        Assert.Contains(log.Events, item => item.Kind == LifecycleEvent.ServerSuspend);
        Assert.Contains(log.Events, item => item.Kind == LifecycleEvent.ServerResume);
        Assert.Contains(log.Events, item => item.Kind == LifecycleEvent.GameWorldSave);
    }

    [ServerScenario]
    public async Task TimerTasksAndServerThreads_CanBeInspectedAndDriven()
    {
        int timerRuns = 0;
        int taskRuns = 0;
        Action timerHandler = () => Interlocked.Increment(ref timerRuns);
        Action taskHandler = () => Interlocked.Increment(ref taskRuns);

        long previousTimerId = Server.Timers.All.Select(timer => timer.Id).DefaultIfEmpty(0).Max();
        Server.RunOnGameThread(() => Api.Event.Timer(timerHandler, interval: 3600));
        Api.Event.EnqueueMainThreadTask(taskHandler, "pharos-lifecycle-drain");

        ServerTimerRecord timer = Assert.Single(Server.Timers.All.Where(item => item.Id > previousTimerId));
        Assert.True(timer.IsRegistered);
        Assert.Equal(3600d, timer.IntervalSeconds);

        ServerMainThreadTaskRecord queued = Assert.Single(Server.MainThreadTasks.All.Where(item => item.Code == "pharos-lifecycle-drain"));
        Assert.Equal(ServerMainThreadTaskState.Queued, queued.State);
        MainThreadTaskDrainReport drained = await Server.MainThreadTasks.DrainAsync(maxTicks: 5);
        Assert.Equal(1, taskRuns);
        Assert.Equal(ServerMainThreadTaskState.Completed, Assert.Single(drained.Tasks).State);

        Assert.True(await Server.Timers.FireAsync(timer.Id));
        Assert.Equal(1, timerRuns);
        Assert.Contains(Server.Lifecycle.History, item => item.Kind == LifecycleEvent.TimerFired && item.Id == timer.Id);

        const string threadName = "pharos-lifecycle-test";
        Server.RunOnGameThread(() => Api.Server.AddServerThread(threadName, new LifecycleThreadSystem()));
        Assert.Contains(Server.Threads.All, thread => thread.Name == threadName && thread.IsAlive);
        Assert.True(await Server.Threads.PauseAsync(threadName, timeoutMilliseconds: 1000));
        Assert.Contains(Server.Threads.All, thread => thread.Name == threadName && thread.IsPaused);
        await Server.Threads.ResumeAsync(threadName);
    }

    [ServerScenario]
    public async Task ShutdownAsync_ReportsPlayerSaveAndModDisposalOrder()
    {
        _ = await CreateTestPlayerAsync("LifeShutdown");
        bool shutdownPhaseRan = false;
        Server.RunOnGameThread(() => Api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, () => shutdownPhaseRan = true));

        ShutdownReport report = await Server.Lifecycle.ShutdownAsync();

        string events = string.Join(Environment.NewLine, report.Events.Select(item =>
            $"{item.Sequence}: {item.Kind} {item.Name} ({item.Handler})"));
        Assert.True(report.Events.Any(item => item.Kind == LifecycleEvent.PlayerDisconnect), events);
        Assert.True(report.Events.Any(item => item.Kind == LifecycleEvent.GameWorldSave), events);
        Assert.True(report.Events.Any(item => item.Kind == LifecycleEvent.ModSystemDispose), events);
        Assert.True(report.Events.Any(item => item.Kind == LifecycleEvent.ServerRunPhaseHandler && item.Name == "Shutdown"), events);
        Assert.True(shutdownPhaseRan, events);
        string[] order = report.Order.ToArray();
        int leaveIndex = Array.IndexOf(order, "PlayerLeave");
        int disposeIndex = Array.FindIndex(order, item => item.EndsWith(".Dispose", StringComparison.Ordinal));
        int shutdownSaveIndex = Array.FindIndex(order, disposeIndex + 1, item => item == "GameWorldSave");
        Assert.True(leaveIndex >= 0 && leaveIndex < disposeIndex, string.Join(" -> ", order));
        Assert.True(shutdownSaveIndex > disposeIndex, string.Join(" -> ", order));
    }

    private sealed class LifecycleThreadSystem : IAsyncServerSystem
    {
        public int OffThreadInterval() => 1;
        public void OnSeparateThreadTick() { }
        public void ThreadDispose() { }
    }
}
