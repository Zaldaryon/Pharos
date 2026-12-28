using System.Reflection;
using Xunit.Sdk;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>Runs a client theory with each native near LOD bias as a float row.
/// Apply the bias with Client.Settings.Apply before stepping the client.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class LodBiasAttribute(params float[] biases) : DataAttribute
{
    /// <inheritdoc />
    public override IEnumerable<object[]> GetData(MethodInfo testMethod)
    {
        if (biases.Length == 0 || biases.Any(bias => !float.IsFinite(bias) || bias < 0))
            throw new ArgumentException("LodBias requires finite, nonnegative bias values.");
        foreach (float bias in biases) yield return [bias];
    }
}
