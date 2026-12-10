using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Zaldaryon.Pharos.Cli.ParallelRuns;

/// <summary>The frameworks whose tests <c>pharos run</c> reads from metadata.</summary>
internal enum TestMetadataFramework
{
    /// <summary>TUnit, which lists tests by display name only.</summary>
    TUnit,

    /// <summary>MSTest, whose scenario attributes cannot give a test the <c>Live</c> category.</summary>
    MSTest,
}

/// <summary>
/// Lists the test methods of an assembly from its metadata, without loading it: those of each
/// class that can be built, with the ones it inherits from base classes in the assemblies next to
/// it, and their categories. A Pharos scenario attribute counts as the <c>Live</c> category.
/// </summary>
internal static class TestMetadata
{
    private const string TUnitCore = "TUnit.Core";
    private const string MSTestFramework = "Microsoft.VisualStudio.TestTools.UnitTesting";

    private static readonly ImmutableHashSet<string> s_scenarioAttributes =
    [
        "ServerScenarioAttribute", "ClientScenarioAttribute", "ClientServerScenarioAttribute", "LiveAttribute",
    ];

    /// <summary>The test methods of <paramref name="assembly"/> under <paramref name="framework"/>.</summary>
    public static IReadOnlyList<TUnitTest> List(string assembly, TestMetadataFramework framework)
    {
        using Assemblies assemblies = new(Path.GetDirectoryName(Path.GetFullPath(assembly))!);
        MetadataReader reader = assemblies.Open(assembly);
        List<TUnitTest> tests = [];
        foreach (TypeDefinitionHandle typeHandle in reader.TypeDefinitions)
        {
            TypeDefinition type = reader.GetTypeDefinition(typeHandle);
            if ((type.Attributes & TypeAttributes.Abstract) != 0 || type.GetGenericParameters().Count > 0) continue;
            (string ns, string name) = Name(reader, type);
            if (name.StartsWith('<')) continue;
            HashSet<string> classCategories = Read(reader, type.GetCustomAttributes(), framework, out _, out bool inheritsTests);
            // MSTest runs the test methods a class inherits; TUnit only when it says [InheritsTests].
            bool inherits = framework == TestMetadataFramework.MSTest || inheritsTests;

            HashSet<string> seen = new(StringComparer.Ordinal);
            (MetadataReader Reader, TypeDefinition Type)? current = (reader, type);
            for (int depth = 0; current is { } level && depth < 32; depth++)
            {
                foreach (MethodDefinitionHandle methodHandle in level.Type.GetMethods())
                {
                    MethodDefinition method = level.Reader.GetMethodDefinition(methodHandle);
                    string methodName = level.Reader.GetString(method.Name);
                    // A method a derived class declares again hides the base class's.
                    if ((method.Attributes & MethodAttributes.Static) != 0 || !seen.Add(methodName)) continue;
                    HashSet<string> categories = Read(level.Reader, method.GetCustomAttributes(), framework, out bool isTest, out _);
                    if (!isTest) continue;
                    categories.UnionWith(classCategories);
                    tests.Add(new TUnitTest(ns, name, methodName, categories));
                }

                if (!inherits) break;
                current = assemblies.BaseType(level.Reader, level.Type);
            }
        }

        return tests;
    }

    private static (string Namespace, string Name) Name(MetadataReader reader, TypeDefinition type)
    {
        string name = reader.GetString(type.Name);
        TypeDefinitionHandle declaring = type.GetDeclaringType();
        while (!declaring.IsNil)
        {
            TypeDefinition outer = reader.GetTypeDefinition(declaring);
            name = reader.GetString(outer.Name) + "+" + name;
            type = outer;
            declaring = outer.GetDeclaringType();
        }

        return (reader.GetString(type.Namespace), name);
    }

    // The categories the attributes give, whether one of them makes a test, and whether a class
    // takes the tests of its base classes (TUnit's [InheritsTests]).
    private static HashSet<string> Read(MetadataReader reader, CustomAttributeHandleCollection attributes,
        TestMetadataFramework framework, out bool isTest, out bool inheritsTests)
    {
        HashSet<string> categories = new(StringComparer.Ordinal);
        isTest = false;
        inheritsTests = false;
        string pharos = framework == TestMetadataFramework.TUnit ? "Zaldaryon.Pharos.TUnit" : "Zaldaryon.Pharos.MSTest";
        string core = framework == TestMetadataFramework.TUnit ? TUnitCore : MSTestFramework;
        foreach (CustomAttributeHandle handle in attributes)
        {
            CustomAttribute attribute = reader.GetCustomAttribute(handle);
            (string ns, string name) = AttributeType(reader, attribute);
            if (ns == pharos && s_scenarioAttributes.Contains(name))
            {
                categories.Add(XUnit.PharosTraits.Live);
                // An MSTest scenario attribute is MSTest's [TestMethod]; a TUnit one goes with [Test].
                if (framework == TestMetadataFramework.MSTest && name != "LiveAttribute") isTest = true;
            }
            else if (ns != core)
            {
                continue;
            }
            else if (name is "TestAttribute" or "TestMethodAttribute" or "DataTestMethodAttribute")
            {
                isTest = true;
            }
            else if (name == "InheritsTestsAttribute")
            {
                inheritsTests = true;
            }
            else if (name is "CategoryAttribute" or "TestCategoryAttribute")
            {
                CustomAttributeValue<object?> value = attribute.DecodeValue(StringArguments.Instance);
                if (value.FixedArguments is [{ Value: string category }]) categories.Add(category);
            }
        }

        return categories;
    }

    private static (string Namespace, string Name) AttributeType(MetadataReader reader, CustomAttribute attribute)
    {
        EntityHandle type = attribute.Constructor.Kind switch
        {
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
            _ => default,
        };
        return TypeName(reader, type);
    }

    private static (string Namespace, string Name) TypeName(MetadataReader reader, EntityHandle type) => type.Kind switch
    {
        HandleKind.TypeReference => (reader.GetString(reader.GetTypeReference((TypeReferenceHandle)type).Namespace), reader.GetString(reader.GetTypeReference((TypeReferenceHandle)type).Name)),
        HandleKind.TypeDefinition => (reader.GetString(reader.GetTypeDefinition((TypeDefinitionHandle)type).Namespace), reader.GetString(reader.GetTypeDefinition((TypeDefinitionHandle)type).Name)),
        _ => ("", ""),
    };

    /// <summary>The assemblies of a build output, opened as base classes lead to them.</summary>
    private sealed class Assemblies(string directory) : IDisposable
    {
        private readonly Dictionary<string, PEReader?> _byName = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<PEReader> _open = [];

        public MetadataReader Open(string path)
        {
            PEReader pe = new(File.OpenRead(path));
            _open.Add(pe);
            return pe.GetMetadataReader();
        }

        /// <summary>The base class of <paramref name="type"/>, or null at <c>object</c> or outside the output.</summary>
        public (MetadataReader, TypeDefinition)? BaseType(MetadataReader reader, TypeDefinition type)
        {
            EntityHandle handle = type.BaseType;
            if (handle.Kind == HandleKind.TypeSpecification)
            {
                // A generic base class: the type it instantiates.
                BlobReader blob = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;
                blob.ReadSignatureTypeCode();
                handle = blob.ReadTypeHandle();
            }

            switch (handle.Kind)
            {
                case HandleKind.TypeDefinition:
                    return (reader, reader.GetTypeDefinition((TypeDefinitionHandle)handle));
                case HandleKind.TypeReference:
                    TypeReference reference = reader.GetTypeReference((TypeReferenceHandle)handle);
                    if (reference.ResolutionScope.Kind != HandleKind.AssemblyReference) return null;
                    string ns = reader.GetString(reference.Namespace);
                    string name = reader.GetString(reference.Name);
                    if (ns == "System" && name is "Object" or "ValueType") return null;
                    AssemblyReference assembly = reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope);
                    if (Load(reader.GetString(assembly.Name)) is not { } other) return null;
                    foreach (TypeDefinitionHandle candidate in other.TypeDefinitions)
                    {
                        TypeDefinition definition = other.GetTypeDefinition(candidate);
                        if (definition.GetDeclaringType().IsNil && other.StringComparer.Equals(definition.Name, name) &&
                            other.StringComparer.Equals(definition.Namespace, ns))
                        {
                            return (other, definition);
                        }
                    }

                    return null;
                default:
                    return null;
            }
        }

        private MetadataReader? Load(string name)
        {
            if (!_byName.TryGetValue(name, out PEReader? pe))
            {
                string path = Path.Combine(directory, name + ".dll");
                pe = null;
                if (File.Exists(path))
                {
                    try
                    {
                        pe = new PEReader(File.OpenRead(path));
                        if (!pe.HasMetadata)
                        {
                            pe.Dispose();
                            pe = null;
                        }
                        else
                        {
                            _open.Add(pe);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
                    {
                        pe = null;
                    }
                }

                _byName[name] = pe;
            }

            return pe?.GetMetadataReader();
        }

        public void Dispose()
        {
            foreach (PEReader pe in _open) pe.Dispose();
        }
    }

    // Decodes string constructor arguments; anything else comes back as null.
    private sealed class StringArguments : ICustomAttributeTypeProvider<object?>
    {
        public static readonly StringArguments Instance = new();

        public object? GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode == PrimitiveTypeCode.String ? typeof(string) : null;

        public object? GetSystemType() => typeof(Type);

        public object? GetSZArrayType(object? elementType) => null;

        public object? GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => null;

        public object? GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => null;

        public object? GetTypeFromSerializedName(string name) => null;

        public PrimitiveTypeCode GetUnderlyingEnumType(object? type) => PrimitiveTypeCode.Int32;

        public bool IsSystemType(object? type) => type is Type;
    }
}
