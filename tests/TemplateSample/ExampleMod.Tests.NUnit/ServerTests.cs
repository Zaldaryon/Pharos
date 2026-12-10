using NUnit.Framework;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.NUnit;

namespace ExampleMod.Tests.NUnit;

/// <summary>Tests that need only a server.</summary>
public sealed class ServerTests : ServerScenarioBase
{
    [ServerScenario]
    public void TheServer_LoadsTheMod()
    {
        Assert.That(Server.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod), Is.True, $"The server did not see {ModUnderTest.Id}.");
        Assert.That(mod!.Enabled, Is.True, mod.ToString());
        PharosAssert.NoModErrors(Server);
    }
}
