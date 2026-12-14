using System.IO.Compression;
using System.Reflection;
using Xunit;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.XUnit;

public sealed class ModProjectTests
{
    private const string ProjectPath = "../../../TestMods/pharosprojectmod/PharosProjectMod.csproj";

    [Fact]
    public void ServerMods_ResolvesFromProjectToItsBuildOutput()
    {
        IReadOnlyList<string> modPaths = ScenarioAttributes.ServerMods(typeof(FromProjectScenario));
        DirectoryInfo testOutput = new(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        string expectedOutput = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(Path.Combine(testOutput.FullName, ProjectPath)))!,
            "bin",
            testOutput.Parent!.Name,
            testOutput.Name));

        Assert.Equal(expectedOutput, Assert.Single(modPaths));
        Assert.True(File.Exists(Path.Combine(expectedOutput, "PharosProjectMod.dll")));
        Assert.True(File.Exists(Path.Combine(expectedOutput, "PharosProjectMod.pdb")));
        Assert.True(File.Exists(Path.Combine(expectedOutput, "modinfo.json")));
    }

    [Fact]
    public async Task CoverageProbe_IsLoadedFromTheBuiltModAssembly()
    {
        string modDirectory = Assert.Single(ScenarioAttributes.ServerMods(typeof(FromProjectScenario)));
        Assembly mod = Assembly.LoadFrom(Path.Combine(modDirectory, "PharosProjectMod.dll"));
        MethodInfo probe = mod.GetType("PharosProjectMod.PharosProjectModSystem")!
            .GetMethod("CoverageProbe", BindingFlags.Public | BindingFlags.Static)!;

        MethodInfo scenarioMethod = typeof(CoverageProbeScenario).GetMethod(nameof(CoverageProbeScenario.Run))!;
        ScenarioExecutionResult result = await ScenarioEngine.ExecuteAsync(new ScenarioExecutionRequest
        {
            DisplayName = "Coverage probe scenario",
            TestClass = typeof(CoverageProbeScenario),
            Method = scenarioMethod,
            BodyInvoker = _ =>
            {
                Assert.Equal(42, (int)probe.Invoke(null, [41])!);
                return Task.CompletedTask;
            },
        });

        Assert.Equal(ScenarioOutcome.Passed, result.Outcome);
    }

    [Theory]
    [InlineData("Release/net10.0", "Release")]
    [InlineData("Release/net10.0/linux-x64", "Release")]
    public void FromProject_UsesConfigurationAboveTargetFrameworkAndRuntimeIdentifier(string outputSuffix, string expectedConfiguration)
    {
        string outputDirectory = Path.Combine(Path.GetTempPath(), "pharos-config-test", "bin", outputSuffix);

        Assert.Equal(expectedConfiguration, ResolvedServerModProject.ConfigurationFromOutputDirectory(outputDirectory));
    }

    [Fact]
    public void StageServerMods_CopiesProjectOutputPdbAndAssetsIntoModIdDirectory()
    {
        string modsDirectory = Path.Combine(Path.GetTempPath(), "pharos-project-mod-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            IReadOnlyList<string> modPaths = ScenarioAttributes.ServerMods(typeof(FromProjectScenario));
            IReadOnlyList<HotReloadModSource> hotReloadSources = ScenarioAttributes.StageServerMods(
                typeof(FromProjectScenario), modPaths, modsDirectory);
            string stagedMod = Path.Combine(modsDirectory, "pharosprojectmod");

            Assert.Single(hotReloadSources);
            Assert.Equal("pharosprojectmod", hotReloadSources[0].ModId);
            Assert.Equal(stagedMod, hotReloadSources[0].StagedModDirectory);
            Assert.True(File.Exists(Path.Combine(stagedMod, "PharosProjectMod.dll")));
            Assert.True(File.Exists(Path.Combine(stagedMod, "PharosProjectMod.pdb")));
            Assert.True(File.Exists(Path.Combine(stagedMod, "modinfo.json")));
            Assert.True(File.Exists(Path.Combine(stagedMod, "assets", "pharosprojectmod", "config", "reload.json")));
        }
        finally
        {
            if (Directory.Exists(modsDirectory)) Directory.Delete(modsDirectory, recursive: true);
        }
    }

    [Fact]
    public void StageServerMods_UsesProjectOverrideDirectoryAndZip()
    {
        string root = Path.Combine(Path.GetTempPath(), "pharos-project-override-test-" + Guid.NewGuid().ToString("N"));
        string overrides = Path.Combine(root, "overrides");
        string baseline = Path.Combine(overrides, "pharosprojectmod");
        string baselineAsset = Path.Combine(baseline, "assets", "pharosprojectmod", "config", "reload.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(baselineAsset)!);
            File.WriteAllText(Path.Combine(baseline, "modinfo.json"), "{\"modid\":\"pharosprojectmod\"}");
            File.WriteAllText(Path.Combine(baseline, "PharosProjectMod.dll"), "baseline assembly");
            File.WriteAllText(baselineAsset, "{\"value\":\"baseline\"}");

            IReadOnlyList<string> modPaths = ScenarioAttributes.ServerMods(typeof(FromProjectScenario));
            string directoryStage = Path.Combine(root, "directory-stage");
            IReadOnlyList<HotReloadModSource> directorySources = ScenarioAttributes.StageServerMods(
                typeof(FromProjectScenario), modPaths, directoryStage, overrides);
            Assert.Equal("baseline assembly", File.ReadAllText(Path.Combine(directoryStage, "pharosprojectmod", "PharosProjectMod.dll")));
            Assert.Equal("{\"value\":\"baseline\"}", File.ReadAllText(Path.Combine(directoryStage, "pharosprojectmod", "assets", "pharosprojectmod", "config", "reload.json")));
            Assert.Equal(Path.Combine(baseline, "assets"), Assert.Single(directorySources).SourceAssetsDirectory);

            string zipOverrides = Path.Combine(root, "zip-overrides");
            Directory.CreateDirectory(zipOverrides);
            string zipPath = Path.Combine(zipOverrides, "pharosprojectmod.zip");
            ZipFile.CreateFromDirectory(baseline, zipPath);
            string zipStage = Path.Combine(root, "zip-stage");
            IReadOnlyList<HotReloadModSource> zipSources = ScenarioAttributes.StageServerMods(
                typeof(FromProjectScenario), modPaths, zipStage, zipOverrides);
            Assert.Equal("baseline assembly", File.ReadAllText(Path.Combine(zipStage, "pharosprojectmod", "PharosProjectMod.dll")));
            Assert.True(Directory.Exists(Assert.Single(zipSources).SourceAssetsDirectory));

            string dllOverrides = Path.Combine(root, "dll-overrides");
            Directory.CreateDirectory(dllOverrides);
            string dllOverride = Path.Combine(dllOverrides, "PharosProjectMod.dll");
            File.WriteAllText(dllOverride, "baseline dll");
            ResolvedServerModProject project = Assert.Single(ScenarioAttributes.ServerModProjects(typeof(FromProjectScenario)));
            string? selectedOverride = ScenarioAttributes.FindProjectOverride(project, dllOverrides);
            Assert.True(selectedOverride != null, $"Project: {project.ProjectPath}; assembly: {project.AssemblyPath}; override: {dllOverride}");
            Assert.Equal(dllOverride, selectedOverride);
            string dllStage = Path.Combine(root, "dll-stage");
            _ = ScenarioAttributes.StageServerMods(typeof(FromProjectScenario), modPaths, dllStage, dllOverrides);
            Assert.Equal("baseline dll", File.ReadAllText(Path.Combine(dllStage, "pharosprojectmod", "PharosProjectMod.dll")));
            Assert.False(File.Exists(Path.Combine(dllStage, "pharosprojectmod", "PharosProjectMod.pdb")));

            string keyBeforeOverrideChange = ScenarioAttributes.ServerModsKey(typeof(FromProjectScenario), modPaths, dllOverrides);
            File.WriteAllText(dllOverride, "changed baseline dll");
            string keyAfterOverrideChange = ScenarioAttributes.ServerModsKey(typeof(FromProjectScenario), modPaths, dllOverrides);
            Assert.NotEqual(keyBeforeOverrideChange, keyAfterOverrideChange);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void StageServerMods_RejectsProjectModDirectoryCollisions()
    {
        string root = Path.Combine(Path.GetTempPath(), "pharos-project-collision-test-" + Guid.NewGuid().ToString("N"));
        string ordinaryMod = Path.Combine(root, "ordinary", "pharosprojectmod");
        string modsDirectory = Path.Combine(root, "staged");
        try
        {
            Directory.CreateDirectory(ordinaryMod);
            File.WriteAllText(Path.Combine(ordinaryMod, "modinfo.json"), "{\"modid\":\"pharosprojectmod\"}");
            string[] modPaths = [.. ScenarioAttributes.ServerMods(typeof(FromProjectScenario)), ordinaryMod];

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                ScenarioAttributes.StageServerMods(typeof(FromProjectScenario), modPaths, modsDirectory));

            Assert.Contains("would collide", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ReloadAssets_SynchronizesChangedAndDeletedProjectFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "pharos-project-assets-test-" + Guid.NewGuid().ToString("N"));
        string sourceAssets = Path.Combine(root, "source", "assets");
        string stagedMod = Path.Combine(root, "staged", "pharosprojectmod");
        string sourceFile = Path.Combine(sourceAssets, "pharosprojectmod", "config", "reload.json");
        string stagedAssets = Path.Combine(stagedMod, "assets");
        string stagedFile = Path.Combine(stagedAssets, "pharosprojectmod", "config", "reload.json");
        string outputOnlyFile = Path.Combine(stagedAssets, "pharosprojectmod", "config", "generated.json");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sourceFile)!);
            Directory.CreateDirectory(Path.GetDirectoryName(stagedFile)!);
            File.WriteAllText(sourceFile, "{\"value\":\"after\"}");
            File.WriteAllText(stagedFile, "{\"value\":\"before\"}");
            File.WriteAllText(outputOnlyFile, "{\"value\":\"generated\"}");

            HotReloadModSource source = new("pharosprojectmod", sourceAssets, stagedMod);
            HotReloadModAssets.Sync(source, CancellationToken.None);

            Assert.Equal("{\"value\":\"after\"}", File.ReadAllText(stagedFile));
            Assert.True(File.Exists(outputOnlyFile));

            File.Delete(sourceFile);
            HotReloadModAssets.Sync(source, CancellationToken.None);
            Assert.False(File.Exists(stagedFile));
            Assert.True(File.Exists(outputOnlyFile));

            File.WriteAllText(sourceFile, "{\"value\":\"restored\"}");
            HotReloadModAssets.Sync(source, CancellationToken.None);
            Assert.Equal("{\"value\":\"restored\"}", File.ReadAllText(stagedFile));

            Directory.Delete(sourceAssets, recursive: true);
            HotReloadModAssets.Sync(source, CancellationToken.None);
            Assert.False(File.Exists(stagedFile));
            Assert.True(File.Exists(outputOnlyFile));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ProjectOutputFingerprint_ChangesWhenAnyStagedOutputFileChanges()
    {
        string outputDirectory = Path.Combine(Path.GetTempPath(), "pharos-project-output-fingerprint-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(outputDirectory);
            File.WriteAllText(Path.Combine(outputDirectory, "PharosProjectMod.dll"), "main assembly");
            File.WriteAllText(Path.Combine(outputDirectory, "PharosProjectMod.pdb"), "main symbols");
            string helperAssembly = Path.Combine(outputDirectory, "PharosProjectDependency.dll");
            File.WriteAllText(helperAssembly, "helper v1");
            string modInfo = Path.Combine(outputDirectory, "modinfo.json");
            File.WriteAllText(modInfo, "{\"modid\":\"pharosprojectmod\",\"version\":\"1.0.0\"}");
            string before = ScenarioAttributes.ProjectOutputFingerprint(outputDirectory);

            File.WriteAllText(helperAssembly, "helper v2");
            string after = ScenarioAttributes.ProjectOutputFingerprint(outputDirectory);

            Assert.NotEqual(before, after);

            string asset = Path.Combine(outputDirectory, "assets", "pharosprojectmod", "config", "generated.json");
            Directory.CreateDirectory(Path.GetDirectoryName(asset)!);
            File.WriteAllText(asset, "{\"value\":\"generated v1\"}");
            string withOutputOnlyAsset = ScenarioAttributes.ProjectOutputFingerprint(outputDirectory);
            Assert.NotEqual(after, withOutputOnlyAsset);

            File.WriteAllText(asset, "{\"value\":\"generated v2\"}");
            string withChangedOutputOnlyAsset = ScenarioAttributes.ProjectOutputFingerprint(outputDirectory);
            Assert.NotEqual(withOutputOnlyAsset, withChangedOutputOnlyAsset);

            File.WriteAllText(modInfo, "{\"modid\":\"pharosprojectmod\",\"version\":\"2.0.0\"}");
            string withChangedModInfo = ScenarioAttributes.ProjectOutputFingerprint(outputDirectory);
            Assert.NotEqual(withChangedOutputOnlyAsset, withChangedModInfo);

            File.Delete(asset);
            string withoutOutputOnlyAsset = ScenarioAttributes.ProjectOutputFingerprint(outputDirectory);
            Assert.NotEqual(withChangedModInfo, withoutOutputOnlyAsset);
        }
        finally
        {
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Fact]
    public void ServerMods_RejectsHotReloadWithoutProject()
    {
        Assert.Throws<InvalidOperationException>(() => ScenarioAttributes.ServerMods(typeof(HotReloadWithoutProjectScenario)));
    }

    [ServerMods(FromProject = ProjectPath, HotReload = true)]
    private sealed class FromProjectScenario { }

    private sealed class CoverageProbeScenario
    {
        public static Task Run() => Task.CompletedTask;
    }

    [ServerMods(HotReload = true)]
    private sealed class HotReloadWithoutProjectScenario { }
}
