using System.Reflection;
using Xunit.Sdk;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Runs a theory once for each deterministic pairwise combination in a settings space, passing
/// the combination as a <see cref="ClientSettingsProfile"/>.
/// </summary>
/// <remarks>
/// A space is a public, concrete type with a public parameterless constructor that implements
/// <see cref="IClientSettingsSpace"/>. Each row is applied with
/// <c>Client.Settings.Apply(profile)</c> and restored when disposed.
/// <code>
/// public sealed class InterfaceSettings : IClientSettingsSpace
/// {
///     public IReadOnlyList&lt;ClientSettingsFactor&gt; Factors { get; } = [
///         new("guiScale", 0.5f, 1f, 2f, 4f),
///         new("fontSize", 0.75f, 1f, 1.25f),
///         new("showBlockInfoHud", false, true),
///     ];
/// }
///
/// [Theory, ClientSettingsPairwise(typeof(InterfaceSettings))]
/// public async Task DialogFits(ClientSettingsProfile profile)
/// {
///     using IDisposable restore = Client!.Settings.Apply(profile);
///     await Session!.StepFramesAsync(2);
///     Assert.NotNull(Client.CaptureFrame());
/// }
/// </code>
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ClientSettingsPairwiseAttribute(Type spaceType) : DataAttribute
{
    /// <summary>The settings space type that supplies the factors for this theory.</summary>
    public Type SpaceType { get; } = spaceType ?? throw new ArgumentNullException(nameof(spaceType));

    /// <inheritdoc />
    public override IEnumerable<object[]> GetData(MethodInfo testMethod)
    {
        ArgumentNullException.ThrowIfNull(testMethod);
        if (testMethod.GetCustomAttribute<WindowSizesAttribute>() != null)
        {
            throw new ArgumentException(
                "[WindowSizes] and [ClientSettingsPairwise] cannot be combined on one theory: xUnit does not combine their rows. " +
                "Use [WindowSizes] on a separate theory for window layouts.",
                nameof(testMethod));
        }

        IClientSettingsSpace space = ClientSettingsSpaceFactory.Create(SpaceType);
        return ClientSettingsPairwiseGenerator.Generate(space).Select(profile => new object[] { profile });
    }
}
