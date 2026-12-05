using System.Text.Json;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.XUnit;

public sealed class ModPackAttributeTests
{
    [Fact]
    public void ModPack_StagesResolvedEntriesOnBothScenarioSides()
    {
        string expected = Path.Combine(AppContext.BaseDirectory, "ModPacks", "mods", "attribute-pack-mod");

        Assert.Equal([expected], ScenarioAttributes.ServerMods(typeof(PackScenario)));
        Assert.Equal([expected], ScenarioAttributes.ClientMods(typeof(PackScenario)));
        Assert.True(ScenarioAttributes.HasExplicitClientMods(typeof(PackScenario)));
    }

    [Fact]
    public void PackOverride_ReplacesTheDeclaredPackForOneTestProcess()
    {
        string overrideManifest = Path.Combine(Path.GetTempPath(), "pharos-pack-override-" + Guid.NewGuid().ToString("N") + ".json");
        string mod = Path.Combine(Path.GetTempPath(), "pharos-pack-override-mod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "modinfo.json"), "{\"modid\":\"overridepackmod\"}");
        File.WriteAllText(overrideManifest, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            mods = new[] { new { path = mod } },
        }));
        string? previous = Environment.GetEnvironmentVariable(ScenarioAttributes.PackOverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(ScenarioAttributes.PackOverrideVariable, overrideManifest);
            Assert.Equal([mod], ScenarioAttributes.ServerMods(typeof(PackScenario)));
            Assert.Equal([mod], ScenarioAttributes.ClientMods(typeof(PackScenario)));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScenarioAttributes.PackOverrideVariable, previous);
            if (Directory.Exists(mod)) Directory.Delete(mod, recursive: true);
            if (File.Exists(overrideManifest)) File.Delete(overrideManifest);
        }
    }

    [ModPack("ModPacks/attribute-pack.json")]
    private sealed class PackScenario
    {
    }
}
