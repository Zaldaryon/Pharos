using Xunit.Abstractions;
using Xunit.Sdk;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>Marks a live balance test for its own test lane. Combine with a fact or scenario attribute.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
[TraitDiscoverer("Zaldaryon.Pharos.XUnit.BalanceTraitDiscoverer", "Zaldaryon.Pharos.XUnit")]
public sealed class BalanceScenarioAttribute : Attribute, ITraitAttribute { }

/// <summary>Discovers the balance category on annotated tests.</summary>
public sealed class BalanceTraitDiscoverer : ITraitDiscoverer
{
    /// <inheritdoc />
    public IEnumerable<KeyValuePair<string, string>> GetTraits(IAttributeInfo traitAttribute)
    {
        yield return new(PharosTraits.Category, PharosTraits.Balance);
        yield return new(PharosTraits.Category, PharosTraits.Live);
    }
}
