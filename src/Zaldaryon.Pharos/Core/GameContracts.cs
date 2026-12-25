using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zaldaryon.Pharos.Core;

internal enum GameContractMemberKind
{
    Field,
    Property,
    FieldOrProperty,
    Method,
}

internal sealed record GameContract(
    string AssemblyName,
    string TypeName,
    GameContractMemberKind Kind,
    string MemberName,
    string Driver,
    IReadOnlyList<string> Signatures,
    bool IsOptional = false,
    bool ExactOverload = false)
{
    public bool Required => !IsOptional;
    public IReadOnlyList<string> Drivers { get; init; } = [Driver];
}

internal sealed record GameContractFinding(GameContract Contract, string? ActualSignature, bool Found);

internal sealed record GameContractInspection(
    IReadOnlyList<GameContractFinding> Findings,
    IReadOnlyList<string> DynamicLookupSites,
    TimeSpan Elapsed)
{
    public string? ReferenceGameVersion { get; init; }
    public IReadOnlyList<string> RequiredDynamicLookupSites { get; init; } = [];
    public IReadOnlyList<GameContractOptionalLookup> OptionalDynamicLookupSites { get; init; } = [];
    public IReadOnlyList<GameContractExclusion> ExcludedLookups { get; init; } = [];
    public IReadOnlyList<GameContractLookupBinding> CoveredDynamicLookups { get; init; } = [];
    public int RequiredCount => Findings.Count(finding => finding.Contract.Required);
    public int MissingCount => Findings.Count(finding => finding.Contract.Required && !finding.Found);
    public int OptionalMissingCount => Findings.Count(finding => !finding.Contract.Required && !finding.Found);
    public int PassedCount => Findings.Count(finding => finding.Contract.Required && finding.Found);
    public int ContractCount => Findings.Count;
    public int DynamicLookups => DynamicLookupSites.Count;
    public int RequiredDynamicLookups => RequiredDynamicLookupSites.Count;
}

internal sealed record GameContractDiscovery(
    List<GameContract> Contracts,
    HashSet<string> DynamicLookups,
    HashSet<string> RequiredDynamicLookups,
    List<GameContractExclusion> ExcludedLookups);

internal sealed record GameContractExclusion(string Driver, string Member, string Reason);
internal sealed record GameContractOptionalLookup(string Site, string Reason);
internal sealed record GameContractLookupBinding(string Site, IReadOnlyList<GameContractLookupReference> Contracts);
internal sealed record GameContractLookupReference(
    string AssemblyName,
    string TypeName,
    GameContractMemberKind Kind,
    string MemberName,
    string Driver,
    IReadOnlyList<string> Signatures,
    bool ExactOverload);

/// <summary>Finds game members referenced through reflection or Harmony and checks an install.</summary>
internal static class GameContractInspector
{
    private const string ManifestResourceName = "Zaldaryon.Pharos.Core.GameContracts.1.22.7.json";
    private const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly Lazy<GameContractManifest> s_manifest = new(LoadManifest, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly JsonSerializerOptions s_manifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };
    private static readonly HashSet<string> s_optionalContracts = new(StringComparer.Ordinal)
    {
        "VintagestoryAPI|Vintagestory.API.Client.MeshRef|Field|indexCount",
        "VintagestoryAPI|Vintagestory.API.Client.MeshRef|Field|vertexCount",
        "VintagestoryAPI|Vintagestory.API.Common.Entities.Entity|Field|Properties",
        "VintagestoryLib|Vintagestory.Client.NoObf.ClientChunk|Field|chunkMeshRef",
        "VintagestoryLib|Vintagestory.Client.NoObf.ClientPlatformWindows|Property|FrameStopWatch",
        "VintagestoryLib|Vintagestory.Client.NoObf.ClientPlatformWindows|Field|_renderFrameHandler",
        "VintagestoryLib|Vintagestory.Client.NoObf.ClientPlatformWindows|Property|frameStopWatch",
        "VintagestoryLib|Vintagestory.Client.NoObf.ClientPlatformWindows|Field|window_RenderFrame",
        "VintagestoryLib|Vintagestory.Client.ScreenManager|Field|HudDialogs",
        "VintagestoryLib|Vintagestory.Client.ScreenManager|Property|IsModalOpen",
        "VintagestoryLib|Vintagestory.Client.ScreenManager|Field|OpenedGuis",
    };
    private static readonly IReadOnlyDictionary<short, OpCode> s_opCodes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .GroupBy(opCode => opCode.Value)
        .ToDictionary(group => group.Key, group => group.First());

    internal static GameContractInspection Inspect(string gamePath, string? referenceGamePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gamePath);

        DateTime started = DateTime.UtcNow;
        string fullGamePath = Path.GetFullPath(gamePath);
        GameContractManifest manifest = s_manifest.Value;
        string? referenceVersion = referenceGamePath == null
            ? manifest.ReferenceVersion
            : InstalledGame.ReadVersion(Path.GetFullPath(referenceGamePath));
        if (referenceGamePath != null && !string.Equals(referenceVersion, manifest.ReferenceVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The embedded game-contract manifest covers Vintage Story {manifest.ReferenceVersion}, " +
                $"but the selected contract reference is {referenceVersion ?? "unknown"}. Select a {manifest.ReferenceVersion} reference install or update the manifest.");
        }

        Dictionary<string, string> assemblyPaths = FindAssemblies(fullGamePath);
        List<GameContractFinding> findings = Validate(ToContracts(manifest), assemblyPaths);
        GameContractInspection inspection = new(
            findings,
            manifest.DynamicLookupSites.Order(StringComparer.Ordinal).ToArray(),
            DateTime.UtcNow - started)
        {
            ReferenceGameVersion = manifest.ReferenceVersion,
            RequiredDynamicLookupSites = manifest.RequiredDynamicLookupSites.Order(StringComparer.Ordinal).ToArray(),
            OptionalDynamicLookupSites = manifest.OptionalDynamicLookupSites.OrderBy(item => item.Site, StringComparer.Ordinal).ToArray(),
            ExcludedLookups = manifest.ExcludedLookups.OrderBy(item => item.Driver, StringComparer.Ordinal)
                .ThenBy(item => item.Member, StringComparer.Ordinal).ToArray(),
            CoveredDynamicLookups = manifest.CoveredDynamicLookups.OrderBy(item => item.Site, StringComparer.Ordinal).ToArray(),
        };
        GameContractAvailability.RecordInspection(inspection, InstalledGame.ReadVersion(fullGamePath));
        return inspection;
    }

    private static GameContractManifest LoadManifest()
    {
        using Stream stream = typeof(GameContractInspector).Assembly.GetManifestResourceStream(ManifestResourceName)
            ?? throw new InvalidOperationException($"The embedded game-contract manifest '{ManifestResourceName}' is missing.");
        GameContractManifest manifest = JsonSerializer.Deserialize<GameContractManifest>(stream, s_manifestJsonOptions)
            ?? throw new InvalidOperationException("The embedded game-contract manifest is empty.");
        if (manifest.SchemaVersion != 3 || string.IsNullOrWhiteSpace(manifest.ReferenceVersion)
            || manifest.Contracts.Length == 0 || manifest.DynamicLookupSites == null
            || manifest.RequiredDynamicLookupSites == null || manifest.OptionalDynamicLookupSites == null || manifest.ExcludedLookups == null
            || manifest.CoveredDynamicLookups == null)
        {
            throw new InvalidOperationException("The embedded game-contract manifest has an unsupported or incomplete schema.");
        }

        HashSet<string> dynamicSites = manifest.DynamicLookupSites.ToHashSet(StringComparer.Ordinal);
        HashSet<string> requiredDynamicSites = manifest.RequiredDynamicLookupSites.ToHashSet(StringComparer.Ordinal);
        HashSet<string> optionalDynamicSites = manifest.OptionalDynamicLookupSites.Select(item => item.Site).ToHashSet(StringComparer.Ordinal);
        if (dynamicSites.Count != manifest.DynamicLookupSites.Length
            || requiredDynamicSites.Count != manifest.RequiredDynamicLookupSites.Length
            || optionalDynamicSites.Count != manifest.OptionalDynamicLookupSites.Length
            || requiredDynamicSites.Overlaps(optionalDynamicSites)
            || !dynamicSites.SetEquals(requiredDynamicSites.Concat(optionalDynamicSites)))
        {
            throw new InvalidOperationException("The embedded game-contract manifest contains incomplete or overlapping dynamic lookup classifications.");
        }

        foreach (GameContractManifestEntry entry in manifest.Contracts)
        {
            if (string.IsNullOrWhiteSpace(entry.AssemblyName) || string.IsNullOrWhiteSpace(entry.TypeName)
                || string.IsNullOrWhiteSpace(entry.MemberName) || entry.Signatures == null || entry.Signatures.Length == 0
                || entry.Signatures.Any(string.IsNullOrWhiteSpace) || entry.Drivers == null
                || entry.Drivers.Length == 0 || entry.Drivers.Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidOperationException("The embedded game-contract manifest contains an incomplete contract entry.");
            }
        }
        foreach (GameContractLookupBinding binding in manifest.CoveredDynamicLookups)
        {
            if (string.IsNullOrWhiteSpace(binding.Site) || binding.Contracts == null || binding.Contracts.Count == 0
                || binding.Contracts.Any(contract => string.IsNullOrWhiteSpace(contract.AssemblyName)
                    || string.IsNullOrWhiteSpace(contract.TypeName) || string.IsNullOrWhiteSpace(contract.MemberName)
                    || string.IsNullOrWhiteSpace(contract.Driver) || contract.Signatures == null
                    || contract.Signatures.Count == 0 || contract.Signatures.Any(string.IsNullOrWhiteSpace)))
            {
                throw new InvalidOperationException("The embedded game-contract manifest contains an incomplete dynamic lookup binding.");
            }
        }
        foreach (GameContractOptionalLookup lookup in manifest.OptionalDynamicLookupSites)
        {
            if (string.IsNullOrWhiteSpace(lookup.Site) || string.IsNullOrWhiteSpace(lookup.Reason))
                throw new InvalidOperationException("The embedded game-contract manifest contains an incomplete optional dynamic lookup.");
        }
        return manifest;
    }

    internal static IReadOnlyList<GameContract> ReflectedMembers => ToContracts(s_manifest.Value);

    private static List<GameContract> ToContracts(GameContractManifest manifest) => manifest.Contracts
        .Select(entry => new GameContract(
            entry.AssemblyName,
            entry.TypeName,
            entry.Kind,
            entry.MemberName,
            entry.Drivers[0],
            entry.Signatures,
            IsOptional: !entry.Required,
            ExactOverload: entry.ExactOverload)
        {
            Drivers = entry.Drivers,
        })
        .ToList();

    private sealed record GameContractManifest(
        int SchemaVersion,
        string ReferenceVersion,
        GameContractManifestEntry[] Contracts,
        string[] DynamicLookupSites,
        string[] RequiredDynamicLookupSites,
        GameContractOptionalLookup[] OptionalDynamicLookupSites,
        GameContractExclusion[] ExcludedLookups,
        GameContractLookupBinding[] CoveredDynamicLookups);

    private sealed record GameContractManifestEntry(
        string AssemblyName,
        string TypeName,
        GameContractMemberKind Kind,
        string MemberName,
        string[] Signatures,
        string[] Drivers,
        bool Required,
        bool ExactOverload);

    internal static GameContractDiscovery Discover(Assembly pharosAssembly)
        => Discover([pharosAssembly]);

    internal static GameContractDiscovery Discover(IEnumerable<Assembly> pharosAssemblies)
        => Discover(pharosAssemblies, ResolveLoadedType, (_, _) => null, (_, _) => true);

    private static GameContractDiscovery Discover(
        IEnumerable<Assembly> pharosAssemblies,
        Func<string, Type?> typeResolver,
        Func<GameContractMemberKind, string, Type?> uniqueTypeResolver,
        Func<GameContractMemberKind, string, bool> memberExistsResolver)
    {
        ArgumentNullException.ThrowIfNull(pharosAssemblies);
        ArgumentNullException.ThrowIfNull(typeResolver);
        ArgumentNullException.ThrowIfNull(uniqueTypeResolver);
        ArgumentNullException.ThrowIfNull(memberExistsResolver);
        List<GameContract> contracts = [];
        HashSet<string> dynamicLookups = new(StringComparer.Ordinal);
        HashSet<string> requiredDynamicLookups = new(StringComparer.Ordinal);
        List<GameContractExclusion> excludedLookups = [];
        Dictionary<(Module Module, int MetadataToken), Type?> resolvedTypeFields = [];
        foreach (Assembly pharosAssembly in pharosAssemblies.DistinctBy(assembly => assembly.FullName))
        {
            Type[] driverTypes = GetTypes(pharosAssembly).ToArray();
            foreach (Type driverType in driverTypes)
            {
                MethodBase[] methods = GetMethods(driverType)
                             .OrderBy(method => method.Name == ".cctor" ? 0 : method.Name == ".ctor" ? 1 : 2)
                             .ThenBy(method => method.MetadataToken)
                             .ToArray();
                foreach (MethodBase method in methods)
                {
                    CollectMethodContracts(method, typeResolver, uniqueTypeResolver, memberExistsResolver, resolvedTypeFields, contracts, dynamicLookups, requiredDynamicLookups);
                }
            }
        }
        return new GameContractDiscovery(contracts, dynamicLookups, requiredDynamicLookups, excludedLookups);
    }

    private static Type? ResolveLoadedType(string fullName)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? type = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
            if (type != null) return type;
        }
        return null;
    }

    private static List<GameContractFinding> Validate(List<GameContract> contracts, IReadOnlyDictionary<string, string> assemblyPaths)
    {
        using GameInstallLoadContext context = new(assemblyPaths);
        List<GameContractFinding> findings = [];
        foreach (GameContract contract in AggregateContracts(contracts)
                     .OrderBy(contract => contract.AssemblyName, StringComparer.Ordinal)
                     .ThenBy(contract => contract.TypeName, StringComparer.Ordinal)
                     .ThenBy(contract => contract.MemberName, StringComparer.Ordinal))
        {
            bool found = false;
            string? actualSignature = null;
            if (assemblyPaths.TryGetValue(contract.AssemblyName, out string? assemblyPath))
            {
                try
                {
                    Assembly targetAssembly = context.LoadFromAssemblyPath(assemblyPath);
                    Type? targetType = targetAssembly.GetType(contract.TypeName, throwOnError: false, ignoreCase: false);
                    GameContractFinding result = ValidateContract(contract, targetType);
                    actualSignature = result.ActualSignature;
                    found = result.Found;
                }
                catch (Exception ex) when (ex is FileLoadException or FileNotFoundException or BadImageFormatException or TypeLoadException)
                {
                    found = false;
                }
            }

            findings.Add(new GameContractFinding(contract, actualSignature, found));
        }
        return findings;
    }

    private static IEnumerable<GameContract> AggregateContracts(IEnumerable<GameContract> contracts) => contracts
        .GroupBy(contract => (
            contract.AssemblyName,
            contract.TypeName,
            contract.Kind,
            contract.MemberName,
            Signatures: string.Join("\0", contract.Signatures.Order(StringComparer.Ordinal)),
            contract.ExactOverload))
        .Select(group =>
        {
            GameContract first = group.First();
            return first with
            {
                IsOptional = group.All(contract => contract.IsOptional),
                Drivers = group.SelectMany(contract => contract.Drivers)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
            };
        });

    internal static GameContractFinding ValidateContract(GameContract contract, Type? targetType)
    {
        ArgumentNullException.ThrowIfNull(contract);
        MemberInfo[] members = targetType == null ? [] : FindMembers(targetType, contract.Kind, contract.MemberName);
        string[] actualSignatures = members.Select(Signature).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] comparableActualSignatures = actualSignatures.Select(NormalizeSignature).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] comparableExpectedSignatures = contract.Signatures.Select(NormalizeSignature).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string? actualSignature = actualSignatures.Length == 0 ? null : string.Join(" | ", actualSignatures);
        bool signatureMatches = contract.ExactOverload
            ? contract.Signatures.Count > 0 && comparableActualSignatures.Intersect(comparableExpectedSignatures, StringComparer.Ordinal).Any()
            : contract.Signatures.Count == 0
                || (contract.Kind == GameContractMemberKind.FieldOrProperty
                    ? comparableActualSignatures.Intersect(comparableExpectedSignatures, StringComparer.Ordinal).Any()
                    : comparableActualSignatures.SequenceEqual(comparableExpectedSignatures, StringComparer.Ordinal));
        bool found = actualSignatures.Length > 0 && signatureMatches;
        return new GameContractFinding(contract, actualSignature, found);
    }

    private static Dictionary<string, string> FindAssemblies(string gamePath)
    {
        Dictionary<string, string> paths = new(StringComparer.OrdinalIgnoreCase);
        foreach (string directory in new[] { gamePath, Path.Combine(gamePath, "Lib"), Path.Combine(gamePath, "Mods") })
        {
            if (!Directory.Exists(directory)) continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string file in files.Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                paths.TryAdd(name, file);
            }
        }
        return paths;
    }

    private static IEnumerable<Type> GetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            string failures = string.Join("; ", ex.LoaderExceptions.OfType<Exception>().Select(loaderException => loaderException.Message));
            throw new InvalidOperationException($"Pharos could not inspect every type in {assembly.GetName().Name}: {failures}", ex);
        }
    }

    private static IEnumerable<MethodBase> GetMethods(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        return type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags));
    }

    private static void CollectMethodContracts(
        MethodBase method,
        Func<string, Type?> typeResolver,
        Func<GameContractMemberKind, string, Type?> uniqueTypeResolver,
        Func<GameContractMemberKind, string, bool> memberExistsResolver,
        Dictionary<(Module Module, int MetadataToken), Type?> resolvedTypeFields,
        List<GameContract> contracts,
        HashSet<string> dynamicLookups,
        HashSet<string> requiredDynamicLookups)
    {
        MethodBody? body;
        byte[]? il;
        try
        {
            body = method.GetMethodBody();
            il = body?.GetILAsByteArray();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        if (body == null || il == null) return;

        Type? pendingType = null;
        Type? pendingObjectType = null;
        Type? currentType = null;
        Type? targetType = null;
        string? memberName = null;
        bool methodParameterArray = false;
        List<Type> methodParameterTypes = [];
        Dictionary<int, Type?> resolvedTypeLocals = [];
        Dictionary<int, Type?> resolvedObjectLocals = [];
        Dictionary<int, string?> resolvedStringLocals = [];
        HashSet<string> stringConstants = new(StringComparer.Ordinal);
        Module module = method.Module;
        int position = 0;
        while (position < il.Length)
        {
            int instructionStart = position;
            short opCodeValue = il[position++];
            if (opCodeValue == 0xfe)
            {
                if (position >= il.Length) throw InvalidIl(method, instructionStart);
                opCodeValue = (short)(0xfe00 | il[position++]);
            }
            if (!s_opCodes.TryGetValue(opCodeValue, out OpCode opCode)) throw InvalidIl(method, instructionStart);

            int operandStart = position;
            int operandSize = OperandSize(opCode.OperandType, il, operandStart);
            if (operandSize < 0 || position + operandSize > il.Length) throw InvalidIl(method, instructionStart);

            int? token = operandSize == 4 && opCode.OperandType is OperandType.InlineString or OperandType.InlineType or OperandType.InlineTok or OperandType.InlineMethod or OperandType.InlineField
                ? BitConverter.ToInt32(il, operandStart)
                : null;

            if (token != null && opCode.OperandType == OperandType.InlineString)
            {
                if (memberName == null)
                {
                    try
                    {
                        memberName = module.ResolveString(token.Value);
                        targetType ??= currentType;
                        stringConstants.Add(memberName);
                    }
                    catch (ArgumentException ex)
                    {
                        throw new InvalidOperationException($"Pharos could not read an IL string in {method.DeclaringType?.FullName}.{method.Name}.", ex);
                    }
                }
            }
            else if (token != null && (opCode.OperandType == OperandType.InlineType
                || opCode.OperandType == OperandType.InlineTok && IsTypeToken(token.Value)))
            {
                try
                {
                    pendingType = module.ResolveType(
                        token.Value,
                        method.DeclaringType?.GetGenericArguments(),
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                }
                catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or FileLoadException or TypeLoadException)
                {
                    pendingType = null;
                }
                if (opCode == OpCodes.Newarr && pendingType == typeof(Type)) methodParameterArray = true;
            }
            else if (token != null && (opCode.OperandType == OperandType.InlineField
                || opCode.OperandType == OperandType.InlineTok && IsFieldToken(token.Value)))
            {
                try
                {
                    FieldInfo? field = module.ResolveField(
                        token.Value,
                        method.DeclaringType?.GetGenericArguments(),
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                    if (field == null)
                    {
                        pendingObjectType = null;
                    }
                    else if ((opCode.Name ?? "").StartsWith("ld", StringComparison.Ordinal))
                    {
                        if (field.FieldType == typeof(Type))
                            resolvedTypeFields.TryGetValue((field.Module, field.MetadataToken), out currentType);
                        else
                            pendingObjectType = field.FieldType.IsByRef ? field.FieldType.GetElementType() : field.FieldType;
                    }
                    else if (field.FieldType == typeof(Type))
                    {
                        resolvedTypeFields[(field.Module, field.MetadataToken)] = currentType;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or FileLoadException or TypeLoadException)
                {
                    pendingObjectType = null;
                }
            }
            else if (token != null && opCode.OperandType == OperandType.InlineMethod)
            {
                MethodBase? called = null;
                try
                {
                    called = module.ResolveMethod(
                        token.Value,
                        method.DeclaringType?.GetGenericArguments(),
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                }
                catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or FileLoadException or TypeLoadException)
                {
                }
                if (called?.DeclaringType == typeof(Type) && called.Name == nameof(Type.GetTypeFromHandle))
                {
                    if (methodParameterArray && pendingType != null) methodParameterTypes.Add(pendingType);
                    else currentType = pendingType;
                    pendingType = null;
                }
                else if (called?.DeclaringType == typeof(Type) && called.Name == nameof(Type.GetType))
                {
                    string typeName = memberName?.Split(',', 2)[0].Trim() ?? "";
                    currentType = typeName.Length == 0 ? null : typeResolver(typeName);
                    targetType = null;
                    memberName = null;
                    pendingType = null;
                }
                else if (called is MethodInfo { Name: nameof(object.GetType), ReturnType: var getTypeReturnType }
                    && getTypeReturnType == typeof(Type))
                {
                    currentType = pendingObjectType ?? targetType;
                    pendingObjectType = null;
                    targetType = null;
                }
                else if (called?.Name == "GetModSystem"
                    && called.GetParameters().LastOrDefault()?.ParameterType == typeof(string))
                {
                    pendingObjectType = memberName == null ? null : typeResolver(memberName);
                    currentType = null;
                    targetType = null;
                    memberName = null;
                }
                else if (called?.DeclaringType?.FullName == "HarmonyLib.AccessTools" && called.Name == "TypeByName")
                {
                    string? typeName = memberName;
                    currentType = typeName == null ? null : typeResolver(typeName);
                    targetType = null;
                    memberName = null;
                    pendingType = null;
                }
                else if (called?.DeclaringType == typeof(Zaldaryon.Pharos.Server.GameMembers)
                    && called.Name is "FindBehavior" or "FindBlockEntity")
                {
                    pendingObjectType = memberName == null ? null : typeResolver(memberName);
                    currentType = null;
                    targetType = null;
                    memberName = null;
                }
                else if (called?.Name == "FindSystem"
                    && called is MethodInfo { ReturnType: var returnType }
                    && returnType == typeof(object)
                    && called.GetParameters().LastOrDefault()?.ParameterType == typeof(string))
                {
                    pendingObjectType = memberName == null ? null : typeResolver(memberName);
                    currentType = null;
                    targetType = null;
                    memberName = null;
                }
                else if (called != null)
                {
                    RecordLookup(
                        method,
                        called,
                        targetType,
                        memberName,
                        methodParameterArray ? methodParameterTypes : null,
                        stringConstants,
                        uniqueTypeResolver,
                        memberExistsResolver,
                        requiredDynamicLookups,
                        contracts,
                        dynamicLookups);
                    if (called.DeclaringType == typeof(Zaldaryon.Pharos.Server.GameMembers)
                        && called.Name is "Get" or "TryGet" or "Call"
                        && !string.IsNullOrWhiteSpace(memberName))
                    {
                        GameContractMemberKind resultKind = called.Name == "Call"
                            ? GameContractMemberKind.Method
                            : GameContractMemberKind.FieldOrProperty;
                        Type? resultOwner = targetType;
                        if (resultOwner == null || resultOwner == typeof(object))
                            resultOwner = uniqueTypeResolver(resultKind, memberName);
                        pendingObjectType = resultOwner == null ? null : GameMemberResultType(resultOwner, resultKind, memberName);
                        if (pendingObjectType == null && called is MethodInfo { ReturnType: var gameMemberReturnType }
                            && gameMemberReturnType != typeof(void) && gameMemberReturnType != typeof(object))
                            pendingObjectType = gameMemberReturnType;
                    }
                    else if (called is MethodInfo { ReturnType: var methodReturnType }
                        && methodReturnType != typeof(void) && methodReturnType != typeof(object))
                    {
                        pendingObjectType = methodReturnType;
                    }
                    pendingType = null;
                    currentType = null;
                    targetType = null;
                    memberName = null;
                    methodParameterArray = false;
                    methodParameterTypes.Clear();
                }
            }
            else if (TryGetLocalIndex(opCode, il, operandStart, out int localIndex)
                && localIndex < body.LocalVariables.Count)
            {
                if ((opCode.Name ?? "").StartsWith("stloc", StringComparison.Ordinal))
                {
                    if (body.LocalVariables[localIndex].LocalType == typeof(string)) resolvedStringLocals[localIndex] = memberName;
                    else if (body.LocalVariables[localIndex].LocalType == typeof(Type)) resolvedTypeLocals[localIndex] = currentType;
                    else resolvedObjectLocals[localIndex] = pendingObjectType ?? body.LocalVariables[localIndex].LocalType;
                    pendingObjectType = null;
                }
                else
                {
                    if (body.LocalVariables[localIndex].LocalType == typeof(string)) resolvedStringLocals.TryGetValue(localIndex, out memberName);
                    else if (body.LocalVariables[localIndex].LocalType == typeof(Type)) resolvedTypeLocals.TryGetValue(localIndex, out currentType);
                    else if (resolvedObjectLocals.TryGetValue(localIndex, out Type? resolvedObjectType)) pendingObjectType = resolvedObjectType;
                    else pendingObjectType = body.LocalVariables[localIndex].LocalType;
                }
            }
            else if (TryGetArgumentIndex(opCode, il, operandStart, out int argumentIndex))
            {
                ParameterInfo[] parameters = method.GetParameters();
                if (!method.IsStatic && argumentIndex == 0)
                    pendingObjectType = method.DeclaringType;
                else
                {
                    int parameterIndex = method.IsStatic ? argumentIndex : argumentIndex - 1;
                    if ((uint)parameterIndex < (uint)parameters.Length)
                        pendingObjectType = ElementType(parameters[parameterIndex].ParameterType);
                }
            }

            position += operandSize;
        }
    }

    private static bool TryGetLocalIndex(OpCode opCode, byte[] il, int operandStart, out int index)
    {
        string name = opCode.Name ?? "";
        index = name switch
        {
            "ldloc.0" or "stloc.0" => 0,
            "ldloc.1" or "stloc.1" => 1,
            "ldloc.2" or "stloc.2" => 2,
            "ldloc.3" or "stloc.3" => 3,
            _ when (name.StartsWith("ldloc", StringComparison.Ordinal) || name.StartsWith("stloc", StringComparison.Ordinal))
                && opCode.OperandType == OperandType.ShortInlineVar => il[operandStart],
            _ when (name.StartsWith("ldloc", StringComparison.Ordinal) || name.StartsWith("stloc", StringComparison.Ordinal))
                && opCode.OperandType == OperandType.InlineVar => BitConverter.ToUInt16(il, operandStart),
            _ => -1,
        };
        return index >= 0;
    }

    private static bool TryGetArgumentIndex(OpCode opCode, byte[] il, int operandStart, out int index)
    {
        string name = opCode.Name ?? "";
        index = name switch
        {
            "ldarg.0" => 0,
            "ldarg.1" => 1,
            "ldarg.2" => 2,
            "ldarg.3" => 3,
            _ when (name.StartsWith("ldarg", StringComparison.Ordinal) || name.StartsWith("ldarga", StringComparison.Ordinal))
                && opCode.OperandType == OperandType.ShortInlineVar => il[operandStart],
            _ when (name.StartsWith("ldarg", StringComparison.Ordinal) || name.StartsWith("ldarga", StringComparison.Ordinal))
                && opCode.OperandType == OperandType.InlineVar => BitConverter.ToUInt16(il, operandStart),
            _ => -1,
        };
        return index >= 0;
    }

    private static InvalidOperationException InvalidIl(MethodBase method, int offset) =>
        new($"Pharos could not inspect reflected game-member calls in {method.DeclaringType?.FullName}.{method.Name} at IL offset {offset}.");

    private static Type? GameMemberResultType(Type targetType, GameContractMemberKind kind, string memberName)
    {
        Type[] resultTypes = FindMembers(targetType, kind, memberName)
            .Select(member => member switch
            {
                FieldInfo field => field.FieldType,
                PropertyInfo property => property.PropertyType,
                MethodInfo method when method.ReturnType != typeof(void) => method.ReturnType,
                _ => null,
            })
            .OfType<Type>()
            .Distinct()
            .ToArray();
        return resultTypes.Length == 1 ? resultTypes[0] : null;
    }

    private static bool IsTypeToken(int token) => (token & unchecked((int)0xff000000)) is 0x01000000 or 0x02000000 or 0x1b000000;

    private static bool IsFieldToken(int token) => (token & unchecked((int)0xff000000)) == 0x04000000;

    private static void RecordLookup(
        MethodBase driver,
        MethodBase called,
        Type? targetType,
        string? memberName,
        IReadOnlyList<Type>? methodParameterTypes,
        IReadOnlySet<string> stringConstants,
        Func<GameContractMemberKind, string, Type?> uniqueTypeResolver,
        Func<GameContractMemberKind, string, bool> memberExistsResolver,
        HashSet<string> requiredDynamicLookups,
        List<GameContract> contracts,
        HashSet<string> dynamicLookups)
    {
        string calledType = called.DeclaringType?.FullName ?? "";
        string calledName = called.Name;
        string driverName = GameContractException.DriverName(driver);
        if (called.GetCustomAttribute<UnsafeAccessorAttribute>() is { } unsafeAccessor)
        {
            RecordUnsafeAccessor(driverName, called, unsafeAccessor, contracts, dynamicLookups, requiredDynamicLookups);
            return;
        }

        GameContractMemberKind? kind = calledType == typeof(Type).FullName ? calledName switch
        {
            "GetField" => GameContractMemberKind.Field,
            "GetProperty" => GameContractMemberKind.Property,
            "GetMethod" => GameContractMemberKind.Method,
            "GetMember" => null,
            _ => null,
        } : calledType == "HarmonyLib.AccessTools" ? calledName switch
        {
            "Field" or "FieldRefAccess" => GameContractMemberKind.Field,
            "Property" or "PropertyGetter" or "PropertySetter" => GameContractMemberKind.Property,
            "Method" or "DeclaredMethod" => GameContractMemberKind.Method,
            _ => null,
        } : null;

        if (calledType == "Zaldaryon.Pharos.Server.GameMembers" && calledName is "Get" or "TryGet" or "Set" or "Call" or "RequireField")
        {
            Type? targetHint = targetType != null && IsGameAssembly(targetType.Assembly.GetName().Name)
                ? targetType
                : called.IsGenericMethod && !called.ContainsGenericParameters
                    ? called.GetGenericArguments().FirstOrDefault()
                    : null;
            if (targetHint != null && IsGameAssembly(targetHint.Assembly.GetName().Name))
            {
                GameContractMemberKind gameMembersKind = calledName switch
                {
                    "Call" => GameContractMemberKind.Method,
                    "RequireField" => GameContractMemberKind.Field,
                    _ => GameContractMemberKind.FieldOrProperty,
                };
                if (string.IsNullOrWhiteSpace(memberName)
                    || FindMembers(targetHint, gameMembersKind, memberName).Length == 0)
                {
                    string[] candidates = stringConstants
                        .Where(name => FindMembers(targetHint, gameMembersKind, name).Length > 0)
                        .Distinct(StringComparer.Ordinal)
                        .ToArray();
                    memberName = candidates.Length == 1 ? candidates[0] : null;
                }
                if (string.IsNullOrWhiteSpace(memberName))
                {
                    AddDynamicLookup(driverName, "<dynamic>", calledName is not "TryGet", dynamicLookups, requiredDynamicLookups);
                }
                else
                {
                    string[] contractSignatures = FindMembers(targetHint, gameMembersKind, memberName)
                        .Select(Signature)
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .ToArray();
                    if (contractSignatures.Length == 0)
                    {
                        AddDynamicLookup(driverName, memberName, calledName is not "TryGet", dynamicLookups, requiredDynamicLookups);
                        return;
                    }
                    contracts.Add(new GameContract(
                        targetHint.Assembly.GetName().Name!,
                        targetHint.FullName ?? targetHint.Name,
                        gameMembersKind,
                        memberName,
                        driverName,
                        contractSignatures,
                        IsOptional: calledName == "TryGet"));
                }
            }
            else if (targetHint == null || targetHint == typeof(object))
            {
                GameContractMemberKind dynamicKind = calledName == "Call"
                    ? GameContractMemberKind.Method
                    : GameContractMemberKind.FieldOrProperty;
                if (string.IsNullOrWhiteSpace(memberName))
                {
                    (string Name, Type Type)[] candidates = stringConstants
                        .Select(name => (Name: name, Type: uniqueTypeResolver(dynamicKind, name)))
                        .Where(candidate => candidate.Type != null)
                        .Select(candidate => (candidate.Name, candidate.Type!))
                        .DistinctBy(candidate => candidate.Name, StringComparer.Ordinal)
                        .ToArray();
                    if (candidates.Length == 1)
                    {
                        memberName = candidates[0].Name;
                        targetHint = candidates[0].Type;
                    }
                }
                if (targetHint != null && IsGameAssembly(targetHint.Assembly.GetName().Name))
                {
                    MemberInfo[] candidateMembers = FindMembers(targetHint, dynamicKind, memberName ?? "");
                    string[] candidateSignatures = candidateMembers.Select(Signature)
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .ToArray();
                    if (candidateSignatures.Length > 0)
                    {
                        contracts.Add(new GameContract(
                            targetHint.Assembly.GetName().Name!,
                            targetHint.FullName ?? targetHint.Name,
                            dynamicKind,
                            memberName!,
                            driverName,
                            candidateSignatures,
                            IsOptional: calledName == "TryGet"));
                        return;
                    }
                }
                if (!string.IsNullOrWhiteSpace(memberName)
                    && TryAddUniqueTargetContract(driverName, dynamicKind, memberName, calledName == "TryGet", uniqueTypeResolver, contracts))
                {
                    return;
                }
                if (string.IsNullOrWhiteSpace(memberName))
                    AddDynamicLookup(driverName, "<dynamic>", calledName != "TryGet", dynamicLookups, requiredDynamicLookups);
                else if (memberExistsResolver(dynamicKind, memberName))
                    AddDynamicLookup(driverName, memberName, calledName != "TryGet", dynamicLookups, requiredDynamicLookups);
            }
            return;
        }
        if (targetType == null && calledType == "HarmonyLib.AccessTools" && called.IsGenericMethod && !called.ContainsGenericParameters)
        {
            targetType = called.GetGenericArguments().FirstOrDefault();
        }
        if (kind == null || string.IsNullOrWhiteSpace(memberName)) return;
        if (targetType == null)
        {
            if (memberExistsResolver(kind.Value, memberName))
                AddDynamicLookup(driverName, memberName, required: true, dynamicLookups, requiredDynamicLookups);
            return;
        }
        if (!IsGameAssembly(targetType.Assembly.GetName().Name)) return;

        IReadOnlyList<Type>? exactMethodParameters = kind == GameContractMemberKind.Method
            && methodParameterTypes != null
            && called.GetParameters().Any(parameter => parameter.ParameterType == typeof(Type[]))
                ? methodParameterTypes
                : null;
        MemberInfo[] expectedMembers = FindMembers(targetType, kind.Value, memberName, exactMethodParameters);
        string[] signatures = expectedMembers.Select(Signature).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (signatures.Length == 0)
        {
            AddDynamicLookup(driverName, memberName, required: true, dynamicLookups, requiredDynamicLookups);
            return;
        }
        bool optional = s_optionalContracts.Contains($"{targetType.Assembly.GetName().Name}|{targetType.FullName}|{kind.Value}|{memberName}");
        contracts.Add(new GameContract(
            targetType.Assembly.GetName().Name!,
            targetType.FullName ?? targetType.Name,
            kind.Value,
            memberName,
            driverName,
            signatures,
            IsOptional: optional,
            ExactOverload: exactMethodParameters != null));
    }

    private static bool TryAddUniqueTargetContract(
        string driverName,
        GameContractMemberKind kind,
        string memberName,
        bool optional,
        Func<GameContractMemberKind, string, Type?> uniqueTypeResolver,
        List<GameContract> contracts)
    {
        Type? targetType = uniqueTypeResolver(kind, memberName);
        if (targetType == null) return false;
        MemberInfo[] members = FindMembers(targetType, kind, memberName);
        if (members.Length == 0) return false;
        string[] signatures = members.Select(Signature).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (signatures.Length == 0) return false;
        contracts.Add(new GameContract(
            targetType.Assembly.GetName().Name!,
            targetType.FullName ?? targetType.Name,
            kind,
            memberName,
            driverName,
            signatures,
            IsOptional: optional));
        return true;
    }

    private static void RecordUnsafeAccessor(
        string driverName,
        MethodBase accessor,
        UnsafeAccessorAttribute attribute,
        List<GameContract> contracts,
        HashSet<string> dynamicLookups,
        HashSet<string> requiredDynamicLookups)
    {
        ParameterInfo[] parameters = accessor.GetParameters();
        Type? targetType = parameters.Length == 0 ? null : ElementType(parameters[0].ParameterType);
        string memberName = attribute.Name ?? accessor.Name;
        GameContractMemberKind? kind = attribute.Kind switch
        {
            UnsafeAccessorKind.Field or UnsafeAccessorKind.StaticField => GameContractMemberKind.Field,
            UnsafeAccessorKind.Method or UnsafeAccessorKind.StaticMethod or UnsafeAccessorKind.Constructor => GameContractMemberKind.Method,
            _ => null,
        };
        if (targetType == null || kind == null || !IsGameAssembly(targetType.Assembly.GetName().Name))
        {
            AddDynamicLookup(driverName, $"<unsafe-accessor:{memberName}>", required: true, dynamicLookups, requiredDynamicLookups);
            return;
        }

        Type[]? exactParameters = kind == GameContractMemberKind.Method
            ? parameters.Skip(1).Select(parameter => ElementType(parameter.ParameterType)).ToArray()
            : null;
        MemberInfo[] members = FindMembers(targetType, kind.Value, memberName, exactParameters);
        string[] signatures = members.Select(Signature).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        contracts.Add(new GameContract(
            targetType.Assembly.GetName().Name!,
            targetType.FullName ?? targetType.Name,
            kind.Value,
            memberName,
            driverName,
            signatures,
            ExactOverload: exactParameters != null));
    }

    private static void AddDynamicLookup(
        string driverName,
        string memberName,
        bool required,
        HashSet<string> dynamicLookups,
        HashSet<string> requiredDynamicLookups)
    {
        string site = $"{driverName}|{memberName}";
        dynamicLookups.Add(site);
        if (required) requiredDynamicLookups.Add(site);
    }

    private static Type ElementType(Type type) => type.IsByRef ? type.GetElementType()! : type;

    private static bool IsGameAssembly(string? name) => name != null
        && (name.StartsWith("Vintagestory", StringComparison.OrdinalIgnoreCase)
            || name.Equals("VSEssentials", StringComparison.OrdinalIgnoreCase)
            || name.Equals("VSSurvivalMod", StringComparison.OrdinalIgnoreCase));

    private static MemberInfo[] FindMembers(
        Type type,
        GameContractMemberKind kind,
        string name,
        IReadOnlyList<Type>? exactMethodParameters = null) => kind switch
    {
        GameContractMemberKind.Field => type.GetField(name, AllMembers) is { } field ? [field] : [],
        GameContractMemberKind.Property => type.GetMember(name, MemberTypes.Property, AllMembers).OfType<MemberInfo>().ToArray(),
        GameContractMemberKind.FieldOrProperty => type.GetMember(name, MemberTypes.Property, AllMembers).OfType<MemberInfo>()
            .Concat(type.GetField(name, AllMembers) is { } field ? [field] : []).ToArray(),
        GameContractMemberKind.Method => type.GetMember(name, MemberTypes.Method, AllMembers).OfType<MethodInfo>()
            .Where(method => exactMethodParameters == null
                    || method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(exactMethodParameters))
            .Cast<MemberInfo>().ToArray(),
        _ => [],
    };

    private static string Signature(MemberInfo member) => member switch
    {
        FieldInfo field => $"{Visibility(field)} {(field.IsStatic ? "static" : "instance")} {TypeName(field.FieldType)} {field.Name}",
        PropertyInfo property => PropertySignature(property),
        MethodInfo method => $"{Visibility(method)} {(method.IsStatic ? "static" : "instance")} {TypeName(method.ReturnType)} {method.Name}({string.Join(", ", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType)))})",
        _ => member.Name,
    };

    private static string PropertySignature(PropertyInfo property)
    {
        MethodInfo? getter = property.GetGetMethod(nonPublic: true);
        MethodInfo? setter = property.GetSetMethod(nonPublic: true);
        MethodInfo accessor = getter ?? setter!;
        string get = getter == null ? "" : $"get {Visibility(getter)};";
        string set = setter == null ? "" : $"set {Visibility(setter)};";
        string accessors = string.Join(" ", new[] { get, set }.Where(value => value.Length > 0));
        return $"{Visibility(accessor)} {(accessor.IsStatic ? "static" : "instance")} {TypeName(property.PropertyType)} {property.Name} {{ {accessors} }}";
    }

    private static string NormalizeSignature(string signature)
    {
        const string VersionToken = ", Version=";
        StringBuilder normalized = new(signature.Length);
        int position = 0;
        while (position < signature.Length)
        {
            int versionStart = signature.IndexOf(VersionToken, position, StringComparison.Ordinal);
            if (versionStart < 0)
            {
                normalized.Append(signature, position, signature.Length - position);
                break;
            }

            normalized.Append(signature, position, versionStart - position);
            int versionEnd = signature.IndexOfAny([',', ']'], versionStart + VersionToken.Length);
            if (versionEnd < 0)
            {
                normalized.Append(signature, versionStart, signature.Length - versionStart);
                break;
            }

            position = versionEnd;
        }
        return normalized.ToString();
    }

    private static string Visibility(FieldInfo field) => field.IsPublic ? "public"
        : field.IsFamilyAndAssembly ? "private-protected"
        : field.IsFamilyOrAssembly ? "protected-internal"
        : field.IsFamily ? "protected"
        : field.IsAssembly ? "internal"
        : "private";

    private static string Visibility(MethodBase method) => method.IsPublic ? "public"
        : method.IsFamilyAndAssembly ? "private-protected"
        : method.IsFamilyOrAssembly ? "protected-internal"
        : method.IsFamily ? "protected"
        : method.IsAssembly ? "internal"
        : "private";

    private static string TypeName(Type type) => type.FullName ?? type.Name;

    private static int OperandSize(OperandType type, byte[] il, int start) => type switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI or OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineMethod
            or OperandType.InlineSig or OperandType.InlineString or OperandType.InlineTok or OperandType.InlineType
            or OperandType.ShortInlineR => 4,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => start + 4 <= il.Length ? 4 + BitConverter.ToInt32(il, start) * 4 : -1,
        _ => -1,
    };

    private sealed class GameInstallLoadContext(IReadOnlyDictionary<string, string> assemblyPaths)
        : AssemblyLoadContext("Pharos game contract inspection", isCollectible: true), IDisposable
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == null || !assemblyPaths.TryGetValue(assemblyName.Name, out string? path)) return null;
            return LoadFromAssemblyPath(path);
        }

        public void Dispose() => Unload();
    }
}
