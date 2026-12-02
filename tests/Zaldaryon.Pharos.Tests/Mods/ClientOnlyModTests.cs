using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Network;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Mods;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ClientMods("TestMods/pharosclientonlymod")]
public sealed class ClientOnlyModTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    protected override string PlayerName => "ClientOnlyPilot";

    [ClientServerScenario]
    public async Task ClientOnlyMod_JoinsVanillaServerWithoutUnknownChannelTraffic()
    {
        Assert.True(Client.IsJoined);
        ClientCommandResult sendAttempt = await Client.Commands.ExecuteSuccessAsync(".pharosclientonly");
        Assert.Contains("blocked:", sendAttempt.Message);
        PharosAssert.ClientOnlyModClean(Session, "pharosclientonlymod", "pharosclientonlymod:probe");

        ModChannelDifference difference = Assert.Single(PharosAssert.ChannelDifferences(Session));
        Assert.Equal("pharosclientonlymod:probe", difference.Name);
        Assert.True(difference.ClientRegistered);
        Assert.False(difference.ServerRegistered);
        Assert.Throws<PharosAssertException>(() => PharosAssert.ChannelsMatch(Session));
    }
}

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods("TestMods/pharosrequiredservermod")]
[ClientMods]
public sealed class RequiredServerModJoinTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    protected override string PlayerName => "MissingReqMod";

    protected override bool WaitForPlayerJoinOnInit => false;

    [ClientServerScenario]
    public async Task JoinResult_ListsServerModsRequiredOnTheClient()
    {
        ClientJoinResult result = await Session.WaitForJoinResultAsync(TimeSpan.FromSeconds(90));

        Assert.Equal(ClientJoinStatus.RequiredModsMissing, result.Status);
        Assert.Contains(result.MissingMods, mod => mod.StartsWith("pharosrequiredservermod@", StringComparison.OrdinalIgnoreCase));
        Assert.False(Client.IsJoined);
    }
}

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods("TestMods/pharosoptionalservermod")]
[ClientMods]
public sealed class OptionalServerModJoinTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    protected override string PlayerName => "OptionalMod";

    [ClientServerScenario]
    public void OptionalServerMod_UnknownChannelSendIsVisibleToClient()
    {
        Assert.True(Client.IsJoined);
        Assert.NotNull(Server.Mods.Mod("pharosoptionalservermod"));
        Assert.Null(Client.Mods.Mod("pharosoptionalservermod"));

        Assert.Contains(Server.ModNetwork.Messages(), message =>
            message.Direction == ModMessageDirection.Sent && message.Channel == "pharosoptionalserver");
        Assert.Contains(Client.Logs.Warnings, entry =>
            entry.Message.Contains("server sends me channel name pharosoptionalserver", StringComparison.OrdinalIgnoreCase));
        ModChannelDifference difference = Assert.Single(PharosAssert.ChannelDifferences(Session));
        Assert.Equal("pharosoptionalserver", difference.Name);
        Assert.False(difference.ClientRegistered);
        Assert.True(difference.ServerRegistered);
        Assert.DoesNotContain(Client.Logs.Errors.Concat(Server.Logs.Errors), entry =>
            entry.Message.Contains("pharosoptionalserver", StringComparison.OrdinalIgnoreCase)
                || entry.Message.Contains("NetworkAPI", StringComparison.OrdinalIgnoreCase));
    }
}

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods("TestMods/pharosversionmod/server")]
[ClientMods("TestMods/pharosversionmod/client")]
public sealed class ModVersionMismatchTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    protected override string PlayerName => "VersionMismatch";

    [ClientServerScenario]
    public void ModVersionsMatch_ReportsDifferentVersionsForSharedModIds()
    {
        Assert.True(Client.IsJoined);
        PharosAssertException error = Assert.Throws<PharosAssertException>(() =>
            PharosAssert.ModVersionsMatch(Server, Client));
        Assert.Contains("pharosversionmod", error.Message);
        Assert.Contains("1.0.0", error.Message);
        Assert.Contains("2.0.0", error.Message);
    }
}
