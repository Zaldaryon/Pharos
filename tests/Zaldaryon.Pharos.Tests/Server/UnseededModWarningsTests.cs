using PharosHookMod;
using Xunit;
using Zaldaryon.Pharos.World;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods(FromProject = "../../../TestMods/pharoshookmod/PharosHookMod.csproj")]
[Seeded(342)]
public sealed class UnseededModWarningsTests : ServerScenarioBase
{
    [ServerScenario]
    public void LoadedModRandomSource_IsListedAndReportedAsWarning()
    {
        string member = $"{typeof(UnseededRandomFixture).FullName}.{nameof(UnseededRandomFixture.Draw)}";
        IReadOnlyList<UnseededRandom> unseeded = Server!.Random.Unseeded;

        Assert.Contains(unseeded, source => source.Assembly == typeof(PharosHookModSystem).Assembly && source.Member == member);
        Assert.Contains($"Warning: mod 'PharosHookMod' has unseeded random source {member}", RandomSeeding.Notes?.Text ?? "");
    }
}
