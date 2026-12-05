using System.Text;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.Visual;

namespace Zaldaryon.Pharos.Tests.Visual;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FfmpegEncoderCollection
{
    public const string Name = "FFmpeg executable";
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class PosixFactAttribute : FactAttribute
{
    public PosixFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "The test executable shim uses a POSIX shell.";
    }
}

[Collection(FfmpegEncoderCollection.Name)]
public sealed class FfmpegEncoderTests
{
    [PosixFact]
    public void WriteArtifacts_UsesFfmpegOnPathAndWritesRgbaFramesToMp4()
    {
        string root = Path.Combine(Path.GetTempPath(), "pharos ffmpeg " + Guid.NewGuid().ToString("N"));
        string bin = Path.Combine(root, "bin");
        string output = Path.Combine(root, "artifacts with spaces");
        Directory.CreateDirectory(bin);
        Directory.CreateDirectory(output);

        string argumentLog = Path.Combine(root, "arguments.txt");
        string inputLog = Path.Combine(root, "input.rgba");
        string executable = Path.Combine(bin, "ffmpeg");
        File.WriteAllText(executable,
            "#!/bin/sh\n" +
            "set -eu\n" +
            ": > \"$PHAROS_TEST_FFMPEG_ARGS\"\n" +
            "last=\n" +
            "for arg do printf '%s\\n' \"$arg\" >> \"$PHAROS_TEST_FFMPEG_ARGS\"; last=$arg; done\n" +
            "/bin/cat > \"$PHAROS_TEST_FFMPEG_INPUT\"\n" +
            "printf 'fake-mp4' > \"$last\"\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(executable,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        string? originalPath = Environment.GetEnvironmentVariable("PATH");
        string? originalArguments = Environment.GetEnvironmentVariable("PHAROS_TEST_FFMPEG_ARGS");
        string? originalInput = Environment.GetEnvironmentVariable("PHAROS_TEST_FFMPEG_INPUT");
        try
        {
            Environment.SetEnvironmentVariable("PATH", bin);
            Environment.SetEnvironmentVariable("PHAROS_TEST_FFMPEG_ARGS", argumentLog);
            Environment.SetEnvironmentVariable("PHAROS_TEST_FFMPEG_INPUT", inputLog);

            using FrameSequenceRecorder recorder = new(() => Snapshot(1, 2, 3, 4), every: 1, max: 2);
            recorder.ObserveFrame(new FrameCompletedEventArgs(1, 1f / 30, 1d / 30));
            recorder.ObserveFrame(new FrameCompletedEventArgs(2, 1f / 30, 2d / 30));

            IReadOnlyList<string> written = recorder.WriteArtifacts(output, 1, out IReadOnlyList<string> problems);

            Assert.Empty(problems);
            Assert.Equal(new[] { "frames.apng", "frames.mp4" }, written);
            Assert.Equal("fake-mp4", File.ReadAllText(Path.Combine(output, "frames.mp4")));
            Assert.Equal(new byte[] { 1, 2, 3, 4, 1, 2, 3, 4 }, File.ReadAllBytes(inputLog));

            string[] arguments = File.ReadAllLines(argumentLog);
            Assert.Contains("-pixel_format", arguments);
            Assert.Equal("rgba", arguments[Array.IndexOf(arguments, "-pixel_format") + 1]);
            Assert.Equal("1x1", arguments[Array.IndexOf(arguments, "-video_size") + 1]);
            Assert.Equal("30", arguments[Array.IndexOf(arguments, "-framerate") + 1]);
            Assert.Equal("pipe:0", arguments[Array.IndexOf(arguments, "-i") + 1]);
            Assert.Equal("libx264", arguments[Array.IndexOf(arguments, "-c:v") + 1]);
            Assert.Equal("ultrafast", arguments[Array.IndexOf(arguments, "-preset") + 1]);
            Assert.Equal("yuv420p", arguments[Array.IndexOf(arguments, "-pix_fmt") + 1]);
            Assert.Equal("+faststart", arguments[Array.IndexOf(arguments, "-movflags") + 1]);
            Assert.EndsWith(".mp4", arguments[^1], StringComparison.Ordinal);
            Assert.Contains(" ", arguments[^1]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
            Environment.SetEnvironmentVariable("PHAROS_TEST_FFMPEG_ARGS", originalArguments);
            Environment.SetEnvironmentVariable("PHAROS_TEST_FFMPEG_INPUT", originalInput);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static FramebufferSnapshot Snapshot(byte red, byte green, byte blue, byte alpha) =>
        new([red, green, blue, alpha], 1, 1);
}
