using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Zaldaryon.Pharos.Cli.ParallelRuns;

/// <summary>How <c>pharos run</c> lists and runs the tests of an assembly.</summary>
internal enum TestRunnerKind
{
    /// <summary>
    /// <c>dotnet vstest</c>: xUnit v2, NUnit and MSTest, whose adapters also serve VSTest when the
    /// project enables Microsoft.Testing.Platform.
    /// </summary>
    VSTest,

    /// <summary>The xUnit v3 test application and its own command line (<c>-list</c>, <c>-method</c>).</summary>
    XunitV3,

    /// <summary>
    /// A TUnit test application on Microsoft.Testing.Platform. It has no VSTest adapter and lists
    /// tests by display name only, so <c>pharos run</c> lists them from the assembly's metadata and
    /// selects them with <c>--treenode-filter</c>.
    /// </summary>
    TUnit,
}

/// <summary>The test framework of an assembly, read from its <c>.deps.json</c>.</summary>
/// <param name="Kind">How the tests are listed and run.</param>
/// <param name="CategoryProperty">
/// The filter property that holds test categories: <c>TestCategory</c> for MSTest, which does not
/// read <c>Category</c>, and <c>Category</c> for the others.
/// </param>
internal sealed record TestRunner(TestRunnerKind Kind, string CategoryProperty)
{
    /// <summary>Whether the tests are MSTest's, whose scenario attributes cannot add a category.</summary>
    public bool IsMSTest => CategoryProperty == "TestCategory";

    /// <summary>The runner of <paramref name="assembly"/>; VSTest when its dependencies cannot be read.</summary>
    public static TestRunner Detect(string assembly)
    {
        HashSet<string> libraries = Libraries(Path.ChangeExtension(assembly, ".deps.json"));
        TestRunnerKind kind = libraries.Contains("TUnit.Engine") ? TestRunnerKind.TUnit
            // The in-process console runner gives an xUnit v3 test application its command line.
            // xunit.v3.runner.utility alone, which every Pharos test project gets from the core
            // package, does not.
            : libraries.Contains("xunit.v3.runner.inproc.console") ? TestRunnerKind.XunitV3
            : TestRunnerKind.VSTest;
        string category = libraries.Contains("MSTest.TestAdapter") ? "TestCategory" : XUnit.PharosTraits.Category;
        return new TestRunner(kind, category);
    }

    private static HashSet<string> Libraries(string deps)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(deps)) return names;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(deps));
            if (document.RootElement.TryGetProperty("libraries", out JsonElement libraries) && libraries.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty library in libraries.EnumerateObject())
                {
                    int slash = library.Name.IndexOf('/');
                    names.Add(slash < 0 ? library.Name : library.Name[..slash]);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable file names no framework: the tests go to VSTest, which reports why it
            // cannot run them.
        }

        return names;
    }
}

/// <summary>A test method, read from the assembly's metadata.</summary>
/// <param name="Namespace">The namespace of the class, empty for none.</param>
/// <param name="Class">The class name, nested classes joined with <c>+</c>.</param>
/// <param name="Method">The method name.</param>
/// <param name="Categories">Its categories and its class's, <c>Live</c> for a Pharos scenario.</param>
internal sealed record TUnitTest(string Namespace, string Class, string Method, IReadOnlySet<string> Categories)
{
    /// <summary>The name <c>pharos run</c> and the TRX give the test: <c>Namespace.Class.Method</c>.</summary>
    public string FullyQualifiedName => (Namespace.Length == 0 ? "" : Namespace + ".") + Class + "." + Method;

    /// <summary>The class part of <see cref="FullyQualifiedName"/>.</summary>
    public string ClassName => (Namespace.Length == 0 ? "" : Namespace + ".") + Class;
}

/// <summary>Selects the tests of a TUnit test application.</summary>
internal static class TUnitTests
{
    /// <summary>
    /// The <c>[Test]</c> methods of <paramref name="assembly"/>, with the ones a class marked
    /// <c>[InheritsTests]</c> inherits. TUnit discovers tests from the same attributes.
    /// </summary>
    public static IReadOnlyList<TUnitTest> List(string assembly) => TestMetadata.List(assembly, TestMetadataFramework.TUnit);

    /// <summary>
    /// The <c>--treenode-filter</c> that runs exactly <paramref name="tests"/>, all of one class:
    /// <c>/*/Namespace/Class/(A|B)</c>. Every row of a parameterized test runs.
    /// </summary>
    public static string TreeNodeFilter(IReadOnlyList<TUnitTest> tests)
    {
        if (tests.Count == 0) throw new ArgumentException("A worker runs at least one test.", nameof(tests));
        TUnitTest first = tests[0];
        if (tests.Any(test => test.Namespace != first.Namespace || test.Class != first.Class))
            throw new ArgumentException("A TUnit worker runs the tests of one class.", nameof(tests));

        string[] methods = tests.Select(test => test.Method).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string method = methods.Length == 1 ? methods[0] : "(" + string.Join('|', methods) + ")";
        return $"/*/{(first.Namespace.Length == 0 ? "*" : first.Namespace)}/{first.Class}/{method}";
    }
}

/// <summary>
/// Evaluates a VSTest filter expression against a test that <c>pharos run</c> listed itself, for
/// runners that cannot apply one: <c>FullyQualifiedName</c>, <c>Name</c> (the method),
/// <c>ClassName</c> and <c>Category</c> (also spelt <c>TestCategory</c>, <c>Trait</c> or
/// <c>Traits</c>), with <c>=</c>, <c>!=</c>, <c>~</c> and <c>!~</c>, combined with <c>&amp;</c>,
/// <c>|</c>, <c>!</c> and parentheses.
/// </summary>
/// <remarks>
/// <c>DisplayName</c> is accepted and matches every test: the metadata has no display names, so a
/// filter on one selects every row of the methods it names, and the run reports each row.
/// </remarks>
internal sealed class TestFilterExpression
{
    private readonly Func<TUnitTest, bool> _match;

    private TestFilterExpression(Func<TUnitTest, bool> match) => _match = match;

    /// <summary>Whether <paramref name="test"/> passes the filter.</summary>
    public bool Matches(TUnitTest test) => _match(test);

    /// <summary>Parses <paramref name="filter"/>; null or blank matches every test.</summary>
    /// <exception cref="FormatException">The filter is not valid, or names another property.</exception>
    public static TestFilterExpression Parse(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return new TestFilterExpression(_ => true);
        Parser parser = new(filter);
        Func<TUnitTest, bool> match = parser.Or();
        parser.SkipSpaces();
        if (!parser.AtEnd) throw new FormatException($"Unexpected '{filter[parser.Position..]}' in the filter '{filter}'.");
        return new TestFilterExpression(match);
    }

    private sealed class Parser(string text)
    {
        public int Position { get; private set; }

        public bool AtEnd => Position >= text.Length;

        public void SkipSpaces()
        {
            while (!AtEnd && char.IsWhiteSpace(text[Position])) Position++;
        }

        public Func<TUnitTest, bool> Or()
        {
            Func<TUnitTest, bool> left = And();
            while (Take('|'))
            {
                Func<TUnitTest, bool> first = left, second = And();
                left = test => first(test) || second(test);
            }

            return left;
        }

        private Func<TUnitTest, bool> And()
        {
            Func<TUnitTest, bool> left = Unary();
            while (Take('&'))
            {
                Func<TUnitTest, bool> first = left, second = Unary();
                left = test => first(test) && second(test);
            }

            return left;
        }

        private Func<TUnitTest, bool> Unary()
        {
            SkipSpaces();
            if (!AtEnd && text[Position] == '!' && (Position + 1 >= text.Length || text[Position + 1] is not ('=' or '~')))
            {
                Position++;
                Func<TUnitTest, bool> inner = Unary();
                return test => !inner(test);
            }

            if (Take('('))
            {
                Func<TUnitTest, bool> inner = Or();
                if (!Take(')')) throw new FormatException($"A ')' is missing in the filter '{text}'.");
                return inner;
            }

            return Condition();
        }

        private Func<TUnitTest, bool> Condition()
        {
            SkipSpaces();
            int start = Position;
            while (!AtEnd && (char.IsLetterOrDigit(text[Position]) || text[Position] is '.' or '_')) Position++;
            string property = text[start..Position];
            if (property.Length == 0) throw new FormatException($"A property name is missing at {start} in the filter '{text}'.");

            SkipSpaces();
            string op = !AtEnd && text[Position] == '!' ? "!" : "";
            if (op.Length == 1) Position++;
            if (AtEnd || text[Position] is not ('=' or '~')) throw new FormatException($"An operator (=, !=, ~ or !~) is missing after {property} in the filter '{text}'.");
            op += text[Position++];

            System.Text.StringBuilder value = new();
            while (!AtEnd && text[Position] is not ('&' or '|' or ')'))
            {
                if (text[Position] == '\\' && Position + 1 < text.Length) Position++;
                value.Append(text[Position++]);
            }

            string expected = value.ToString().Trim();
            if (property.Equals("DisplayName", StringComparison.OrdinalIgnoreCase)) return _ => true;
            Func<TUnitTest, IEnumerable<string>> values = property.ToLowerInvariant() switch
            {
                "fullyqualifiedname" => test => [test.FullyQualifiedName],
                "name" => test => [test.Method],
                "classname" => test => [test.ClassName],
                "category" or "testcategory" or "trait" or "traits" => test => test.Categories,
                _ => throw new FormatException($"pharos run cannot filter TUnit tests by {property}: use FullyQualifiedName, Name, ClassName or Category."),
            };

            return op switch
            {
                "=" => test => values(test).Any(v => string.Equals(v, expected, StringComparison.OrdinalIgnoreCase)),
                "!=" => test => !values(test).Any(v => string.Equals(v, expected, StringComparison.OrdinalIgnoreCase)),
                "~" => test => values(test).Any(v => v.Contains(expected, StringComparison.OrdinalIgnoreCase)),
                _ => test => !values(test).Any(v => v.Contains(expected, StringComparison.OrdinalIgnoreCase)),
            };
        }

        private bool Take(char c)
        {
            SkipSpaces();
            if (AtEnd || text[Position] != c) return false;
            Position++;
            return true;
        }
    }
}
