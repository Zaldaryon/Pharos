using System.Reflection;
using System.Reflection.Emit;
using Xunit;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.XUnit;

public sealed class ScenarioClientModsTests
{
    [Fact]
    public void ClientMods_UsesExplicitDeclarationsInsteadOfLegacyPaths()
    {
        Assert.Equal(new[] { "explicit" }, ScenarioAttributes.ClientMods(typeof(ExplicitClientMods)));
        Assert.Empty(ScenarioAttributes.ClientMods(typeof(ExplicitEmptyClientMods)));
    }

    [Fact]
    public void ClientMods_FallsBackToLegacyPharosModsThroughInheritance()
    {
        Assert.Equal(new[] { "legacy-base" }, ScenarioAttributes.ClientMods(typeof(LegacyClientMods)));
    }

    [Fact]
    public void ClientMods_ReadsAnAssemblyLevelDeclaration()
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("PharosClientModsAssemblyFixture"), AssemblyBuilderAccess.Run);
        ConstructorInfo constructor = typeof(ClientModsAttribute).GetConstructor([typeof(string[])])!;
        assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, new object[] { new[] { "assembly-client" } }));
        Type testClass = assembly.DefineDynamicModule("main").DefineType("AssemblyClientModsFixture").CreateType()!;

        Assert.Equal(new[] { "assembly-client" }, ScenarioAttributes.ClientMods(testClass));
    }

    [PharosMods("legacy-base")]
    private abstract class LegacyBase { }

    private sealed class LegacyClientMods : LegacyBase { }

    [ClientMods("explicit")]
    private sealed class ExplicitClientMods : LegacyBase { }

    [ClientMods]
    private sealed class ExplicitEmptyClientMods : LegacyBase { }
}
