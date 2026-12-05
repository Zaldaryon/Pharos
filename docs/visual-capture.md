# Visual capture

Client scenarios can capture deterministic frame sequences, ask Vintage Story to save a screenshot,
exercise its video recorder, and play a camera path through the vanilla cinematic camera.
The screenshot, video and camera systems require an engine-mode client, such as
`ClientServerScenarioBase`. Frame sequences also work with fixture-mode clients when those clients
render frames.

## Frame sequences

`RecordFrames` subscribes to completed deterministic frames. `every` selects each Nth frame after
recording starts; `max` limits the count. Captures stop when their shared pixel buffers reach 128 MiB.
`Frame(i)` uses a zero-based capture index and returns a detached snapshot.

```csharp
using var recording = Client.RecordFrames(every: 2, max: 120);
await Session.Blocks.UseAsync(pos);
await Session.StepFramesAsync(120);

PharosAssert.MatchesGolden(recording.Frame(30), "portal-halfway");
```

When a scenario fails, Pharos writes its recordings as APNG artifacts. If `ffmpeg` is on `PATH`, it
also attempts an MP4. A report embeds the first APNG up to 4 MB and links all APNG and MP4 files.
Call `Keep()` to save the recording on a passing test as well:

```csharp
using var recording = Client.RecordFrames(max: 120).Keep();
```

The recorder listens to the same deterministic frame controller used by session replay. Starting a
`Client.Replay` while a recorder is active captures the replayed frames without additional wiring.

## Screenshots and video

`Client.Screenshots.TakeAsync(scale)` presses the registered `screenshot` hotkey, runs the game's
render stages, and returns the file path reported by `SystemScreenshot`. It temporarily applies
`scale` through `ClientSettings.ScaleScreenshot` and restores the prior setting. To keep this test
operation deterministic, it clears the vanilla hotkey's one-second wall-clock throttle for the
scoped capture; `SystemScreenshot` still writes the file and sets its next deadline normally. With
`scale: true`, vanilla captures from the primary framebuffer, then resizes the saved PNG to the
window dimensions.

```csharp
string screenshot = await Client.Screenshots.TakeAsync(scale: true);
Assert.True(File.Exists(screenshot));
```

`Client.VideoRecorder.RecordAsync(frames)` starts and stops `SystemVideoRecorder` through its
`vrec` command. During this call only, Pharos substitutes an in-memory `IAviWriter` that captures
the rendered frames. The call needs no `ffmpeg`, creates no AVI, accepts 1–300 frames, and rejects
requests that would exceed the same 128 MiB pixel budget.

## Camera paths

`CameraPathDriver.Save` writes a version 1 JSON file with a `points` array. Every point has `x`, `y`,
`z`, `pitch`, `yaw` and `roll` values; positions use world units and angles use radians. Vanilla
stores camera positions as single-precision floats, so very large world coordinates have the
precision of that float representation. `Load` also accepts the comma-separated text copied by the
game's `.cam save` command. The Vintage Story 1.22.7
camera system has `.cam save` and `.cam load`; it has no `.cam export` command or JSON format.

The player must be in Creative or Spectator mode. `PlayAsync` loads the points into
`SystemCinematicCamera`, starts the vanilla path, advances every segment through deterministic
frames, and renders each exact endpoint before calling `atPoint`. It includes point zero in the
callback. `framesPerPoint` counts movement frames for each segment, with at most 3,600 movement
frames in one path; the additional endpoint render keeps the saved golden aligned with the path point.

```csharp
await Client.CameraPath.Load("paths/village.json").PlayAsync(
    framesPerPoint: 30,
    atPoint: (index, frame) =>
    {
        PharosAssert.MatchesGolden(frame, $"village-{index}");
        return Task.CompletedTask;
    });
```

The path player stops the vanilla camera and restores the prior camera/player state when playback
finishes or the callback fails. It rejects playback when another cinematic camera is already active.
