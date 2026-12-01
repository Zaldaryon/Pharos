using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using Newtonsoft.Json.Linq;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>A server mod project resolved to the build output used by a scenario.</summary>
internal sealed record ResolvedServerModProject(
    string ProjectPath,
    string ProjectDirectory,
    string OutputDirectory,
    string AssemblyPath,
    string ModId,
    bool HotReload)
{
    private static readonly ConcurrentDictionary<string, Lazy<ProjectBuildOutput>> Outputs = new(StringComparer.Ordinal);

    public static ResolvedServerModProject Resolve(ServerModsAttribute attribute, string assemblyDirectory)
    {
        if (string.IsNullOrWhiteSpace(attribute.FromProject))
        {
            throw new InvalidOperationException(attribute.HotReload
                ? "[ServerMods(HotReload = true)] requires FromProject."
                : "[ServerMods(FromProject = ...)] requires a non-empty project path.");
        }

        string projectPath = Path.GetFullPath(attribute.FromProject!, assemblyDirectory);
        if (!File.Exists(projectPath))
        {
            throw new FileNotFoundException($"The mod project declared by [ServerMods(FromProject = ...)] does not exist: '{projectPath}'.", projectPath);
        }

        string configuration = ConfigurationFromOutputDirectory(AppContext.BaseDirectory);
        string cacheKey = projectPath + "\n" + configuration;
        ProjectBuildOutput output = Outputs.GetOrAdd(cacheKey, _ => new Lazy<ProjectBuildOutput>(
            () => Build(projectPath, configuration), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

        if (!File.Exists(output.AssemblyPath))
        {
            throw new FileNotFoundException($"The mod project build did not produce '{output.AssemblyPath}'.", output.AssemblyPath);
        }

        string pdbPath = Path.ChangeExtension(output.AssemblyPath, ".pdb");
        if (!File.Exists(pdbPath))
        {
            throw new FileNotFoundException($"The mod project must emit a PDB next to its assembly for Pharos project loading: '{pdbPath}'.", pdbPath);
        }

        string projectDirectory = Path.GetDirectoryName(projectPath)!;
        string outputDirectory = Path.GetDirectoryName(output.AssemblyPath)!;
        string modInfoPath = Path.Combine(outputDirectory, "modinfo.json");
        if (!File.Exists(modInfoPath)) modInfoPath = Path.Combine(projectDirectory, "modinfo.json");
        if (!File.Exists(modInfoPath))
        {
            throw new FileNotFoundException($"The mod project must include modinfo.json in its project directory or build output: '{projectPath}'.", modInfoPath);
        }

        JObject modInfo;
        try
        {
            modInfo = JObject.Parse(File.ReadAllText(modInfoPath));
        }
        catch (Exception exception) when (exception is IOException or Newtonsoft.Json.JsonException)
        {
            throw new InvalidDataException($"Could not read modinfo.json for project '{projectPath}'.", exception);
        }

        string? modId = modInfo.Value<string>("modid");
        if (string.IsNullOrWhiteSpace(modId))
        {
            throw new InvalidDataException($"The modinfo.json for project '{projectPath}' must declare a non-empty 'modid'.");
        }
        if (modId is "." or ".." || Path.IsPathRooted(modId)
            || modId.Contains('/') || modId.Contains('\\')
            || modId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidDataException($"The modinfo.json for project '{projectPath}' declares an invalid mod id '{modId}'.");
        }

        return new ResolvedServerModProject(projectPath, projectDirectory, outputDirectory, output.AssemblyPath, modId, attribute.HotReload);
    }

    private static ProjectBuildOutput Build(string projectPath, string configuration)
    {
        string projectDirectory = Path.GetDirectoryName(projectPath)!;
        JsonDocument evaluated = RunMsBuild(projectPath, projectDirectory,
            $"-getProperty:TargetFramework,TargetFrameworks",
            $"-property:Configuration={configuration}");
        JsonElement properties = evaluated.RootElement.GetProperty("Properties");
        string singleTarget = properties.GetProperty("TargetFramework").GetString() ?? string.Empty;
        string[] targetFrameworks = singleTarget.Length > 0
            ? [singleTarget]
            : (properties.GetProperty("TargetFrameworks").GetString() ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string targetFramework = SelectTargetFramework(targetFrameworks, projectPath);

        ProcessResult build = RunDotnet(projectDirectory,
            "build", projectPath,
            "--configuration", configuration,
            "--framework", targetFramework,
            "--nologo", "--verbosity", "quiet");
        if (build.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Building mod project '{projectPath}' failed (exit code {build.ExitCode}).\n{build.StandardOutput}{build.StandardError}");
        }

        using JsonDocument target = RunMsBuild(projectPath, projectDirectory,
            "-getProperty:TargetPath,AssemblyName",
            $"-property:Configuration={configuration}",
            $"-property:TargetFramework={targetFramework}");
        string targetPath = target.RootElement.GetProperty("Properties").GetProperty("TargetPath").GetString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            throw new InvalidOperationException($"MSBuild did not resolve TargetPath for mod project '{projectPath}' ({targetFramework}).");
        }

        return new ProjectBuildOutput(Path.GetFullPath(targetPath));
    }

    private static string SelectTargetFramework(string[] targetFrameworks, string projectPath)
    {
        if (targetFrameworks.Length == 0)
        {
            throw new InvalidOperationException($"Mod project '{projectPath}' does not declare TargetFramework or TargetFrameworks.");
        }
        if (targetFrameworks.Length == 1) return targetFrameworks[0];

        string? pharosFramework = typeof(ResolvedServerModProject).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
        string? preferred = ToTargetFrameworkMoniker(pharosFramework);
        if (preferred != null && targetFrameworks.Contains(preferred, StringComparer.OrdinalIgnoreCase)) return preferred;

        string? standard = targetFrameworks
            .Where(framework => framework.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(framework => framework, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (standard != null) return standard;

        throw new InvalidOperationException(
            $"Mod project '{projectPath}' targets multiple frameworks ({string.Join(", ", targetFrameworks)}) but none matches Pharos' target framework '{preferred ?? "unknown"}'. Add a matching target framework.");
    }

    private static string? ToTargetFrameworkMoniker(string? frameworkName)
    {
        if (frameworkName == null) return null;
        FrameworkName framework = new(frameworkName);
        return framework.Identifier switch
        {
            ".NETCoreApp" => $"net{framework.Version.Major}.{framework.Version.Minor}",
            ".NETStandard" => $"netstandard{framework.Version.Major}.{framework.Version.Minor}",
            ".NETFramework" => $"net{framework.Version.Major}{framework.Version.Minor}{framework.Version.Build}",
            _ => null,
        };
    }

    internal static string ConfigurationFromOutputDirectory(string outputDirectory)
    {
        DirectoryInfo output = new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory)));
        for (DirectoryInfo? current = output; current?.Parent != null; current = current.Parent)
        {
            if (current.Parent.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)) return current.Name;
        }

        return output.Parent?.Name ?? "Debug";
    }

    private static JsonDocument RunMsBuild(string projectPath, string workingDirectory, params string[] arguments)
    {
        ProcessResult result = RunDotnet(workingDirectory, ["msbuild", projectPath, .. arguments]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Could not inspect mod project '{projectPath}' with MSBuild (exit code {result.ExitCode}).\n{result.StandardOutput}{result.StandardError}");
        }

        try
        {
            return JsonDocument.Parse(result.StandardOutput);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"MSBuild returned invalid project metadata for '{projectPath}'.", exception);
        }
    }

    private static ProcessResult RunDotnet(string workingDirectory, params string[] arguments)
    {
        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the dotnet CLI to build a mod project.");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(300_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"The dotnet CLI did not finish while resolving a mod project: {string.Join(' ', arguments)}");
        }
        Task.WaitAll(standardOutput, standardError);
        return new ProcessResult(process.ExitCode, standardOutput.Result, standardError.Result);
    }

    private sealed record ProjectBuildOutput(string AssemblyPath);
    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
