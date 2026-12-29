using System.Reflection;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

namespace Zaldaryon.Pharos.XUnit.V3;

/// <summary>Runs a client theory with each native near LOD bias as a float row.
/// Apply the bias with Client.Settings.Apply before stepping the client.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class LodBiasAttribute(params float[] biases) : DataAttribute
{
    /// <inheritdoc />
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(MethodInfo testMethod, DisposalTracker disposalTracker)
    {
        if (biases.Length == 0 || biases.Any(bias => !float.IsFinite(bias) || bias < 0))
            throw new ArgumentException("LodBias requires finite, nonnegative bias values.");
        return new(biases.Select(bias => (ITheoryDataRow)new TheoryDataRow<float>(bias)).ToArray());
    }

    /// <inheritdoc />
    public override bool SupportsDiscoveryEnumeration() => true;
}
