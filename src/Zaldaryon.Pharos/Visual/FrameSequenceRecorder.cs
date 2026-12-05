using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Timing;

namespace Zaldaryon.Pharos.Visual;

/// <summary>Captures selected deterministic client frames and saves them as an animated PNG.</summary>
public sealed class FrameSequenceRecorder : IDisposable
{
    internal const long DefaultMaxBytes = 128L * 1024 * 1024;

    private readonly DeterministicFrameController? _frameController;
    private readonly Func<FramebufferSnapshot> _captureFrame;
    private readonly Func<long>? _frameBytes;
    private readonly int _every;
    private readonly int _max;
    private readonly long _maxBytes;
    private readonly object _gate = new();
    private readonly List<CapturedFrame> _frames = [];
    private int _observedFrames;
    private long _bytes;
    private float _pendingDelaySeconds;
    private bool _disposed;
    private bool _kept;

    internal FrameSequenceRecorder(HeadlessClient client, int every, int max, long maxBytes = DefaultMaxBytes)
        : this(client.CaptureFrameOnCurrentClientThread,
            () => checked((long)client.Platform.WindowSize.Width * client.Platform.WindowSize.Height * 4), every, max, maxBytes)
    {
        _frameController = client.FrameController;
        client.FrameController.OnFrameCompleted += OnFrameCompleted;
    }

    internal FrameSequenceRecorder(Func<FramebufferSnapshot> captureFrame, int every, int max, long maxBytes = DefaultMaxBytes)
        : this(captureFrame, frameBytes: null, every, max, maxBytes)
    {
    }

    private FrameSequenceRecorder(Func<FramebufferSnapshot> captureFrame, Func<long>? frameBytes, int every, int max, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(captureFrame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(every);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _captureFrame = captureFrame;
        _frameBytes = frameBytes;
        _every = every;
        _max = max;
        _maxBytes = maxBytes;
    }

    /// <summary>Number of frames captured so far.</summary>
    public int FrameCount { get { lock (_gate) return _frames.Count; } }

    /// <summary>Whether recording stopped because its bounded memory budget was reached.</summary>
    public bool MemoryLimitReached { get; private set; }

    /// <summary>Any readback error that stopped this recording.</summary>
    public Exception? CaptureError { get; private set; }

    /// <summary>
    /// Gets a detached snapshot by zero-based capture index.
    /// </summary>
    public FramebufferSnapshot Frame(int index)
    {
        lock (_gate)
        {
            if ((uint)index >= (uint)_frames.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"Captured frame index must be in [0, {_frames.Count - 1}].");
            CapturedFrame frame = _frames[index];
            return new FramebufferSnapshot((byte[])frame.Snapshot.RawRgba.Clone(), frame.Snapshot.Width, frame.Snapshot.Height);
        }
    }

    /// <summary>Preserves this recording as an artifact when the scenario passes.</summary>
    public FrameSequenceRecorder Keep()
    {
        lock (_gate) _kept = true;
        return this;
    }

    /// <summary>Uses the default policy of saving this recording when its scenario fails.</summary>
    public FrameSequenceRecorder KeepOnFailure() => this;

    private void OnFrameCompleted(object? sender, FrameCompletedEventArgs args)
    {
        ObserveFrame(args);
    }

    internal void ObserveFrame(FrameCompletedEventArgs args)
    {
        float delaySeconds;
        lock (_gate)
        {
            if (_disposed || _frames.Count >= _max || MemoryLimitReached || CaptureError != null) return;
            _observedFrames++;
            _pendingDelaySeconds += args.DeltaTime;
            if (_observedFrames % _every != 0) return;
            delaySeconds = Math.Clamp(_pendingDelaySeconds, 0.001f, 65.535f);
            _pendingDelaySeconds = 0;
            if (_frameBytes != null)
            {
                long nextBytes = _frameBytes();
                if (nextBytes > _maxBytes - _bytes)
                {
                    MemoryLimitReached = true;
                    return;
                }
            }
        }

        FramebufferSnapshot captured;
        try
        {
            captured = _captureFrame();
        }
        catch (Exception ex)
        {
            lock (_gate) CaptureError = ex;
            return;
        }

        lock (_gate)
        {
            if (_disposed || _frames.Count >= _max) return;
            long nextBytes = captured.RawRgba.LongLength;
            if (nextBytes > _maxBytes - _bytes)
            {
                MemoryLimitReached = true;
                return;
            }

            // The returned snapshot owns its buffer. Do not let later callers mutate it through
            // FramebufferSnapshot.RawRgba while the APNG writer is reading the recording.
            FramebufferSnapshot owned = new((byte[])captured.RawRgba.Clone(), captured.Width, captured.Height);
            _frames.Add(new CapturedFrame(owned, delaySeconds));
            _bytes += nextBytes;
        }
    }

    internal bool IsKept { get { lock (_gate) return _kept; } }

    internal CapturedFrame[] GetCapturedFrames()
    {
        lock (_gate) return [.. _frames];
    }

    internal IReadOnlyList<string> WriteArtifacts(string directory, int sequence, out IReadOnlyList<string> problems)
    {
        List<string> written = [];
        List<string> errors = [];
        CapturedFrame[] frames = GetCapturedFrames();
        if (frames.Length == 0)
        {
            if (CaptureError != null) errors.Add($"frame recording {sequence} ({CaptureError.GetType().Name}: {CaptureError.Message})");
            else if (MemoryLimitReached) errors.Add($"frame recording {sequence} (the first selected frame exceeded the {_maxBytes}-byte memory budget)");
            else errors.Add($"frame recording {sequence} (no selected frames were captured)");
            problems = errors;
            return written;
        }

        Directory.CreateDirectory(directory);
        string stem = sequence == 1 ? "frames" : $"frames-{sequence}";
        string apng = Path.Combine(directory, stem + ".apng");
        try
        {
            string temporary = Path.Combine(directory, $".{stem}-{Guid.NewGuid():N}.apng");
            try
            {
                ApngEncoder.Save(temporary, frames);
                File.Move(temporary, apng, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            written.Add(Path.GetFileName(apng));
        }
        catch (Exception ex)
        {
            errors.Add($"{Path.GetFileName(apng)} ({ex.GetType().Name}: {ex.Message})");
        }

        if (FfmpegEncoder.IsAvailable())
        {
            string mp4 = Path.Combine(directory, stem + ".mp4");
            string temporary = Path.Combine(directory, $".{stem}-{Guid.NewGuid():N}.mp4");
            try
            {
                FfmpegEncoder.Save(temporary, frames);
                File.Move(temporary, mp4, overwrite: true);
                written.Add(Path.GetFileName(mp4));
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(mp4)} ({ex.GetType().Name}: {ex.Message})");
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        if (CaptureError != null) errors.Add($"frame recording {sequence} stopped ({CaptureError.GetType().Name}: {CaptureError.Message})");
        else if (MemoryLimitReached) errors.Add($"frame recording {sequence} stopped at its {_maxBytes}-byte memory budget");
        problems = errors;
        return written;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        if (_frameController != null) _frameController.OnFrameCompleted -= OnFrameCompleted;
    }

    internal sealed record CapturedFrame(FramebufferSnapshot Snapshot, float DelaySeconds);
}

internal static class ApngEncoder
{
    private static readonly byte[] s_signature = [137, 80, 78, 71, 13, 10, 26, 10];

    internal static void Save(string path, IReadOnlyList<FrameSequenceRecorder.CapturedFrame> frames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count == 0) throw new ArgumentException("An animated PNG needs at least one frame.", nameof(frames));
        int width = frames[0].Snapshot.Width;
        int height = frames[0].Snapshot.Height;
        if (frames.Any(frame => frame.Snapshot.Width != width || frame.Snapshot.Height != height))
            throw new ArgumentException("All animated PNG frames must have identical dimensions.", nameof(frames));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using FileStream stream = File.Create(path);
        stream.Write(s_signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..], (uint)height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(stream, "IHDR", ihdr);

        Span<byte> actl = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(actl, (uint)frames.Count);
        BinaryPrimitives.WriteUInt32BigEndian(actl[4..], 0); // loop forever
        WriteChunk(stream, "acTL", actl);

        uint sequence = 0;
        byte[] fctl = new byte[26];
        for (int i = 0; i < frames.Count; i++)
        {
            FrameSequenceRecorder.CapturedFrame frame = frames[i];
            BinaryPrimitives.WriteUInt32BigEndian(fctl, sequence++);
            BinaryPrimitives.WriteUInt32BigEndian(fctl.AsSpan(4), (uint)width);
            BinaryPrimitives.WriteUInt32BigEndian(fctl.AsSpan(8), (uint)height);
            BinaryPrimitives.WriteUInt32BigEndian(fctl.AsSpan(12), 0);
            BinaryPrimitives.WriteUInt32BigEndian(fctl.AsSpan(16), 0);
            BinaryPrimitives.WriteUInt16BigEndian(fctl.AsSpan(20), (ushort)Math.Clamp((int)Math.Round(frame.DelaySeconds * 1000), 1, 65535));
            BinaryPrimitives.WriteUInt16BigEndian(fctl.AsSpan(22), 1000);
            fctl[24] = 0; // dispose: none
            fctl[25] = 0; // blend: source
            WriteChunk(stream, "fcTL", fctl);

            using MemoryStream compressed = Compress(frame.Snapshot);
            if (i == 0)
            {
                WriteChunk(stream, "IDAT", compressed.GetBuffer().AsSpan(0, checked((int)compressed.Length)));
            }
            else
            {
                byte[] data = new byte[checked((int)compressed.Length + 4)];
                BinaryPrimitives.WriteUInt32BigEndian(data, sequence++);
                compressed.GetBuffer().AsSpan(0, checked((int)compressed.Length)).CopyTo(data.AsSpan(4));
                WriteChunk(stream, "fdAT", data);
            }
        }

        WriteChunk(stream, "IEND", ReadOnlySpan<byte>.Empty);
    }

    private static MemoryStream Compress(FramebufferSnapshot frame)
    {
        MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] pixels = frame.RawRgba;
            byte[] filter = [0];
            int rowLength = checked(frame.Width * 4);
            for (int row = 0; row < frame.Height; row++)
            {
                zlib.Write(filter);
                zlib.Write(pixels, row * rowLength, rowLength);
            }
        }
        return output;
    }

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        stream.Write(length);
        Span<byte> typeBytes = stackalloc byte[4];
        System.Text.Encoding.ASCII.GetBytes(type, typeBytes);
        stream.Write(typeBytes);
        stream.Write(data);
        uint crc = 0xffffffff;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        BinaryPrimitives.WriteUInt32BigEndian(length, ~crc);
        stream.Write(length);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) == 1 ? 0xedb88320U ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }
}

internal static class FfmpegEncoder
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(15);

    internal static bool IsAvailable() => FindExecutable("ffmpeg") != null;

    internal static void Save(string path, IReadOnlyList<FrameSequenceRecorder.CapturedFrame> frames)
    {
        string executable = FindExecutable("ffmpeg") ?? throw new FileNotFoundException("ffmpeg was not found on PATH.");
        FramebufferSnapshot first = frames[0].Snapshot;
        double averageDelay = frames.Average(frame => frame.DelaySeconds);
        double fps = 1.0 / Math.Max(averageDelay, 1.0 / 240.0);
        ProcessStartInfo start = new(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string arg in new[]
        {
            "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo", "-pixel_format", "rgba",
            "-video_size", $"{first.Width}x{first.Height}", "-framerate", fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            "-i", "pipe:0", "-an", "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-movflags", "+faststart", path,
        }) start.ArgumentList.Add(arg);

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start ffmpeg.");
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        Task writeFrames = Task.Run(async () =>
        {
            foreach (FrameSequenceRecorder.CapturedFrame frame in frames)
                await process.StandardInput.BaseStream.WriteAsync(frame.Snapshot.RawRgba.AsMemory()).ConfigureAwait(false);
            process.StandardInput.Close();
        });
        try
        {
            Task.WhenAll(writeFrames, process.WaitForExitAsync()).WaitAsync(s_timeout).GetAwaiter().GetResult();
            string error = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0) throw new InvalidOperationException($"ffmpeg exited with code {process.ExitCode}: {error.Trim()}");
        }
        catch (TimeoutException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw new TimeoutException($"ffmpeg did not finish encoding within {s_timeout.TotalSeconds:0} seconds.");
        }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static string? FindExecutable(string name)
    {
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ""] : [""];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        foreach (string extension in extensions)
        {
            string path = Path.Combine(directory, name + extension);
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
