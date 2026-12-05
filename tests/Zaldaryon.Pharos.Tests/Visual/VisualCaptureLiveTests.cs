using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using Xunit;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.Visual;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Visual;

[Collection("Sequential")]
public sealed class VisualCaptureLiveTests : ClientServerScenarioBase
{
    private static readonly BindingFlags s_privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo s_teleportBack = typeof(SystemCinematicCamera).GetField("teleportBack", s_privateInstance)!;
    private static readonly FieldInfo s_pendingScreenshot = typeof(SystemScreenshot).GetField("takeScreenshot", s_privateInstance)!;
    private static readonly FieldInfo s_usePrimaryFramebuffer = typeof(SystemScreenshot).GetField("usePrimaryFramebuffer", s_privateInstance)!;
    private static readonly FieldInfo s_cameraLive = typeof(SystemCinematicCamera).GetField("cameraLive", s_privateInstance)!;
    private static readonly FieldInfo s_cameraAngleMode = typeof(SystemCinematicCamera).GetField("camAngleMode", s_privateInstance)!;
    private static readonly FieldInfo s_cameraPoints = typeof(SystemCinematicCamera).GetField("cameraPoints", s_privateInstance)!;
    private static readonly FieldInfo s_cameraPointsCount = typeof(SystemCinematicCamera).GetField("cameraPointsCount", s_privateInstance)!;
    private static readonly FieldInfo s_closedPath = typeof(SystemCinematicCamera).GetField("closedPath", s_privateInstance)!;
    private static readonly FieldInfo s_origin = typeof(SystemCinematicCamera).GetField("origin", s_privateInstance)!;
    private static readonly FieldInfo s_cameraPathModel = typeof(SystemCinematicCamera).GetField("cameraPathModel", s_privateInstance)!;
    private static readonly FieldInfo s_cameraPathModelRef = typeof(SystemCinematicCamera).GetField("cameraPathModelRef", s_privateInstance)!;
    private static readonly FieldInfo s_currentPoint = typeof(SystemCinematicCamera).GetField("currentPoint", s_privateInstance)!;
    private static readonly FieldInfo s_currentLoop = typeof(SystemCinematicCamera).GetField("currentLoop", s_privateInstance)!;
    private static readonly FieldInfo s_currentLength = typeof(SystemCinematicCamera).GetField("currentLengthTraveled", s_privateInstance)!;
    private static readonly FieldInfo s_totalDistance = typeof(SystemCinematicCamera).GetField("totalDistance", s_privateInstance)!;
    private static readonly FieldInfo s_totalTime = typeof(SystemCinematicCamera).GetField("totalTime", s_privateInstance)!;

    [ClientServerScenario(TimeoutMs = 600_000)]
    public async Task FrameRecording_CapturesTheRequestedCompletedFrames()
    {
        var client = Client!;
        using var recording = client.RecordFrames(every: 2, max: 3);
        await Session!.StepFramesAsync(8);

        Assert.Equal(3, recording.FrameCount);
        Assert.Equal(client.Platform.WindowSize.Width, recording.Frame(0).Width);
        Assert.Equal(client.Platform.WindowSize.Height, recording.Frame(0).Height);
    }

    [ClientServerScenario(TimeoutMs = 600_000)]
    public async Task ScreenshotHotkey_SavesTheVanillaScreenshot()
    {
        var client = Client!;
        bool previousScale = client.RunOnClientThread(() => ClientSettings.ScaleScreenshot);
        float previousSsaa = client.RunOnClientThread(() => ClientSettings.SSAA);
        string? unscaledPath = null;
        string? scaledPath = null;
        try
        {
            unscaledPath = await client.Screenshots.TakeAsync(scale: false);
            Assert.True(File.Exists(unscaledPath), $"SystemScreenshot returned a missing file: {unscaledPath}");
            Assert.Equal(new[] { client.Platform.WindowSize.Width, client.Platform.WindowSize.Height }, PngDimensions(unscaledPath));
            Assert.Equal(previousScale, client.RunOnClientThread(() => ClientSettings.ScaleScreenshot));

            const float scaledSsaa = 1.25f;
            client.RunOnClientThread(() =>
            {
                ClientSettings.SSAA = scaledSsaa;
                client.Platform.RebuildFrameBuffers();
            });
            var primaryFramebuffer = client.RunOnClientThread(() =>
            {
                var framebuffer = client.Platform.FrameBuffers[0];
                return (ClientSettings.SSAA, framebuffer.Width, framebuffer.Height);
            });
            Assert.Equal(scaledSsaa, primaryFramebuffer.SSAA);
            Assert.Equal((int)(client.Platform.WindowSize.Width * scaledSsaa), primaryFramebuffer.Width);
            Assert.Equal((int)(client.Platform.WindowSize.Height * scaledSsaa), primaryFramebuffer.Height);
            scaledPath = await client.Screenshots.TakeAsync(scale: true);
            Assert.True(File.Exists(scaledPath), $"SystemScreenshot returned a missing scaled file: {scaledPath}");
            bool usedPrimaryFramebuffer = client.RunOnClientThread(() =>
            {
                var system = client.Client.clientSystems!.OfType<SystemScreenshot>().Single();
                return (bool)s_usePrimaryFramebuffer.GetValue(system)!;
            });
            Assert.True(usedPrimaryFramebuffer, "The vanilla screenshot hotkey did not select the primary framebuffer for a scaled capture.");
            // Vanilla reads the primary framebuffer, then ScaleScreenshot downsamples the PNG
            // to the window size in ClientNative.Screenshot. The mode check above proves the
            // high-resolution framebuffer was selected before that final resize.
            Assert.Equal(new[] { client.Platform.WindowSize.Width, client.Platform.WindowSize.Height }, PngDimensions(scaledPath));
            Assert.Equal(previousScale, client.RunOnClientThread(() => ClientSettings.ScaleScreenshot));
            Assert.False(client.RunOnClientThread(() =>
            {
                var system = client.Client.clientSystems!.OfType<SystemScreenshot>().Single();
                return (bool)s_pendingScreenshot.GetValue(system)!;
            }));
        }
        finally
        {
            client.RunOnClientThread(() =>
            {
                ClientSettings.SSAA = previousSsaa;
                client.Platform.RebuildFrameBuffers();
            });
            if (unscaledPath != null && File.Exists(unscaledPath)) File.Delete(unscaledPath);
            if (scaledPath != null && File.Exists(scaledPath)) File.Delete(scaledPath);
        }
    }

    [ClientServerScenario(TimeoutMs = 600_000)]
    public async Task VideoRecorder_UsesTheVanillaSystemWithTheInMemoryWriter()
    {
        var client = Client!;
        (float rate, string? target, bool firstFrameDone, float writeAccum, string? fileName, float deltaTimeLimiter) before = client.RunOnClientThread(() =>
        {
            var system = client.Client.clientSystems!.OfType<Vintagestory.Client.NoObf.SystemVideoRecorder>().Single();
            return (ClientSettings.RecordingFrameRate, ClientSettings.VideoFileTarget, system.firstFrameDone,
                system.writeAccum, system.videoFileName, client.Client.DeltaTimeLimiter);
        });

        (float MouseYaw, double CameraYaw) previousView = client.RunOnClientThread(() =>
            (client.Client.mouseYaw, client.Client.MainCamera.Yaw));
        EventHandler<FrameCompletedEventArgs> rotateView = (_, _) =>
            client.Client.mouseYaw += MathF.PI / 3f;
        client.FrameController.OnFrameCompleted += rotateView;
        VideoRecordingResult result;
        try
        {
            result = await client.VideoRecorder.RecordAsync(frames: 3);
        }
        finally
        {
            client.FrameController.OnFrameCompleted -= rotateView;
            client.RunOnClientThread(() =>
            {
                client.Client.mouseYaw = previousView.MouseYaw;
                client.Client.MainCamera.Yaw = previousView.CameraYaw;
            });
        }

        Assert.Equal(3, result.Frames.Count);
        Assert.All(result.Frames, frame =>
        {
            Assert.Equal(result.Width, frame.Width);
            Assert.Equal(result.Height, frame.Height);
        });
        var after = client.RunOnClientThread(() =>
        {
            var system = client.Client.clientSystems!.OfType<Vintagestory.Client.NoObf.SystemVideoRecorder>().Single();
            return (ClientSettings.RecordingFrameRate, ClientSettings.VideoFileTarget, system.firstFrameDone,
                system.writeAccum, system.videoFileName, client.Client.DeltaTimeLimiter, system.Recording);
        });
        Assert.Equal(before.rate, after.RecordingFrameRate);
        Assert.Equal(before.target, after.VideoFileTarget);
        Assert.Equal(before.firstFrameDone, after.firstFrameDone);
        Assert.Equal(before.writeAccum, after.writeAccum);
        Assert.Equal(before.fileName, after.videoFileName);
        Assert.Equal(before.deltaTimeLimiter, after.DeltaTimeLimiter);
        Assert.False(after.Recording);
        Assert.NotSame(result.Frames[0].RawRgba, result.Frames[1].RawRgba);
        Assert.True(result.Frames.Skip(1).Any(frame => !frame.RawRgba.AsSpan().SequenceEqual(result.Frames[0].RawRgba)),
            "The vanilla video recorder should capture the camera changes across recorded frames.");
    }

    [ClientServerScenario(TimeoutMs = 600_000)]
    public async Task CameraPath_RendersJsonAndVanillaSavedPointsThroughTheVanillaCamera()
    {
        var client = Client!;
        (double x, double y, double z, float pitch, float yaw, float roll, bool cameraControl, bool updateCameraPos) = client.RunOnClientThread(() =>
        {
            var pos = client.Client.EntityPlayer.Pos;
            return (pos.X, pos.Y, pos.Z, pos.Pitch, pos.Yaw, pos.Roll,
                client.Client.AllowCameraControl, client.Client.MainCamera.UpdateCameraPos);
        });
        (bool overlays, float deltaTimeLimiter, double cameraYaw, double cameraPitch, double cameraRoll,
            double cameraSourceX, double cameraSourceY, double cameraSourceZ, float mouseYaw, float mousePitch,
            bool teleportBack, bool cameraLive, object? angleMode) stateBefore = client.RunOnClientThread(() =>
        {
            var system = client.Client.clientSystems!.OfType<SystemCinematicCamera>().Single();
            var camera = client.Client.MainCamera;
            return (client.Client.ShouldRender2DOverlays, client.Client.DeltaTimeLimiter, camera.Yaw, camera.Pitch, camera.Roll,
                camera.CamSourcePosition.X, camera.CamSourcePosition.Y, camera.CamSourcePosition.Z,
                client.Client.mouseYaw, client.Client.mousePitch,
                (bool)s_teleportBack.GetValue(system)!, (bool)s_cameraLive.GetValue(system)!, s_cameraAngleMode.GetValue(system));
        });
        (Array points, int count, object? model, object? modelRef, object? origin, bool closedPath,
            int currentPoint, int currentLoop, double currentLength, double totalDistance, double totalTime) pathBefore = client.RunOnClientThread(() =>
        {
            var system = client.Client.clientSystems!.OfType<SystemCinematicCamera>().Single();
            Array points = (Array)s_cameraPoints.GetValue(system)!;
            return (Points: (Array)points.Clone(), PointsCount: (int)s_cameraPointsCount.GetValue(system)!,
                s_cameraPathModel.GetValue(system), s_cameraPathModelRef.GetValue(system), s_origin.GetValue(system),
                ClosedPath: (bool)s_closedPath.GetValue(system)!,
                CurrentPoint: (int)s_currentPoint.GetValue(system)!, CurrentLoop: (int)s_currentLoop.GetValue(system)!,
                CurrentLength: (double)s_currentLength.GetValue(system)!, TotalDistance: (double)s_totalDistance.GetValue(system)!,
                TotalTime: (double)s_totalTime.GetValue(system)!);
        });
        string path = Path.Combine(Path.GetTempPath(), "pharos-camera-path-" + Guid.NewGuid().ToString("N") + ".json");
        string previousClipboard = client.RunOnClientThread(() => client.Platform.XPlatInterface.GetClipboardText());
        const float expectedPitch = 0.31f;
        const float expectedYaw = 1.17f;
        const float expectedRoll = 0.23f;
        CameraPathPoint[] expectedPoints =
        [
            new CameraPathPoint(x, y, z, expectedPitch, expectedYaw, expectedRoll),
            new CameraPathPoint(x + 2, y, z, expectedPitch, expectedYaw, expectedRoll),
        ];
        List<int> points = [];
        try
        {
            client.CameraPath.Save(path, expectedPoints);
            await client.CameraPath.Load(path).PlayAsync(2, async (index, frame) =>
            {
                points.Add(index);
                Assert.Equal(client.Platform.WindowSize.Width, frame.Width);
                Assert.Equal(client.Platform.WindowSize.Height, frame.Height);
                if (index == 0)
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                        await client.CameraPath.Load(path).PlayAsync(2));
                }
                CameraPathPoint expected = expectedPoints[index];
                var pose = client.RunOnClientThread(() =>
                {
                    var camera = client.Client.MainCamera;
                    var playerPose = client.Client.EntityPlayer.Pos;
                    return (X: camera.CamSourcePosition.X, Y: camera.CamSourcePosition.Y, Z: camera.CamSourcePosition.Z,
                        Pitch: camera.Pitch, Yaw: camera.Yaw, Roll: camera.Roll,
                        PlayerPitch: playerPose.Pitch, PlayerYaw: playerPose.Yaw, PlayerRoll: playerPose.Roll,
                        MousePitch: client.Client.mousePitch, MouseYaw: client.Client.mouseYaw);
                });
                Assert.InRange(Math.Abs(pose.X - expected.X), 0, CameraCoordinateTolerance(expected.X));
                Assert.InRange(Math.Abs(pose.Y - expected.Y), 0, CameraCoordinateTolerance(expected.Y));
                Assert.InRange(Math.Abs(pose.Z - expected.Z), 0, CameraCoordinateTolerance(expected.Z));
                Assert.InRange(Math.Abs(pose.Pitch - expected.Pitch), 0, 0.0011);
                Assert.True(Math.Abs(pose.Yaw - expected.Yaw) <= 0.0011,
                    $"Camera point {index} yaw differs: expected {expected.Yaw:R}, got {pose.Yaw:R}; player={pose.PlayerYaw:R}, mouse={pose.MouseYaw:R}, camera pitch={pose.Pitch:R}/{pose.MousePitch:R}, player pitch={pose.PlayerPitch:R}.");
                Assert.True(Math.Abs(pose.Roll - expected.Roll) <= 0.0011,
                    $"Camera point {index} roll differs: expected {expected.Roll:R}, got {pose.Roll:R}, player={pose.PlayerRoll:R}.");
            });
            Assert.Equal(new[] { 0, 1 }, points);

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await client.CameraPath.Load(path).PlayAsync(2, (_, _) => throw new InvalidOperationException("stop at first camera point")));

            await client.Commands.ExecuteSuccessAsync("cam load " + VanillaCameraSaveText(expectedPoints), maxFrames: 0);
            await client.Commands.ExecuteSuccessAsync("cam save", maxFrames: 0);
            string savedVanillaText = client.RunOnClientThread(() => client.Platform.XPlatInterface.GetClipboardText());
            Assert.StartsWith("1,", savedVanillaText);
            File.WriteAllText(path, savedVanillaText);
            CameraPath vanillaPath = client.CameraPath.Load(path);
            Assert.Equal(expectedPoints.Length, vanillaPath.Points.Count);
            for (int i = 0; i < expectedPoints.Length; i++)
            {
                CameraPathPoint expected = expectedPoints[i];
                CameraPathPoint exported = vanillaPath.Points[i];
                Assert.InRange(Math.Abs(exported.X - expected.X), 0, CameraCoordinateTolerance(expected.X));
                Assert.InRange(Math.Abs(exported.Y - expected.Y), 0, CameraCoordinateTolerance(expected.Y));
                Assert.InRange(Math.Abs(exported.Z - expected.Z), 0, CameraCoordinateTolerance(expected.Z));
                Assert.InRange(Math.Abs(exported.Pitch - expected.Pitch), 0, 0.0011);
                Assert.InRange(Math.Abs(exported.Yaw - expected.Yaw), 0, 0.0011);
                Assert.InRange(Math.Abs(exported.Roll - expected.Roll), 0, 0.0011);
            }
            List<int> vanillaPointIndices = [];
            await vanillaPath.PlayAsync(2, (index, _) =>
            {
                vanillaPointIndices.Add(index);
                CameraPathPoint expected = vanillaPath.Points[index];
                var pose = client.RunOnClientThread(() =>
                {
                    var camera = client.Client.MainCamera;
                    return (camera.Pitch, camera.Yaw, camera.Roll);
                });
                Assert.InRange(Math.Abs(pose.Pitch - expected.Pitch), 0, 0.0011);
                Assert.InRange(Math.Abs(pose.Yaw - expected.Yaw), 0, 0.0011);
                Assert.InRange(Math.Abs(pose.Roll - expected.Roll), 0, 0.0011);
                return Task.CompletedTask;
            });
            Assert.Equal(new[] { 0, 1 }, vanillaPointIndices);
        }
        finally
        {
            client.RunOnClientThread(() =>
            {
                client.Platform.XPlatInterface.SetClipboardText(previousClipboard);
                var system = client.Client.clientSystems!.OfType<SystemCinematicCamera>().Single();
                Array cameraPoints = (Array)s_cameraPoints.GetValue(system)!;
                Array.Copy(pathBefore.points, cameraPoints, pathBefore.points.Length);
                s_cameraPointsCount.SetValue(system, pathBefore.count);
                s_closedPath.SetValue(system, pathBefore.closedPath);
                s_origin.SetValue(system, pathBefore.origin);
                s_cameraPathModel.SetValue(system, pathBefore.model);
                s_cameraPathModelRef.SetValue(system, pathBefore.modelRef);
                s_currentPoint.SetValue(system, pathBefore.currentPoint);
                s_currentLoop.SetValue(system, pathBefore.currentLoop);
                s_currentLength.SetValue(system, pathBefore.currentLength);
                s_totalDistance.SetValue(system, pathBefore.totalDistance);
                s_totalTime.SetValue(system, pathBefore.totalTime);
            });
            if (File.Exists(path)) File.Delete(path);
        }

        var restored = client.RunOnClientThread(() =>
        {
            var pos = client.Client.EntityPlayer.Pos;
            return (pos.X, pos.Y, pos.Z, pos.Pitch, pos.Yaw, pos.Roll,
                client.Client.AllowCameraControl, client.Client.MainCamera.UpdateCameraPos);
        });
        Assert.Equal((x, y, z, pitch, yaw, roll, cameraControl, updateCameraPos), restored);
        var restoredState = client.RunOnClientThread(() =>
        {
            var system = client.Client.clientSystems!.OfType<SystemCinematicCamera>().Single();
            var camera = client.Client.MainCamera;
            return (client.Client.ShouldRender2DOverlays, client.Client.DeltaTimeLimiter, camera.Yaw, camera.Pitch, camera.Roll,
                camera.CamSourcePosition.X, camera.CamSourcePosition.Y, camera.CamSourcePosition.Z,
                client.Client.mouseYaw, client.Client.mousePitch,
                (bool)s_teleportBack.GetValue(system)!, (bool)s_cameraLive.GetValue(system)!, s_cameraAngleMode.GetValue(system));
        });
        Assert.Equal(stateBefore.overlays, restoredState.ShouldRender2DOverlays);
        Assert.Equal(stateBefore.deltaTimeLimiter, restoredState.DeltaTimeLimiter);
        Assert.Equal(stateBefore.cameraYaw, restoredState.Item3);
        Assert.Equal(stateBefore.cameraPitch, restoredState.Item4);
        Assert.Equal(stateBefore.cameraRoll, restoredState.Item5);
        Assert.Equal((stateBefore.cameraSourceX, stateBefore.cameraSourceY, stateBefore.cameraSourceZ),
            (restoredState.Item6, restoredState.Item7, restoredState.Item8));
        Assert.Equal(stateBefore.mouseYaw, restoredState.Item9);
        Assert.Equal(stateBefore.mousePitch, restoredState.Item10);
        Assert.Equal(stateBefore.teleportBack, restoredState.Item11);
        Assert.Equal(stateBefore.cameraLive, restoredState.Item12);
        Assert.Equal(stateBefore.angleMode, restoredState.Item13);
        var restoredPath = client.RunOnClientThread(() =>
        {
            var system = client.Client.clientSystems!.OfType<SystemCinematicCamera>().Single();
            return (Points: (Array)s_cameraPoints.GetValue(system)!, PointsCount: (int)s_cameraPointsCount.GetValue(system)!,
                s_cameraPathModel.GetValue(system), s_cameraPathModelRef.GetValue(system), s_origin.GetValue(system),
                ClosedPath: (bool)s_closedPath.GetValue(system)!,
                CurrentPoint: (int)s_currentPoint.GetValue(system)!, CurrentLoop: (int)s_currentLoop.GetValue(system)!,
                CurrentLength: (double)s_currentLength.GetValue(system)!, TotalDistance: (double)s_totalDistance.GetValue(system)!,
                TotalTime: (double)s_totalTime.GetValue(system)!);
        });
        Assert.Equal(pathBefore.count, restoredPath.Item2);
        for (int i = 0; i < pathBefore.points.Length; i++)
            Assert.Same(pathBefore.points.GetValue(i), restoredPath.Item1.GetValue(i));
        Assert.Same(pathBefore.model, restoredPath.Item3);
        Assert.Same(pathBefore.modelRef, restoredPath.Item4);
        Assert.Same(pathBefore.origin, restoredPath.Item5);
        Assert.Equal(pathBefore.closedPath, restoredPath.Item6);
        Assert.Equal(pathBefore.currentPoint, restoredPath.CurrentPoint);
        Assert.Equal(pathBefore.currentLoop, restoredPath.CurrentLoop);
        Assert.Equal(pathBefore.currentLength, restoredPath.CurrentLength);
        Assert.Equal(pathBefore.totalDistance, restoredPath.TotalDistance);
        Assert.Equal(pathBefore.totalTime, restoredPath.TotalTime);
    }

    private static int[] PngDimensions(string path)
    {
        byte[] header = new byte[24];
        using FileStream stream = File.OpenRead(path);
        stream.ReadExactly(header);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, header[..8]);
        return [
            checked((int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16, 4))),
            checked((int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20, 4)))
        ];
    }

    private static string VanillaCameraSaveText(IEnumerable<CameraPathPoint> points)
    {
        List<string> values = ["1"];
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

    private static double CameraCoordinateTolerance(double coordinate)
    {
        float encoded = (float)coordinate;
        double floatStep = Math.Abs(MathF.BitIncrement(encoded) - encoded);
        return 0.011 + floatStep;
    }
}
