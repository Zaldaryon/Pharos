#if (framework == "nunit")
using NUnit.Framework;
#elif (framework == "mstest")
using Microsoft.VisualStudio.TestTools.UnitTesting;
#elif (framework == "xunit2" || framework == "xunit3")
using Xunit;
#endif
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;
#if (framework == "xunit3")
using Zaldaryon.Pharos.XUnit.V3;
#elif (framework == "nunit")
using Zaldaryon.Pharos.NUnit;
#elif (framework == "mstest")
using Zaldaryon.Pharos.MSTest;
#elif (framework == "tunit")
using Zaldaryon.Pharos.TUnit;
#endif

namespace PharosModTests;

/// <summary>Tests in which an engine-mode client joins the server. See docs/writing-client-server-scenarios.md.</summary>
#if (framework == "mstest")
[TestClass]
[Live]
#elif (framework == "xunit2" || framework == "xunit3")
[Trait(PharosTraits.Category, PharosTraits.Live)]
#endif
public sealed class ClientServerTests : ClientServerScenarioBase
{
#if (framework == "tunit")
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
#else
    [ClientServerScenario]
    public void TheClient_JoinsWithTheMod()
    {
#if (framework == "nunit")
        Assert.That(Client.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), Is.True, $"The client did not see {ModUnderTest.Id}.");
        Assert.That(mod!.Enabled, Is.True, mod.ToString());
        PharosAssert.NoModErrors(Client);
        Assert.That(Server.AllOnlinePlayers, Has.Length.EqualTo(1));
#elif (framework == "mstest")
        Assert.IsTrue(Client.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), $"The client did not see {ModUnderTest.Id}.");
        Assert.IsTrue(mod!.Enabled, mod.ToString());
        PharosAssert.NoModErrors(Client);
        Assert.AreEqual(1, Server.AllOnlinePlayers.Length);
#else
        Assert.True(Client.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), $"The client did not see {ModUnderTest.Id}.");
        Assert.True(mod.Enabled, mod.ToString());
        PharosAssert.NoModErrors(Client);
        Assert.Single(Server.AllOnlinePlayers);
#endif
    }
#endif
}
