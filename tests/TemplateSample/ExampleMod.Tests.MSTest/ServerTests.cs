using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.MSTest;

namespace ExampleMod.Tests.MSTest;

/// <summary>Tests that need only a server.</summary>
[TestClass]
[Live]
public sealed class ServerTests : ServerScenarioBase
{
    [ServerScenario]
    public void TheServer_LoadsTheMod()
    {
        Assert.IsTrue(Server.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), $"The server did not see {ModUnderTest.Id}.");
        Assert.IsTrue(mod!.Enabled, mod.ToString());
        PharosAssert.NoModErrors(Server);
    }
}
