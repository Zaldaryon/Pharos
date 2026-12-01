using System.Diagnostics;
using System.Reflection;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Engine;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public class EngineClientJoinTests
{
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(120);

    private static ServerWorldOptions World(string name) => new()
    {
        WorldName = name,
        Seed = "1234",
        PlayStyle = "creativebuilding",
        WorldType = "superflat"
    };

    private static HeadlessClientOptions EngineOptions => new()
    {
        Width = 640,
        Height = 360,
        DisableAudio = true,
        BootMode = ClientBootMode.Engine
    };

    [Fact]
    public void Boot_EngineMode_StartsTheClientEngine()
    {
        using HeadlessClient client = HeadlessClientBootstrap.Boot(EngineOptions);

        Assert.True(client.IsEngineMode);
        Assert.False(client.IsJoined);

        // ClientMain.Start builds the full client system list; the fixture bootstrap installs one.
        Assert.True(client.Client.clientSystems.Length > 10, $"Expected the vanilla client systems, got {client.Client.clientSystems.Length}");
        Assert.NotNull(client.Client.networkProc);
    }

    [Fact]
    public void ConnectLoopback_EngineMode_JoinsAndSpawnsThePlayer()
    {
        using EmbeddedServerHost server = EmbeddedServerHost.Boot(World("PharosEngineJoin"));
        using HeadlessClient client = HeadlessClientBootstrap.Boot(EngineOptions);
        using ClientServerLoopbackSession session = client.ConnectLoopback(server, "EnginePilot");

        bool joined = session.WaitForPlayerJoined(JoinTimeout);

        Assert.True(joined, $"Client did not join within {JoinTimeout}. Disconnect reason: {client.Client.disconnectReason ?? "none"}");
        Assert.True(session.IsConnected);
        Assert.True(client.IsJoined);
        Assert.NotNull(client.Client.EntityPlayer);
        Assert.Equal("EnginePilot", client.Client.player.PlayerName);

        // The server sees the same player as a real, world-present entity that went through
        // character creation with the default class and is now playing.
        var serverClient = Assert.Single(server.Server.Clients.Values, c => c.PlayerName == "EnginePilot");
        Assert.NotNull(serverClient.Entityplayer);
        Assert.Equal("commoner", serverClient.Entityplayer.WatchedAttributes.GetString("characterClass"));
        session.StepFrames(5);
        Assert.Equal(EnumClientState.Playing, serverClient.State);
    }

    [Fact]
    public async Task ConnectLoopback_PauseOnBreak_SuspendsAtTickBoundaryAndResumesOnHeartbeat()
    {
        using EmbeddedServerHost server = EmbeddedServerHost.Boot(World("PharosPauseOnBreak"));
        using HeadlessClient client = HeadlessClientBootstrap.Boot(EngineOptions);
        using ClientServerLoopbackSession session = client.ConnectLoopback(server, "PausePilot");

        Assert.True(session.WaitForPlayerJoined(JoinTimeout), "Client did not join");
        session.PauseOnBreak = true;

        FieldInfo heartbeatField = typeof(ClientServerLoopbackSession).GetField(
            "_testThreadHeartbeat",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        bool stoppedHeartbeat = false;
        Action ageHeartbeat = () =>
        {
            if (stoppedHeartbeat) return;
            stoppedHeartbeat = true;
            heartbeatField.SetValue(session, Stopwatch.GetTimestamp() - Stopwatch.Frequency * 3);
        };

        int before = server.TickCount;
        int sessionTicksBefore = session.ServerTickCount;
        int framesBefore = session.FrameCount;
        server.TickProcessed += ageHeartbeat;
        try
        {
            session.Step();
        }
        finally
        {
            server.TickProcessed -= ageHeartbeat;
        }

        Assert.True(stoppedHeartbeat, "The session did not process the tick used to age its heartbeat");
        Assert.Equal(before + 1, server.TickCount);
        Assert.Equal(sessionTicksBefore + 1, session.ServerTickCount);
        Assert.Equal(framesBefore + 1, session.FrameCount);
        Assert.True(server.RunOnGameThread(() => server.Server.Suspended));

        int pausedAt = server.TickCount;
        Assert.True(session.TestThreadAppearsStopped);
        MethodInfo tickForSession = typeof(EmbeddedServerHost).GetMethod(
            "TickForSession",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        bool advancedWhileStopped = (bool)tickForSession.Invoke(
            server,
            [new Func<bool>(() => session.PauseOnBreak && session.TestThreadAppearsStopped)])!;
        Assert.False(advancedWhileStopped);
        Assert.Equal(pausedAt, server.TickCount);
        Assert.Equal(sessionTicksBefore + 1, session.ServerTickCount);
        Assert.Equal(framesBefore + 1, session.FrameCount);

        session.Heartbeat();
        Assert.False(session.TestThreadAppearsStopped);
        session.Step();

        Assert.Equal(pausedAt + 1, server.TickCount);
        Assert.Equal(sessionTicksBefore + 2, session.ServerTickCount);
        Assert.Equal(framesBefore + 2, session.FrameCount);
        Assert.False(server.RunOnGameThread(() => server.Server.Suspended));

        Assert.True(server.RunOnGameThread(() => server.Server.Suspend(true, 10000)));
        int independentlyPausedAt = server.TickCount;
        int independentlyPausedFrames = session.FrameCount;
        try
        {
            session.Step();
            Assert.Equal(independentlyPausedAt, server.TickCount);
            Assert.Equal(independentlyPausedFrames, session.FrameCount);
            Assert.True(server.RunOnGameThread(() => server.Server.Suspended));
        }
        finally
        {
            server.RunOnGameThread(() =>
            {
                if (server.Server.Suspended) server.Server.Suspend(false);
            });
        }

        session.Step();

        bool secondHeartbeatStopped = false;
        Action ageSecondHeartbeat = () =>
        {
            if (secondHeartbeatStopped) return;
            secondHeartbeatStopped = true;
            heartbeatField.SetValue(session, Stopwatch.GetTimestamp() - Stopwatch.Frequency * 3);
        };

        server.TickProcessed += ageSecondHeartbeat;
        try
        {
            session.Step();
        }
        finally
        {
            server.TickProcessed -= ageSecondHeartbeat;
        }

        Assert.True(secondHeartbeatStopped, "The second tick did not age the heartbeat before crash teardown");
        Assert.True(server.RunOnGameThread(() => server.Server.Suspended));

        await server.CrashAsync();
        string[] shutdownMessages = server.Logs.Entries.Select(entry => entry.Message).ToArray();
        int resumedAt = Array.FindLastIndex(shutdownMessages, message => message.Contains("Server ticking has been resumed", StringComparison.Ordinal));
        int shutdownAt = Array.FindIndex(shutdownMessages, message => message.Contains("Server stop requested, begin shutdown sequence. Stop reason: Pharos crash", StringComparison.Ordinal));
        Assert.True(resumedAt >= 0 && shutdownAt > resumedAt, "Crash teardown did not resume the session-owned pause before stopping the server");
    }

    [Fact]
    public void ConnectLoopback_EngineMode_SelectsTheConfiguredCharacterClass()
    {
        using EmbeddedServerHost server = EmbeddedServerHost.Boot(World("PharosEngineClass"));
        using HeadlessClient client = HeadlessClientBootstrap.Boot(new HeadlessClientOptions
        {
            Width = 640,
            Height = 360,
            DisableAudio = true,
            BootMode = ClientBootMode.Engine,
            CharacterClass = "hunter"
        });
        using ClientServerLoopbackSession session = client.ConnectLoopback(server, "HunterPilot");

        Assert.True(session.WaitForPlayerJoined(JoinTimeout), "Client did not join");
        session.StepFrames(5);

        var serverClient = Assert.Single(server.Server.Clients.Values, c => c.PlayerName == "HunterPilot");
        Assert.Equal("hunter", serverClient.Entityplayer.WatchedAttributes.GetString("characterClass"));
        Assert.Equal("hunter", client.Client.EntityPlayer.WatchedAttributes.GetString("characterClass"));
    }

    [Fact]
    public void ConnectLoopback_EngineModeWithoutCharacterSelection_WaitsOnTheDialog()
    {
        using EmbeddedServerHost server = EmbeddedServerHost.Boot(World("PharosEngineNoSelect"));
        using HeadlessClient client = HeadlessClientBootstrap.Boot(new HeadlessClientOptions
        {
            Width = 640,
            Height = 360,
            DisableAudio = true,
            BootMode = ClientBootMode.Engine,
            CompleteCharacterSelection = false
        });
        using ClientServerLoopbackSession session = client.ConnectLoopback(server, "WaitingPilot");

        // The player spawns and the dialog opens. Waits are in frames until that point, not a
        // fixed time, so a slow software renderer only makes the test slower.
        bool waiting = false;
        DateTime start = DateTime.UtcNow;
        while (!waiting && DateTime.UtcNow - start < JoinTimeout)
        {
            session.Step();
            waiting = client.RunOnClientThread(() =>
                client.Client.EntityPlayer != null
                && client.Client.BlocksReceivedAndLoaded
                && client.Client.api.Gui.OpenedGuis.Any(g => g.GetType().Name == "GuiDialogCreateCharacter"));
        }

        Assert.True(waiting, "The player never spawned with the character dialog open");

        // Without a character the client never reports ready.
        session.StepFrames(300);
        Assert.False(client.IsJoined);
    }

    [Fact]
    public async Task ConnectLoopback_EngineMode_MeshesTheSpawnAndRendersAFrame()
    {
        using EmbeddedServerHost server = EmbeddedServerHost.Boot(World("PharosEngineRender"));
        using HeadlessClient client = HeadlessClientBootstrap.Boot(EngineOptions);
        using ClientServerLoopbackSession session = client.ConnectLoopback(server, "RenderPilot");

        Assert.True(session.WaitForPlayerJoined(JoinTimeout), "Client did not join");

        ChunkPos spawnChunk = ChunkPos.FromBlockPos(client.Client.EntityPlayer.Pos.AsBlockPos);
        await session.WaitForChunkMeshedAsync(spawnChunk, maxFrames: 3000);

        // Look down at the superflat ground so the frame cannot be sky alone.
        client.TestPlayer.Camera.SetOrientation(0f, -1.2f, 0f);
        await session.StepFramesAsync(30);

        FramebufferSnapshot frame = client.CaptureFrame();
        Assert.Equal(640, frame.Width);
        Assert.Equal(360, frame.Height);
        Assert.True(DistinctColors(frame) > 16, "Rendered frame is blank or a flat color");
    }

    private static int DistinctColors(FramebufferSnapshot frame)
    {
        HashSet<int> colors = [];
        byte[] rgba = frame.RawRgba;
        for (int i = 0; i < rgba.Length; i += 4 * 97)
        {
            colors.Add(rgba[i] << 16 | rgba[i + 1] << 8 | rgba[i + 2]);
        }

        return colors.Count;
    }
}
