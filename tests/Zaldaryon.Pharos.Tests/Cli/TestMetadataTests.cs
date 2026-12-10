using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using Zaldaryon.Pharos.Cli.ParallelRuns;

namespace Zaldaryon.Pharos.Tests.Cli;

/// <summary>
/// pharos run lists TUnit tests, and finds MSTest scenarios, from metadata. These compile a test
/// assembly whose scenarios come from a base class in another assembly, as a mod's smoke test
/// inherits ModSmokeTest from the adapter package.
/// </summary>
public sealed class TestMetadataTests : IDisposable
{
    private const string Frameworks = """
        namespace TUnit.Core
        {
            public sealed class TestAttribute : System.Attribute { }
            public sealed class InheritsTestsAttribute : System.Attribute { }
            public sealed class CategoryAttribute(string category) : System.Attribute { public string Category { get; } = category; }
        }
        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            public class TestMethodAttribute : System.Attribute { }
            public sealed class TestClassAttribute : System.Attribute { }
            public sealed class TestCategoryAttribute(string category) : System.Attribute { public string Category { get; } = category; }
        }
        namespace Zaldaryon.Pharos.TUnit
        {
            public sealed class ServerScenarioAttribute : System.Attribute { }
        }
        namespace Zaldaryon.Pharos.MSTest
        {
            public sealed class ClientServerScenarioAttribute : Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute { }
        }
        """;

    private const string Package = """
        namespace Adapter
        {
            public abstract class SmokeTest<T>
            {
                [TUnit.Core.Test, Zaldaryon.Pharos.TUnit.ServerScenario]
                [Zaldaryon.Pharos.MSTest.ClientServerScenario]
                public void Boots() { }

                [TUnit.Core.Test, TUnit.Core.Category("Slow")]
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
                public void Plain() { }

                [TUnit.Core.Test, Zaldaryon.Pharos.TUnit.ServerScenario]
                [Zaldaryon.Pharos.MSTest.ClientServerScenario]
                public void Hidden() { }
            }
        }
        """;

    private const string Tests = """
        namespace My.Mod
        {
            [TUnit.Core.InheritsTests]
            [Microsoft.VisualStudio.TestTools.UnitTesting.TestClass]
            public sealed class ForgeSmoke : Adapter.SmokeTest<int>
            {
                public new void Hidden() { }

                [TUnit.Core.Test]
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestCategory("Live")]
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
                public void Own() { }
            }

            public sealed class NotInheriting : Adapter.SmokeTest<int> { }

            public static class Outer
            {
                public sealed class Inner
                {
                    [TUnit.Core.Test, Zaldaryon.Pharos.TUnit.ServerScenario]
                    public void Nested() { }
                }
            }
        }
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("pharos-metadata-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void TUnit_ListsInheritedTests_OnlyForClassesThatInheritThem()
    {
        string assembly = Build();

        IReadOnlyList<TUnitTest> tests = TestMetadata.List(assembly, TestMetadataFramework.TUnit);

        Assert.Equal(
            ["My.Mod.ForgeSmoke.Boots", "My.Mod.ForgeSmoke.Own", "My.Mod.ForgeSmoke.Plain", "My.Mod.Outer+Inner.Nested"],
            tests.Select(test => test.FullyQualifiedName).Order(StringComparer.Ordinal));
        Assert.Contains("Live", tests.Single(test => test.Method == "Boots").Categories);
        Assert.Equal(["Slow"], tests.Single(test => test.Method == "Plain").Categories);
        Assert.Contains("Live", tests.Single(test => test.Method == "Nested").Categories);
    }

    [Fact]
    public void MSTest_FindsInheritedScenarios_AsLive()
    {
        string assembly = Build();

        IReadOnlyList<TUnitTest> tests = TestMetadata.List(assembly, TestMetadataFramework.MSTest);

        Assert.Equal(
            ["My.Mod.ForgeSmoke.Boots", "My.Mod.ForgeSmoke.Own", "My.Mod.NotInheriting.Boots", "My.Mod.NotInheriting.Hidden"],
            tests.Where(test => test.Categories.Contains("Live")).Select(test => test.FullyQualifiedName).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(tests, test => test.Method == "Hidden" && test.Class == "ForgeSmoke");
    }

    [Fact]
    public void ABaseClassOutsideTheOutput_EndsTheWalk()
    {
        string assembly = Build();
        File.Delete(Path.Combine(_directory, "Adapter.dll"));

        IReadOnlyList<TUnitTest> tests = TestMetadata.List(assembly, TestMetadataFramework.TUnit);

        Assert.Equal(["My.Mod.ForgeSmoke.Own", "My.Mod.Outer+Inner.Nested"], tests.Select(test => test.FullyQualifiedName).Order(StringComparer.Ordinal));
    }

    private string Build()
    {
        MetadataReference runtime = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        string frameworks = Emit("Frameworks", Frameworks, runtime);
        string package = Emit("Adapter", Package, runtime, MetadataReference.CreateFromFile(frameworks));
        return Emit("My.Mod.Tests", Tests, runtime, MetadataReference.CreateFromFile(frameworks), MetadataReference.CreateFromFile(package));
    }

    private string Emit(string name, string source, params MetadataReference[] references)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        string path = Path.Combine(_directory, name + ".dll");
        Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(path);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return path;
    }
}
