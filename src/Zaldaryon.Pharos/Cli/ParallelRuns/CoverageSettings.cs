using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Cli.ParallelRuns;

internal sealed record CoverageSettings(IReadOnlyList<string> ModulePatterns, IReadOnlyList<string> SymbolSearchPaths)
{
    public static CoverageSettings Resolve(string assemblyPath, RunOptions options, string symbolsRoot)
    {
        if (options.CoverageIncludes.Count > 0)
        {
            return new CoverageSettings(options.CoverageIncludes.Select(GlobToModulePattern).ToArray(), []);
        }

        Assembly testAssembly;
        Type[] testClasses;
        try
        {
            testAssembly = Assembly.LoadFrom(Path.GetFullPath(assemblyPath));
            testClasses = testAssembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            string details = string.Join(Environment.NewLine, exception.LoaderExceptions.Where(error => error != null).Select(error => error!.Message));
            throw new RunCommand.RunSetupException($"Could not inspect mod declarations in {assemblyPath}. Use --coverage-include to name the mod assemblies explicitly.\n{details}");
        }
        catch (Exception exception) when (exception is BadImageFormatException or FileLoadException or FileNotFoundException)
        {
            throw new RunCommand.RunSetupException($"Could not inspect mod declarations in {assemblyPath}: {exception.Message}. Use --coverage-include to name the mod assemblies explicitly.");
        }

        HashSet<string> moduleNames = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> symbolSearchPaths = new(PathComparer);
        foreach (Type testClass in testClasses)
        {
            IEnumerable<string> modPaths;
            try
            {
                modPaths = ScenarioAttributes.ServerMods(testClass).Concat(ScenarioAttributes.ClientMods(testClass)).Distinct(PathComparer).ToArray();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                throw new RunCommand.RunSetupException($"Could not resolve mods declared by {testClass.FullName}: {exception.Message}. Use --coverage-include to name the mod assemblies explicitly.");
            }

            foreach (string modPath in modPaths)
            {
                try
                {
                    AddModules(modPath, moduleNames, symbolSearchPaths, symbolsRoot);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException)
                {
                    throw new RunCommand.RunSetupException($"Could not inspect mod files at '{modPath}': {exception.Message}");
                }
            }
        }

        if (moduleNames.Count == 0)
        {
            throw new RunCommand.RunSetupException($"No mod assemblies were declared by {assemblyPath}. Add [ServerMods]/[ClientMods] or use --coverage-include <glob>.");
        }

        string[] patterns = moduleNames.Order(StringComparer.OrdinalIgnoreCase).Select(name => $@".*[/\\]{Regex.Escape(name)}$").ToArray();
        return new CoverageSettings(patterns, symbolSearchPaths.Order(PathComparer).ToArray());
    }

    public string Write(string path)
    {
        XElement modulePaths = new(
            "ModulePaths",
            new XElement("Include", ModulePatterns.Select(pattern => new XElement("ModulePath", pattern))),
            new XElement("Exclude", new XElement("ModulePath", @".*[/\\](?:Vintagestory[^/\\]*|VSEssentials|VSSurvivalMod|Zaldaryon\.Pharos[^/\\]*)\.dll$")));

        XElement codeCoverage = new(
            "CodeCoverage",
            new XElement("SymbolSearchPaths", SymbolSearchPaths.Select(directory => new XElement("Path", directory))),
            modulePaths,
            new XElement("EnableStaticManagedInstrumentation", "False"),
            new XElement("EnableDynamicManagedInstrumentation", "True"));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new XDocument(new XElement("Configuration", codeCoverage)).Save(path);
        return path;
    }

    private static void AddModules(string rawPath, ISet<string> moduleNames, ISet<string> symbolSearchPaths, string symbolsRoot)
    {
        string path = Path.GetFullPath(rawPath);
        if (Directory.Exists(path))
        {
            foreach (string assembly in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Where(file => Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase)))
            {
                AddAssembly(assembly, moduleNames, symbolSearchPaths);
            }
            return;
        }

        if (!File.Exists(path)) throw new FileNotFoundException($"A mod declared for coverage does not exist: '{path}'.", path);
        if (Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            AddAssembly(path, moduleNames, symbolSearchPaths);
            return;
        }

        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return;
        using ZipArchive archive = ZipFile.OpenRead(path);
        foreach (ZipArchiveEntry assembly in archive.Entries.Where(entry => Path.GetExtension(entry.Name).Equals(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            moduleNames.Add(assembly.Name);
            string pdbName = Path.ChangeExtension(assembly.FullName, ".pdb");
            ZipArchiveEntry? symbols = archive.Entries.FirstOrDefault(entry => entry.FullName.Equals(pdbName, StringComparison.OrdinalIgnoreCase));
            if (symbols == null) continue;
            if (symbols.Length > 128L * 1024 * 1024)
                throw new InvalidDataException($"The PDB entry '{symbols.FullName}' in '{path}' is larger than 128 MiB.");

            string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path + "\n" + assembly.FullName)))[..16];
            string symbolDirectory = Path.Combine(symbolsRoot, key);
            Directory.CreateDirectory(symbolDirectory);
            string symbolPath = Path.Combine(symbolDirectory, Path.GetFileName(pdbName));
            using Stream source = symbols.Open();
            using FileStream destination = File.Create(symbolPath);
            source.CopyTo(destination);
            symbolSearchPaths.Add(symbolDirectory);
        }
    }

    private static void AddAssembly(string path, ISet<string> moduleNames, ISet<string> symbolSearchPaths)
    {
        string name = Path.GetFileName(path);
        if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return;
        moduleNames.Add(name);
        if (File.Exists(Path.ChangeExtension(path, ".pdb"))) symbolSearchPaths.Add(Path.GetDirectoryName(path)!);
    }

    private static string GlobToModulePattern(string glob)
    {
        string pattern = Regex.Escape(glob).Replace("\\*", ".*").Replace("\\?", ".");
        return $@".*[/\\]{pattern}$";
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
