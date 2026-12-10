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

/// <summary>Tests that need only a server.</summary>
#if (framework == "mstest")
[TestClass]
[Live]
#elif (framework == "xunit2" || framework == "xunit3")
[Trait(PharosTraits.Category, PharosTraits.Live)]
#endif
public sealed class ServerTests : ServerScenarioBase
{
#if (framework == "tunit")
    [Test]
    [ServerScenario]
    public async Task TheServer_LoadsTheMod()
    {
        bool loaded = Server.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod);
        await Assert.That(loaded).IsTrue().Because($"The server did not see {ModUnderTest.Id}.");
        await Assert.That(mod!.Enabled).IsTrue().Because(mod.ToString());
        PharosAssert.NoModErrors(Server);
    }
#else
    [ServerScenario]
    public void TheServer_LoadsTheMod()
    {
#if (framework == "nunit")
        Assert.That(Server.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), Is.True, $"The server did not see {ModUnderTest.Id}.");
        Assert.That(mod!.Enabled, Is.True, mod.ToString());
#elif (framework == "mstest")
        Assert.IsTrue(Server.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), $"The server did not see {ModUnderTest.Id}.");
        Assert.IsTrue(mod!.Enabled, mod.ToString());
#else
        Assert.True(Server.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), $"The server did not see {ModUnderTest.Id}.");
        Assert.True(mod.Enabled, mod.ToString());
#endif
        PharosAssert.NoModErrors(Server);
    }
#endif
}
