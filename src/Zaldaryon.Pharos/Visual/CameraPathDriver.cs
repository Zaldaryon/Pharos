using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.Visual;

/// <summary>A camera pose in a path file. Angles use the game's radians.</summary>
public sealed record CameraPathPoint(double X, double Y, double Z, float Pitch, float Yaw, float Roll);

/// <summary>The portable JSON camera path format understood by <see cref="CameraPathDriver.Load"/>.</summary>
public sealed record CameraPathDocument(int Version, IReadOnlyList<CameraPathPoint> Points);

/// <summary>Loads exported game camera points and plays them through Vintage Story's cinematic camera.</summary>
public sealed class CameraPathDriver
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.Strict,
    };
    private readonly HeadlessClient _client;
    private readonly SemaphoreSlim _playbackGate = new(1, 1);

    internal CameraPathDriver(HeadlessClient client) => _client = client;

    /// <summary>
    /// Loads a JSON camera path, or the comma-separated point text copied by the game's
    /// <c>.cam save</c> command. JSON uses version 1 with a <c>points</c> array containing
    /// x, y, z, pitch, yaw and roll fields.
    /// </summary>
    [TimeDomain(TimeDomain.Ticks)]
    public CameraPath Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string contents = File.ReadAllText(path);
        CameraPathDocument document = ParseDocument(contents);
        Validate(document);
        return new CameraPath(this, _client, document);
    }

    internal static CameraPathDocument ParseDocument(string contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return contents.TrimStart().StartsWith('{')
            ? JsonSerializer.Deserialize<CameraPathDocument>(contents, s_json)
                ?? throw new InvalidDataException("Camera path JSON is empty.")
            : ParseVanillaText(contents);
    }

    /// <summary>Writes a camera path in Pharos's versioned JSON format.</summary>
    [TimeDomain(TimeDomain.Ticks)]
    public void Save(string path, IEnumerable<CameraPathPoint> points)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(points);
        CameraPathPoint[] detached = points.ToArray();
        CameraPathDocument document = new(1, detached);
        Validate(document);
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, JsonSerializer.Serialize(document, s_json));
    }

    internal static CameraPathDocument ParseVanillaText(string text)
    {
        string[] values = text.Trim().Split(',', StringSplitOptions.TrimEntries);
        // The vanilla loader ignores a final empty segment, so accept saved text that retains a
        // trailing separator as well as the current save format without one.
        if (values.Length > 0 && values[^1].Length == 0)
            values = values[..^1];
        if (values.Length < 13 || !int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int version) || version != 1 || (values.Length - 1) % 6 != 0)
            throw new InvalidDataException("Camera points must be .cam save text: '1,x,y,z,pitch,yaw,roll,...'.");
        if (values.Any(string.IsNullOrEmpty))
            throw new InvalidDataException("Camera point coordinates and angles cannot be empty.");

        List<CameraPathPoint> points = new((values.Length - 1) / 6);
        for (int i = 1; i < values.Length; i += 6)
        {
            int x = ParseCoordinate(values[i], i);
            int y = ParseCoordinate(values[i + 1], i + 1);
            int z = ParseCoordinate(values[i + 2], i + 2);
            int pitch = ParseCoordinate(values[i + 3], i + 3);
            int yaw = ParseCoordinate(values[i + 4], i + 4);
            int roll = ParseCoordinate(values[i + 5], i + 5);
            points.Add(new CameraPathPoint(x / 100d, y / 100d, z / 100d, pitch / 1000f, yaw / 1000f, roll / 1000f));
        }
        return new CameraPathDocument(1, points);
    }

    private static int ParseCoordinate(string value, int index) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int coordinate)
            ? coordinate
            : throw new InvalidDataException($"Camera path value {index} is not a valid integer coordinate or angle.");

    internal static void Validate(CameraPathDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Version != 1) throw new InvalidDataException($"Unsupported camera path version {document.Version}; expected 1.");
        if (document.Points == null || document.Points.Count is < 2 or > 256)
            throw new InvalidDataException("A camera path must contain between 2 and 256 points.");
        for (int i = 0; i < document.Points.Count; i++)
        {
            CameraPathPoint point = document.Points[i] ?? throw new InvalidDataException($"Camera path point {i} is null.");
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z) ||
                !float.IsFinite(point.Pitch) || !float.IsFinite(point.Yaw) || !float.IsFinite(point.Roll))
                throw new InvalidDataException($"Camera path point {i} contains a non-finite coordinate or angle.");
            if (point.X is < int.MinValue / 100d or > int.MaxValue / 100d ||
                point.Y is < int.MinValue / 100d or > int.MaxValue / 100d ||
                point.Z is < int.MinValue / 100d or > int.MaxValue / 100d ||
                point.Pitch is < int.MinValue / 1000f or > int.MaxValue / 1000f ||
                point.Yaw is < int.MinValue / 1000f or > int.MaxValue / 1000f ||
                point.Roll is < int.MinValue / 1000f or > int.MaxValue / 1000f)
                throw new InvalidDataException($"Camera path point {i} cannot be represented by the game's .cam point encoding.");
        }
    }

    internal SystemCinematicCamera RequireSystem() =>
        _client.RunOnClientThread(() => _client.Client.clientSystems?.OfType<SystemCinematicCamera>().FirstOrDefault()
            ?? throw new InvalidOperationException("Vintage Story did not load its SystemCinematicCamera for this client."));

    internal SemaphoreSlim PlaybackGate => _playbackGate;
}

/// <summary>A parsed path that can be loaded into the game's cinematic camera and played by deterministic frames.</summary>
public sealed class CameraPath
{
    private static readonly BindingFlags s_members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo s_cameraLive = RequiredField("cameraLive");
    private static readonly FieldInfo s_currentPoint = RequiredField("currentPoint");
    private static readonly FieldInfo s_currentLoop = RequiredField("currentLoop");
    private static readonly FieldInfo s_currentLength = RequiredField("currentLengthTraveled");
    private static readonly FieldInfo s_totalDistance = RequiredField("totalDistance");
    private static readonly FieldInfo s_totalTime = RequiredField("totalTime");
    private static readonly FieldInfo s_segmentPoints = RequiredField("points");
    private static readonly FieldInfo s_cameraPoints = RequiredField("cameraPoints");
    private static readonly FieldInfo s_cameraPointsCount = RequiredField("cameraPointsCount");
    private static readonly FieldInfo s_closedPath = RequiredField("closedPath");
    private static readonly FieldInfo s_cameraAngleMode = RequiredField("camAngleMode");
    private static readonly object s_pointAngleMode = Enum.Parse(s_cameraAngleMode.FieldType, "Point");
    private static readonly FieldInfo s_origin = RequiredField("origin");
    private static readonly FieldInfo s_cameraPathModel = RequiredField("cameraPathModel");
    private static readonly FieldInfo s_cameraPathModelRef = RequiredField("cameraPathModelRef");
    private static readonly FieldInfo s_previousWorldData = RequiredField("prevWData");
    private static readonly FieldInfo s_teleportBack = RequiredField("teleportBack");
    private static readonly MethodInfo s_precalculate = RequiredMethod("PrecalcCurrentPoint");
    private static readonly MethodInfo s_setupKeyframes = RequiredMethod("SetupCameraKeyframesForCurrentPoint");
    private static readonly MethodInfo s_stop = RequiredMethod("StopAutoCamera");
    private readonly CameraPathDriver _driver;
    private readonly HeadlessClient _client;
    private readonly CameraPathDocument _document;

    internal CameraPath(CameraPathDriver driver, HeadlessClient client, CameraPathDocument document)
    {
        _driver = driver;
        _client = client;
        _document = document;
    }

    /// <summary>Points in this path, detached from the JSON parser.</summary>
    public IReadOnlyList<CameraPathPoint> Points => _document.Points;

    /// <summary>
    /// Loads the points into <c>SystemCinematicCamera</c> and advances each segment with exactly
    /// <paramref name="framesPerPoint"/> deterministic movement frames. The callback receives
    /// each rendered endpoint, including the first point.
    /// </summary>
    public async Task PlayAsync(int framesPerPoint, System.Func<int, FramebufferSnapshot, Task>? atPoint = null, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesPerPoint);
        if (!_client.IsEngineMode)
            throw new InvalidOperationException("Vanilla cinematic camera playback requires an engine-mode client.");
        if (!await _driver.PlaybackGate.WaitAsync(0, ct).ConfigureAwait(false))
            throw new InvalidOperationException("A camera path is already playing for this client.");

        try
        {
            await PlayCoreAsync(framesPerPoint, atPoint, ct).ConfigureAwait(false);
        }
        finally
        {
            _driver.PlaybackGate.Release();
        }
    }

    private async Task PlayCoreAsync(int framesPerPoint, System.Func<int, FramebufferSnapshot, Task>? atPoint, CancellationToken ct)
    {
        if ((long)framesPerPoint * (_document.Points.Count - 1) > 3600)
            throw new ArgumentOutOfRangeException(nameof(framesPerPoint), "A camera path may advance at most 3600 deterministic movement frames.");

        SystemCinematicCamera system = _driver.RequireSystem();
        EnumGameMode mode = _client.RunOnClientThread(() =>
        {
            ClientPlayer? player = _client.Client.player;
            ClientWorldPlayerData? worldData = player == null
                ? null
                : typeof(ClientPlayer).GetField("worlddata", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(player) as ClientWorldPlayerData;
            return worldData?.CurrentGameMode ?? EnumGameMode.Survival;
        });
        if (mode is not (EnumGameMode.Creative or EnumGameMode.Spectator))
            throw new InvalidOperationException("Vintage Story's .cam path requires a Creative or Spectator player.");
        if (_client.RunOnClientThread(() => (bool)(s_cameraLive.GetValue(system) ?? false)))
            throw new InvalidOperationException("Vintage Story is already playing a cinematic camera path for this client.");

        CameraPlaybackState previous = _client.RunOnClientThread(() =>
        {
            var player = _client.Client.EntityPlayer;
            var position = player.Pos;
            var playerCameraPosition = player.CameraPos;
            var camera = _client.Client.MainCamera;
            var cameraSourcePosition = camera.CamSourcePosition;
            return new CameraPlaybackState(s_previousWorldData.GetValue(system),
                (bool)(s_teleportBack.GetValue(system) ?? false), _client.Client.AllowCameraControl,
                camera.UpdateCameraPos, _client.Client.ShouldRender2DOverlays, _client.Client.DeltaTimeLimiter,
                s_cameraAngleMode.GetValue(system), camera.Yaw, camera.Pitch, camera.Roll,
                cameraSourcePosition.X, cameraSourcePosition.Y, cameraSourcePosition.Z,
                _client.Client.mouseYaw, _client.Client.mousePitch,
                position.X, position.Y, position.Z, position.Pitch, position.Yaw, position.Roll,
                playerCameraPosition.X, playerCameraPosition.Y, playerCameraPosition.Z);
        });
        CameraSystemPathState previousPath = _client.RunOnClientThread(() =>
        {
            Array cameraPoints = (Array)s_cameraPoints.GetValue(system)!;
            return new CameraSystemPathState((Array)cameraPoints.Clone(), (int)(s_cameraPointsCount.GetValue(system) ?? 0),
                (bool)(s_closedPath.GetValue(system) ?? false), s_origin.GetValue(system),
                s_cameraPathModel.GetValue(system), s_cameraPathModelRef.GetValue(system),
                (int)(s_currentPoint.GetValue(system) ?? 0), (int)(s_currentLoop.GetValue(system) ?? 0),
                (double)(s_currentLength.GetValue(system) ?? 0d), (double)(s_totalDistance.GetValue(system) ?? 0d),
                (double)(s_totalTime.GetValue(system) ?? 0d));
        });

        string points = ToVanillaText(_document.Points);
        bool pathLoadAttempted = false;
        bool startAttempted = false;
        bool cameraStarted = false;
        using IDisposable cameraRollSync = VanillaCapturePatches.SyncCameraRoll(system,
            () => _client.Client.MainCamera.Roll = _client.Client.EntityPlayer.Pos.Roll);
        try
        {
            pathLoadAttempted = true;
            ClientCommandResult loaded = await _client.Commands.ExecuteAsync("cam load " + points, maxFrames: 0, ct).ConfigureAwait(false);
            if (!loaded.Succeeded) throw new InvalidOperationException($"SystemCinematicCamera rejected the path: {loaded}");

            startAttempted = true;
            _client.RunOnClientThread(() =>
            {
                // A path file carries explicit yaw, pitch and roll, independent of the vanilla
                // global option that can instead aim along the direction of travel.
                s_cameraAngleMode.SetValue(system, s_pointAngleMode);
                s_teleportBack.SetValue(system, true);
            });
            ClientCommandResult started = await _client.Commands.ExecuteAsync("cam play 10", maxFrames: 0, ct).ConfigureAwait(false);
            if (!started.Succeeded) throw new InvalidOperationException($"SystemCinematicCamera could not start the path: {started}");
            cameraStarted = _client.RunOnClientThread(() => (bool)(s_cameraLive.GetValue(system) ?? false));
            if (!cameraStarted)
                throw new InvalidOperationException("SystemCinematicCamera refused playback; the player or server does not allow free movement.");

            await RenderPointAsync(system, 0, 0d, atPoint, resumeCamera: true, ct: ct).ConfigureAwait(false);
            double totalDistance = _client.RunOnClientThread(() => (double)(s_totalDistance.GetValue(system) ?? 0d));
            if (!double.IsFinite(totalDistance) || totalDistance <= 0)
                throw new InvalidOperationException("SystemCinematicCamera calculated a zero-length camera path.");

            for (int point = 0; point < _document.Points.Count - 1; point++)
            {
                ct.ThrowIfCancellationRequested();
                double segmentDistance = _client.RunOnClientThread(() => GetSegmentDistance(system));
                if (!double.IsFinite(segmentDistance) || segmentDistance <= 0)
                    throw new InvalidOperationException($"Camera path segment {point} has no measurable length.");

                double deltaTime = 1d / 60d;
                double duration = totalDistance * (framesPerPoint * deltaTime) / (segmentDistance * (1d - 1e-6));
                _client.RunOnClientThread(() => s_totalTime.SetValue(system, duration));
                await _client.FramesAsync(framesPerPoint, (float)deltaTime, ct).ConfigureAwait(false);

                // Vanilla advances the cinematic pose in Done, after rendering. Snap to the exact
                // Catmull-Rom endpoint, freeze the camera, then render that pose for goldens.
                await RenderPointAsync(system, point + 1, 1d, atPoint, resumeCamera: false, ct: ct).ConfigureAwait(false);

                if (point + 1 < _document.Points.Count - 1)
                {
                    _client.RunOnClientThread(() =>
                    {
                        s_currentPoint.SetValue(system, point + 1);
                        s_currentLength.SetValue(system, 0d);
                        s_precalculate.Invoke(system, null);
                        s_setupKeyframes.Invoke(system, null);
                        s_cameraLive.SetValue(system, true);
                    });
                }
            }
        }
        finally
        {
            if (pathLoadAttempted)
            {
                try
                {
                    _client.RunOnClientThreadForCleanup(() =>
                    {
                        if (startAttempted)
                        {
                            try
                            {
                                bool liveNow = (bool)(s_cameraLive.GetValue(system) ?? false);
                                object? worldDataSnapshot = s_previousWorldData.GetValue(system);
                                bool changedWorldData = worldDataSnapshot != null && !ReferenceEquals(worldDataSnapshot, previous.WorldData);
                                if (cameraStarted || liveNow || changedWorldData) s_cameraLive.SetValue(system, true);
                                s_stop.Invoke(system, null);
                            }
                            finally
                            {
                                RestorePlaybackState(system, previous);
                            }
                        }
                    });
                }
                catch (Exception) when (_client.IsDisposed || ScenarioAbort.Current?.Token.IsCancellationRequested == true)
                {
                    // A timed-out scenario has abandoned the client and will tear down the host.
                }
                finally
                {
                    try
                    {
                        _client.RunOnClientThreadForCleanup(() => RestorePath(system, previousPath));
                    }
                    catch (Exception) when (_client.IsDisposed || ScenarioAbort.Current?.Token.IsCancellationRequested == true)
                    {
                        // A timed-out scenario has abandoned the client and will tear down the host.
                    }
                }
            }
        }
    }

    private void RestorePlaybackState(SystemCinematicCamera system, CameraPlaybackState previous)
    {
        s_cameraLive.SetValue(system, false);
        var player = _client.Client.EntityPlayer;
        player.Pos.X = previous.PlayerX;
        player.Pos.Y = previous.PlayerY;
        player.Pos.Z = previous.PlayerZ;
        player.Pos.Pitch = previous.PlayerPitch;
        player.Pos.Yaw = previous.PlayerYaw;
        player.Pos.Roll = previous.PlayerRoll;
        player.CameraPos.X = previous.PlayerCameraX;
        player.CameraPos.Y = previous.PlayerCameraY;
        player.CameraPos.Z = previous.PlayerCameraZ;

        _client.Client.mouseYaw = previous.MouseYaw;
        _client.Client.mousePitch = previous.MousePitch;
        _client.Client.AllowCameraControl = previous.CameraControl;
        _client.Client.MainCamera.UpdateCameraPos = previous.UpdateCameraPos;
        _client.Client.MainCamera.CamSourcePosition.Set(previous.CameraSourceX, previous.CameraSourceY, previous.CameraSourceZ);
        _client.Client.MainCamera.Yaw = previous.CameraYaw;
        _client.Client.MainCamera.Pitch = previous.CameraPitch;
        _client.Client.MainCamera.Roll = previous.CameraRoll;
        _client.Client.ShouldRender2DOverlays = previous.RenderOverlays;
        _client.Client.DeltaTimeLimiter = previous.DeltaTimeLimiter;
        s_teleportBack.SetValue(system, previous.TeleportBack);
        s_previousWorldData.SetValue(system, previous.WorldData);
        s_cameraAngleMode.SetValue(system, previous.CameraAngleMode);
    }

    private void RestorePath(SystemCinematicCamera system, CameraSystemPathState previous)
    {
        Array currentPoints = (Array)s_cameraPoints.GetValue(system)!;
        Array.Copy(previous.Points, currentPoints, previous.Points.Length);
        s_cameraPointsCount.SetValue(system, previous.PointsCount);
        s_closedPath.SetValue(system, previous.ClosedPath);
        s_origin.SetValue(system, previous.Origin);
        s_currentPoint.SetValue(system, previous.CurrentPoint);
        s_currentLoop.SetValue(system, previous.CurrentLoop);
        s_currentLength.SetValue(system, previous.CurrentLength);
        s_totalDistance.SetValue(system, previous.TotalDistance);
        s_totalTime.SetValue(system, previous.TotalTime);

        object? currentMeshRef = s_cameraPathModelRef.GetValue(system);
        if (currentMeshRef != null && !ReferenceEquals(currentMeshRef, previous.ModelRef))
        {
            try
            {
                _client.Platform.DeleteMesh((Vintagestory.API.Client.MeshRef)currentMeshRef);
            }
            finally
            {
                s_cameraPathModel.SetValue(system, previous.Model);
                s_cameraPathModelRef.SetValue(system, previous.ModelRef);
            }
        }
        else
        {
            s_cameraPathModel.SetValue(system, previous.Model);
            s_cameraPathModelRef.SetValue(system, previous.ModelRef);
        }
    }

    private async Task RenderPointAsync(SystemCinematicCamera system, int index, double percent,
        System.Func<int, FramebufferSnapshot, Task>? atPoint, bool resumeCamera, CancellationToken ct)
    {
        _client.RunOnClientThread(() =>
        {
            system.AdvanceTo(percent);
            _client.Client.MainCamera.Roll = _client.Client.EntityPlayer.Pos.Roll;
            s_cameraLive.SetValue(system, false);
        });
        await _client.FrameAsync(1f / 60f, ct).ConfigureAwait(false);
        if (atPoint != null) await atPoint(index, _client.CaptureFrame()).ConfigureAwait(false);
        if (resumeCamera) _client.RunOnClientThread(() => s_cameraLive.SetValue(system, true));
    }

    private static double GetSegmentDistance(SystemCinematicCamera system)
    {
        object[] segmentPoints = (object[])s_segmentPoints.GetValue(system)!;
        object current = segmentPoints[1];
        FieldInfo distance = current.GetType().GetField("distance", s_members)
            ?? throw new MissingFieldException(current.GetType().FullName, "distance");
        return Convert.ToDouble(distance.GetValue(current), CultureInfo.InvariantCulture);
    }

    private static string ToVanillaText(IReadOnlyList<CameraPathPoint> points)
    {
        List<string> values = new(1 + points.Count * 6) { "1" };
        foreach (CameraPathPoint point in points)
        {
            values.Add(((int)(point.X * 100)).ToString(CultureInfo.InvariantCulture));
            values.Add(((int)(point.Y * 100)).ToString(CultureInfo.InvariantCulture));
            values.Add(((int)(point.Z * 100)).ToString(CultureInfo.InvariantCulture));
            values.Add(((int)(point.Pitch * 1000)).ToString(CultureInfo.InvariantCulture));
            values.Add(((int)(point.Yaw * 1000)).ToString(CultureInfo.InvariantCulture));
            values.Add(((int)(point.Roll * 1000)).ToString(CultureInfo.InvariantCulture));
        }
        return string.Join(',', values);
    }

    private static FieldInfo RequiredField(string name) =>
        typeof(SystemCinematicCamera).GetField(name, s_members)
        ?? throw new MissingFieldException(typeof(SystemCinematicCamera).FullName, name);

    private static MethodInfo RequiredMethod(string name) =>
        typeof(SystemCinematicCamera).GetMethod(name, s_members)
        ?? throw new MissingMethodException(typeof(SystemCinematicCamera).FullName, name);

    private sealed record CameraSystemPathState(Array Points, int PointsCount, bool ClosedPath,
        object? Origin, object? Model, object? ModelRef, int CurrentPoint, int CurrentLoop,
        double CurrentLength, double TotalDistance, double TotalTime);

    private sealed record CameraPlaybackState(object? WorldData, bool TeleportBack, bool CameraControl,
        bool UpdateCameraPos, bool RenderOverlays, float DeltaTimeLimiter, object? CameraAngleMode,
        double CameraYaw, double CameraPitch, double CameraRoll,
        double CameraSourceX, double CameraSourceY, double CameraSourceZ,
        float MouseYaw, float MousePitch, double PlayerX, double PlayerY, double PlayerZ,
        float PlayerPitch, float PlayerYaw, float PlayerRoll,
        double PlayerCameraX, double PlayerCameraY, double PlayerCameraZ);
}
