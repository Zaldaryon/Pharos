using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace Zaldaryon.Pharos.Inspection;

/// <summary>The lowest and highest observed values for one property in a spawn call.</summary>
public sealed record ParticleValueRange(double Min, double Max);

/// <summary>The lowest and highest observed components of a vector property.</summary>
public sealed record ParticleVectorRange(ParticleValueRange X, ParticleValueRange Y, ParticleValueRange Z);

/// <summary>The lowest and highest observed components of a particle color.</summary>
public sealed record ParticleColorRange(ParticleValueRange Red, ParticleValueRange Green, ParticleValueRange Blue, ParticleValueRange Alpha);

/// <summary>The copied settings for a particle value that changes over its lifetime.</summary>
public sealed record ParticleEvolutionSnapshot(EnumTransformFunction Transform, float Factor, float? MaxValue);

/// <summary>The actual values assigned to particles accepted by one spawn call.</summary>
/// <remarks>
/// Ranges are the minimum and maximum among the particles the engine created for this call. They
/// describe emitted instances, not the provider's theoretical range. Evolution settings are copied
/// from the created particles and are the same for every instance in a provider call.
/// </remarks>
public sealed record ParticlePropertiesSnapshot(
    ParticleVectorRange Position,
    ParticleVectorRange Velocity,
    ParticleValueRange Size,
    ParticleValueRange LifeLength,
    ParticleValueRange GravityStrength,
    ParticleColorRange Color,
    ParticleEvolutionSnapshot? OpacityEvolution,
    ParticleEvolutionSnapshot? RedEvolution,
    ParticleEvolutionSnapshot? GreenEvolution,
    ParticleEvolutionSnapshot? BlueEvolution,
    ParticleEvolutionSnapshot? SizeEvolution,
    IReadOnlyList<ParticleEvolutionSnapshot?>? VelocityEvolution)
{
    internal static ParticlePropertiesSnapshot From(IReadOnlyList<ParticleGeneric> particles)
    {
        ArgumentOutOfRangeException.ThrowIfZero(particles.Count);
        ParticleGeneric first = particles[0];
        return new ParticlePropertiesSnapshot(
            Vector(particles, p => p.Position.X, p => p.Position.Y, p => p.Position.Z),
            Vector(particles, p => p.Velocity.X, p => p.Velocity.Y, p => p.Velocity.Z),
            Range(particles, p => p.SizeMultiplier),
            Range(particles, p => p.LifeLength),
            Range(particles, p => p.GravityStrength),
            // ParticlePoolQuads stores packed ARGB bytes in the ParticleGeneric fields in
            // reverse RGB order, then ParticleGeneric writes Blue/Green/Red into the RGBA
            // vertex attribute. Report the visible channels, not those storage field names.
            new ParticleColorRange(
                Range(particles, p => p.ColorBlue),
                Range(particles, p => p.ColorGreen),
                Range(particles, p => p.ColorRed),
                Range(particles, p => p.ColorAlpha)),
            Evolution(first.OpacityEvolve),
            Evolution(first.RedEvolve),
            Evolution(first.GreenEvolve),
            Evolution(first.BlueEvolve),
            Evolution(first.SizeEvolve),
            first.VelocityEvolve is { } velocity
                ? velocity.Select(Evolution).ToArray()
                : null);
    }

    private static ParticleVectorRange Vector(
        IReadOnlyList<ParticleGeneric> particles,
        Func<ParticleGeneric, double> x,
        Func<ParticleGeneric, double> y,
        Func<ParticleGeneric, double> z) => new(
            Range(particles, x),
            Range(particles, y),
            Range(particles, z));

    private static ParticleValueRange Range(IReadOnlyList<ParticleGeneric> particles, Func<ParticleGeneric, double> value)
    {
        double min = value(particles[0]);
        double max = min;
        for (int i = 1; i < particles.Count; i++)
        {
            double current = value(particles[i]);
            min = Math.Min(min, current);
            max = Math.Max(max, current);
        }

        return new ParticleValueRange(min, max);
    }

    private static ParticleEvolutionSnapshot? Evolution(EvolvingNatFloat value) =>
        value.Transform == EnumTransformFunction.UNSPECIFIED
            ? null
            : new ParticleEvolutionSnapshot(value.Transform, value.Factor, value.MaxValue);
}
