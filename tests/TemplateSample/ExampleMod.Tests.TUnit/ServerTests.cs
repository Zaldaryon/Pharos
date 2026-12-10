using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.TUnit;

namespace ExampleMod.Tests.TUnit;

/// <summary>Tests that need only a server.</summary>
public sealed class ServerTests : ServerScenarioBase
{
    [Test]
    [ServerScenario]
    public async Task TheServer_LoadsTheMod()
    {
        bool loaded = Server.Mods.Loaded.TryGetValue(ModUnderTest.Id, out LoadedMod? mod);
        await Assert.That(loaded).IsTrue().Because($"The server did not see {ModUnderTest.Id}.");
        await Assert.That(mod!.Enabled).IsTrue().Because(mod.ToString());
        PharosAssert.NoModErrors(Server);
    }
}
