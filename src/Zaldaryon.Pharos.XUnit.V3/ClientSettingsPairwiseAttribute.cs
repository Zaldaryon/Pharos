using System.Reflection;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.XUnit.V3;

/// <summary>
/// Runs a theory once for each deterministic pairwise combination in a settings space, passing
/// the combination as a <see cref="ClientSettingsProfile"/>.
/// </summary>
/// <remarks>
/// A space is a public, concrete type with a public parameterless constructor that implements
/// <see cref="IClientSettingsSpace"/>. Apply each profile with
/// <c>Client.Settings.Apply(profile)</c> and dispose the returned handle to restore it.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ClientSettingsPairwiseAttribute(Type spaceType) : DataAttribute
{
    /// <summary>The settings space type that supplies the factors for this theory.</summary>
    public Type SpaceType { get; } = spaceType ?? throw new ArgumentNullException(nameof(spaceType));

    /// <inheritdoc />
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(MethodInfo testMethod, DisposalTracker disposalTracker)
    {
        ArgumentNullException.ThrowIfNull(testMethod);
        ArgumentNullException.ThrowIfNull(disposalTracker);
        if (testMethod.GetCustomAttribute<WindowSizesAttribute>() != null)
        {
            throw new ArgumentException(
                "[WindowSizes] and [ClientSettingsPairwise] cannot be combined on one theory: xUnit does not combine their rows. " +
                "Use [WindowSizes] on a separate theory for window layouts.",
                nameof(testMethod));
        }

        IClientSettingsSpace space = ClientSettingsSpaceFactory.Create(SpaceType);
        IReadOnlyCollection<ITheoryDataRow> rows = ClientSettingsPairwiseGenerator.Generate(space)
            .Select(profile => (ITheoryDataRow)new TheoryDataRow<ClientSettingsProfile>(profile))
            .ToList();
        return new ValueTask<IReadOnlyCollection<ITheoryDataRow>>(rows);
    }

    /// <inheritdoc />
    public override bool SupportsDiscoveryEnumeration() => true;
}
