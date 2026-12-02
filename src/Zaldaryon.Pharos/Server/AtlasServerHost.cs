using System;
using System.IO;
using System.Reflection;
using Vintagestory;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.Common;
using Vintagestory.Server;
using Vintagestory.Server.Network;
using Zaldaryon.Pharos.Platform;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// Hosts an embedded, in-process Vintage Story server configured with Pixnop.Atlas world options and loopback networking.
/// </summary>
[Obsolete("Use EmbeddedServerHost instead. AtlasServerHost Removed in Pharos 1.0.", false, DiagnosticId = "PHAROSOBS029", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
public sealed class AtlasServerHost : IDisposable
{
    private bool _disposed;
    private readonly bool _ownsDataPath;

    public ServerMain Server { get; }
    public DummyNetwork TcpNetwork { get; }
    public DummyNetwork UdpNetwork { get; }
    public ServerWorldOptions Options { get; }
    public string DataPath { get; }

    public bool IsRunning => !_disposed && !Server.stopped;
    public int ConnectedClientCount => Server.Clients?.Count ?? 0;

    private AtlasServerHost(
        ServerMain server,
        DummyNetwork tcpNetwork,
        DummyNetwork udpNetwork,
        ServerWorldOptions options,
        string dataPath,
        bool ownsDataPath)
    {
        Server = server;
        TcpNetwork = tcpNetwork;
        UdpNetwork = udpNetwork;
        Options = options;
        DataPath = dataPath;
        _ownsDataPath = ownsDataPath;
    }

    /// <summary>
    /// Boots an embedded Atlas server instance with the specified world options and isolated scratch storage.
    /// </summary>
    public static AtlasServerHost Boot(ServerWorldOptions? options = null, string? customDataPath = null)
    {
        HeadlessPlatformResolver.Initialize();
        HeadlessPlatformResolver.EnsureAssetsPath();

        options ??= new ServerWorldOptions
        {
            Seed = "424242",
            WorldName = "PharosAtlasWorld",
            PlayStyle = "creativebuilding",
            WorldType = "superflat"
        };

        bool ownsDataPath = string.IsNullOrEmpty(customDataPath);
        string dataPath = customDataPath ?? Path.Combine(Path.GetTempPath(), "pharos-atlas-" + Guid.NewGuid().ToString("N")[..8]);

        GamePaths.DataPath = dataPath;
        GamePaths.EnsurePathsExist();

        ServerProgramArgs progArgs = new()
        {
            DataPath = dataPath
        };
        ServerMain.Logger = (Logger)new ServerLogger(progArgs);
        TyronThreadPool.Inst.Logger = ServerMain.Logger;
        Lang.PreLoad((ILogger)(object)ServerMain.Logger, GamePaths.AssetsPath, "en");

        DummyNetwork tcpNetwork = new();
        tcpNetwork.Start();

        DummyNetwork udpNetwork = new();
        udpNetwork.Start();

        DummyTcpNetServer dummyTcpServer = new();
        dummyTcpServer.SetNetwork(tcpNetwork);

        DummyUdpNetServer dummyUdpServer = new();
        dummyUdpServer.SetNetwork(udpNetwork);

        string saveLocation = options.SaveFileLocation ?? Path.Combine(dataPath, "Saves", options.WorldName + ".vcdbs");

        StartServerArgs startArgs = new()
        {
            Seed = options.Seed,
            WorldName = options.WorldName,
            SaveFileLocation = saveLocation,
            AllowCreativeMode = true,
            PlayStyle = options.PlayStyle,
            PlayStyleLangCode = options.PlayStyle,
            WorldType = options.WorldType,
            WorldConfiguration = JsonObject.FromJson("{}"),
            Language = "en",
            IsNew = true
        };

        ModSafetyCheck.Disable();

        ServerMain server = new(startArgs, new[] { "--dataPath", dataPath }, progArgs, isDedicatedServer: false);
        server.exitState = new GameExitState();
        server.MainSockets[0] = dummyTcpServer;
        server.UdpSockets[0] = dummyUdpServer;

        server.PreLaunch();
        server.Launch();

        try
        {
            MethodInfo? waitMethod = typeof(ServerMain).GetMethod("WaitOnBuildServerAssetsPacket", BindingFlags.Instance | BindingFlags.NonPublic);
            waitMethod?.Invoke(server, null);
        }
        catch
        {
            // Best effort wait
        }

        return new AtlasServerHost(server, tcpNetwork, udpNetwork, options, dataPath, ownsDataPath);
    }

    /// <summary>
    /// Advances the server by one tick.
    /// </summary>
    public void Tick()
    {
        if (_disposed) return;
        Server.Process();
    }

    /// <summary>
    /// Advances the server by N ticks.
    /// </summary>
    public void Ticks(int count)
    {
        if (_disposed) return;
        for (int i = 0; i < count; i++)
        {
            Server.Process();
        }
    }

    /// <summary>
    /// Gracefully stops the server and cleans up resources.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var logger = ServerMain.Logger;

        try
        {
            MethodInfo? waitMethod = typeof(ServerMain).GetMethod("WaitOnBuildServerAssetsPacket", BindingFlags.Instance | BindingFlags.NonPublic);
            waitMethod?.Invoke(Server, null);
        }
        catch
        {
            // Best effort wait
        }

        try
        {
            if (!Server.stopped)
            {
                Server.Stop("Pharos host teardown", EnumExitMode.SoftExit);
            }
        }
        catch
        {
            // Ignore server stop failures during teardown
        }

        ServerThreadPoolDrain stopThreadPoolDrain = new(Server, logger);
        if (!stopThreadPoolDrain.WaitForQuietPeriod()) stopThreadPoolDrain.LogTimeout(logger, "after Stop");

        ServerThreadPoolDrain.TryInstallBeforeThreadPoolDisposal(Server, logger);

        try
        {
            Server.Dispose();
        }
        catch
        {
            // Ignore server dispose failures during teardown
        }

        ServerThreadPoolDrain disposeThreadPoolDrain = new(Server, logger);
        if (!disposeThreadPoolDrain.WaitForQuietPeriod()) disposeThreadPoolDrain.LogTimeout(logger, "after Server.Dispose");

        if (_ownsDataPath && Directory.Exists(DataPath))
        {
            try
            {
                Directory.Delete(DataPath, recursive: true);
            }
            catch
            {
                // Ignore scratch cleanup failures during teardown
            }
        }
    }
}
