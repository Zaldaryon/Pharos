using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.Visual;

/// <summary>A frame sequence collected by the game's own video recorder with an in-memory AVI stub.</summary>
public sealed record VideoRecordingResult(int Width, int Height, IReadOnlyList<FramebufferSnapshot> Frames);

/// <summary>Exercises Vintage Story's SystemVideoRecorder without creating an AVI or using ffmpeg.</summary>
public sealed class VideoRecorderDriver
{
    private const int MaximumFrames = 300;
    private readonly HeadlessClient _client;
    private int _active;

    internal VideoRecorderDriver(HeadlessClient client) => _client = client;

    /// <summary>
    /// Records the requested number of rendered frames through the vanilla <c>vrec</c> system.
    /// Pharos substitutes an in-memory <see cref="IAviWriter"/> for this call only.
    /// </summary>
    [TimeDomain(TimeDomain.Ticks)]
    public async Task<VideoRecordingResult> RecordAsync(int frames, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        if (frames > MaximumFrames)
            throw new ArgumentOutOfRangeException(nameof(frames), frames, $"A video recording may contain at most {MaximumFrames} frames.");
        if (!_client.IsEngineMode)
            throw new InvalidOperationException("The vanilla video recorder requires an engine-mode client.");
        if (Interlocked.Exchange(ref _active, 1) != 0)
            throw new InvalidOperationException("A video recording is already active for this client.");

        try
        {
            using IDisposable systemScope = await VanillaCapturePatches.AcquireSystemScopeAsync(ct).ConfigureAwait(false);
            long requestedBytes = checked((long)frames * _client.Platform.WindowSize.Width * _client.Platform.WindowSize.Height * 4);
            if (requestedBytes > FrameSequenceRecorder.DefaultMaxBytes)
                throw new ArgumentOutOfRangeException(nameof(frames), frames, "The requested video exceeds Pharos's 128 MiB frame memory budget.");
            StubAviWriter writer = new(_client, FrameSequenceRecorder.DefaultMaxBytes);
            (SystemVideoRecorder system, float frameRate, string? videoTarget, bool firstFrameDone,
                float writeAccum, string? videoFileName, float deltaTimeLimiter) previous = _client.RunOnClientThread(() =>
            {
                SystemVideoRecorder system = RequireRecorder();
                if (system.Recording)
                    throw new InvalidOperationException("Vintage Story is already recording a video for this client.");
                return (system, ClientSettings.RecordingFrameRate, ClientSettings.VideoFileTarget,
                    system.firstFrameDone, system.writeAccum, system.videoFileName, _client.Client.DeltaTimeLimiter);
            });
            string temporaryVideoTarget = Path.Combine(Path.GetTempPath(), "pharos-video-stub-" + Guid.NewGuid().ToString("N"));
            IDisposable patch = VanillaCapturePatches.UseAviWriter(_client.Platform, () => writer);
            try
            {
                _client.RunOnClientThread(() =>
                {
                    previous.system.firstFrameDone = false;
                    previous.system.writeAccum = 0;
                    ClientSettings.RecordingFrameRate = 60;
                    ClientSettings.VideoFileTarget = temporaryVideoTarget;
                });

                ClientCommandResult start = await _client.Commands.ExecuteAsync("vrec start", maxFrames: 0, ct).ConfigureAwait(false);
                if (!start.Succeeded)
                    throw new InvalidOperationException($"The vanilla video recorder could not start: {start}");
                if (!_client.RunOnClientThread(() => previous.system.Recording))
                    throw new InvalidOperationException($"The vanilla video recorder did not enter its recording state: {start}");

                // SystemVideoRecorder intentionally waits for its first Done stage before adding a
                // frame. At 60 fps, one warm-up frame followed by N frames produces N AVI frames.
                await _client.FramesAsync(frames + 1, 1f / 60f, ct).ConfigureAwait(false);
                return writer.Result;
            }
            finally
            {
                try
                {
                    AbortScope? abort = ScenarioAbort.Current;
                    ScenarioAbort.Enter(null);
                    try
                    {
                        await _client.Commands.ExecuteAsync("vrec stop", maxFrames: 0, CancellationToken.None).ConfigureAwait(false);
                    }
                    finally
                    {
                        ScenarioAbort.Enter(abort);
                    }
                }
                catch (Exception) when (_client.IsDisposed || ScenarioAbort.Current?.Token.IsCancellationRequested == true)
                {
                    // The test is already being torn down; do not replace its failure with cleanup.
                }
                finally
                {
                    patch.Dispose();
                    try
                    {
                        _client.RunOnClientThreadForCleanup(() =>
                        {
                            previous.system.firstFrameDone = previous.firstFrameDone;
                            previous.system.writeAccum = previous.writeAccum;
                            previous.system.videoFileName = previous.videoFileName!;
                            previous.system.Recording = false;
                            ClientSettings.RecordingFrameRate = previous.frameRate;
                            ClientSettings.VideoFileTarget = previous.videoTarget;
                            _client.Client.DeltaTimeLimiter = previous.deltaTimeLimiter;
                        });
                    }
                    catch (Exception) when (_client.IsDisposed)
                    {
                        // The client's systems no longer exist; restore the process-wide settings.
                        ClientSettings.RecordingFrameRate = previous.frameRate;
                        ClientSettings.VideoFileTarget = previous.videoTarget;
                    }
                    try
                    {
                        if (Directory.Exists(temporaryVideoTarget)) Directory.Delete(temporaryVideoTarget, recursive: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // The recorder stub never creates a file; a leftover empty test folder is harmless.
                    }
                }
            }
        }
        finally
        {
            Volatile.Write(ref _active, 0);
        }
    }

    private SystemVideoRecorder RequireRecorder() =>
        _client.Client.clientSystems?.OfType<SystemVideoRecorder>().FirstOrDefault()
        ?? throw new InvalidOperationException("Vintage Story did not load its SystemVideoRecorder for this client.");

    private sealed class StubAviWriter(HeadlessClient client, long maxBytes) : IAviWriter
    {
        private readonly List<FramebufferSnapshot> _frames = [];
        private long _bytes;
        private bool _opened;
        private bool _closed;
        private int _width;
        private int _height;

        [TimeDomain(TimeDomain.Ticks)]
        public void Open(string filename, int width, int height)
        {
            if (_opened) throw new InvalidOperationException("The stub AVI writer is already open.");
            _opened = true;
            _width = width;
            _height = height;
        }

        [TimeDomain(TimeDomain.Ticks)]
        public void AddFrame()
        {
            if (!_opened || _closed) throw new InvalidOperationException("The stub AVI writer is not open.");
            FramebufferSnapshot frame = client.CaptureFrameOnCurrentClientThread();
            if (frame.Width != _width || frame.Height != _height)
                throw new InvalidOperationException("The video frame dimensions changed during recording.");
            if (frame.RawRgba.LongLength > maxBytes - _bytes)
                throw new InvalidOperationException("The video recording exceeded its 128 MiB memory budget.");
            _frames.Add(frame);
            _bytes += frame.RawRgba.LongLength;
        }

        [TimeDomain(TimeDomain.Ticks)]
        public void Close() => _closed = true;

        public VideoRecordingResult Result => new(_width, _height, _frames.ToArray());
    }
}
