using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Zaldaryon.Pharos;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Determinism;

public sealed class DriverTimeDomainMatrixTests
{
    private const string UpdateEnvironmentVariable = "PHAROS_UPDATE_DRIVER_TIME_DOMAIN_MATRIX";

    [Fact]
    public void GeneratedDriverTimeDomainMatrix_IsCurrent()
    {
        string root = FindRepositoryRoot();
        string path = Path.Combine(root, "docs", "driver-time-domain-coverage.md");
        string expected = Render(typeof(TimeDomainAttribute).Assembly);

        if (Environment.GetEnvironmentVariable(UpdateEnvironmentVariable) == "1")
        {
            File.WriteAllText(path, expected, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        Assert.True(File.Exists(path), $"Missing {Path.GetRelativePath(root, path)}; run scripts/agent/generate-driver-time-domain-matrix.py.");
        Assert.Equal(expected, File.ReadAllText(path));
    }

    private static string Render(Assembly assembly)
    {
        List<(string Driver, string DeclaredOn, string Signature, string Domain, string Rationale)> entries = [];
        foreach (Type type in assembly.GetTypes()
            .Where(type => FindDriver(type) != null)
            .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => !method.IsSpecialName && !method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                .OrderBy(FormatSignature, StringComparer.Ordinal))
            {
                TimeDomainAttribute attribute = method.GetCustomAttribute<TimeDomainAttribute>()
                    ?? throw new InvalidOperationException($"{type.FullName}.{FormatSignature(method)} has no TimeDomainAttribute.");
                Type driver = FindDriver(type)!;
                entries.Add((
                    driver.FullName!,
                    type.FullName!,
                    FormatSignature(method),
                    attribute.Domain.ToString().Replace(", ", " | ", StringComparison.Ordinal),
                    attribute.Rationale ?? ""));
            }
        }

        StringBuilder markdown = new();
        markdown.AppendLine("# Driver time-domain coverage");
        markdown.AppendLine();
        markdown.AppendLine("This matrix is generated from public methods declared on driver types and their nested types. PHAROS007 fails the build if a public driver method is missing a declaration; PHAROS006 rejects direct nondeterministic time and random sources; PHAROS008 validates flags and measurement rationales; PHAROS009 requires methods that directly advance ticks or frames to declare `Ticks`.");
        markdown.AppendLine();
        markdown.AppendLine($"Coverage: {entries.Count} public methods across {entries.Select(entry => entry.Driver).Distinct(StringComparer.Ordinal).Count()} driver types, including nested public methods.");
        markdown.AppendLine();
        markdown.AppendLine("| Driver | Declared on | Public method | Time domain | Wall-clock rationale |");
        markdown.AppendLine("| --- | --- | --- | --- | --- |");
        foreach ((string driver, string declaredOn, string signature, string domain, string rationale) in entries)
        {
            markdown.AppendLine($"| `{Cell(driver)}` | `{Cell(declaredOn)}` | `{Cell(signature)}` | `{domain}` | {Cell(rationale)} |");
        }

        return markdown.ToString();
    }

    private static string FormatSignature(MethodInfo method) =>
        $"{FormatType(method.ReturnType)} {method.Name}({string.Join(", ", method.GetParameters().Select(parameter => FormatType(parameter.ParameterType)))})";

    private static string FormatType(Type type)
    {
        if (type.IsByRef) return FormatType(type.GetElementType()!) + "&";
        if (type.IsArray) return FormatType(type.GetElementType()!) + "[]";
        if (type.IsGenericParameter) return type.Name;
        if (!type.IsGenericType) return type.FullName ?? type.Name;

        Type definition = type.GetGenericTypeDefinition();
        string name = (definition.FullName ?? definition.Name).Split('`')[0];
        return name + "<" + string.Join(", ", type.GetGenericArguments().Select(FormatType)) + ">";
    }

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    private static Type? FindDriver(Type type)
    {
        for (Type? current = type; current != null; current = current.DeclaringType)
        {
            string? ns = current.Namespace;
            if (current.Name.EndsWith("Driver", StringComparison.Ordinal) &&
                ns != null && (ns == "Zaldaryon.Pharos" || ns.StartsWith("Zaldaryon.Pharos.", StringComparison.Ordinal)))
            {
                return current;
            }
        }

        return null;
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Pharos.sln"))) return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not find the Pharos repository root from the test output directory.");
    }
}
