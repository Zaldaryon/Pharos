using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Inspection;

namespace Zaldaryon.Pharos.Tests.Inspection;

public sealed class ParticleSnapshotTests
{
    [Fact]
    public void PropertiesSnapshot_UsesTheValuesAssignedToAcceptedParticles()
    {
        ParticleGeneric first = Particle(position: (10, 20, 30), velocity: (1, 2, 3), size: 0.5f, life: 2, gravity: 4, color: (2, 4, 6, 8));
        first.SizeEvolve = EvolvingNatFloat.createIdentical(0.25f);
        ParticleGeneric second = Particle(position: (12, 24, 36), velocity: (3, 4, 5), size: 1.5f, life: 3, gravity: 6, color: (10, 12, 14, 16));

        ParticlePropertiesSnapshot snapshot = ParticlePropertiesSnapshot.From([first, second]);

        Assert.Equal(new ParticleValueRange(10, 12), snapshot.Position.X);
        Assert.Equal(new ParticleValueRange(20, 24), snapshot.Position.Y);
        Assert.Equal(new ParticleValueRange(1, 3), snapshot.Velocity.X);
        Assert.Equal(new ParticleValueRange(0.5, 1.5), snapshot.Size);
        Assert.Equal(new ParticleValueRange(2, 3), snapshot.LifeLength);
        Assert.Equal(new ParticleValueRange(4, 6), snapshot.GravityStrength);
        Assert.Equal(new ParticleValueRange(6, 14), snapshot.Color.Red);
        Assert.Equal(new ParticleValueRange(2, 10), snapshot.Color.Blue);
        Assert.Equal(new ParticleEvolutionSnapshot(EnumTransformFunction.IDENTICAL, 0.25f, null), snapshot.SizeEvolution);
    }

    [Fact]
    public void ParticlesWithin_UsesAcceptedPerFrameCountsAndPeakAlive()
    {
        using ParticleCapture capture = new(limit: 10);
        capture.Add(Spawned(3), frame: 1);
        capture.Add(Spawned(2), frame: 1);
        capture.ObserveFrameAlive(6);
        capture.Add(Spawned(5), frame: 2);
        capture.ObserveFrameAlive(5);

        PharosAssert.ParticlesWithin(capture, maxPerFrame: 5, maxAlive: 6);

        Assert.Equal(5, capture.MaxSpawnedPerFrame);
        Assert.Equal(6, capture.PeakAlive);
    }

    [Fact]
    public void ParticlesWithin_RejectsBudgetOveragesAndTruncatedCaptures()
    {
        using ParticleCapture tooMany = new(limit: 10);
        tooMany.Add(Spawned(4), frame: 1);
        tooMany.Add(Spawned(3), frame: 1);
        tooMany.ObserveFrameAlive(7);

        PharosAssertException spawnError = Assert.Throws<PharosAssertException>(() =>
            PharosAssert.ParticlesWithin(tooMany, maxPerFrame: 6, maxAlive: 10));
        Assert.Contains("7 accepted", spawnError.Message);

        PharosAssertException aliveError = Assert.Throws<PharosAssertException>(() =>
            PharosAssert.ParticlesWithin(tooMany, maxPerFrame: 10, maxAlive: 6));
        Assert.Contains("7 alive", aliveError.Message);

        using ParticleCapture truncated = new(limit: 1);
        truncated.Add(Spawned(1), frame: 1);
        truncated.Add(Spawned(1), frame: 2);
        truncated.ObserveFrameAlive(1);

        Assert.Throws<PharosAssertException>(() => PharosAssert.ParticlesWithin(truncated, maxPerFrame: 10, maxAlive: 10));
    }

    [Fact]
    public void ParticlesWithin_RequiresACompletedFrameSample()
    {
        using ParticleCapture capture = new(limit: 10);

        PharosAssertException error = Assert.Throws<PharosAssertException>(() =>
            PharosAssert.ParticlesWithin(capture, maxPerFrame: 10, maxAlive: 10));

        Assert.Contains("no completed-frame samples", error.Message);
    }

    [Theory]
    [InlineData(false, 1, 1, false)]
    [InlineData(true, 2, 1, false)]
    [InlineData(true, 1, 1, true)]
    [InlineData(true, 0, 0, true)]
    public void AsyncOriginIsQueuedOnlyForMainThreadAsyncCalls(bool isAsync, int currentThreadId, int mainThreadId, bool expected) =>
        Assert.Equal(expected, ParticleInspector.ShouldQueueAsyncOrigin(isAsync, currentThreadId, mainThreadId));

    private static SpawnedParticles Spawned(int count) =>
        new("TestProvider", EnumParticleModel.Quad, count, null, null, null, null, null, OffThread: false, Async: false);

    private static ParticleGeneric Particle(
        (double X, double Y, double Z) position,
        (float X, float Y, float Z) velocity,
        float size,
        float life,
        float gravity,
        (byte R, byte G, byte B, byte A) color)
    {
        ParticleGeneric particle = new()
        {
            SizeMultiplier = size,
            LifeLength = life,
            GravityStrength = gravity,
            ColorRed = color.R,
            ColorGreen = color.G,
            ColorBlue = color.B,
            ColorAlpha = color.A,
        };
        particle.Position.Set(position.X, position.Y, position.Z);
        particle.Velocity.Set(velocity.X, velocity.Y, velocity.Z);
        return particle;
    }
}
