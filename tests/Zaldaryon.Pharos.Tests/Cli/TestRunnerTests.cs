using Zaldaryon.Pharos.Cli.ParallelRuns;

namespace Zaldaryon.Pharos.Tests.Cli;

/// <summary>
/// How <c>pharos run</c> tells the test frameworks apart, and how it lists and selects TUnit tests,
/// which have no VSTest adapter.
/// </summary>
public sealed class TestRunnerTests
{
    [Theory]
    // An xUnit v2 project that references Pharos gets xunit.v3.runner.utility from the core package.
    [InlineData(nameof(TestRunnerKind.VSTest), "Category", "xunit", "xunit.v3.runner.utility", "xunit.v3.common")]
    [InlineData(nameof(TestRunnerKind.XunitV3), "Category", "xunit.v3", "xunit.v3.runner.inproc.console", "Microsoft.Testing.Platform")]
    // NUnit3TestAdapter and MSTest.TestAdapter depend on Microsoft.Testing.Platform, and serve VSTest.
    [InlineData(nameof(TestRunnerKind.VSTest), "Category", "NUnit", "NUnit3TestAdapter", "Microsoft.Testing.Platform")]
    [InlineData(nameof(TestRunnerKind.VSTest), "TestCategory", "MSTest.TestFramework", "MSTest.TestAdapter", "Microsoft.Testing.Platform")]
    [InlineData(nameof(TestRunnerKind.TUnit), "Category", "TUnit", "TUnit.Core", "TUnit.Engine", "Microsoft.Testing.Platform")]
    public void Detect_ReadsTheFrameworkFromTheDependencies(string expected, string categoryProperty, params string[] libraries)
    {
        TestRunnerKind kind = Enum.Parse<TestRunnerKind>(expected);
        string directory = Directory.CreateTempSubdirectory("pharos-runner-").FullName;
        try
        {
            string assembly = Path.Combine(directory, "My.Tests.dll");
            string entries = string.Join(",", libraries.Select(name => $"\"{name}/1.0.0\": {{ \"type\": \"package\" }}"));
            File.WriteAllText(Path.ChangeExtension(assembly, ".deps.json"), $"{{ \"libraries\": {{ {entries} }} }}");

            TestRunner runner = TestRunner.Detect(assembly);

            Assert.Equal(kind, runner.Kind);
            Assert.Equal(categoryProperty, runner.CategoryProperty);
            Assert.Equal(kind == TestRunnerKind.XunitV3, RunCommand.IsTestingPlatform(assembly));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Detect_WithoutReadableDependencies_UsesVSTest()
    {
        string directory = Directory.CreateTempSubdirectory("pharos-runner-").FullName;
        try
        {
            string assembly = Path.Combine(directory, "My.Tests.dll");
            Assert.Equal(TestRunnerKind.VSTest, TestRunner.Detect(assembly).Kind);
            File.WriteAllText(Path.ChangeExtension(assembly, ".deps.json"), "{ not json");
            Assert.Equal(TestRunnerKind.VSTest, TestRunner.Detect(assembly).Kind);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static readonly TUnitTest s_live = new("My.Mod", "ForgeTests", "Forge_heats", new HashSet<string> { "Live" });
    private static readonly TUnitTest s_quick = new("My.Mod", "ForgeTests", "Recipe_parses", new HashSet<string>());
    private static readonly TUnitTest s_other = new("My.Mod.Other", "Outer+Inner", "Works", new HashSet<string> { "Slow" });

    [Theory]
    [InlineData(null, true, true, true)]
    [InlineData("Category=Live", true, false, false)]
    [InlineData("TestCategory=Live", true, false, false)]
    [InlineData("Category!=Live", false, true, true)]
    [InlineData("FullyQualifiedName=My.Mod.ForgeTests.Forge_heats", true, false, false)]
    [InlineData("FullyQualifiedName~ForgeTests", true, true, false)]
    [InlineData("FullyQualifiedName!~ForgeTests", false, false, true)]
    [InlineData("Name=Works", false, false, true)]
    [InlineData("ClassName=My.Mod.Other.Outer+Inner", false, false, true)]
    [InlineData("(Category=Live)|(Category=Slow)", true, false, true)]
    [InlineData("FullyQualifiedName~ForgeTests&Category!=Live", false, true, false)]
    [InlineData("!(Category=Live)", false, true, true)]
    // The metadata has no display names: a DisplayName term keeps every row of the method.
    [InlineData("FullyQualifiedName=My.Mod.ForgeTests.Forge_heats&DisplayName=Forge_heats\\(1\\)", true, false, false)]
    [InlineData("FullyQualifiedName=My.Mod.ForgeTests.Forge\\(heats\\)", false, false, false)]
    public void FilterExpression_SelectsListedTUnitTests(string? filter, bool live, bool quick, bool other)
    {
        TestFilterExpression expression = TestFilterExpression.Parse(filter);

        Assert.Equal(live, expression.Matches(s_live));
        Assert.Equal(quick, expression.Matches(s_quick));
        Assert.Equal(other, expression.Matches(s_other));
    }

    [Theory]
    [InlineData("Priority=1")]
    [InlineData("Category")]
    [InlineData("(Category=Live")]
    [InlineData("Category=Live)")]
    public void FilterExpression_RejectsWhatItCannotEvaluate(string filter) =>
        Assert.Throws<FormatException>(() => TestFilterExpression.Parse(filter));

    [Fact]
    public void TreeNodeFilter_SelectsTheListedMethodsOfOneClass()
    {
        Assert.Equal("/*/My.Mod/ForgeTests/Forge_heats", TUnitTests.TreeNodeFilter([s_live]));
        Assert.Equal("/*/My.Mod/ForgeTests/(Forge_heats|Recipe_parses)", TUnitTests.TreeNodeFilter([s_quick, s_live, s_live]));
        Assert.Equal("/*/*/Global/Works", TUnitTests.TreeNodeFilter([new TUnitTest("", "Global", "Works", new HashSet<string>())]));
        Assert.Throws<ArgumentException>(() => TUnitTests.TreeNodeFilter([s_live, s_other]));
        Assert.Throws<ArgumentException>(() => TUnitTests.TreeNodeFilter([]));
    }

    [Fact]
    public void TUnitTest_NamesMatchTheTrx()
    {
        Assert.Equal("My.Mod.ForgeTests.Forge_heats", s_live.FullyQualifiedName);
        Assert.Equal("My.Mod.ForgeTests", s_live.ClassName);
        Assert.Equal("Global.Works", new TUnitTest("", "Global", "Works", new HashSet<string>()).FullyQualifiedName);
    }

    [Fact]
    public void TUnitWorker_RunsItsGroupThroughTheTreeNodeFilter()
    {
        string directory = Directory.CreateTempSubdirectory("pharos-runner-").FullName;
        try
        {
            Worker worker = new("dotnet", Path.Combine(directory, "My.Tests.dll"), directory, userFilter: "Category=Live",
                new Dictionary<string, string>(), runner: new TestRunner(TestRunnerKind.TUnit, "Category"));

            IReadOnlyList<string> command = worker.Command(3, TimeSpan.FromMinutes(5));

            Assert.Equal(["dotnet", Path.Combine(directory, "My.Tests.dll"), "--results-directory", directory,
                "--report-trx", "--report-trx-filename", "3.trx", "--no-progress", "--no-ansi"], command);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
