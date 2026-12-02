using System.Collections.Immutable;
using System.Xml.Linq;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.CodeAnalysis.Text;
using Zaldaryon.Pharos.Analyzers;

namespace Zaldaryon.Pharos.Cli;

/// <summary>Migrates a Pharos 0.x test project to the 1.0 API and xUnit v3 package.</summary>
internal static class MigrateV1Command
{
    public const string HelpText = """
        pharos migrate - Migrate a Pharos project to 1.0

        Usage: pharos migrate --to 1.0 <project.csproj> [options]

        Options:
          --dry-run     Show the proposed diff without writing files
          --verbose     Print project-loading diagnostics
          -h, --help    Show this help message

        Examples:
          pharos migrate --to 1.0 tests/MyMod.Tests --dry-run
          pharos migrate --to 1.0 tests/MyMod.Tests/MyMod.Tests.csproj
        """;

    private const string TargetVersion = "1.0";
    private const string PackageVersion = "1.0.0";

    private static readonly (DiagnosticAnalyzer Analyzer, CodeFixProvider Fix)[] SafeAnalyzerFixes =
    [
        (new GameStateThreadAnalyzer(), new GameStateThreadCodeFixProvider()),
        (new UnawaitedScenarioStepAnalyzer(), new UnawaitedScenarioStepCodeFixProvider()),
        (new ScenarioBaseInheritanceAnalyzer(), new ScenarioBaseInheritanceCodeFixProvider()),
        (new RequireOptimumOnPlainFactAnalyzer(), new RequireOptimumCodeFixProvider()),
    ];

    private static readonly Dictionary<string, string> MemberRenames = new(StringComparer.Ordinal)
    {
        // The overload remains ConnectLoopback; rewriting the AtlasServerHost argument type selects the native overload.
        ["Zaldaryon.Pharos.Core.HeadlessClient.ConnectLoopback"] = "ConnectLoopback",
        ["Zaldaryon.Pharos.Core.HeadlessClient.Frame"] = "FrameAsync",
        ["Zaldaryon.Pharos.Core.HeadlessClient.Frames"] = "FramesAsync",
        ["Zaldaryon.Pharos.Core.HeadlessClient.WaitFor"] = "TryWaitForAsync",
        ["Zaldaryon.Pharos.Core.HeadlessClient.WaitForWorldReady"] = "TryWaitForWorldReadyAsync",
        ["Zaldaryon.Pharos.Core.HeadlessClient.WaitForChunkMeshed"] = "TryWaitForChunkMeshedAsync",
        ["Zaldaryon.Pharos.Core.HeadlessClient.WaitForAllMeshesReady"] = "TryWaitForAllMeshesReadyAsync",
        ["Zaldaryon.Pharos.Timing.DeterministicFrameController.WaitFor"] = "TryWaitForAsync",
        ["Zaldaryon.Pharos.Timing.DeterministicFrameController.WaitForWorldReady"] = "TryWaitForWorldReadyAsync",
        ["Zaldaryon.Pharos.Timing.DeterministicFrameController.WaitForChunkMeshed"] = "TryWaitForChunkMeshedAsync",
        ["Zaldaryon.Pharos.Timing.DeterministicFrameController.WaitForAllMeshesReady"] = "TryWaitForAllMeshesReadyAsync",
        ["Zaldaryon.Pharos.Server.ClientServerLoopbackSession.StepUntilAsync"] = "TryStepUntilAsync",
        ["Zaldaryon.Pharos.Server.ClientServerLoopbackSession.Server"] = "NativeServer",
        ["Zaldaryon.Pharos.Server.ClientServerLoopbackSession.WaitForWorldReady"] = "TryWaitForWorldReadyAsync",
        ["Zaldaryon.Pharos.Server.ClientServerLoopbackSession.WaitForChunkMeshed"] = "TryWaitForChunkMeshedAsync",
        ["Zaldaryon.Pharos.Server.ClientServerLoopbackSession.WaitForAllMeshesReady"] = "TryWaitForAllMeshesReadyAsync",
        ["Zaldaryon.Pharos.Server.EmbeddedServerHost.TickUntilAsync"] = "TryTickUntilAsync",
        ["Zaldaryon.Pharos.XUnit.IServerTestPlayer.TeleportTo"] = "TeleportToAsync",
        ["Zaldaryon.Pharos.XUnit.ServerTestPlayer.TeleportTo"] = "TeleportToAsync",
        ["Zaldaryon.Pharos.XUnit.ClientServerScenarioBase.ServerHost"] = "Server",
        ["Zaldaryon.Pharos.XUnit.ServerScenarioBase.Host"] = "Server",
        ["Zaldaryon.Pharos.XUnit.ClientServerScenarioBase.ExecuteCommand"] = "ExecuteCommandAsync",
        ["Zaldaryon.Pharos.XUnit.ClientServerScenarioBase.ExecuteCommandAsPlayer"] = "ExecuteCommandAsPlayerAsync",
        ["Zaldaryon.Pharos.XUnit.ClientServerScenarioBase.ExecuteSuccess"] = "ExecuteSuccessAsync",
        ["Zaldaryon.Pharos.XUnit.ClientServerScenarioBase.ExecuteSuccessAsPlayer"] = "ExecuteSuccessAsPlayerAsync",
        ["Zaldaryon.Pharos.XUnit.ServerScenarioBase.ExecuteCommand"] = "ExecuteCommandAsync",
        ["Zaldaryon.Pharos.XUnit.ServerScenarioBase.ExecuteCommandAsPlayer"] = "ExecuteCommandAsPlayerAsync",
        ["Zaldaryon.Pharos.XUnit.ServerScenarioBase.ExecuteSuccess"] = "ExecuteSuccessAsync",
        ["Zaldaryon.Pharos.XUnit.ServerScenarioBase.ExecuteSuccessAsPlayer"] = "ExecuteSuccessAsPlayerAsync",
        ["Zaldaryon.Pharos.XUnit.ClientIsolationManager.IsolationMode"] = "Mode",
        ["Zaldaryon.Pharos.XUnit.IsolationOverhead.IsolationMode"] = "Mode",
        ["Zaldaryon.Pharos.XUnit.ClientScenarioBase.IsolationMode"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.ServerScenarioBase.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.ClientServerScenarioBase.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.ServerWorldAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.ClientServerScenarioAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.ClientServerTheoryAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.ServerScenarioAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.ServerTheoryAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.V3.ClientServerScenarioAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.V3.ClientServerTheoryAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.V3.ServerScenarioAttribute.WorldIsolation"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.V3.ServerTheoryAttribute.WorldIsolation"] = "Isolation",
    };

    private static readonly Dictionary<string, string> TypeRenames = new(StringComparer.Ordinal)
    {
        ["Zaldaryon.Pharos.Server.AtlasServerHost"] = "EmbeddedServerHost",
        ["Zaldaryon.Pharos.XUnit.IsolationMode"] = "Isolation",
        ["Zaldaryon.Pharos.XUnit.WorldIsolation"] = "Isolation",
    };

    internal sealed record Options(string ProjectPath, bool DryRun, bool Verbose);

    internal static Options? ParseArgs(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length == 0)
            return null;
        string? projectPath = null;
        bool dryRun = false;
        bool verbose = false;
        bool targetSeen = false;

        for (int index = 0; index < args.Length; index++)
        {
            string arg = args[index];
            if (arg is "--help" or "-h")
                return null;
            if (arg == "--dry-run")
            {
                dryRun = true;
                continue;
            }
            if (arg is "--verbose" or "-v")
            {
                verbose = true;
                continue;
            }
            if (arg == "--to")
            {
                if (targetSeen || index + 1 >= args.Length || args[++index] != TargetVersion)
                    throw new ArgumentException("--to requires the supported target version 1.0.");
                targetSeen = true;
                continue;
            }
            if (arg.StartsWith('-'))
                throw new ArgumentException($"Unknown option: {arg}");
            projectPath ??= arg;
        }

        if (!targetSeen)
            throw new ArgumentException("Specify the migration target with --to 1.0.");
        if (projectPath is null)
            throw new ArgumentException("Specify a project file or project directory to migrate.");
        return new Options(projectPath, dryRun, verbose);
    }

    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            Options? options = ParseArgs(args);
            if (options is null)
            {
                stdout.WriteLine(HelpText);
                return 0;
            }
            string projectPath = ResolveProjectPath(options.ProjectPath);
            if (projectPath.Length == 0)
            {
                stderr.WriteLine($"Error: project file not found: {options.ProjectPath}");
                return 2;
            }
            if (!MSBuildLocator.IsRegistered)
                MSBuildLocator.RegisterDefaults();
            return RunWithWorkspace(options with { ProjectPath = projectPath }, stdout, stderr).GetAwaiter().GetResult();
        }
        catch (ArgumentException error)
        {
            stderr.WriteLine($"Error: {error.Message}");
            stderr.WriteLine();
            stderr.WriteLine(HelpText);
            return 2;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            stderr.WriteLine($"Error: migration could not be completed: {error.Message}");
            return 2;
        }
    }

    private static string ResolveProjectPath(string path)
    {
        if (File.Exists(path) && Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(path);
        if (!Directory.Exists(path))
            return string.Empty;
        string[] projects = Directory.GetFiles(path, "*.csproj", SearchOption.TopDirectoryOnly);
        if (projects.Length == 1)
            return Path.GetFullPath(projects[0]);
        if (projects.Length > 1)
            throw new ArgumentException($"Directory contains multiple project files; pass the project file explicitly: {path}");
        return string.Empty;
    }

    private static async Task<int> RunWithWorkspace(Options options, TextWriter stdout, TextWriter stderr)
    {
        var workspaceFailures = new List<string>();
        using MSBuildWorkspace workspace = MSBuildWorkspace.Create();
        workspace.RegisterWorkspaceFailedHandler(args =>
        {
            if (args.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
                workspaceFailures.Add(args.Diagnostic.Message);
            else if (options.Verbose)
                stdout.WriteLine($"MSBuild: {args.Diagnostic.Message}");
        });

        string projectPath = Path.GetFullPath(options.ProjectPath);
        stdout.WriteLine($"Loading: {projectPath}");
        Project project = await workspace.OpenProjectAsync(projectPath).ConfigureAwait(false);
        if (options.Verbose)
            stdout.WriteLine($"Loaded project with {project.Documents.Count()} source documents.");
        if (workspaceFailures.Count > 0)
        {
            foreach (string failure in workspaceFailures)
                stderr.WriteLine($"Project load error: {failure}");
            return 2;
        }

        Solution solution = workspace.CurrentSolution;
        var changes = new Dictionary<string, (string Before, string After)>(StringComparer.OrdinalIgnoreCase);
        var manualReports = new SortedSet<string>(StringComparer.Ordinal);
        int analyzerFixCount = 0;
        string projectContents = File.ReadAllText(projectPath);
        bool usesAtlasCompat = HasPackageReference(projectContents, "Zaldaryon.Pharos.AtlasCompat") ||
            project.MetadataReferences.Any(IsAtlasCompatReference);
        string? centralPackageFile = FindCentralPackageManagementFile(projectPath, projectContents);
        bool usesPreviewXUnitV3 = HasPackageReference(projectContents, "Zaldaryon.Pharos.XUnit.V3") ||
            HasPackageReference(projectContents, "xunit.v3") ||
            project.MetadataReferences.Any(IsXUnitV3Reference);
        if (usesAtlasCompat)
        {
            AddManualReport(manualReports, "AtlasCompat is v2-only and remains supported through the v2 support window. Migrate its Atlas types to native Pharos APIs before moving this project to xUnit v3.", "xunit-v3-package-move");
            if (usesPreviewXUnitV3)
                AddManualReport(manualReports, "This project combines AtlasCompat with xUnit v3. Split the v3 tests into a separate project before upgrading to Pharos 1.0.", "xunit-v3-package-move");
        }
        if (centralPackageFile is not null)
            AddManualReport(manualReports, $"Central package management is enabled in {Path.GetFileName(centralPackageFile)}. Update the Pharos and xUnit package IDs and versions there after reviewing the API changes.", "xunit-v3-package-move");

        solution = await ApplySafeAnalyzerFixesAsync(solution, project.Id, manualReports, options.Verbose, stdout)
            .ConfigureAwait(false);
        if (options.Verbose)
            stdout.WriteLine("Safe analyzer migration pass complete.");
        analyzerFixCount = CountChangedDocuments(project, solution);
        project = solution.GetProject(project.Id)!;

        foreach (Document document in project.Documents.Where(document => document.SourceCodeKind == SourceCodeKind.Regular))
        {
            SyntaxNode? root = await document.GetSyntaxRootAsync().ConfigureAwait(false);
            SemanticModel? model = await document.GetSemanticModelAsync().ConfigureAwait(false);
            if (root is null || model is null)
                continue;

            var rewriter = new V1ApiRewriter(model, manualReports, usesAtlasCompat);
            SyntaxNode rewritten = rewriter.Visit(root)!;
            if (!rewritten.IsEquivalentTo(root, topLevel: false))
            {
                string path = document.FilePath ?? document.Name;
                changes[path] = (root.ToFullString(), rewritten.ToFullString());
                solution = solution.WithDocumentSyntaxRoot(document.Id, rewritten);
            }
        }

        string migratedProject = centralPackageFile is null ? MigrateProjectFile(projectContents, usesAtlasCompat) : projectContents;
        if (!string.Equals(projectContents, migratedProject, StringComparison.Ordinal))
            changes[projectPath] = (projectContents, migratedProject);

        PrintChanges(changes, Path.GetDirectoryName(projectPath)!, stdout);
        if (options.DryRun)
        {
            stdout.WriteLine();
            stdout.WriteLine($"Dry run: {changes.Count} files would change.");
        }
        else if (changes.Count > 0)
        {
            foreach ((string path, (_, string after)) in changes)
                File.WriteAllText(path, after);
            stdout.WriteLine();
            stdout.WriteLine($"Updated {changes.Count} files.");
        }
        else
        {
            stdout.WriteLine("No mechanical changes are needed.");
        }

        if (analyzerFixCount > 0)
            stdout.WriteLine($"Applied safe fixes from {analyzerFixCount} analyzer-updated source file(s).");
        if (manualReports.Count > 0)
        {
            stdout.WriteLine();
            stdout.WriteLine("Manual migration required:");
            foreach (string report in manualReports)
                stdout.WriteLine($"  {report}");
        }
        stdout.WriteLine("Build and test the project against Pharos 1.0 before removing the 0.x package.");
        return 0;
    }

    private static async Task<Solution> ApplySafeAnalyzerFixesAsync(
        Solution solution,
        ProjectId projectId,
        ISet<string> manualReports,
        bool verbose,
        TextWriter stdout)
    {
        for (int pass = 0; pass < 500; pass++)
        {
            Project? project = solution.GetProject(projectId);
            Compilation? compilation = project is null ? null : await project.GetCompilationAsync().ConfigureAwait(false);
            if (project is null || compilation is null)
                break;

            bool changed = false;
            foreach ((DiagnosticAnalyzer analyzer, CodeFixProvider fixProvider) in SafeAnalyzerFixes)
            {
                if (verbose)
                    stdout.WriteLine($"Checking {analyzer.GetType().Name}.");
                ImmutableArray<Diagnostic> diagnostics = await compilation
                    .WithAnalyzers(ImmutableArray.Create(analyzer))
                    .GetAnalyzerDiagnosticsAsync()
                    .ConfigureAwait(false);
                if (verbose)
                    stdout.WriteLine($"  {diagnostics.Length} diagnostic(s).");
                foreach (Diagnostic diagnostic in diagnostics.OrderByDescending(item => item.Location.SourceSpan.Start))
                {
                    if (diagnostic.Location.SourceTree is null)
                        continue;
                    DocumentId? documentId = project.GetDocumentId(diagnostic.Location.SourceTree);
                    Document? document = documentId is null ? null : solution.GetDocument(documentId);
                    if (document is null)
                        continue;

                    var actions = new List<CodeAction>();
                    var context = new CodeFixContext(
                        document,
                        diagnostic,
                        (action, _) => actions.Add(action),
                        CancellationToken.None);
                    await fixProvider.RegisterCodeFixesAsync(context).ConfigureAwait(false);
                    if (actions.Count == 0)
                        continue;

                    ImmutableArray<CodeActionOperation> operations = await actions[0]
                        .GetOperationsAsync(CancellationToken.None)
                        .ConfigureAwait(false);
                    ApplyChangesOperation? apply = operations.OfType<ApplyChangesOperation>().FirstOrDefault();
                    Document? changedDocument = apply?.ChangedSolution.GetDocument(document.Id);
                    if (apply is null || changedDocument is null)
                        continue;
                    SourceText oldText = await document.GetTextAsync().ConfigureAwait(false);
                    SourceText changedText = await changedDocument.GetTextAsync().ConfigureAwait(false);
                    if (oldText.ContentEquals(changedText))
                        continue;

                    solution = apply.ChangedSolution;
                    changed = true;
                    if (verbose)
                        stdout.WriteLine($"Analyzer fix {diagnostic.Id}: {diagnostic.GetMessage()}");
                    break;
                }
                if (changed)
                    break;
            }
            if (!changed)
                break;
            if (pass == 499)
                AddManualReport(manualReports, "Safe analyzer fixes reached the 500-change limit; rerun the migrator after reviewing the generated edits.", "migration-command");
        }
        return solution;
    }

    private static int CountChangedDocuments(Project original, Solution solution) =>
        original.Documents.Count(document =>
        {
            SourceText? before = document.GetTextAsync().GetAwaiter().GetResult();
            SourceText? after = solution.GetDocument(document.Id)?.GetTextAsync().GetAwaiter().GetResult();
            return before is not null && after is not null && !before.ContentEquals(after);
        });

    internal static void AddManualReport(ISet<string> reports, string message, string guideSection) =>
        reports.Add($"{message} Migration guide: https://zaldaryon.github.io/Pharos/migrating-to-1.0#{guideSection}");

    internal static string MigrateProjectFile(string contents, bool workspaceUsesAtlasCompat = false)
    {
        XDocument project = XDocument.Parse(contents, LoadOptions.PreserveWhitespace);
        XNamespace ns = project.Root?.Name.Namespace ?? XNamespace.None;
        XElement root = project.Root ?? throw new InvalidDataException("Project file has no root element.");
        List<XElement> references = root.Descendants(ns + "PackageReference").ToList();
        bool usesAtlasCompat = workspaceUsesAtlasCompat || references.Any(reference =>
        {
            XAttribute? packageId = reference.Attribute("Include") ?? reference.Attribute("Update");
            return packageId?.Value.Equals("Zaldaryon.Pharos.AtlasCompat", StringComparison.OrdinalIgnoreCase) == true;
        });

        foreach (XElement reference in references)
        {
            XAttribute? include = reference.Attribute("Include") ?? reference.Attribute("Update");
            if (include is null)
                continue;
            string packageId = include.Value;
            if (packageId.Equals("xunit", StringComparison.OrdinalIgnoreCase))
            {
                if (!usesAtlasCompat)
                {
                    include.Value = "xunit.v3";
                    SetPackageVersion(reference, ns, "3.2.2");
                }
            }
            else if (!usesAtlasCompat && packageId.Equals("Zaldaryon.Pharos.XUnit.V3", StringComparison.OrdinalIgnoreCase))
            {
                include.Value = "Zaldaryon.Pharos.XUnit";
                SetPackageVersion(reference, ns, PackageVersion);
            }
            else if (packageId.Equals("Zaldaryon.Pharos.XUnit", StringComparison.OrdinalIgnoreCase))
            {
                if (usesAtlasCompat)
                    include.Value = "Zaldaryon.Pharos.XUnit.V2";
                SetPackageVersion(reference, ns, PackageVersion);
            }
        }

        references = root.Descendants(ns + "PackageReference").ToList();
        string pharosXUnitId = usesAtlasCompat ? "Zaldaryon.Pharos.XUnit.V2" : "Zaldaryon.Pharos.XUnit";
        if (!HasPackageReference(references, pharosXUnitId))
        {
            AddPackageReference(root, ns, pharosXUnitId, PackageVersion);
        }
        if (!usesAtlasCompat && !HasPackageReference(references, "xunit.v3"))
        {
            AddPackageReference(root, ns, "xunit.v3", "3.2.2");
        }

        return project.ToString(SaveOptions.DisableFormatting);
    }

    private static bool HasPackageReference(IEnumerable<XElement> references, string packageId) => references.Any(reference =>
    {
        XAttribute? include = reference.Attribute("Include") ?? reference.Attribute("Update");
        return include?.Value.Equals(packageId, StringComparison.OrdinalIgnoreCase) == true;
    });

    private static void SetPackageVersion(XElement reference, XNamespace ns, string version)
    {
        XAttribute? versionAttribute = reference.Attribute("Version");
        if (versionAttribute is not null)
        {
            versionAttribute.Value = version;
            return;
        }

        XElement? versionElement = reference.Element(ns + "Version");
        if (versionElement is not null)
        {
            versionElement.Value = version;
            return;
        }

        reference.SetAttributeValue("Version", version);
    }

    private static void AddPackageReference(XElement root, XNamespace ns, string packageId, string version)
    {
        XElement reference = new(ns + "PackageReference",
            new XAttribute("Include", packageId),
            new XAttribute("Version", version));
        XElement? group = root.Elements(ns + "ItemGroup")
            .FirstOrDefault(itemGroup => itemGroup.Attribute("Condition") is null);
        if (group is null)
        {
            root.Add(new XElement(ns + "ItemGroup", reference));
            return;
        }
        group.Add(reference);
    }

    private static bool HasPackageReference(string projectContents, string packageId)
    {
        XDocument project = XDocument.Parse(projectContents, LoadOptions.None);
        return project.Descendants().Where(element => element.Name.LocalName == "PackageReference").Any(element =>
            string.Equals((string?)element.Attribute("Include"), packageId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals((string?)element.Attribute("Update"), packageId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAtlasCompatReference(MetadataReference reference) =>
        Path.GetFileNameWithoutExtension(reference.Display ?? string.Empty)
            .Equals("Zaldaryon.Pharos.AtlasCompat", StringComparison.OrdinalIgnoreCase);

    private static bool IsXUnitV3Reference(MetadataReference reference) =>
        Path.GetFileNameWithoutExtension(reference.Display ?? string.Empty)
            .StartsWith("xunit.v3", StringComparison.OrdinalIgnoreCase);

    internal static string? FindCentralPackageManagementFile(string projectPath, string projectContents)
    {
        if (HasCentralPackageManagement(XDocument.Parse(projectContents, LoadOptions.None)))
            return Path.GetFullPath(projectPath);

        DirectoryInfo? directory = new(Path.GetDirectoryName(Path.GetFullPath(projectPath))!);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Directory.Packages.props");
            if (File.Exists(candidate))
                return HasCentralPackageManagement(XDocument.Load(candidate)) ? candidate : null;
            directory = directory.Parent;
        }
        return null;
    }

    private static bool HasCentralPackageManagement(XDocument project) => project.Descendants().Any(element =>
        element.Name.LocalName == "ManagePackageVersionsCentrally" &&
        bool.TryParse(element.Value, out bool enabled) && enabled);

    private static void PrintChanges(
        IReadOnlyDictionary<string, (string Before, string After)> changes,
        string projectDirectory,
        TextWriter stdout)
    {
        foreach ((string path, (string before, string after)) in changes.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            stdout.WriteLine($"--- {Path.GetRelativePath(projectDirectory, path)}");
            SourceText oldText = SourceText.From(before);
            SourceText newText = SourceText.From(after);
            foreach (TextChange change in newText.GetTextChanges(oldText))
            {
                string oldValue = change.Span.Length == 0 ? string.Empty : oldText.ToString(change.Span);
                if (oldValue.Length > 0)
                    stdout.WriteLine($"- {oldValue.Replace("\n", "\\n", StringComparison.Ordinal)}");
                if (!string.IsNullOrEmpty(change.NewText))
                    stdout.WriteLine($"+ {change.NewText.Replace("\n", "\\n", StringComparison.Ordinal)}");
            }
        }
    }

    private sealed class V1ApiRewriter(SemanticModel semanticModel, ISet<string> manualReports, bool usesAtlasCompat) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitUsingDirective(UsingDirectiveSyntax node)
        {
            if (!usesAtlasCompat && node.Name?.ToString() == "Xunit.Abstractions")
                return node.WithName(SyntaxFactory.ParseName("Xunit").WithTriviaFrom(node.Name));
            if (!usesAtlasCompat && node.Name?.ToString() == "Zaldaryon.Pharos.XUnit")
                return node.WithName(SyntaxFactory.ParseName("Zaldaryon.Pharos.XUnit.V3").WithTriviaFrom(node.Name));
            return base.VisitUsingDirective(node);
        }

        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            ISymbol? symbol = semanticModel.GetSymbolInfo(node).Symbol;
            string? replacement = GetMemberReplacement(symbol);
            RecordManualMigration(symbol, replacement, manualReports);
            MemberAccessExpressionSyntax visited = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!;
            return replacement is null
                ? visited
                : visited.WithName(SyntaxFactory.IdentifierName(replacement).WithTriviaFrom(visited.Name));
        }

        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (node.Parent is MemberAccessExpressionSyntax parent && parent.Name == node)
                return base.VisitIdentifierName(node);

            ISymbol? symbol = semanticModel.GetSymbolInfo(node).Symbol ?? semanticModel.GetTypeInfo(node).Type;
            string? memberReplacement = GetMemberReplacement(symbol);
            RecordManualMigration(symbol, memberReplacement, manualReports);
            if (memberReplacement is not null)
                return SyntaxFactory.IdentifierName(memberReplacement).WithTriviaFrom(node);
            if (symbol is INamedTypeSymbol namedType && TypeRenames.TryGetValue(namedType.ToDisplayString(), out string? replacement))
            {
                RecordManualMigration(symbol, replacement, manualReports);
                return SyntaxFactory.IdentifierName(replacement).WithTriviaFrom(node);
            }
            RecordManualMigration(symbol, null, manualReports);
            return base.VisitIdentifierName(node);
        }

        public override SyntaxNode? VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.SuppressNullableWarningExpression))
            {
                ISymbol? symbol = semanticModel.GetSymbolInfo(node.Operand).Symbol;
                ITypeSymbol? type = semanticModel.GetTypeInfo(node.Operand).Type;
                if (symbol is IPropertySymbol property &&
                    property.Name is ("Session" or "Client" or "Server" or "Host" or "ServerHost") &&
                    type?.NullableAnnotation == NullableAnnotation.NotAnnotated)
                {
                    return Visit(node.Operand);
                }
            }
            return base.VisitPostfixUnaryExpression(node);
        }

        public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            IMethodSymbol? symbol = semanticModel.GetDeclaredSymbol(node);
            bool implementsV3Lifetime = !usesAtlasCompat && symbol is not null &&
                symbol.Name is "InitializeAsync" or "DisposeAsync" &&
                symbol.ContainingType.AllInterfaces.Any(type => type.ToDisplayString() == "Xunit.IAsyncLifetime") &&
                symbol.ReturnType.ToDisplayString() == "System.Threading.Tasks.Task";
            if (implementsV3Lifetime && !node.Modifiers.Any(SyntaxKind.AsyncKeyword) &&
                !HasOnlySupportedTaskReturns(node, semanticModel, symbol!))
            {
                AddManualReport(manualReports, $"{symbol!.ToDisplayString()}: this non-async IAsyncLifetime method returns a Task expression that needs a manual ValueTask conversion.", "xunit-v3-package-move");
                implementsV3Lifetime = false;
            }

            MethodDeclarationSyntax visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            if (!implementsV3Lifetime)
                return visited;

            var bodyRewriter = new V3LifetimeBodyRewriter(semanticModel);
            BlockSyntax? body = (BlockSyntax?)bodyRewriter.Visit(visited.Body);
            ArrowExpressionClauseSyntax? expressionBody = (ArrowExpressionClauseSyntax?)bodyRewriter.Visit(visited.ExpressionBody);
            return visited
                .WithReturnType(SyntaxFactory.ParseTypeName("global::System.Threading.Tasks.ValueTask").WithTriviaFrom(visited.ReturnType))
                .WithBody(body)
                .WithExpressionBody(expressionBody);
        }

        private static bool HasOnlySupportedTaskReturns(MethodDeclarationSyntax node, SemanticModel semanticModel, IMethodSymbol method)
        {
            if (node.ExpressionBody is not null &&
                IsTaskType(semanticModel.GetTypeInfo(node.ExpressionBody.Expression).Type ??
                    semanticModel.GetTypeInfo(node.ExpressionBody.Expression).ConvertedType) &&
                !IsSupportedTaskReturn(node.ExpressionBody.Expression, semanticModel))
            {
                return false;
            }

            if (node.Body is null)
                return true;

            foreach (ReturnStatementSyntax statement in node.Body.DescendantNodes().OfType<ReturnStatementSyntax>())
            {
                if (statement.Expression is null ||
                    !SymbolEqualityComparer.Default.Equals(semanticModel.GetEnclosingSymbol(statement.SpanStart), method))
                {
                    continue;
                }

                TypeInfo typeInfo = semanticModel.GetTypeInfo(statement.Expression);
                if (IsTaskType(typeInfo.Type ?? typeInfo.ConvertedType) &&
                    !IsSupportedTaskReturn(statement.Expression, semanticModel))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsTaskType(ITypeSymbol? type)
        {
            if (type is not INamedTypeSymbol namedType)
                return false;
            string definition = namedType.OriginalDefinition.ToDisplayString();
            return definition is "System.Threading.Tasks.Task" or "System.Threading.Tasks.Task<TResult>";
        }

        private static bool IsSupportedTaskReturn(ExpressionSyntax expression, SemanticModel semanticModel)
        {
            ISymbol? symbol = semanticModel.GetSymbolInfo(expression).Symbol;
            return symbol is IPropertySymbol { Name: "CompletedTask" } property &&
                    property.ContainingType.ToDisplayString() == "System.Threading.Tasks.Task" ||
                symbol is IMethodSymbol { Name: "FromException", IsGenericMethod: false } method &&
                    method.ContainingType.ToDisplayString() == "System.Threading.Tasks.Task";
        }

        private static string? GetMemberReplacement(ISymbol? symbol)
        {
            if (symbol is null)
                return null;
            string containingType = symbol.ContainingType?.ToDisplayString() ?? string.Empty;
            return MemberRenames.GetValueOrDefault($"{containingType}.{symbol.Name}");
        }
    }

    private static void RecordManualMigration(ISymbol? symbol, string? replacement, ISet<string> reports)
    {
        if (symbol is null || replacement is not null)
            return;
        AttributeData? obsolete = symbol.GetAttributes().FirstOrDefault(attribute =>
            attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute");
        if (obsolete is null)
            return;
        KeyValuePair<string, TypedConstant> idArgument = obsolete.NamedArguments.FirstOrDefault(argument => argument.Key == "DiagnosticId");
        if (idArgument.Value.Value is not string diagnosticId || !diagnosticId.StartsWith("PHAROSOBS", StringComparison.Ordinal))
            return;
        string message = obsolete.ConstructorArguments.FirstOrDefault().Value?.ToString() ?? "No automatic replacement is available.";
        KeyValuePair<string, TypedConstant> urlArgument = obsolete.NamedArguments.FirstOrDefault(argument => argument.Key == "UrlFormat");
        string url = urlArgument.Value.Value is string urlFormat
            ? urlFormat.Replace("{0}", diagnosticId, StringComparison.Ordinal)
            : $"https://zaldaryon.github.io/Pharos/deprecations#{diagnosticId}";
        AddManualReport(reports, $"{diagnosticId}: {symbol.ToDisplayString()}: {message} ({url})", "api-removals-and-replacements");
    }

    private sealed class V3LifetimeBodyRewriter(SemanticModel semanticModel) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            ISymbol? symbol = semanticModel.GetSymbolInfo(node).Symbol;
            if (symbol is IPropertySymbol { Name: "CompletedTask" } property &&
                property.ContainingType.ToDisplayString() == "System.Threading.Tasks.Task" ||
                symbol is IMethodSymbol { Name: "FromException", IsGenericMethod: false } method &&
                method.ContainingType.ToDisplayString() == "System.Threading.Tasks.Task")
            {
                return node.WithExpression(SyntaxFactory.ParseExpression("global::System.Threading.Tasks.ValueTask")
                    .WithTriviaFrom(node.Expression));
            }
            return base.VisitMemberAccessExpression(node);
        }
    }
}
