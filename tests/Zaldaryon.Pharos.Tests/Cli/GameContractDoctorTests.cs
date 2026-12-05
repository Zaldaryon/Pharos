using System.Text.Json;
using System.Reflection;
using System.Runtime.Loader;
using Zaldaryon.Pharos.Cli;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Tests.Cli;

public sealed class GameContractDoctorTests
{
    [Fact]
    public void EmbeddedManifest_CoversEveryShippedReflectionContract()
    {
        string gamePath = InstalledGamePath();
        Assembly[] assemblies =
        [
            typeof(DoctorCommand).Assembly,
            typeof(Zaldaryon.Pharos.Bridge.PhBridgeMod).Assembly,
            Assembly.Load("Zaldaryon.Pharos.XUnit"),
        ];
        Assembly? ResolveGameDependency(AssemblyLoadContext context, AssemblyName requested)
        {
            if (requested.Name == null) return null;
            foreach (string directory in new[] { gamePath, Path.Combine(gamePath, "Lib"), Path.Combine(gamePath, "Mods") })
            {
                string candidate = Path.Combine(directory, requested.Name + ".dll");
                if (File.Exists(candidate)) return context.LoadFromAssemblyPath(candidate);
            }
            return null;
        }

        AssemblyLoadContext.Default.Resolving += ResolveGameDependency;
        GameContractDiscovery discovery;
        try
        {
            discovery = GameContractInspector.Discover(assemblies);
        }
        finally
        {
            AssemblyLoadContext.Default.Resolving -= ResolveGameDependency;
        }
        HashSet<string> manifestContracts = [];
        using JsonDocument document = JsonDocument.Parse(DoctorReport(gamePath));
        JsonElement contractTable = document.RootElement.GetProperty("gameContracts");
        foreach (JsonElement finding in contractTable.GetProperty("findings").EnumerateArray())
        {
            string key = ContractKey(
                finding.GetProperty("assembly").GetString()!,
                finding.GetProperty("type").GetString()!,
                finding.GetProperty("kind").GetString()!,
                finding.GetProperty("member").GetString()!,
                finding.GetProperty("expectedSignatures").EnumerateArray().Select(signature => signature.GetString()!).ToArray(),
                finding.GetProperty("exactOverload").GetBoolean());
            foreach (string driver in finding.GetProperty("drivers").EnumerateArray().Select(driver => driver.GetString()!))
            {
                manifestContracts.Add($"{key}|{driver}");
            }
        }
        const string platformCallbackDriver = "Zaldaryon.Pharos.Timing.PlatformLoopStepper..cctor";
        const string platformCallbackSignature = "private instance System.Void window_RenderFrame(OpenTK.Windowing.Common.FrameEventArgs)";
        string platformCallbackContract = ContractKey(
            "VintagestoryLib",
            "Vintagestory.Client.NoObf.ClientPlatformWindows",
            "method",
            "window_RenderFrame",
            [platformCallbackSignature],
            exactOverload: false) + $"|{platformCallbackDriver}";
        Assert.Contains(platformCallbackContract, manifestContracts);

        string[] missing = discovery.Contracts
            .Where(contract => !manifestContracts.Contains(ContractKey(
                contract.AssemblyName,
                contract.TypeName,
                contract.Kind switch
                {
                    GameContractMemberKind.FieldOrProperty => "field-or-property",
                    _ => contract.Kind.ToString().ToLowerInvariant(),
                },
                contract.MemberName,
                contract.Signatures,
                contract.ExactOverload) + $"|{contract.Driver}"))
            .Select(contract => $"{contract.AssemblyName}!{contract.TypeName}.{contract.MemberName}: {string.Join(" | ", contract.Signatures)} ({contract.Driver})")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(missing.Length == 0, string.Join(Environment.NewLine, missing));

        HashSet<string> sourceDynamicLookups = discovery.DynamicLookups;
        HashSet<string> sourceContracts = discovery.Contracts
            .Select(contract => ContractKey(
                contract.AssemblyName,
                contract.TypeName,
                contract.Kind switch
                {
                    GameContractMemberKind.FieldOrProperty => "field-or-property",
                    _ => contract.Kind.ToString().ToLowerInvariant(),
                },
                contract.MemberName,
                contract.Signatures,
                contract.ExactOverload) + $"|{contract.Driver}")
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> unresolvedLookups = contractTable.GetProperty("dynamicLookups").EnumerateArray()
            .Select(site => site.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> requiredLookups = contractTable.GetProperty("requiredDynamicLookups").EnumerateArray()
            .Select(site => site.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        JsonElement[] optionalLookupEntries = contractTable.GetProperty("optionalDynamicLookups").EnumerateArray().ToArray();
        HashSet<string> optionalLookups = optionalLookupEntries
            .Select(site => site.GetProperty("site").GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> excludedLookups = contractTable.GetProperty("excludedLookups").EnumerateArray()
            .Select(excluded => $"{excluded.GetProperty("driver").GetString()}|{excluded.GetProperty("member").GetString()}")
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> explicitBindings = [];
        HashSet<string> boundManifestContracts = [];
        HashSet<string> sourceResolvedBindings = [];
        foreach (JsonElement binding in contractTable.GetProperty("coveredDynamicLookups").EnumerateArray())
        {
            string site = binding.GetProperty("site").GetString()!;
            explicitBindings.Add(site);
            bool allBindingContractsResolved = true;
            foreach (JsonElement contract in binding.GetProperty("contracts").EnumerateArray())
            {
                string driver = contract.GetProperty("driver").GetString()!;
                Assert.Equal(site[..site.LastIndexOf('|')], driver);
                string contractKey = ContractKey(
                    contract.GetProperty("assembly").GetString()!,
                    contract.GetProperty("type").GetString()!,
                    contract.GetProperty("kind").GetString()!,
                    contract.GetProperty("member").GetString()!,
                    contract.GetProperty("expectedSignatures").EnumerateArray().Select(signature => signature.GetString()!).ToArray(),
                    contract.GetProperty("exactOverload").GetBoolean());
                string fullContractKey = $"{contractKey}|{driver}";
                Assert.Contains(fullContractKey, manifestContracts);
                boundManifestContracts.Add(fullContractKey);
                allBindingContractsResolved &= sourceContracts.Contains(fullContractKey);
            }
            if (allBindingContractsResolved) sourceResolvedBindings.Add(site);
        }

        HashSet<string> accountedLookups = unresolvedLookups.Concat(excludedLookups).Concat(explicitBindings).ToHashSet(StringComparer.Ordinal);
        List<string> overlappingLookups = unresolvedLookups.Intersect(excludedLookups)
            .Concat(unresolvedLookups.Intersect(explicitBindings))
            .Concat(excludedLookups.Intersect(explicitBindings))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        List<string> staleLookups = accountedLookups.Except(sourceDynamicLookups).Except(sourceResolvedBindings).Order(StringComparer.Ordinal).ToList();
        const string handbookLookup = "Zaldaryon.Pharos.UI.HandbookDriver.DialogOrNull|dialog";
        string handbookContract = ContractKey(
            "VSSurvivalMod",
            "Vintagestory.GameContent.ModSystemSurvivalHandbook",
            "field",
            "dialog",
            ["private instance Vintagestory.GameContent.GuiDialogHandbook dialog"],
            exactOverload: false) + "|Zaldaryon.Pharos.UI.HandbookDriver.DialogOrNull";
        Assert.True(sourceDynamicLookups.Contains(handbookLookup) || sourceContracts.Contains(handbookContract),
            "The handbook lookup must be discovered dynamically or resolved to its exact source contract.");
        List<string> staleContracts = manifestContracts.Except(sourceContracts)
            .Except(boundManifestContracts)
            // The IL scanner cannot associate the platform callback's literal with its target Type token.
            .Except([platformCallbackContract])
            .Order(StringComparer.Ordinal).ToList();
        List<string> unclassifiedLookups = [];
        foreach (string site in sourceDynamicLookups.Except(accountedLookups))
            unclassifiedLookups.Add(site);
        Assert.True(overlappingLookups.Count == 0, $"Lookups cannot be both unresolved and excluded:{Environment.NewLine}{string.Join(Environment.NewLine, overlappingLookups)}");
        Assert.True(staleLookups.Count == 0, $"The manifest contains lookup classifications absent from source:{Environment.NewLine}{string.Join(Environment.NewLine, staleLookups)}");
        Assert.True(unclassifiedLookups.Count == 0, $"Source lookups need a contract, unresolved entry, or exclusion:{Environment.NewLine}{string.Join(Environment.NewLine, unclassifiedLookups.Order(StringComparer.Ordinal))}");
        Assert.True(staleContracts.Count == 0, $"The manifest contains contracts absent from reflection discovery and dynamic bindings:{Environment.NewLine}{string.Join(Environment.NewLine, staleContracts)}");
        Assert.Empty(requiredLookups.Intersect(optionalLookups));
        Assert.Equal(unresolvedLookups.Order(StringComparer.Ordinal), requiredLookups.Concat(optionalLookups).Order(StringComparer.Ordinal));
        Assert.All(optionalLookupEntries, lookup => Assert.False(string.IsNullOrWhiteSpace(lookup.GetProperty("reason").GetString())));
        Assert.True(requiredLookups.IsSubsetOf(unresolvedLookups), "Required unresolved lookups must also appear in the complete unresolved list.");
        Assert.All(contractTable.GetProperty("excludedLookups").EnumerateArray(), excluded =>
        {
            Assert.False(string.IsNullOrWhiteSpace(excluded.GetProperty("driver").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(excluded.GetProperty("member").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(excluded.GetProperty("reason").GetString()));
        });
    }

    [Fact]
    public void Doctor_ContractsOnly_ResolvesInstalledGameMembersAndReportsDriverContext()
    {
        string gamePath = Environment.GetEnvironmentVariable("VINTAGE_STORY")
            ?? throw new InvalidOperationException("VINTAGE_STORY must point at an installed game for the contract check.");
        StringWriter stdout = new();
        StringWriter stderr = new();
        GameContractAvailability.MarkUnavailable("DoctorCoverageFixture.RuntimeOnly", InstalledGame.Version, "fixture contract failure");

        int exitCode = DoctorCommand.Run(["--game", gamePath, "--contracts-only", "--json"], stdout, stderr);

        Assert.True(exitCode == 0, $"Doctor exited {exitCode}. stdout: {stdout} stderr: {stderr}");
        Assert.Equal("", stderr.ToString());
        using JsonDocument document = JsonDocument.Parse(stdout.ToString());
        JsonElement root = document.RootElement;
        JsonElement checks = root.GetProperty("checks");
        JsonElement contracts = Assert.Single(checks.EnumerateArray(), check => check.GetProperty("name").GetString() == "Game contracts");
        Assert.Equal("ok", contracts.GetProperty("status").GetString());
        string message = contracts.GetProperty("message").GetString()!;
        Assert.Matches(@"\d+/\d+ required reflected game contracts resolved", message);
        Assert.Matches(@"in \d+ ms", message);
        Assert.DoesNotContain(checks.EnumerateArray(), check => check.GetProperty("status").GetString() == "fail");

        JsonElement table = root.GetProperty("gameContracts");
        Assert.Equal(root.GetProperty("gameVersion").GetString(), table.GetProperty("checkedGameVersion").GetString());
        Assert.Equal(InstalledGame.Version, table.GetProperty("referenceVersion").GetString());
        Assert.True(table.GetProperty("elapsedMilliseconds").GetDouble() > 0);
        Assert.True(table.GetProperty("elapsedMilliseconds").GetDouble() < 1000,
            $"The embedded contract table should be checked in under one second; actual: {table.GetProperty("elapsedMilliseconds").GetDouble():F1} ms.");
        Assert.True(table.GetProperty("checkedCount").GetInt32() >= 400);
        Assert.Equal(0, table.GetProperty("requiredUnverifiedCount").GetInt32());
        Assert.Empty(table.GetProperty("requiredDynamicLookups").EnumerateArray());
        Assert.All(table.GetProperty("findings").EnumerateArray(), finding =>
        {
            Assert.Equal(InstalledGame.Version, finding.GetProperty("expectedFromVersion").GetString());
            Assert.Equal(root.GetProperty("gameVersion").GetString(), finding.GetProperty("verifiedOnVersion").GetString());
        });
        Assert.Contains(table.GetProperty("findings").EnumerateArray(), finding =>
            finding.GetProperty("driver").GetString()!.Contains("PhBridgeMod", StringComparison.Ordinal)
            && finding.GetProperty("member").GetString() == "positionX");
        Assert.Contains(table.GetProperty("findings").EnumerateArray(), finding =>
            finding.GetProperty("driver").GetString()!.Contains("ListenerWatermark", StringComparison.Ordinal)
            && finding.GetProperty("member").GetString() == "GameTickListenersBlock");
        Assert.Contains(table.GetProperty("findings").EnumerateArray(), finding =>
            finding.GetProperty("driver").GetString()!.Contains("ModLoadObserver", StringComparison.Ordinal)
            && finding.GetProperty("member").GetString() == "ApplyPatch");
        Assert.Contains(table.GetProperty("findings").EnumerateArray(), finding =>
            finding.GetProperty("driver").GetString()!.Contains("AdminDriver", StringComparison.Ordinal)
            && finding.GetProperty("member").GetString() == "BanPlayer");
        JsonElement systems = Assert.Single(table.GetProperty("findings").EnumerateArray(), finding => finding.GetProperty("member").GetString() == "Systems");
        Assert.True(systems.GetProperty("drivers").GetArrayLength() > 1);
        Assert.Contains(table.GetProperty("coverageMatrix").EnumerateArray(), surface =>
            surface.GetProperty("surface").GetString()!.Contains("ModLoadObserver.InstallExtendedHooksLocked", StringComparison.Ordinal)
            && surface.GetProperty("gameVersion").GetString() == root.GetProperty("gameVersion").GetString());
        Assert.Contains(table.GetProperty("coverageMatrix").EnumerateArray(), surface =>
            surface.GetProperty("status").GetString() == "unverified");
        Assert.Contains(table.GetProperty("coverageMatrix").EnumerateArray(), surface =>
            surface.GetProperty("surface").GetString() == "DoctorCoverageFixture.RuntimeOnly"
            && surface.GetProperty("status").GetString() == "unavailable"
            && surface.GetProperty("failures").EnumerateArray().Any(failure => failure.GetString() == "fixture contract failure"));
    }

    [Fact]
    public void EmbeddedManifest_CoversThePlatformLoopCallbackResolvedByTheDriver()
    {
        const string signature = "private instance System.Void window_RenderFrame(OpenTK.Windowing.Common.FrameEventArgs)";
        Type driverType = typeof(Zaldaryon.Pharos.Timing.PlatformLoopStepper);
        MethodInfo callback = Assert.IsAssignableFrom<MethodInfo>(
            driverType.GetField("s_onRenderFrame", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
        Assert.Equal("window_RenderFrame", callback.Name);
        Assert.Equal("OpenTK.Windowing.Common.FrameEventArgs", callback.GetParameters().Single().ParameterType.FullName);

        using JsonDocument document = JsonDocument.Parse(DoctorReport(InstalledGamePath()));
        Assert.Contains(document.RootElement.GetProperty("gameContracts").GetProperty("findings").EnumerateArray(), finding =>
            finding.GetProperty("assembly").GetString() == "VintagestoryLib"
            && finding.GetProperty("type").GetString() == "Vintagestory.Client.NoObf.ClientPlatformWindows"
            && finding.GetProperty("member").GetString() == "window_RenderFrame"
            && finding.GetProperty("expectedSignatures").EnumerateArray().Any(value => value.GetString() == signature));
    }

    private static string InstalledGamePath() => Environment.GetEnvironmentVariable("VINTAGE_STORY")
        ?? throw new InvalidOperationException("VINTAGE_STORY must point at an installed game for the contract check.");

    private static string DoctorReport(string gamePath)
    {
        StringWriter stdout = new();
        StringWriter stderr = new();
        int exitCode = DoctorCommand.Run(["--game", gamePath, "--contracts-only", "--json"], stdout, stderr);
        Assert.True(exitCode == 0, $"Doctor exited {exitCode}. stderr: {stderr}");
        return stdout.ToString();
    }

    private static string ContractKey(string assembly, string type, string kind, string member, IEnumerable<string> signatures, bool exactOverload) =>
        $"{assembly}|{type}|{kind}|{member}|{string.Join("\0", signatures.Order(StringComparer.Ordinal))}|{exactOverload}";
}
