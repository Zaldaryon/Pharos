using System.Reflection;
using System.Runtime.CompilerServices;
using System.IO;
using HarmonyLib;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Vintagestory.Server;

namespace Zaldaryon.Pharos.Tests.Cli;

public sealed class GameContractValidationTests
{
    [Fact]
    public void ValidateContract_WhenExactPrivateFieldExists_Passes()
    {
        GameContract contract = Contract(GameContractMemberKind.Field, "PrivateValue", "private instance System.Int32 PrivateValue");

        GameContractFinding finding = GameContractInspector.ValidateContract(contract, typeof(ContractTarget));

        Assert.True(finding.Found);
        Assert.Equal("private instance System.Int32 PrivateValue", finding.ActualSignature);
    }

    [Fact]
    public void ValidateContract_IgnoresAssemblyVersionChangesInsideGenericTypes()
    {
        Type targetType = typeof(GenericSignatureContractTarget);
        string referenceVersion = targetType.Assembly.GetName().Version!.ToString();
        (GameContractMemberKind Kind, string Member, string Signature, bool ExactOverload)[] contracts =
        [
            (GameContractMemberKind.Field, "Values", Signature(targetType.GetField("Values", BindingFlags.Instance | BindingFlags.NonPublic)!), false),
            (GameContractMemberKind.Method, "Run", Signature(targetType.GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic)!), true),
        ];

        foreach ((GameContractMemberKind kind, string member, string actualSignature, bool exactOverload) in contracts)
        {
            string versionedType = $"Version={referenceVersion}";
            Assert.Contains(versionedType, actualSignature, StringComparison.Ordinal);
            string referenceSignature = actualSignature.Replace(versionedType, "Version=99.0.0.0", StringComparison.Ordinal);
            Assert.NotEqual(actualSignature, referenceSignature);
            GameContract contract = new(
                targetType.Assembly.GetName().Name!,
                targetType.FullName!,
                kind,
                member,
                "ExampleDriver",
                [referenceSignature],
                ExactOverload: exactOverload);

            GameContractFinding finding = GameContractInspector.ValidateContract(contract, targetType);

            Assert.True(finding.Found, $"{member} failed when only an assembly version changed: {finding.ActualSignature}");
            Assert.Equal(actualSignature, finding.ActualSignature);
        }
    }

    [Fact]
    public void ValidateContract_WhenMemberIsMissing_ReportsFailure()
    {
        GameContract contract = Contract(GameContractMemberKind.Method, "Removed", "System.String Removed()");

        GameContractFinding finding = GameContractInspector.ValidateContract(contract, typeof(ContractTarget));

        Assert.False(finding.Found);
        Assert.Null(finding.ActualSignature);
        Assert.Equal("ExampleDriver", finding.Contract.Driver);
    }

    [Fact]
    public void ValidateContract_WhenSignatureChanges_ReportsExpectedAndActualShapes()
    {
        GameContract contract = Contract(GameContractMemberKind.Method, "Run", "private instance System.String Run(System.String)");

        GameContractFinding finding = GameContractInspector.ValidateContract(contract, typeof(ContractTarget));

        Assert.False(finding.Found);
        Assert.Equal("private instance System.String Run(System.Int32)", finding.ActualSignature);
    }

    [Fact]
    public void ValidateContract_WhenExactOverloadExistsAlongsideOtherOverloads_Passes()
    {
        GameContract contract = new(
            typeof(OverloadedContractTarget).Assembly.GetName().Name!,
            typeof(OverloadedContractTarget).FullName!,
            GameContractMemberKind.Method,
            "Run",
            "ExampleDriver",
            ["private instance System.String Run(System.Int32)"],
            ExactOverload: true);

        GameContractFinding finding = GameContractInspector.ValidateContract(contract, typeof(OverloadedContractTarget));

        Assert.True(finding.Found);
        Assert.Contains("Run(System.Int32)", finding.ActualSignature, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateContract_WhenExactOverloadIsMissing_FailsEvenIfAnotherOverloadExists()
    {
        GameContract contract = new(
            typeof(OverloadedContractTarget).Assembly.GetName().Name!,
            typeof(OverloadedContractTarget).FullName!,
            GameContractMemberKind.Method,
            "Run",
            "ExampleDriver",
            [],
            ExactOverload: true);

        GameContractFinding finding = GameContractInspector.ValidateContract(contract, typeof(OverloadedContractTarget));

        Assert.False(finding.Found);
        Assert.NotNull(finding.ActualSignature);
    }

    [Fact]
    public void ContractRequiredness_DoesNotDependOnWhetherTheReferenceHasASignature()
    {
        GameContract required = Contract(GameContractMemberKind.Field, "Removed", "");
        GameContract optional = required with { IsOptional = true };

        Assert.True(required.Required);
        Assert.False(optional.Required);
    }

    [Fact]
    public void Inspection_CountsMissingRequiredAndOptionalMembersSeparately()
    {
        GameContract required = Contract(GameContractMemberKind.Field, "RequiredMember", "");
        GameContract optional = required with { MemberName = "OptionalMember", IsOptional = true };
        GameContractInspection inspection = new(
        [
            GameContractInspector.ValidateContract(required, null),
            GameContractInspector.ValidateContract(optional, null),
        ],
        [],
        TimeSpan.Zero);

        Assert.Equal(1, inspection.MissingCount);
        Assert.Equal(1, inspection.OptionalMissingCount);
        Assert.Equal(0, inspection.PassedCount);
    }

    [Fact]
    public void Inspect_UsesReferenceInstallForExpectedSignaturesAndTargetInstallForValidation()
    {
        string referencePath = Environment.GetEnvironmentVariable("VINTAGE_STORY")
            ?? throw new InvalidOperationException("VINTAGE_STORY must point at an installed game for the contract check.");
        string targetPath = Path.Combine(Path.GetTempPath(), $"pharos-contract-target-{Guid.NewGuid():N}");
        Directory.CreateDirectory(targetPath);
        try
        {
            GameContractInspection inspection = GameContractInspector.Inspect(targetPath, referencePath);

            GameContractFinding systems = Assert.Single(inspection.Findings, finding =>
                finding.Contract.TypeName == typeof(ServerMain).FullName
                && finding.Contract.MemberName == "Systems");
            Assert.Equal(InstalledGame.ReadVersion(referencePath), inspection.ReferenceGameVersion);
            Assert.NotEmpty(systems.Contract.Signatures);
            Assert.False(systems.Found);
            Assert.Null(systems.ActualSignature);
        }
        finally
        {
            Directory.Delete(targetPath, recursive: true);
        }
    }

    [Fact]
    public void Inspect_RejectsAReferenceInstallThatDoesNotMatchTheEmbeddedManifestVersion()
    {
        string targetPath = Path.Combine(Path.GetTempPath(), $"pharos-contract-target-{Guid.NewGuid():N}");
        string referencePath = Path.Combine(Path.GetTempPath(), $"pharos-contract-reference-{Guid.NewGuid():N}");
        Directory.CreateDirectory(targetPath);
        Directory.CreateDirectory(referencePath);
        try
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => GameContractInspector.Inspect(targetPath, referencePath));

            Assert.Contains("embedded game-contract manifest covers Vintage Story 1.22.7", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(targetPath, recursive: true);
            Directory.Delete(referencePath, recursive: true);
        }
    }

    [Fact]
    public void Discover_UsesClosedGenericTargetAndDoesNotMistakeArgumentStringsForMemberNames()
    {
        GameContractDiscovery discovery = GameContractInspector.Discover(typeof(DiscoveryFixture).Assembly);
        List<GameContract> contracts = discovery.Contracts;
        HashSet<string> dynamicLookups = discovery.DynamicLookups;

        GameContract systems = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.StaticTarget", StringComparison.Ordinal));
        Assert.Equal(typeof(ServerMain).FullName, systems.TypeName);
        Assert.Equal("Systems", systems.MemberName);
        Assert.True(systems.Required);

        GameContract directReflection = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.DirectField", StringComparison.Ordinal));
        GameContract harmonyField = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.HarmonyField", StringComparison.Ordinal));
        GameContract unsafeField = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.UnsafeAccessorField", StringComparison.Ordinal));
        FieldInfo expectedField = typeof(ServerMain).GetField("Systems", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
        Assert.Equal(GameContractMemberKind.Field, directReflection.Kind);
        Assert.Equal(typeof(ServerMain).FullName, directReflection.TypeName);
        Assert.Equal("Systems", directReflection.MemberName);
        Assert.Equal(new[] { Signature(expectedField) }, directReflection.Signatures);
        Assert.Equal(directReflection.Signatures, harmonyField.Signatures);
        Assert.Equal(directReflection.Signatures, unsafeField.Signatures);

        GameContract directProperty = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.DirectProperty", StringComparison.Ordinal));
        GameContract harmonyProperty = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.HarmonyProperty", StringComparison.Ordinal));
        PropertyInfo expectedProperty = typeof(ServerMain).GetProperty("Suspended", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
        Assert.Equal(GameContractMemberKind.Property, directProperty.Kind);
        Assert.Equal(typeof(ServerMain).FullName, directProperty.TypeName);
        Assert.Equal("Suspended", directProperty.MemberName);
        Assert.Equal(new[] { Signature(expectedProperty) }, directProperty.Signatures);
        Assert.Equal(directProperty.Signatures, harmonyProperty.Signatures);

        GameContract directMethod = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.DirectMethod", StringComparison.Ordinal));
        GameContract harmonyMethod = Assert.Single(contracts, contract =>
            contract.Driver.EndsWith("DiscoveryFixture.HarmonyMethod", StringComparison.Ordinal));
        MethodInfo expectedMethod = typeof(ServerMain).GetMethod("Suspend", [typeof(bool), typeof(int)])!;
        Assert.Equal(GameContractMemberKind.Method, directMethod.Kind);
        Assert.Equal(typeof(ServerMain).FullName, directMethod.TypeName);
        Assert.Equal("Suspend", directMethod.MemberName);
        Assert.True(directMethod.ExactOverload);
        Assert.Equal(new[] { Signature(expectedMethod) }, directMethod.Signatures);
        Assert.Equal(directMethod.Signatures, harmonyMethod.Signatures);

        Assert.Contains(dynamicLookups, site => site.EndsWith("DiscoveryFixture.DynamicTarget|<dynamic>", StringComparison.Ordinal));
        Assert.Contains(dynamicLookups, site => site.EndsWith("DiscoveryFixture.DynamicObjectTarget|member", StringComparison.Ordinal));
    }

    private static GameContract Contract(GameContractMemberKind kind, string memberName, string signature) =>
        new(typeof(ContractTarget).Assembly.GetName().Name!, typeof(ContractTarget).FullName!, kind, memberName, "ExampleDriver", [signature]);

    private static string Signature(FieldInfo field) =>
        $"{(field.IsPrivate ? "private" : field.IsPublic ? "public" : "internal")} {(field.IsStatic ? "static" : "instance")} {field.FieldType.FullName ?? field.FieldType.Name} {field.Name}";

    private static string Signature(MethodInfo method) =>
        $"{(method.IsPrivate ? "private" : method.IsPublic ? "public" : "internal")} {(method.IsStatic ? "static" : "instance")} {method.ReturnType.FullName ?? method.ReturnType.Name} {method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.FullName ?? parameter.ParameterType.Name))})";

    private static string Signature(PropertyInfo property)
    {
        MethodInfo accessor = property.GetMethod ?? property.SetMethod!;
        string visibility = accessor.IsPrivate ? "private" : accessor.IsPublic ? "public" : "internal";
        string accessors = string.Join(" ", new[]
        {
            property.GetMethod == null ? null : $"get {(property.GetMethod.IsPrivate ? "private" : property.GetMethod.IsPublic ? "public" : "internal")};",
            property.SetMethod == null ? null : $"set {(property.SetMethod.IsPrivate ? "private" : property.SetMethod.IsPublic ? "public" : "internal")};",
        }.Where(value => value != null));
        return $"{visibility} {(accessor.IsStatic ? "static" : "instance")} {property.PropertyType.FullName ?? property.PropertyType.Name} {property.Name} {{ {accessors} }}";
    }

    private sealed class GenericSignatureContractTarget
    {
        private List<GenericSignatureContractArgument> Values = [];

        private void Run(List<GenericSignatureContractArgument> values)
        {
            Values = values;
            _ = Values;
        }
    }

    private sealed class GenericSignatureContractArgument
    {
    }

    private sealed class ContractTarget
    {
        private int PrivateValue = 1;

        private string Run(int value) => value.ToString();

        private int ReadPrivateValue() => PrivateValue;
    }

    private sealed class OverloadedContractTarget
    {
        private string Run(int value) => value.ToString();
        private string Run(string value) => value;
    }

    private static class DiscoveryFixture
    {
        public static object? StaticTarget(ServerMain server) => GameMembers.Get(server, "Systems");

        public static FieldInfo? DirectField() => typeof(ServerMain).GetField("Systems", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        public static FieldInfo? HarmonyField() => AccessTools.Field(typeof(ServerMain), "Systems");

        public static int UnsafeAccessorField(ServerMain server) => UnsafeSystems(server).Length;

        public static PropertyInfo? DirectProperty() => typeof(ServerMain).GetProperty("Suspended", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        public static PropertyInfo? HarmonyProperty() => AccessTools.Property(typeof(ServerMain), "Suspended");

        public static MethodInfo? DirectMethod() => typeof(ServerMain).GetMethod("Suspend", [typeof(bool), typeof(int)]);

        public static MethodInfo? HarmonyMethod() => AccessTools.Method(typeof(ServerMain), "Suspend", [typeof(bool), typeof(int)]);

        public static object? DynamicTarget(ServerMain server, string memberName) => GameMembers.Get(server, memberName);

        public static object? DynamicObjectTarget(object target) => GameMembers.Get(target, "member");

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "Systems")]
        private static extern ref ServerSystem[] UnsafeSystems(ServerMain server);
    }
}
