using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.TUnit;

namespace ExampleMod.Tests.TUnit;

/// <summary>Tests in which an engine-mode client joins the server. See docs/writing-client-server-scenarios.md.</summary>
public sealed class ClientServerTests : ClientServerScenarioBase
{
    [Test]
    [ClientServerScenario]
    public async Task TheClient_JoinsWithTheMod()
    {
        bool loaded = Client.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod);
        await Assert.That(loaded).IsTrue().Because($"The client did not see {ModUnderTest.Id}.");
        await Assert.That(mod!.Enabled).IsTrue().Because(mod.ToString());
        PharosAssert.NoModErrors(Client);
        await Assert.That(Server.AllOnlinePlayers.Length).IsEqualTo(1);
    }
}
