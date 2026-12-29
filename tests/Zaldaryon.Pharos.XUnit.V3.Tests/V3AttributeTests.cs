using System.Reflection;
using Xunit;
using Xunit.v3;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.UI;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.XUnit.V3.Tests;

public class V3AttributeTests
{
    public sealed class AttributeSpace : IClientSettingsSpace
    {
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = [new("guiScale", 1f, 2f), new("fontSize", 1f, 1.2f)];
    }

    [Fact]
    public void ClientScenarioAttribute_HasLiveTrait()
    {
        ClientScenarioAttribute attr = new();
        IReadOnlyCollection<KeyValuePair<string, string>> traits = attr.GetTraits();

        Assert.Contains(new KeyValuePair<string, string>(PharosTraits.Category, PharosTraits.Live), traits);
        Assert.Equal(ClientScenarioAttribute.DefaultTimeoutMs, attr.TimeoutMs);
    }

    [Fact]
    public void ServerScenarioAttribute_HasLiveTrait()
    {
        ServerScenarioAttribute attr = new();
        IReadOnlyCollection<KeyValuePair<string, string>> traits = attr.GetTraits();

        Assert.Contains(new KeyValuePair<string, string>(PharosTraits.Category, PharosTraits.Live), traits);
        Assert.Equal(ServerScenarioAttribute.DefaultTimeoutMs, attr.TimeoutMs);
        Assert.Equal(Isolation.Rollback, attr.Isolation);
    }

    [Fact]
    public void ClientServerScenarioAttribute_HasLiveTrait()
    {
        ClientServerScenarioAttribute attr = new();
        IReadOnlyCollection<KeyValuePair<string, string>> traits = attr.GetTraits();

        Assert.Contains(new KeyValuePair<string, string>(PharosTraits.Category, PharosTraits.Live), traits);
        Assert.Equal(ClientServerScenarioAttribute.DefaultTimeoutMs, attr.TimeoutMs);
        Assert.True(attr.WaitForPlayerJoin);
    }

    [Fact]
    public void ModSmokeTestScenarioAttribute_PreservesItsSourceAndTimeoutContract()
    {
        MethodInfo method = typeof(ModSmokeTest).GetMethod(nameof(ModSmokeTest.ModBootsJoinsAndPlays))!;
        CustomAttributeData attribute = Assert.Single(method.GetCustomAttributesData(), data => data.AttributeType == typeof(ClientServerScenarioAttribute));

        string sourceFilePath = Assert.IsType<string>(attribute.ConstructorArguments[0].Value);
        string sourceFileName = sourceFilePath.Replace('\\', '/').Split('/').Last();
        Assert.Equal("ModSmokeTest.cs", sourceFileName);
        Assert.True(Assert.IsType<int>(attribute.ConstructorArguments[1].Value) > 0);

        CustomAttributeNamedArgument timeout = Assert.Single(
            attribute.NamedArguments,
            argument => argument.MemberName == nameof(ClientServerScenarioAttribute.TimeoutMs));
        Assert.Equal(ModSmokeTestBase.SmokeTimeoutMs, Assert.IsType<int>(timeout.TypedValue.Value));
    }

    [Fact]
    public void ClientTheoryAttribute_HasLiveTrait()
    {
        ClientTheoryAttribute attr = new();
        IReadOnlyCollection<KeyValuePair<string, string>> traits = attr.GetTraits();

        Assert.Contains(new KeyValuePair<string, string>(PharosTraits.Category, PharosTraits.Live), traits);
        Assert.Equal(ClientTheoryAttribute.DefaultTimeoutMs, attr.TimeoutMs);
    }

    [Fact]
    public void ServerTheoryAttribute_HasLiveTrait()
    {
        ServerTheoryAttribute attr = new();
        IReadOnlyCollection<KeyValuePair<string, string>> traits = attr.GetTraits();

        Assert.Contains(new KeyValuePair<string, string>(PharosTraits.Category, PharosTraits.Live), traits);
        Assert.Equal(ServerTheoryAttribute.DefaultTimeoutMs, attr.TimeoutMs);
    }

    [Fact]
    public void LiveTraitAttribute_ReturnsLiveCategory()
    {
        LiveTraitAttribute attr = new();
        Assert.Contains(new KeyValuePair<string, string>(PharosTraits.Category, PharosTraits.Live), attr.GetTraits());
    }

    [Fact]
    public void SoakTraitAttribute_ReturnsSoakCategory()
    {
        SoakTraitAttribute attr = new();
        Assert.Contains(new KeyValuePair<string, string>(PharosTraits.Category, PharosTraits.Soak), attr.GetTraits());
    }

    [Fact]
    public async Task LodBiasAttribute_ProvidesFloatRows()
    {
        MethodInfo method = typeof(V3AttributeTests).GetMethod(nameof(LodBiasAttribute_ProvidesFloatRows))!;
        var attr = new LodBiasAttribute(0.2f, 1f);
        var rows = await attr.GetData(method, new Xunit.Sdk.DisposalTracker());
        Assert.True(attr.SupportsDiscoveryEnumeration());
        Assert.Equal([0.2f, 1f], rows.Select(row => Assert.IsType<float>(Assert.Single(row.GetData()))));
        Assert.Throws<ArgumentException>(() => new LodBiasAttribute(float.NaN).GetData(method, new Xunit.Sdk.DisposalTracker()));
    }

    [Fact]
    public async Task ClientSettingsMatrixAttribute_ProvidesDataRows()
    {
        ClientSettingsMatrixAttribute attr = new("minimum", "guiScale:1.5");
        var method = typeof(V3AttributeTests).GetMethod(nameof(ClientSettingsMatrixAttribute_ProvidesDataRows))!;
        var rows = await attr.GetData(method, new Xunit.Sdk.DisposalTracker());

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Null(row.TestDisplayName));
        Assert.Equal(["minimum", "guiScale:1.5"], rows.Select(row => Assert.IsType<ClientSettingsProfile>(row.GetData()[0]).ToString()));
        Assert.True(attr.SupportsDiscoveryEnumeration());
    }

    [Fact]
    public async Task ClientSettingsPairwiseAttribute_ProvidesDataRows()
    {
        ClientSettingsPairwiseAttribute attr = new(typeof(AttributeSpace));
        MethodInfo method = typeof(V3AttributeTests).GetMethod(nameof(ClientSettingsPairwiseAttribute_ProvidesDataRows))!;
        IReadOnlyCollection<ITheoryDataRow> rows = await attr.GetData(method, new Xunit.Sdk.DisposalTracker());

        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Null(row.TestDisplayName));
        Assert.All(rows, row => Assert.IsType<ClientSettingsProfile>(row.GetData()[0]));
        Assert.True(attr.SupportsDiscoveryEnumeration());
    }

    [Theory]
    [ClientSettingsPairwise(typeof(AttributeSpace))]
    public void ClientSettingsPairwise_ExecutesTheDiscoveredProfiles(ClientSettingsProfile profile)
    {
        Assert.Equal(["fontSize", "guiScale"], profile.Values.Keys.OrderBy(key => key));
    }

    [Fact]
    public async Task WindowSizesAttribute_RejectsPairwiseMatrixOnTheSameTheory()
    {
        MethodInfo method = typeof(V3AttributeTests).GetMethod(nameof(CombinedPairwise), BindingFlags.NonPublic | BindingFlags.Static)!;
        WindowSizesAttribute attr = new("1280x720");

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await attr.GetData(method, new Xunit.Sdk.DisposalTracker()));

        Assert.Contains("[ClientSettingsPairwise]", error.Message);
    }

#pragma warning disable xUnit1008 // This method exists only to test an invalid data-attribute combination.
    [WindowSizes("1280x720")]
    [ClientSettingsPairwise(typeof(AttributeSpace))]
    private static void CombinedPairwise()
    {
    }
#pragma warning restore xUnit1008

    [Theory]
    [ClientSettingsMatrix("minimum", "guiScale:1.5")]
    public void ClientSettingsMatrix_DefaultName_IncludesMethodAndProfile(ClientSettingsProfile profile)
    {
        Xunit.v3.XunitTest test = Assert.IsAssignableFrom<Xunit.v3.XunitTest>(TestContext.Current.Test);
        string displayName = test.TestDisplayName;

        Assert.Contains(nameof(ClientSettingsMatrix_DefaultName_IncludesMethodAndProfile), displayName);
        Assert.Contains(profile.Name, displayName);
    }

    [Fact]
    public async Task WindowSizesAttribute_ProvidesDataRows()
    {
        WindowSizesAttribute attr = new("800x600", "1280x720", "2560x1080", "3840x2160") { GuiScales = [0.5f, 1.5f] };
        var method = typeof(V3AttributeTests).GetMethod(nameof(WindowSizesAttribute_ProvidesDataRows))!;
        var rows = await attr.GetData(method, new Xunit.Sdk.DisposalTracker());

        Assert.Equal(8, rows.Count);
        Assert.All(rows, row => Assert.Null(row.TestDisplayName));
        Assert.Equal(
            [
                "800x600@0.5", "800x600@1.5",
                "1280x720@0.5", "1280x720@1.5",
                "2560x1080@0.5", "2560x1080@1.5",
                "3840x2160@0.5", "3840x2160@1.5",
            ],
            rows.Select(row => Assert.IsType<WindowLayout>(row.GetData()[0]).ToString()));

        WindowSizesAttribute unscaledAttr = new("1280x720");
        var unscaledRows = await unscaledAttr.GetData(method, new Xunit.Sdk.DisposalTracker());

        ITheoryDataRow unscaledRow = Assert.Single(unscaledRows);
        Assert.Null(unscaledRow.TestDisplayName);
        Assert.Equal("1280x720@1", Assert.IsType<WindowLayout>(unscaledRow.GetData()[0]).ToString());
        Assert.True(attr.SupportsDiscoveryEnumeration());
    }

    [Theory]
    [WindowSizes("1280x720", GuiScales = [1f, 1.5f])]
    public void WindowSizes_DefaultName_IncludesMethodAndLayout(WindowLayout layout)
    {
        Xunit.v3.XunitTest test = Assert.IsAssignableFrom<Xunit.v3.XunitTest>(TestContext.Current.Test);
        string displayName = test.TestDisplayName;

        Assert.Contains(nameof(WindowSizes_DefaultName_IncludesMethodAndLayout), displayName);
        Assert.Contains(layout.ToString(), displayName);
    }

    [Fact]
    public async Task WorldConfigMatrixAttribute_ProvidesDataRows()
    {
        WorldConfigMatrixAttribute attr = new("creatureHostility", "aggressive", "passive");
        var rows = await attr.GetData(TheoryMethod(), new Xunit.Sdk.DisposalTracker());

        Assert.Equal(2, rows.Count);
        Assert.True(attr.SupportsDiscoveryEnumeration());
        Assert.Equal(ScenarioConfigurationMatrixKind.World, attr.Kind);
    }

    [Fact]
    public async Task ServerConfigMatrixAttribute_ProvidesDataRows()
    {
        ServerConfigMatrixAttribute attr = new("MaxChunkRadius", "4", "8");
        var rows = await attr.GetData(TheoryMethod(), new Xunit.Sdk.DisposalTracker());

        Assert.Equal(2, rows.Count);
        Assert.Equal(ScenarioConfigurationMatrixKind.Server, attr.Kind);
    }

    [Fact]
    public async Task ModConfigMatrixAttribute_ProvidesDataRows()
    {
        ModConfigMatrixAttribute attr = new("mymod.json", "easy.json", "hard.json");
        var rows = await attr.GetData(TheoryMethod(), new Xunit.Sdk.DisposalTracker());

        Assert.Equal(2, rows.Count);
        Assert.Equal(ScenarioConfigurationMatrixKind.Mod, attr.Kind);
    }

    [Fact]
    public async Task CommandPrivilegeMatrixAttribute_ProvidesDataRows()
    {
        CommandPrivilegeMatrixAttribute attr = new("/mycmd reset", "suplayer", "admin") { Expected = "denied,allowed" };
        var rows = await attr.GetData(PrivilegeMethod(), new Xunit.Sdk.DisposalTracker());

        Assert.Equal(2, rows.Count);
        Assert.True(attr.SupportsDiscoveryEnumeration());
    }

    [Fact]
    public async Task AllLanguagesAttribute_ProvidesShippedLanguages_AndSupportsIncludeExclude()
    {
        AllLanguagesAttribute attr = new() { IncludePseudoLong = true, Exclude = ["de"] };
        var rows = await attr.GetData(TheoryMethod(), new Xunit.Sdk.DisposalTracker());

        string[] codes = [.. rows.Select(r => (string)r.GetData()[0]!)];
        Assert.Contains("en", codes);
        Assert.Contains("ar", codes);
        Assert.Contains("pseudo-long", codes);
        Assert.DoesNotContain("de", codes);
        Assert.True(attr.SupportsDiscoveryEnumeration());
    }

    [Fact]
    public async Task LanguagesAttribute_ProvidesSpecifiedLanguages_AndValidatesInput()
    {
        LanguagesAttribute attr = new("de", "ar", "ja", "th");
        var rows = await attr.GetData(TheoryMethod(), new Xunit.Sdk.DisposalTracker());

        Assert.Equal(["de", "ar", "ja", "th"], rows.Select(r => (string)r.GetData()[0]!));
        Assert.True(attr.SupportsDiscoveryEnumeration());
        Assert.Throws<ArgumentException>(() => new LanguagesAttribute());
        Assert.Throws<ArgumentException>(() => new LanguagesAttribute("en", " "));
    }

    private static MethodInfo TheoryMethod() =>
        typeof(Rows).GetMethod("TheRow", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static MethodInfo PrivilegeMethod() =>
        typeof(Rows).GetMethod("ThePrivilegeRow", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private sealed class Rows
    {
        private void TheRow(string value)
        {
        }

        private void ThePrivilegeRow(CommandPrivilegeCase privilege)
        {
        }
    }
}
