using Xunit.v3;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.XUnit.V3;

/// <summary>Marks a live balance test for its own test lane. Combine with a fact or scenario attribute.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
public sealed class BalanceScenarioAttribute : Attribute, ITraitAttribute
{
    /// <inheritdoc />
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        [new(PharosTraits.Category, PharosTraits.Balance), new(PharosTraits.Category, PharosTraits.Live)];
}
