using Xunit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Xml.Linq;
using Zaldaryon.Pharos.Cli;

namespace Zaldaryon.Pharos.Tests.Cli;

public sealed class MigrateV1CommandTests
{
    [Fact]
    public void ParseArgs_RequiresTargetAndProject()
    {
        Assert.Null(MigrateV1Command.ParseArgs([]));
        Assert.Throws<ArgumentException>(() => MigrateV1Command.ParseArgs(["project.csproj"]));
        Assert.Throws<ArgumentException>(() => MigrateV1Command.ParseArgs(["--to", "2.0", "project.csproj"]));
        Assert.Throws<ArgumentException>(() => MigrateV1Command.ParseArgs(["--to", "1.0"]));
    }

    [Fact]
    public void Run_MigratesRoslynBoundApiAndPackageReferences_AndDryRunLeavesFilesAlone()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pharos-migrate-v1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string projectPath = Path.Combine(directory, "Sample.csproj");
            string sourcePath = Path.Combine(directory, "Sample.cs");
            const string project = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """;
            const string source = """
                using System.Threading.Tasks;
                using Zaldaryon.Pharos.Core;
                using Zaldaryon.Pharos.XUnit;

                namespace Zaldaryon.Pharos.Core
                {
                    public sealed class HeadlessClient
                    {
                        public Task FrameAsync() => Task.CompletedTask;
                        [System.Obsolete("Use FrameAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS001", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
                        public Task Frame() => Task.CompletedTask;
                        [System.Obsolete("Only counts an attempt; it does not reconnect. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS016", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
                        public bool AttemptReconnect() => false;
                    }
                }

                public sealed class Sample
                {
                    public async Task Run(HeadlessClient client)
                    {
                        await client.Frame();
                        client.AttemptReconnect();
                    }
                }
                """;
            File.WriteAllText(projectPath, project);
            File.WriteAllText(sourcePath, source);

            using var dryRunOut = new StringWriter();
            using var dryRunError = new StringWriter();
            int dryRunCode = MigrateV1Command.Run(["--to", "1.0", directory, "--dry-run"], dryRunOut, dryRunError);

            Assert.True(dryRunCode == 0, $"stdout:\n{dryRunOut}\nstderr:\n{dryRunError}");
            Assert.Contains("FrameAsync", dryRunOut.ToString());
            Assert.Contains("Dry run", dryRunOut.ToString());
            Assert.Equal(source, File.ReadAllText(sourcePath));
            Assert.Equal(project, File.ReadAllText(projectPath));

            using var applyOut = new StringWriter();
            using var applyError = new StringWriter();
            int applyCode = MigrateV1Command.Run(["--to", "1.0", projectPath], applyOut, applyError);

            Assert.Equal(0, applyCode);
            Assert.Contains("client.FrameAsync()", File.ReadAllText(sourcePath));
            Assert.Contains("https://zaldaryon.github.io/Pharos/deprecations#PHAROSOBS016", applyOut.ToString());
            Assert.Contains("https://zaldaryon.github.io/Pharos/migrating-to-1.0#api-removals-and-replacements", applyOut.ToString());
            Assert.Contains("using Zaldaryon.Pharos.XUnit.V3;", File.ReadAllText(sourcePath));
            string migratedProject = File.ReadAllText(projectPath);
            Assert.Contains("Include=\"Zaldaryon.Pharos.XUnit\" Version=\"1.0.0\"", migratedProject);
            Assert.Contains("Include=\"xunit.v3\" Version=\"3.2.2\"", migratedProject);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Run_MigratesHistoricalV06Corpus_AndMigratedSourceCompilesAgainstV1Api()
    {
        string fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Migration", "v0.6");
        string directory = Path.Combine(Path.GetTempPath(), "pharos-migrate-v06-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string projectPath = Path.Combine(directory, "MigrationCorpus.csproj");
            string sourcePath = Path.Combine(directory, "FrameControllerMigrationFixture.cs");
            string xunitSourcePath = Path.Combine(directory, "XunitV2MigrationFixture.cs");
            File.WriteAllText(projectPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);
            foreach (string fixturePath in Directory.EnumerateFiles(fixtureDirectory, "*.cs"))
                File.Copy(fixturePath, Path.Combine(directory, Path.GetFileName(fixturePath)));

            using var output = new StringWriter();
            using var error = new StringWriter();
            int exitCode = MigrateV1Command.Run(["--to", "1.0", projectPath], output, error);

            Assert.Equal(0, exitCode);
            string migratedSource = File.ReadAllText(sourcePath);
            Assert.Contains("client.FrameAsync(0.02f)", migratedSource);
            Assert.Contains("client.FramesAsync(5, 0.02f)", migratedSource);
            Assert.Contains("client.TryWaitForAsync", migratedSource);
            Assert.Contains("client.TryWaitForChunkMeshedAsync", migratedSource);
            Assert.Contains("client.TryWaitForWorldReadyAsync", migratedSource);
            string migratedXunitSource = File.ReadAllText(xunitSourcePath);
            Assert.Contains("using Xunit;", migratedXunitSource);
            Assert.Contains("global::System.Threading.Tasks.ValueTask InitializeAsync()", migratedXunitSource);
            Assert.Contains("global::System.Threading.Tasks.ValueTask.CompletedTask", migratedXunitSource);
            Assert.Contains("global::System.Threading.Tasks.ValueTask.FromException", migratedXunitSource);

            string migratedServerSource = File.ReadAllText(Path.Combine(directory, "ServerTickMigrationFixture.cs"));
            Assert.Contains("ServerScenarioBase", migratedServerSource);
            Assert.Contains("Isolation = Isolation.Restart", migratedServerSource);
            Assert.Contains("TryTickUntilAsync", migratedServerSource);
            string migratedInspectionSource = File.ReadAllText(Path.Combine(directory, "ClientInspectionMigrationFixture.cs"));
            Assert.Contains("RunOnGameThread", migratedInspectionSource);
            Assert.Contains("TryStepUntilAsync", migratedInspectionSource);
            string migratedAtlasSource = File.ReadAllText(Path.Combine(directory, "AtlasConnectLoopbackMigrationFixture.cs"));
            Assert.Contains("EmbeddedServerHost host", migratedAtlasSource);
            Assert.Contains("client.ConnectLoopback(host", migratedAtlasSource);

            const string targetApi = """
                using System;
                using System.Threading.Tasks;

                namespace Zaldaryon.Pharos.Core;

                public sealed class HeadlessClient
                {
                    public Task FrameAsync(float dt = 1f / 60f) => Task.CompletedTask;
                    public Task FramesAsync(int count, float dt = 1f / 60f) => Task.CompletedTask;
                    public Task<bool> TryWaitForAsync(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);
                    public Task<bool> TryWaitForChunkMeshedAsync(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);
                    public Task<bool> TryWaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);
                    public Zaldaryon.Pharos.Server.ClientServerLoopbackSession ConnectLoopback(Zaldaryon.Pharos.Server.EmbeddedServerHost host, string playerName = "PharosTest") => new();
                }
                """;
            const string targetServerApi = """
                using System;
                using System.Threading.Tasks;

                namespace Zaldaryon.Pharos.Server
                {
                    public sealed class EmbeddedServerHost
                    {
                        public Task<bool> TryTickUntilAsync(Func<bool> predicate, int maxTicks = 600) => Task.FromResult(true);
                        public void RunOnGameThread(Action action) => action();
                    }

                    public sealed class ClientServerLoopbackSession
                    {
                        public Task<bool> TryStepUntilAsync(Func<bool> condition, int maxFrames = 600) => Task.FromResult(true);
                    }
                }
                """;
            const string targetPharosXunitApi = """
                using System;

                namespace Zaldaryon.Pharos.XUnit.V3
                {
                    public enum Isolation
                    {
                        Restart,
                        Recycle,
                        Rollback,
                    }

                    public abstract class ServerScenarioBase
                    {
                        protected global::Zaldaryon.Pharos.Server.EmbeddedServerHost? Server => null;
                    }

                    public abstract class ClientServerScenarioBase
                    {
                        protected global::Zaldaryon.Pharos.Server.EmbeddedServerHost? Server => null;
                        protected global::Zaldaryon.Pharos.Server.ClientServerLoopbackSession? Session => null;
                    }

                    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
                    public sealed class ServerWorldAttribute : Attribute
                    {
                        public Isolation Isolation { get; set; }
                    }
                }
                """;
            const string targetXunitApi = """
                using System.Threading.Tasks;

                namespace Xunit
                {
                    public interface IAsyncLifetime
                    {
                        ValueTask InitializeAsync();
                        ValueTask DisposeAsync();
                    }

                    public interface ITestOutputHelper
                    {
                    }
                }
                """;
            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName: "PharosV06MigrationCorpus",
                syntaxTrees:
                [
                    CSharpSyntaxTree.ParseText(targetApi),
                    CSharpSyntaxTree.ParseText(targetServerApi),
                    CSharpSyntaxTree.ParseText(targetPharosXunitApi),
                    .. Directory.EnumerateFiles(directory, "*.cs")
                        .Where(path => Path.GetFileName(path) is not "PharosApi.cs" and not "XunitApi.cs")
                        .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), path: path)),
                    CSharpSyntaxTree.ParseText(targetXunitApi),
                ],
                references: GetTrustedPlatformReferences(),
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            Diagnostic[] errors = compilation.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            Assert.True(errors.Length == 0, "Migrated v0.6 corpus failed to compile:\n" + string.Join("\n", errors));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Run_ReportsAtlasCompatAndXUnitV3ManualMigrationWithGuideLinks()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pharos-migrate-atlas-props-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string atlasAssemblyPath = Path.Combine(directory, "Zaldaryon.Pharos.AtlasCompat.dll");
            string xunitV3AssemblyPath = Path.Combine(directory, "xunit.v3.dll");
            CSharpCompilation atlasAssembly = CSharpCompilation.Create(
                assemblyName: "Zaldaryon.Pharos.AtlasCompat",
                syntaxTrees: [CSharpSyntaxTree.ParseText("namespace Zaldaryon.Pharos.AtlasCompat; public sealed class Marker { }")],
                references: GetTrustedPlatformReferences(),
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            CSharpCompilation xunitV3Assembly = CSharpCompilation.Create(
                assemblyName: "xunit.v3",
                syntaxTrees: [CSharpSyntaxTree.ParseText("namespace Xunit.V3; public sealed class Marker { }")],
                references: GetTrustedPlatformReferences(),
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using (var assembly = File.Create(atlasAssemblyPath))
            {
                var emitResult = atlasAssembly.Emit(assembly);
                Assert.True(emitResult.Success, string.Join("\n", emitResult.Diagnostics));
            }
            using (var assembly = File.Create(xunitV3AssemblyPath))
            {
                var emitResult = xunitV3Assembly.Emit(assembly);
                Assert.True(emitResult.Success, string.Join("\n", emitResult.Diagnostics));
            }

            string projectPath = Path.Combine(directory, "Sample.csproj");
            string sourcePath = Path.Combine(directory, "Sample.cs");
            File.WriteAllText(Path.Combine(directory, "Directory.Build.props"), $"""
                <Project>
                  <ItemGroup>
                    <Reference Include="Zaldaryon.Pharos.AtlasCompat">
                      <HintPath>{atlasAssemblyPath}</HintPath>
                    </Reference>
                    <Reference Include="xunit.v3">
                      <HintPath>{xunitV3AssemblyPath}</HintPath>
                    </Reference>
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(directory, "Directory.Packages.props"), """
                <Project>
                  <PropertyGroup>
                    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(projectPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);
            const string source = """
                using Xunit.Abstractions;

                public sealed class Sample
                {
                    private ITestOutputHelper? _output;
                }
                """;
            File.WriteAllText(sourcePath, source);

            using var output = new StringWriter();
            using var error = new StringWriter();
            int exitCode = MigrateV1Command.Run(["--to", "1.0", projectPath], output, error);

            Assert.Equal(0, exitCode);
            Assert.Contains("AtlasCompat is v2-only and remains supported through the v2 support window. Migrate its Atlas types to native Pharos APIs before moving this project to xUnit v3. Migration guide: https://zaldaryon.github.io/Pharos/migrating-to-1.0#xunit-v3-package-move", output.ToString());
            Assert.Contains("This project combines AtlasCompat with xUnit v3. Split the v3 tests into a separate project before upgrading to Pharos 1.0. Migration guide: https://zaldaryon.github.io/Pharos/migrating-to-1.0#xunit-v3-package-move", output.ToString());
            Assert.Contains("Central package management is enabled in Directory.Packages.props. Update the Pharos and xUnit package IDs and versions there after reviewing the API changes. Migration guide: https://zaldaryon.github.io/Pharos/migrating-to-1.0#xunit-v3-package-move", output.ToString());
            Assert.Contains("using Xunit.Abstractions;", File.ReadAllText(sourcePath));
            Assert.DoesNotContain("using Xunit;", File.ReadAllText(sourcePath));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Run_ReportsNonAsyncLifetimeTasksThatNeedManualValueTaskConversion()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pharos-migrate-v1-lifetime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string projectPath = Path.Combine(directory, "Sample.csproj");
            string sourcePath = Path.Combine(directory, "Sample.cs");
            File.WriteAllText(projectPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(sourcePath, """
                using System;
                using System.Threading.Tasks;

                namespace Xunit
                {
                    public interface IAsyncLifetime
                    {
                        Task InitializeAsync();
                        Task DisposeAsync();
                    }
                }

                public sealed class Sample : Xunit.IAsyncLifetime
                {
                    public Task InitializeAsync() => Task.FromException<int>(new InvalidOperationException());
                    public Task DisposeAsync() => Task.CompletedTask;
                }
                """);

            using var output = new StringWriter();
            using var error = new StringWriter();
            int exitCode = MigrateV1Command.Run(["--to", "1.0", projectPath], output, error);

            Assert.Equal(0, exitCode);
            Assert.Contains("manual ValueTask conversion", output.ToString());
            Assert.Contains("https://zaldaryon.github.io/Pharos/migrating-to-1.0#xunit-v3-package-move", output.ToString());
            Assert.Contains("public Task InitializeAsync()", File.ReadAllText(sourcePath));
            Assert.Contains("Task.FromException<int>", File.ReadAllText(sourcePath));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static IEnumerable<MetadataReference> GetTrustedPlatformReferences()
    {
        string trustedAssemblies = Assert.IsType<string>(AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"));
        return trustedAssemblies.Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
    }

    [Fact]
    public void MigrateProjectFile_KeepsAtlasCompatProjectsOnXUnitV2()
    {
        const string project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Zaldaryon.Pharos.XUnit" Version="0.8.0" />
                <PackageReference Include="Zaldaryon.Pharos.AtlasCompat" Version="0.8.0" />
                <PackageReference Include="xunit" Version="2.9.3" />
                <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
              </ItemGroup>
            </Project>
            """;

        string migrated = MigrateV1Command.MigrateProjectFile(project);

        Assert.Contains("Include=\"Zaldaryon.Pharos.XUnit.V2\" Version=\"1.0.0\"", migrated);
        Assert.Contains("Include=\"Zaldaryon.Pharos.AtlasCompat\" Version=\"0.8.0\"", migrated);
        Assert.Contains("Include=\"xunit\" Version=\"2.9.3\"", migrated);
        Assert.Contains("Include=\"xunit.runner.visualstudio\" Version=\"2.8.2\"", migrated);
        Assert.DoesNotContain("xunit.v3", migrated);
    }

    [Fact]
    public void MigrateProjectFile_KeepsWorkspaceDetectedAtlasCompatProjectsOnXUnitV2()
    {
        const string project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Zaldaryon.Pharos.XUnit" Version="0.8.0" />
                <PackageReference Include="xunit" Version="2.9.3" />
              </ItemGroup>
            </Project>
            """;

        string migrated = MigrateV1Command.MigrateProjectFile(project, workspaceUsesAtlasCompat: true);

        Assert.Contains("Include=\"Zaldaryon.Pharos.XUnit.V2\" Version=\"1.0.0\"", migrated);
        Assert.Contains("Include=\"xunit\" Version=\"2.9.3\"", migrated);
        Assert.DoesNotContain("xunit.v3", migrated);
    }

    [Fact]
    public void MigrateProjectFile_KeepsAtlasCompatAndExistingV3PackagesSeparateForManualMigration()
    {
        const string project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Zaldaryon.Pharos.AtlasCompat" Version="0.8.0" />
                <PackageReference Include="Zaldaryon.Pharos.XUnit.V3" Version="0.8.0-preview" />
                <PackageReference Include="xunit.v3" Version="3.2.2" />
              </ItemGroup>
            </Project>
            """;

        string migrated = MigrateV1Command.MigrateProjectFile(project);

        Assert.Contains("Include=\"Zaldaryon.Pharos.XUnit.V3\" Version=\"0.8.0-preview\"", migrated);
        Assert.Contains("Include=\"Zaldaryon.Pharos.XUnit.V2\" Version=\"1.0.0\"", migrated);
        Assert.Contains("Include=\"xunit.v3\" Version=\"3.2.2\"", migrated);
        Assert.DoesNotContain("Include=\"Zaldaryon.Pharos.XUnit\" Version=\"1.0.0\"", migrated);
    }

    [Fact]
    public void MigrateProjectFile_AddsTransitionPackagesOutsideConditionalItemGroups()
    {
        const string project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup Condition="'$(TargetFramework)' == 'net8.0'">
                <PackageReference Include="Some.Package" Version="1.0.0" />
              </ItemGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
                <PackageReference Include="Other.Package" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """;

        XDocument migrated = XDocument.Parse(MigrateV1Command.MigrateProjectFile(project));
        XElement unconditionalGroup = Assert.Single(migrated.Root!.Elements("ItemGroup")
            .Where(group => group.Attribute("Condition") is null));
        string packageIds = string.Join(" ", unconditionalGroup.Elements("PackageReference")
            .Select(reference => (string?)reference.Attribute("Include")));

        Assert.Contains("Zaldaryon.Pharos.XUnit", packageIds);
        Assert.Contains("xunit.v3", packageIds);
    }

    [Fact]
    public void MigrateProjectFile_UpdatesXUnitV3PackageAndKeepsVisualStudioRunner()
    {
        const string project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Zaldaryon.Pharos.XUnit.V3" Version="0.8.0-preview" />
                <PackageReference Include="xunit.v3" Version="3.2.2" />
                <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
              </ItemGroup>
            </Project>
            """;

        string migrated = MigrateV1Command.MigrateProjectFile(project);

        Assert.Contains("Include=\"Zaldaryon.Pharos.XUnit\" Version=\"1.0.0\"", migrated);
        Assert.Contains("Include=\"xunit.v3\" Version=\"3.2.2\"", migrated);
        Assert.Contains("Include=\"xunit.runner.visualstudio\" Version=\"2.8.2\"", migrated);
    }

    [Fact]
    public void MigrateProjectFile_PreservesConditionalPackageReferences()
    {
        const string project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup Condition="'$(TargetFramework)' == 'net8.0'">
                <PackageReference Include="xunit" Version="2.9.3" />
              </ItemGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
                <PackageReference Include="xunit" Version="2.9.3" />
              </ItemGroup>
            </Project>
            """;

        string migrated = MigrateV1Command.MigrateProjectFile(project);

        Assert.Equal(2, migrated.Split("Include=\"xunit.v3\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("Condition=\"'$(TargetFramework)' == 'net8.0'\"", migrated);
        Assert.Contains("Condition=\"'$(TargetFramework)' == 'net10.0'\"", migrated);
    }

    [Fact]
    public void FindCentralPackageManagementFile_ReportsTheNearestEnabledPropsFile()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pharos-central-packages-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string projectPath = Path.Combine(directory, "Sample.csproj");
            string centralPackagePath = Path.Combine(directory, "Directory.Packages.props");
            File.WriteAllText(centralPackagePath, "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>");

            string? result = MigrateV1Command.FindCentralPackageManagementFile(projectPath, "<Project />");

            Assert.Equal(centralPackagePath, result);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void AddManualReport_UsesMigrationCommandGuideAnchorForAnalyzerLimit()
    {
        var reports = new SortedSet<string>(StringComparer.Ordinal);

        MigrateV1Command.AddManualReport(
            reports,
            "Safe analyzer fixes reached the 500-change limit; rerun the migrator after reviewing the generated edits.",
            "migration-command");

        Assert.Contains("Migration guide: https://zaldaryon.github.io/Pharos/migrating-to-1.0#migration-command", Assert.Single(reports));
    }
}
