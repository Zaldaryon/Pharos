using NUnit.Framework;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.NUnit;

namespace ExampleMod.Tests.NUnit;

/// <summary>Tests in which an engine-mode client joins the server. See docs/writing-client-server-scenarios.md.</summary>
public sealed class ClientServerTests : ClientServerScenarioBase
{
    [ClientServerScenario]
    public void TheClient_JoinsWithTheMod()
    {
        Assert.That(Client.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), Is.True, $"The client did not see {ModUnderTest.Id}.");
        Assert.That(mod!.Enabled, Is.True, mod.ToString());
        PharosAssert.NoModErrors(Client);
        Assert.That(Server.AllOnlinePlayers, Has.Length.EqualTo(1));
    }
}
