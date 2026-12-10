using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Reads the scenario attributes of a test class and stages the mods they list.
/// </summary>
internal static class ScenarioAttributes
{
    /// <summary>
    /// The client settings from every <see cref="ClientSettingAttribute"/> on the class and its
    /// base classes, or null when there are none.
    /// </summary>
    public static ClientSettingsProfile? ClientSettings(Type testClass)
    {
        ClientSettingAttribute[] settings = [.. testClass.GetCustomAttributes<ClientSettingAttribute>(inherit: true)];
        return settings.Length == 0
            ? null
            : ClientSettingsProfile.Of(testClass.Name, [.. settings.Select(s => (s.Key, s.Value))]);
    }

    public static ServerWorldAttribute? ServerWorld(Type testClass) =>
        testClass.GetCustomAttribute<ServerWorldAttribute>(inherit: true);

    /// <summary>
    /// The world described by the class-level <see cref="ServerWorldAttribute"/>, or the
    /// <see cref="ServerWorldOptions"/> defaults. Each test class gets its own world name, so
    /// saves from different classes never collide.
    /// </summary>
    public static ServerWorldOptions WorldOptions(Type testClass)
    {
        ServerWorldAttribute? world = ScenarioTestInfo.Current?.Method?.GetCustomAttribute<ServerWorldAttribute>(inherit: true)
            ?? ServerWorld(testClass);
        ServerWorldOptions options = new() { WorldName = "Pharos-" + testClass.Name };
        if (world == null) return options;

        return options with
        {
            Seed = world.Seed == 0 ? options.Seed : world.Seed.ToString(CultureInfo.InvariantCulture),
            PlayStyle = world.PlayStyle,
            WorldType = world.WorldType,
            WorldConfigurationJson = world.WorldConfigurationJson ?? options.WorldConfigurationJson,
            SaveFile = world.SaveFile,
            Preset = world.Preset,
            ListenPort = world.ListenPort >= 0 ? world.ListenPort : options.ListenPort,
        };
    }

    /// <summary>The configuration values declared for the current class and theory row.</summary>
    public static ScenarioConfiguration Configuration(Type testClass)
    {
        SortedDictionary<string, JToken> world = new(StringComparer.OrdinalIgnoreCase);
        SortedDictionary<string, JToken> server = new(StringComparer.OrdinalIgnoreCase);

        List<Type> hierarchy = [];
        for (Type? type = testClass; type != null && type != typeof(object); type = type.BaseType) hierarchy.Add(type);
        hierarchy.Reverse();
        foreach (Type type in hierarchy)
        {
            ApplyWorldLayer(type.GetCustomAttributes<WorldConfigAttribute>(inherit: false), world, type.Name);
            ApplyServerLayer(type.GetCustomAttributes<ServerConfigAttribute>(inherit: false), server, type.Name);
        }

        MethodInfo? method = ScenarioTestInfo.Current?.Method;
        if (method != null)
        {
            ApplyWorldLayer(method.GetCustomAttributes<WorldConfigAttribute>(inherit: false), world, method.Name);
            ApplyServerLayer(method.GetCustomAttributes<ServerConfigAttribute>(inherit: false), server, method.Name);
        }

        List<ScenarioModConfigFile> modFiles = [];
        IScenarioConfigurationMatrix? matrix = SingleMatrix(method?.GetCustomAttributes(inherit: false).OfType<IScenarioConfigurationMatrix>() ?? []);
        if (matrix != null)
        {
            string selected = SelectedMatrixValue(matrix, ScenarioTestInfo.Current);
            switch (matrix.Kind)
            {
                case ScenarioConfigurationMatrixKind.World:
                    world[matrix.Key] = ScenarioConfiguration.ParseMatrixScalar(selected, nameof(matrix));
                    break;
                case ScenarioConfigurationMatrixKind.Server:
                    AddServerValue(server, matrix.Key, ScenarioConfiguration.ParseMatrixScalar(selected, nameof(matrix)), matrix.Key);
                    break;
                case ScenarioConfigurationMatrixKind.Mod:
                    modFiles.Add(new ScenarioModConfigFile(selected, "ModConfig/" + matrix.Key, Vintagestory.API.Common.EnumAppSide.Server));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(matrix), matrix.Kind, "Unknown scenario configuration matrix kind.");
            }
        }

        if (Variants.VariantResolver.ResolveActive(ScenarioTestInfo.Current) is { } variant)
        {
            foreach ((string key, JToken value) in variant.BootContext.WorldConfig)
            {
                world[key] = value.DeepClone();
            }
        }

        return new ScenarioConfiguration(world, server, modFiles);
    }

    /// <summary>Records the resolved world, server and seeded-file values for the current row.</summary>
    public static void RecordConfiguration(ScenarioConfiguration configuration, ServerWorldOptions world, DataFileSet files)
    {
        IReadOnlyDictionary<string, string>? manifest = configuration.ForRunManifest(world, files);
        if (Variants.VariantResolver.ResolveActive(ScenarioTestInfo.Current) is { } variant)
        {
            Dictionary<string, string> combined = manifest != null
                ? new Dictionary<string, string>(manifest, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
            foreach ((string key, string value) in variant.ConfigurationEntries())
            {
                combined[key] = value;
            }

            manifest = combined;
        }

        if (ScenarioTestInfo.Current is { } test) test.Configuration = manifest;
        ScenarioAttemptState.Current?.SetConfiguration(manifest);
    }

    /// <summary>
    /// The data files the class and the running test seed, for the sides a scenario has. See
    /// <see cref="DataFilesAttribute"/>.
    /// </summary>
    public static DataFileSet DataFiles(Type testClass, params Vintagestory.API.Common.EnumAppSide[] sides) =>
        DataFiles(testClass, ScenarioConfiguration.Empty, sides);

    /// <summary>The class, method and matrix-selected files for the current scenario.</summary>
    public static DataFileSet DataFiles(Type testClass, ScenarioConfiguration configuration, params Vintagestory.API.Common.EnumAppSide[] sides)
    {
        // Each class is a level of its own, from the base down, so a derived class can replace
        // its base's file; the test comes last.
        List<IEnumerable<DataFilesAttribute>> levels = [];
        for (Type? type = testClass; type != null && type != typeof(object); type = type.BaseType)
        {
            levels.Insert(0, type.GetCustomAttributes<DataFilesAttribute>(inherit: false));
        }

        List<DataFilesAttribute> methodFiles = [.. ScenarioTestInfo.Current?.Method?.GetCustomAttributes<DataFilesAttribute>(inherit: true) ?? []];
        methodFiles.AddRange(configuration.ModFiles.Select(file => new DataFilesAttribute(file.Source)
        {
            To = file.Destination,
            Side = file.Side,
        }));
        levels.Add(methodFiles);
        return DataFileSet.Create(levels, sides);
    }

    /// <summary>The only configuration matrix of a scenario, or null when it has none.</summary>
    /// <exception cref="ArgumentException">The scenario declares more than one matrix.</exception>
    internal static IScenarioConfigurationMatrix? SingleMatrix(IEnumerable<IScenarioConfigurationMatrix> matrices)
    {
        IScenarioConfigurationMatrix[] list = [.. matrices];
        if (list.Length > 1)
            throw new ArgumentException("A scenario theory can use only one Pharos configuration matrix because xUnit does not combine data attributes.");
        return list.Length == 1 ? list[0] : null;
    }

    private static void ApplyWorldLayer(IEnumerable<WorldConfigAttribute> attributes, SortedDictionary<string, JToken> target, string level)
    {
        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        foreach (WorldConfigAttribute attribute in attributes)
        {
            if (!keys.Add(attribute.Key)) throw new InvalidOperationException($"Two [WorldConfig] attributes set '{attribute.Key}' on {level}.");
            target[attribute.Key] = JToken.Parse(attribute.ValueJson);
        }
    }

    private static void ApplyServerLayer(IEnumerable<ServerConfigAttribute> attributes, SortedDictionary<string, JToken> target, string level)
    {
        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        foreach (ServerConfigAttribute attribute in attributes)
        {
            if (!keys.Add(attribute.Key)) throw new InvalidOperationException($"Two [ServerConfig] attributes set '{attribute.Key}' on {level}.");
            AddServerValue(target, attribute.Key, JToken.Parse(attribute.ValueJson), level);
        }
    }

    private static void AddServerValue(SortedDictionary<string, JToken> target, string key, JToken value, string level)
    {
        PropertyInfo? property = typeof(Vintagestory.Server.ServerConfig).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(candidate => candidate.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                && candidate.GetIndexParameters().Length == 0 && candidate.CanWrite);
        if (property == null)
            throw new ArgumentException($"Server config key '{key}' on {level} is not a writable ServerConfig property.", nameof(key));

        try
        {
            object? converted = value.ToObject(property.PropertyType);
            target[property.Name] = converted == null ? JValue.CreateNull() : JToken.FromObject(converted);
        }
        catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or ArgumentException or FormatException or OverflowException or InvalidCastException)
        {
            throw new ArgumentException($"Server config value for '{property.Name}' cannot be converted to {property.PropertyType.Name}.", nameof(value), ex);
        }
    }

    private static string SelectedMatrixValue(IScenarioConfigurationMatrix matrix, ScenarioTestInfo? test)
    {
        if (matrix.Values.Count == 0) throw new ArgumentException($"The {matrix.GetType().Name} needs at least one value.");
        if (test?.MethodArguments is not [string selected])
            throw new ArgumentException($"The {matrix.GetType().Name} requires a scenario theory with one string argument.");
        if (!matrix.Values.Contains(selected, StringComparer.Ordinal))
            throw new ArgumentException($"The scenario row value '{selected}' is not declared by {matrix.GetType().Name}.");
        return selected;
    }

    /// <summary>
    /// Mod paths from every <see cref="ServerModsAttribute"/> on the class, its base classes and
    /// its assembly.
    /// </summary>
    public static IReadOnlyList<string> ServerMods(Type testClass) =>
        Collect<ServerModsAttribute>(testClass, a => a.ModPaths)
            .Concat(ModPackPaths(testClass))
            .Concat(ServerModProjects(testClass).Select(project => project.OutputDirectory))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>Resolved project-backed server mods declared for this scenario.</summary>
    internal static IReadOnlyList<ResolvedServerModProject> ServerModProjects(Type testClass)
    {
        string assemblyDirectory = Path.GetDirectoryName(testClass.Assembly.Location)
            ?? throw new InvalidOperationException($"Could not resolve the test assembly directory for {testClass.FullName}.");
        return CollectAttributes<ServerModsAttribute>(testClass)
            .Where(attribute => attribute.FromProject != null || attribute.HotReload)
            .Select(attribute => ResolvedServerModProject.Resolve(attribute, assemblyDirectory))
            .ToArray();
    }

    /// <summary>Includes project identity and hot-reload behavior in pooled server keys.</summary>
    internal static string ServerModsKey(Type testClass, IEnumerable<string> modPaths, string? overrideRoot = null)
    {
        HashSet<string> selectedPaths = modPaths.Select(Path.GetFullPath).ToHashSet(PathComparer);
        string ordinary = string.Join("|", selectedPaths.Order(StringComparer.Ordinal));
        overrideRoot ??= Environment.GetEnvironmentVariable(OverrideVariable);
        string projects = string.Join("|", ServerModProjects(testClass)
            .Where(project => selectedPaths.Contains(Path.GetFullPath(project.OutputDirectory)))
            .OrderBy(project => project.ProjectPath, StringComparer.Ordinal)
            .Select(project =>
            {
                string? selectedOverride = FindProjectOverride(project, overrideRoot);
                string overrideFingerprint = selectedOverride == null ? string.Empty : FingerprintOverride(selectedOverride);
                return $"{project.ProjectPath}={project.ModId}={project.HotReload}={ProjectOutputFingerprint(project.OutputDirectory)}={selectedOverride}={overrideFingerprint}";
            }));
        return ordinary + "#" + projects + "@" + overrideRoot;
    }

    /// <summary>
    /// Mod paths declared by <see cref="ClientModsAttribute"/> on the class, its base classes and
    /// its assembly. When none is present, falls back to legacy <see cref="PharosModsAttribute"/>.
    /// </summary>
    public static IReadOnlyList<string> ClientMods(Type testClass)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        ClientModsAttribute[] explicitSets = [.. CollectAttributes<ClientModsAttribute>(testClass)];
        IEnumerable<string> declared = explicitSets.Length > 0
            ? explicitSets.SelectMany(attribute => attribute.ModPaths)
            : Collect<PharosModsAttribute>(testClass, attribute => attribute.ModPaths);
        return declared.Concat(ModPackPaths(testClass)).Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Whether a scenario declares an explicit client mod set, including an empty one.</summary>
    internal static bool HasExplicitClientMods(Type testClass) =>
        CollectAttributes<ClientModsAttribute>(testClass).Any()
        || CollectAttributes<ModPackAttribute>(testClass).Any()
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PackOverrideVariable));

    /// <summary>Pack paths supplied by class/assembly attributes, or by the bisect runner.</summary>
    internal static IReadOnlyList<string> ModPackPaths(Type testClass)
    {
        string? overridePack = Environment.GetEnvironmentVariable(PackOverrideVariable);
        IEnumerable<string> manifests = string.IsNullOrWhiteSpace(overridePack)
            ? CollectAttributes<ModPackAttribute>(testClass).Select(attribute => attribute.Path)
            : [overridePack];
        string[] selectedManifests = manifests.ToArray();
        if (selectedManifests.Length == 0) return [];

        string? assemblyDirectory = Path.GetDirectoryName(testClass.Assembly.Location);
        return selectedManifests
            .Select(manifest =>
            {
                if (Path.IsPathRooted(manifest)) return Path.GetFullPath(manifest);
                if (string.IsNullOrWhiteSpace(assemblyDirectory))
                    throw new InvalidOperationException($"Could not resolve the test assembly directory for {testClass.FullName}.");
                return Path.GetFullPath(Path.Combine(assemblyDirectory, manifest));
            })
            .SelectMany(manifest => Zaldaryon.Pharos.Mods.ModPackResolver.Resolve(
                manifest, allowEmpty: !string.IsNullOrWhiteSpace(overridePack)).Select(mod => mod.Path))
            .Distinct(PathComparer)
            .ToArray();
    }

    /// <summary>
    /// Copies each mod (a folder, a .zip or a .dll) into <paramref name="modsDirectory"/>, where
    /// the game's mod loader picks it up.
    /// </summary>
    /// <exception cref="FileNotFoundException">A listed mod does not exist.</exception>
    public static void StageMods(IEnumerable<string> modPaths, string modsDirectory) =>
        StageMods(modPaths, modsDirectory, Environment.GetEnvironmentVariable(OverrideVariable));

    /// <summary>Stages mods, replacing declared paths with a build from <paramref name="overrideRoot"/>.</summary>
    /// <param name="modPaths">The paths declared on the mod attributes.</param>
    /// <param name="modsDirectory">Where the mods are staged.</param>
    /// <param name="overrideRoot">A directory of alternative builds, or null.</param>
    internal static void StageMods(IEnumerable<string> modPaths, string modsDirectory, string? overrideRoot)
    {
        Directory.CreateDirectory(modsDirectory);

        foreach (string path in modPaths)
        {
            string fullPath = Override(path, overrideRoot) ?? Path.GetFullPath(path);
            if (Directory.Exists(fullPath))
            {
                CopyDirectory(fullPath, Path.Combine(modsDirectory, new DirectoryInfo(fullPath).Name));
            }
            else if (File.Exists(fullPath))
            {
                File.Copy(fullPath, Path.Combine(modsDirectory, Path.GetFileName(fullPath)), overwrite: true);
            }
            else
            {
                throw new FileNotFoundException($"Mod path does not exist: '{path}' (resolved to '{fullPath}').", fullPath);
            }
        }
    }

    /// <summary>Stages ordinary mods and project-backed mods into separate, mod-id-named folders.</summary>
    internal static IReadOnlyList<HotReloadModSource> StageServerMods(
        Type testClass,
        IEnumerable<string> modPaths,
        string modsDirectory,
        string? overrideRoot = null)
    {
        overrideRoot ??= Environment.GetEnvironmentVariable(OverrideVariable);
        Directory.CreateDirectory(modsDirectory);
        HashSet<string> selectedPaths = modPaths.Select(Path.GetFullPath).ToHashSet(PathComparer);
        ResolvedServerModProject[] projects = [.. ServerModProjects(testClass)
            .Where(project => selectedPaths.Contains(Path.GetFullPath(project.OutputDirectory)))];
        HashSet<string> projectPaths = projects.Select(project => Path.GetFullPath(project.OutputDirectory)).ToHashSet(PathComparer);
        StageMods(modPaths.Where(path => !projectPaths.Contains(Path.GetFullPath(path))), modsDirectory, overrideRoot);

        HashSet<string> stagedIds = new(StringComparer.OrdinalIgnoreCase);
        List<HotReloadModSource> hotReloadSources = [];
        foreach (ResolvedServerModProject project in projects)
        {
            if (!stagedIds.Add(project.ModId))
                throw new InvalidOperationException($"More than one [ServerMods(FromProject=...)] declaration stages mod id '{project.ModId}'.");

            string destination = Path.Combine(modsDirectory, project.ModId);
            if (Directory.Exists(destination) || File.Exists(destination))
            {
                throw new InvalidOperationException(
                    $"Project-backed mod '{project.ModId}' would collide with an already staged ordinary mod at '{destination}'. Give the mods distinct staging directory names.");
            }

            string? projectOverride = FindProjectOverride(project, overrideRoot);
            string sourceDirectory = StageProjectMod(project, projectOverride, destination, modsDirectory);
            if (project.HotReload)
            {
                HotReloadModSource source = new(
                    project.ModId,
                    Path.Combine(sourceDirectory, "assets"),
                    destination);
                HotReloadModAssets.Sync(source, CancellationToken.None);
                hotReloadSources.Add(source);
            }
        }

        return hotReloadSources;
    }

    /// <summary>Copies project metadata and, when hot reload is off, root assets alongside build output.</summary>
    private static void CopyProjectModFiles(string projectDirectory, string destination, bool hotReload)
    {
        string sourceModInfo = Path.Combine(projectDirectory, "modinfo.json");
        string destinationModInfo = Path.Combine(destination, "modinfo.json");
        if (!File.Exists(destinationModInfo) && File.Exists(sourceModInfo))
        {
            File.Copy(sourceModInfo, destinationModInfo, overwrite: true);
        }

        string sourceAssets = Path.Combine(projectDirectory, "assets");
        if (hotReload)
        {
            return;
        }
        if (Directory.Exists(sourceAssets))
        {
            CopyDirectory(sourceAssets, Path.Combine(destination, "assets"));
        }
    }

    private static string StageProjectMod(ResolvedServerModProject project, string? projectOverride, string destination, string modsDirectory)
    {
        if (projectOverride == null)
        {
            CopyDirectory(project.OutputDirectory, destination);
            CopyProjectModFiles(project.ProjectDirectory, destination, project.HotReload);
            return project.ProjectDirectory;
        }

        string sourceDirectory;
        if (Directory.Exists(projectOverride))
        {
            sourceDirectory = projectOverride;
        }
        else if (Path.GetExtension(projectOverride).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            sourceDirectory = Path.Combine(Path.GetDirectoryName(modsDirectory)!, ".pharos-project-overrides", project.ModId);
            if (Directory.Exists(sourceDirectory)) Directory.Delete(sourceDirectory, recursive: true);
            Directory.CreateDirectory(sourceDirectory);
            ZipFile.ExtractToDirectory(projectOverride, sourceDirectory, overwriteFiles: true);
        }
        else if (Path.GetExtension(projectOverride).Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            string expectedAssembly = Path.GetFileName(project.AssemblyPath);
            if (!Path.GetFileName(projectOverride).Equals(expectedAssembly, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"The project mod override DLL must be named '{expectedAssembly}' to replace '{project.ModId}', but was '{Path.GetFileName(projectOverride)}'.");
            }

            CopyDirectory(project.OutputDirectory, destination);
            CopyProjectModFiles(project.ProjectDirectory, destination, project.HotReload);
            File.Copy(projectOverride, Path.Combine(destination, expectedAssembly), overwrite: true);
            string projectPdb = Path.ChangeExtension(project.AssemblyPath, ".pdb");
            string stagedPdb = Path.Combine(destination, Path.GetFileName(projectPdb));
            if (File.Exists(stagedPdb)) File.Delete(stagedPdb);
            return project.ProjectDirectory;
        }
        else
        {
            throw new InvalidOperationException(
                $"Project-backed mod '{project.ModId}' can be compared against a mod folder, .zip, or matching .dll override; unsupported override '{projectOverride}'.");
        }

        string overrideModId = ReadModId(sourceDirectory, projectOverride);
        if (!overrideModId.Equals(project.ModId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"The project mod override '{projectOverride}' has mod id '{overrideModId}', but project '{project.ProjectPath}' declares '{project.ModId}'.");
        }

        CopyDirectory(sourceDirectory, destination);
        return sourceDirectory;
    }

    internal static string? FindProjectOverride(ResolvedServerModProject project, string? overrideRoot)
    {
        if (string.IsNullOrWhiteSpace(overrideRoot) || !Directory.Exists(overrideRoot)) return null;
        string assemblyOverride = Path.Combine(overrideRoot, Path.GetFileName(project.AssemblyPath));
        if (File.Exists(assemblyOverride)) return assemblyOverride;

        string[] names =
        [
            project.ModId,
            new DirectoryInfo(project.ProjectDirectory).Name,
            Path.GetFileNameWithoutExtension(project.AssemblyPath),
            Path.GetFileNameWithoutExtension(project.ProjectPath),
        ];
        foreach (string name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string candidate = Path.Combine(overrideRoot, name);
            if (Directory.Exists(candidate) || File.Exists(candidate)) return candidate;
            string zip = candidate + ".zip";
            if (File.Exists(zip)) return zip;
            string dll = candidate + ".dll";
            if (File.Exists(dll)) return dll;
        }

        return null;
    }

    private static string ReadModId(string directory, string source)
    {
        string modInfoPath = Path.Combine(directory, "modinfo.json");
        if (!File.Exists(modInfoPath))
        {
            throw new FileNotFoundException($"Project mod override '{source}' does not contain a root modinfo.json.", modInfoPath);
        }

        string? modId = JObject.Parse(File.ReadAllText(modInfoPath)).Value<string>("modid");
        return !string.IsNullOrWhiteSpace(modId)
            ? modId
            : throw new InvalidDataException($"Project mod override '{source}' has no non-empty modid in modinfo.json.");
    }

    private static string FileFingerprint(string path)
    {
        using FileStream stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static string ProjectOutputFingerprint(string outputDirectory)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        string[] outputFiles = Directory.GetFiles(outputDirectory, "*", SearchOption.AllDirectories)
            .OrderBy(path => Path.GetRelativePath(outputDirectory, path), StringComparer.Ordinal)
            .ToArray();
        foreach (string file in outputFiles)
        {
            string relativePath = Path.GetRelativePath(outputDirectory, file).Replace(Path.DirectorySeparatorChar, '/');
            hash.AppendData(Encoding.UTF8.GetBytes(relativePath));
            hash.AppendData([0]);
            hash.AppendData(Convert.FromHexString(FileFingerprint(file)));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string FingerprintOverride(string path)
    {
        if (File.Exists(path)) return FileFingerprint(path);

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        string[] files = Directory.GetFiles(path, "*", SearchOption.AllDirectories)
            .OrderBy(file => Path.GetRelativePath(path, file), StringComparer.Ordinal)
            .ToArray();
        foreach (string file in files)
        {
            string relativePath = Path.GetRelativePath(path, file).Replace(Path.DirectorySeparatorChar, '/');
            hash.AppendData(Encoding.UTF8.GetBytes(relativePath));
            hash.AppendData([0]);
            hash.AppendData(Convert.FromHexString(FileFingerprint(file)));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>The environment variable that swaps a declared mod build for another one.</summary>
    public const string OverrideVariable = "PHAROS_MOD_OVERRIDE";

    /// <summary>The manifest the pack-bisect runner supplies to each test process.</summary>
    internal const string PackOverrideVariable = "PHAROS_PACK_OVERRIDE";

    /// <summary>
    /// The build of a declared mod that <paramref name="overrideRoot"/> points at, if any: a file,
    /// folder or zip of the same name in that directory is staged instead of the declared path.
    /// <c>pharos compare</c> uses it to run the same tests against a second build.
    /// </summary>
    /// <param name="path">A path declared on a mod attribute.</param>
    /// <param name="overrideRoot">The directory of alternative builds, or null.</param>
    /// <returns>The replacement path, or null when the declared path stands.</returns>
    private static string? Override(string path, string? overrideRoot)
    {
        if (string.IsNullOrWhiteSpace(overrideRoot) || !Directory.Exists(overrideRoot)) return null;
        string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(name)) return null;
        string candidate = Path.Combine(overrideRoot, name);
        return File.Exists(candidate) || Directory.Exists(candidate) ? candidate : null;
    }

    private static IReadOnlyList<string> Collect<T>(Type testClass, Func<T, IEnumerable<string>> paths) where T : Attribute =>
        CollectAttributes<T>(testClass).SelectMany(paths).Distinct(StringComparer.Ordinal).ToList();

    private static IEnumerable<T> CollectAttributes<T>(Type testClass) where T : Attribute
    {
        return testClass.Assembly.GetCustomAttributes<T>()
            .Concat(testClass.GetCustomAttributes<T>(inherit: true));
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static void CopyDirectory(string source, string target)
    {
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }
}
