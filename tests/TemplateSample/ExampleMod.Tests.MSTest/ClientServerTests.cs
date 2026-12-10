using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.MSTest;

namespace ExampleMod.Tests.MSTest;

/// <summary>Tests in which an engine-mode client joins the server. See docs/writing-client-server-scenarios.md.</summary>
[TestClass]
[Live]
public sealed class ClientServerTests : ClientServerScenarioBase
{
    [ClientServerScenario]
    public void TheClient_JoinsWithTheMod()
    {
        Assert.IsTrue(Client.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), $"The client did not see {ModUnderTest.Id}.");
        Assert.IsTrue(mod!.Enabled, mod.ToString());
        PharosAssert.NoModErrors(Client);
        Assert.AreEqual(1, Server.AllOnlinePlayers.Length);
    }
}
