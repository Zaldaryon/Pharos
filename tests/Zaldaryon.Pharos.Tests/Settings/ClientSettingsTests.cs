using Vintagestory.Client;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Settings;

public class ClientSettingsProfileTests
{
    private sealed class FourFactorSpace : IClientSettingsSpace
    {
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = [
            new("guiScale", 0.5f, 1f, 4f),
            new("fontSize", 0.75f, 1f),
            new("showBlockInfoHud", false, true),
            new("viewDistance", 64, 256, 512),
        ];
    }

    private sealed class DuplicateKeySpace : IClientSettingsSpace
    {
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = [
            new("guiScale", 1f, 2f),
            new("GUISCALE", 1f, 4f),
        ];
    }

    public sealed class AttributeSpace : IClientSettingsSpace
    {
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = [new("guiScale", 1f, 2f), new("fontSize", 1f, 1.2f)];
    }

    [Fact]
    public void Presets_MirrorTheGamesGraphicsPresets()
    {
        ClientSettingsProfile high = ClientSettingsProfile.Preset("high");

        Assert.Equal(GraphicsPreset.High.ViewDistance, high.Values["viewDistance"]);
        Assert.Equal(GraphicsPreset.High.SSAO, high.Values["ssaoquality"]);
        Assert.Contains("minimum", ClientSettingsProfile.Presets.Keys);
        Assert.DoesNotContain("custom", ClientSettingsProfile.Presets.Keys);
    }

    [Fact]
    public void Preset_RejectsUnknownNames()
    {
        Assert.Throws<ArgumentException>(() => ClientSettingsProfile.Preset("potato"));
    }

    [Fact]
    public void With_OverridesSingleValues()
    {
        ClientSettingsProfile profile = ClientSettingsProfile.Preset("low").With(("viewDistance", 48));

        Assert.Equal(48, profile.Values["viewdistance"]);
        Assert.Equal("low", profile.Name);
    }

    [Fact]
    public void MatrixAttribute_YieldsOneProfilePerPreset()
    {
        var rows = new ClientSettingsMatrixAttribute("minimum", "high").GetData(null!).ToList();

        Assert.Equal(["minimum", "high"], rows.Select(r => ((ClientSettingsProfile)r[0]).Name));
    }

    [Fact]
    public void PairwiseGenerator_CoversEveryPairAndIsDeterministic()
    {
        FourFactorSpace space = new();

        IReadOnlyList<ClientSettingsProfile> firstRun = ClientSettingsPairwiseGenerator.Generate(space);
        IReadOnlyList<ClientSettingsProfile> secondRun = ClientSettingsPairwiseGenerator.Generate(space);

        Assert.Equal(Signatures(firstRun), Signatures(secondRun));
        Assert.All(firstRun, profile => Assert.Equal(space.Factors.Count, profile.Values.Count));
        Assert.True(firstRun.Count < 3 * 2 * 2 * 3);
        AssertPairwiseCoverage(space, firstRun);

        Assert.Equal(firstRun.Count, firstRun.Select(profile => string.Join("|", profile.Values.OrderBy(value => value.Key).Select(value => $"{value.Key}={value.Value}"))).Distinct().Count());
    }

    [Fact]
    public void PairwiseGenerator_CoversEveryValueForOneFactor()
    {
        IReadOnlyList<ClientSettingsProfile> rows = ClientSettingsPairwiseGenerator.Generate(new OneFactorSpace());

        Assert.Equal([0, 1, 2], rows.Select(row => row.Values["particleLevel"]));
    }

    [Fact]
    public void PairwiseGenerator_RejectsDuplicateSettingKeys()
    {
        Assert.Throws<ArgumentException>(() => ClientSettingsPairwiseGenerator.Generate(new DuplicateKeySpace()));
    }

    [Fact]
    public void SettingsSpaces_ExposeTheBuiltInFactors()
    {
        IClientSettingsSpace[] spaces = [new SettingsSpaces.Graphics(), new SettingsSpaces.Interface(), new SettingsSpaces.Extremes()];

        Assert.Equal(
            ["viewDistance", "smoothShadows", "fxaa", "ssaoquality", "wavingStuff", "liquidFoamAndShinyEffect", "bloom", "godRays", "shadowMapQuality", "particleLevel", "maxDynamicLights", "ssaa", "lodBiasFar", "transparentRenderPass"],
            spaces[0].Factors.Select(factor => factor.Key));
        Assert.Equal(["guiScale", "fontSize", "guiColorsPreset", "showBlockInfoHud", "showCoordinateHud"], spaces[1].Factors.Select(factor => factor.Key));
        Assert.Equal([0.5f, 1f, 4f], spaces[1].Factors[0].Values);
        Assert.Equal([0.75f, 1f, 1.25f], spaces[1].Factors[1].Values);
        Assert.Equal([1, 2, 3], spaces[1].Factors[2].Values);
        Assert.Equal(["guiScale", "fontSize"], spaces[2].Factors.Select(factor => factor.Key));
        Assert.Equal([0.5f, 4f], spaces[2].Factors[0].Values);
        Assert.Equal([0.75f, 1.25f], spaces[2].Factors[1].Values);
        Assert.All(spaces, space => AssertPairwiseCoverage(space, ClientSettingsPairwiseGenerator.Generate(space)));
    }

    [Fact]
    public void Factor_RejectsUnsupportedAndDuplicateValues()
    {
        Assert.Throws<ArgumentException>(() => new ClientSettingsFactor("viewDistance", 64L, 128L));
        Assert.Throws<ArgumentException>(() => new ClientSettingsFactor("guiScale", 1f, 1f));
        Assert.Throws<ArgumentException>(() => new ClientSettingsFactor("guiScale", float.NaN));
    }

    [Theory]
    [ClientSettingsPairwise(typeof(AttributeSpace))]
    public void PairwiseAttribute_ProvidesProfiles(ClientSettingsProfile profile)
    {
        Assert.Equal(["fontSize", "guiScale"], profile.Values.Keys.OrderBy(key => key));
    }

    private static string[] Signatures(IEnumerable<ClientSettingsProfile> profiles) =>
        [.. profiles.Select(profile => $"{profile.Name}:{string.Join("|", profile.Values.OrderBy(value => value.Key).Select(value => $"{value.Key}={value.Value}"))}")];

    private static void AssertPairwiseCoverage(IClientSettingsSpace space, IReadOnlyList<ClientSettingsProfile> profiles)
    {
        foreach ((ClientSettingsFactor factor, int factorIndex) in space.Factors.Select((factor, index) => (factor, index)))
        {
            foreach (object value in factor.Values)
            {
                Assert.Contains(profiles, profile => Equals(profile.Values[factor.Key], value));
            }

            for (int otherIndex = factorIndex + 1; otherIndex < space.Factors.Count; otherIndex++)
            {
                ClientSettingsFactor otherFactor = space.Factors[otherIndex];
                foreach (object value in factor.Values)
                {
                    foreach (object otherValue in otherFactor.Values)
                    {
                        Assert.Contains(profiles, profile =>
                            Equals(profile.Values[factor.Key], value) && Equals(profile.Values[otherFactor.Key], otherValue));
                    }
                }
            }
        }
    }

    private sealed class OneFactorSpace : IClientSettingsSpace
    {
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = [new("particleLevel", 0, 1, 2)];
    }
}

[Collection("Sequential")]
[ClientSetting("viewDistance", 32)]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public class LiveClientSettingsTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public void ClassSetting_IsAppliedOnceTheClientHasJoined()
    {
        Assert.Equal(32, Client!.Settings.Get("viewDistance"));
    }

    [ClientServerScenario]
    public async Task Apply_ChangesLiveAndRestoresOnDispose()
    {
        object? before = Client!.Settings.Get("particleLevel");

        using (Client.Settings.Apply(ClientSettingsProfile.Of("test", ("particleLevel", 7))))
        {
            Assert.Equal(7, Client.Settings.Get("particleLevel"));
            await Session!.StepFramesAsync(2);
        }

        Assert.Equal(before, Client.Settings.Get("particleLevel"));
    }

    [ClientServerScenario]
    public async Task UseColorPreset_NotifiesTheGameAndRestoresOnDispose()
    {
        HeadlessClient client = Client!;
        int beforePreset = Convert.ToInt32(client.Settings.Get("guiColorsPreset"));
        int beforeColor = ReadColor(client);
        int testPreset = beforePreset == 2 ? 3 : 2;

        await using (await client.Settings.UseColorPresetAsync(testPreset))
            Assert.NotEqual(beforeColor, ReadColor(client));

        Assert.Equal(beforePreset, client.Settings.Get("guiColorsPreset"));
        Assert.Equal(beforeColor, ReadColor(client));
    }

    [ClientServerScenario]
    public async Task Apply_TransparentRenderPassRebuildsAndRenders()
    {
        HeadlessClient client = Client!;
        bool before = Convert.ToBoolean(client.Settings.Get("transparentRenderPass"));

        using (client.Settings.Apply(ClientSettingsProfile.Of("toggle OIT", ("transparentRenderPass", !before))))
        {
            await Session!.StepFramesAsync(2);
            Assert.Equal(!before, client.Settings.Get("transparentRenderPass"));
            Assert.True(client.CaptureFrame().RawRgba.Distinct().Count() > 4);
        }

        await Session!.StepFramesAsync(2);
        Assert.Equal(before, client.Settings.Get("transparentRenderPass"));
    }

    private static int ReadColor(HeadlessClient client) =>
        client.RunOnClientThread(() => client.Client.api.ColorPreset.GetColor("voxelColorGreen"));

    [ClientServerScenario]
    public void Set_RejectsValuesOfTheWrongType()
    {
        Assert.Throws<ArgumentException>(() => Client!.Settings.Set("viewDistance", "far"));
    }

    [ClientServerScenario]
    public void Apply_RemovesANewlyAddedModSettingWhenRestored()
    {
        HeadlessClient client = Client!;
        using (client.Settings.Apply(ClientSettingsProfile.Of("new mod setting", ("pharos:test-setting", 1))))
        {
            Assert.Equal(1, client.Settings.Get("pharos:test-setting"));
        }

        Assert.Null(client.Settings.Get("pharos:test-setting"));
    }

    [ClientServerScenario]
    public void Apply_RestoresPartialChangesWhenAProfileValueCannotBeConverted()
    {
        HeadlessClient client = Client!;
        object? beforeViewDistance = client.Settings.Get("viewDistance");
        ClientSettingsProfile invalid = ClientSettingsProfile.Of(
            "invalid mixed profile",
            ("pharos:test-setting", 1),
            ("viewDistance", "far"));

        Assert.Throws<ArgumentException>(() => client.Settings.Apply(invalid));

        Assert.Null(client.Settings.Get("pharos:test-setting"));
        Assert.Equal(beforeViewDistance, client.Settings.Get("viewDistance"));
    }

    [ClientServerScenario]
    public void Apply_RequiresRestorationHandlesInReverseApplicationOrder()
    {
        HeadlessClient client = Client!;
        IDisposable outer = client.Settings.Apply(ClientSettingsProfile.Of("outer setting", ("pharos:outer-setting", 1)));
        IDisposable inner = client.Settings.Apply(ClientSettingsProfile.Of("inner setting", ("pharos:inner-setting", 2)));

        try
        {
            Assert.Throws<InvalidOperationException>(() => outer.Dispose());
        }
        finally
        {
            inner.Dispose();
            outer.Dispose();
        }

        Assert.Null(client.Settings.Get("pharos:outer-setting"));
        Assert.Null(client.Settings.Get("pharos:inner-setting"));
    }

    [ClientServerScenario]
    public async Task ViewDistance_WaitsUntilItsChunkRadiusIsMeshed()
    {
        HeadlessClient client = Client!;
        const int requestedViewDistance = 64;
        int previousViewDistance = Convert.ToInt32(client.Settings.Get("viewDistance"), System.Globalization.CultureInfo.InvariantCulture);
        using IDisposable restore = client.Settings.Apply(ClientSettingsProfile.Of("view distance baseline", ("viewDistance", previousViewDistance)));
        string playerName = client.RunOnClientThread(() => client.Client.player.PlayerName);

        await client.Settings.SetAsync("viewDistance", requestedViewDistance);
        // The game can clamp this request differently per platform; the server receives the effective value.
        int effectiveViewDistance = Convert.ToInt32(client.Settings.Get("viewDistance"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(effectiveViewDistance, previousViewDistance, requestedViewDistance);
        await Session!.WaitForChunkRadiusAsync(2, maxFrames: 3000);

        Assert.Equal(effectiveViewDistance, client.Settings.Get("viewDistance"));
        (int serverDistance, int sentRadius) = Server.RunOnGameThread(() =>
        {
            Vintagestory.Server.ConnectedClient? connected = Server.Server.GetClientByPlayername(playerName);
            return connected == null ? (-1, -1) : (connected.WorldData.Viewdistance, connected.CurrentChunkSentRadius);
        });
        Assert.Equal(effectiveViewDistance, serverDistance);
        Assert.True(sentRadius >= 2, $"Server only sent chunk radius {sentRadius}.");
    }

    [ClientServerTheory]
    [ClientSettingsMatrix("minimum", "high")]
    public async Task EachPreset_RendersAfterTheShadersReload(ClientSettingsProfile profile)
    {
        using IDisposable _ = Client!.Settings.Apply(profile);
        await Session!.StepFramesAsync(10);

        Assert.Equal(profile.Values["ssaoquality"], Client.Settings.Get("ssaoquality"));
        Assert.NotNull(Client.CaptureFrame());
        Assert.True(Client.IsJoined);
    }
}
