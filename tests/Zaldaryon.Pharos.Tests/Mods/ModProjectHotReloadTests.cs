using System.Text.Json;
using Vintagestory.Common;
using Vintagestory.API.Config;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Mods;

/// <summary>Project-backed mod builds load with symbols and can refresh changed asset files.</summary>
[Collection("Sequential")]
[ServerMods(FromProject = "../../../TestMods/pharosprojectmod/PharosProjectMod.csproj", HotReload = true)]
public sealed class ModProjectHotReloadTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public async Task ReloadModAsync_RefreshesProjectAssetsOnTheJoinedClient()
    {
        Assert.Equal("Before reload", Client!.RunOnClientThread(() => Lang.Get("pharosprojectmod:reload")));
        Assert.Equal(ModStatus.Enabled, Assert.IsType<LoadedMod>(Client.Mods.Mod("pharosprojectmod")).Status);
        Assert.Equal(ModStatus.Enabled, Assert.IsType<LoadedMod>(Server.Mods.Mod("pharosprojectmod")).Status);
        LoadedSystem clientSystem = Assert.Single(Client.Mods.Systems.Where(system =>
            system.Key == "pharosprojectmod:PharosProjectModSystem"));
        Assert.Equal("PharosProjectMod", clientSystem.Type.Assembly.GetName().Name);
        Assert.True(clientSystem.Ran);
        LoadedSystem serverSystem = Assert.Single(Server.Mods.Systems.Where(system =>
            system.Key == "pharosprojectmod:PharosProjectModSystem"));
        Assert.Equal("PharosProjectMod", serverSystem.Type.Assembly.GetName().Name);
        Assert.True(serverSystem.Ran);

        string projectDirectory = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "../../../TestMods/pharosprojectmod"));
        string translationPath = Path.Combine(projectDirectory, "assets", "pharosprojectmod", "lang", "en.json");
        string original = await File.ReadAllTextAsync(translationPath);
        try
        {
            await File.WriteAllTextAsync(translationPath, JsonSerializer.Serialize(new { reload = "After reload" }));

            IReadOnlyList<ReloadResult> results = await Client.ReloadModAsync("pharosprojectmod");

            Assert.Equal(["lang", "shapes", "textures", "shaders"], results.Select(result => result.Category.Code));
            Assert.All(results, result => Assert.True(result.Succeeded));
            Assert.Equal("After reload", Client.RunOnClientThread(() => Lang.Get("pharosprojectmod:reload")));
        }
        finally
        {
            await File.WriteAllTextAsync(translationPath, original);
        }
    }
}
