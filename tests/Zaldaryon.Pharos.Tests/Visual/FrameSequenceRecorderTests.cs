using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.Visual;

namespace Zaldaryon.Pharos.Tests.Visual;

public sealed class FrameSequenceRecorderTests
{
    [Fact]
    public void SamplesEveryNthCompletedFrameAndStopsAtMax()
    {
        int capture = 0;
        using FrameSequenceRecorder recorder = new(() => Snapshot((byte)++capture), every: 2, max: 2);

        for (int frame = 1; frame <= 8; frame++)
            recorder.ObserveFrame(new FrameCompletedEventArgs(frame, 1f / 60, frame / 60d));

        Assert.Equal(2, recorder.FrameCount);
        Assert.Equal((byte)1, recorder.Frame(0).GetPixel(0, 0).R);
        Assert.Equal((byte)2, recorder.Frame(1).GetPixel(0, 0).R);
        Assert.Throws<ArgumentOutOfRangeException>(() => recorder.Frame(2));
    }

    [Fact]
    public void SampledFrameDurationIncludesSkippedFrameDeltas()
    {
        using FrameSequenceRecorder recorder = new(() => Snapshot(1), every: 2, max: 1);

        recorder.ObserveFrame(new FrameCompletedEventArgs(1, 1f / 60, 1d / 60));
        recorder.ObserveFrame(new FrameCompletedEventArgs(2, 1f / 30, 1d / 20));

        Assert.Equal(1f / 20, recorder.GetCapturedFrames()[0].DelaySeconds, 0.000001f);
    }

    [Fact]
    public void DetachesFramesAndStopsBeforeExceedingMemoryBudget()
    {
        int capture = 0;
        using FrameSequenceRecorder recorder = new(() => Snapshot((byte)++capture), every: 1, max: 5, maxBytes: 24);

        recorder.ObserveFrame(new FrameCompletedEventArgs(1, 1f / 60, 1d / 60));
        FramebufferSnapshot detached = recorder.Frame(0);
        detached.RawRgba[0] = 99;
        recorder.ObserveFrame(new FrameCompletedEventArgs(2, 1f / 60, 2d / 60));
        recorder.ObserveFrame(new FrameCompletedEventArgs(3, 1f / 60, 3d / 60));

        Assert.Equal((byte)1, recorder.Frame(0).GetPixel(0, 0).R);
        Assert.Equal(2, recorder.FrameCount);
        Assert.True(recorder.MemoryLimitReached);
    }

    [Fact]
    public void ApngContainsOrderedFramesWithValidCrcAndPixels()
    {
        string path = Path.Combine(Path.GetTempPath(), "pharos-apng-" + Guid.NewGuid().ToString("N") + ".apng");
        try
        {
            FrameSequenceRecorder.CapturedFrame[] frames =
            [
                new(Snapshot(17, 32), 0.05f),
                new(Snapshot(83, 144), 0.1f),
            ];
            ApngEncoder.Save(path, frames);

            using FileStream stream = File.OpenRead(path);
            byte[] signature = new byte[8];
            stream.ReadExactly(signature);
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, signature);

            uint frameCount = 0;
            List<byte[]> decoded = [];
            List<float> delays = [];
            List<(uint Width, uint Height)> dimensions = [];
            List<uint> frameSequences = [];
            List<uint> animationSequences = [];
            MemoryStream? activeData = null;
            while (stream.Position < stream.Length)
            {
                byte[] lengthBytes = new byte[4];
                stream.ReadExactly(lengthBytes);
                int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(lengthBytes));
                byte[] type = new byte[4];
                stream.ReadExactly(type);
                byte[] data = new byte[length];
                stream.ReadExactly(data);
                byte[] crcBytes = new byte[4];
                stream.ReadExactly(crcBytes);
                Assert.Equal(BinaryPrimitives.ReadUInt32BigEndian(crcBytes), Crc32(type, data));

                string chunk = Encoding.ASCII.GetString(type);
                if (chunk == "acTL") frameCount = BinaryPrimitives.ReadUInt32BigEndian(data);
                else if (chunk == "fcTL")
                {
                    uint sequence = BinaryPrimitives.ReadUInt32BigEndian(data);
                    frameSequences.Add(sequence);
                    animationSequences.Add(sequence);
                    dimensions.Add((BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4)),
                        BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8))));
                    ushort numerator = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(20));
                    ushort denominator = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(22));
                    delays.Add(numerator / (float)denominator);
                }
                else if (chunk == "IDAT")
                {
                    activeData ??= new MemoryStream();
                    activeData.Write(data);
                }
                else if (chunk == "fdAT")
                {
                    animationSequences.Add(BinaryPrimitives.ReadUInt32BigEndian(data));
                    if (activeData != null)
                    {
                        decoded.Add(Inflate(activeData.ToArray()));
                        activeData.Dispose();
                    }
                    activeData = new MemoryStream();
                    activeData.Write(data, 4, data.Length - 4);
                }
            }

            if (activeData != null)
            {
                decoded.Add(Inflate(activeData.ToArray()));
                activeData.Dispose();
            }

            Assert.Equal(2U, frameCount);
            Assert.Equal(new uint[] { 0, 1 }, frameSequences);
            Assert.Equal(new uint[] { 0, 1, 2 }, animationSequences);
            Assert.Equal(new[] { (3U, 1U), (3U, 1U) }, dimensions);
            Assert.Equal(new[] { 0.05f, 0.1f }, delays);
            Assert.Equal(2, decoded.Count);
            Assert.Equal(new byte[] { 0, 17, 32, 0, 255, 17, 32, 0, 255, 17, 32, 0, 255 }, decoded[0]);
            Assert.Equal(new byte[] { 0, 83, 144, 0, 255, 83, 144, 0, 255, 83, 144, 0, 255 }, decoded[1]);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static FramebufferSnapshot Snapshot(byte red, byte green = 0) =>
        new([red, green, 0, 255, red, green, 0, 255, red, green, 0, 255], 3, 1);

    private static byte[] Inflate(byte[] compressed)
    {
        using MemoryStream source = new(compressed);
        using ZLibStream zlib = new(source, CompressionMode.Decompress);
        using MemoryStream decoded = new();
        zlib.CopyTo(decoded);
        return decoded.ToArray();
    }

    private static uint Crc32(byte[] type, byte[] data)
    {
        uint crc = 0xffffffff;
        foreach (byte value in type.Concat(data))
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) == 1 ? 0xedb88320U ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
