using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Xunit;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerWorld(seed: 321, playStyle: "creativebuilding", worldType: "superflat")]
public sealed class EntitySurfaceInventoryTests : ServerScenarioBase
{
    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task RuntimeEntitySurfaceMatchesTheCheckedInManifest()
    {
        JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "entity-surface-manifest.json")));
        string gameVersion = manifest["gameVersion"]!.Value<string>()!;
        // The manifest records the reference game version. Compare the actual runtime surface on every tested version.
        Assert.False(string.IsNullOrWhiteSpace(gameVersion));

        EnsureSpecialTaskRegistrationsLoaded();

        AssertSet("Entity virtual members",
            manifest["entityMembers"]!.Select(row => row!["signature"]!.Value<string>()!),
            VirtualMemberSignatures(typeof(Entity)),
            gameVersion);
        AssertSet("EntityBehavior virtual members",
            manifest["behaviorMembers"]!.Select(row => row!["signature"]!.Value<string>()!),
            VirtualMemberSignatures(typeof(EntityBehavior)),
            gameVersion);
        AssertSet("BlockEntity virtual members",
            manifest["blockEntityMembers"]!.Select(row => row!["signature"]!.Value<string>()!),
            VirtualMemberSignatures(typeof(BlockEntity)),
            gameVersion);
        AssertSet("BlockEntityBehavior virtual members",
            manifest["blockEntityBehaviorMembers"]!.Select(row => row!["signature"]!.Value<string>()!),
            VirtualMemberSignatures(typeof(BlockEntityBehavior)),
            gameVersion);

        Dictionary<string, string> expectedBehaviors = manifest["behaviors"]!.ToDictionary(
            row => row!["code"]!.Value<string>()!,
            row => row!["type"]!.Value<string>()!,
            StringComparer.Ordinal);
        AssertDictionary("entity behavior registry", expectedBehaviors, RegisteredBehaviors(), gameVersion);

        Dictionary<string, string> expectedTasks = manifest["aiTasks"]!.ToDictionary(
            row => row!["code"]!.Value<string>()!,
            row => row!["type"]!.Value<string>()!,
            StringComparer.Ordinal);
        AssertDictionary("AI task registry", expectedTasks, RegisteredAiTasks(), gameVersion);

        Dictionary<string, string> constructibleBehaviors = expectedBehaviors.ToDictionary(
            pair => pair.Key,
            pair => RegisteredBehaviorTypeWithEntityConstructor(pair.Key, pair.Value),
            StringComparer.Ordinal);
        AssertDictionary("constructible entity behavior registrations", expectedBehaviors, constructibleBehaviors, gameVersion);
    }

    private static IEnumerable<string> VirtualMemberSignatures(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.IsVirtual && !method.IsFinal)
            .Select(method => method.ToString() ?? throw new InvalidOperationException($"{type.FullName} contains a virtual method without a signature."));

    private Dictionary<string, string> RegisteredBehaviors()
    {
        object publicRegistry = Api.World.ClassRegistry;
        FieldInfo registryField = publicRegistry.GetType().GetField("registry", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw RuntimeApiMismatch($"{publicRegistry.GetType().FullName}.registry is unavailable");
        object classRegistry = registryField.GetValue(publicRegistry)
            ?? throw RuntimeApiMismatch("The class registry storage is null");
        FieldInfo mappingField = classRegistry.GetType().GetField(
            "entityBehaviorClassNameToTypeMapping",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw RuntimeApiMismatch($"{classRegistry.GetType().FullName}.entityBehaviorClassNameToTypeMapping is unavailable");
        object mapping = mappingField.GetValue(classRegistry)
            ?? throw RuntimeApiMismatch("The entity behavior registry map is null");

        return Entries(mapping).ToDictionary(
            entry => entry.Key.ToString()!,
            entry => (entry.Value as Type)?.FullName ?? throw RuntimeApiMismatch($"Behavior '{entry.Key}' is not mapped to a runtime type"),
            StringComparer.Ordinal);
    }

    private static Dictionary<string, string> RegisteredAiTasks()
    {
        Type? registry = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("Vintagestory.GameContent.AiTaskRegistry", throwOnError: false))
            .FirstOrDefault(type => type is not null);
        FieldInfo field = registry?.GetField("TaskTypes", BindingFlags.Public | BindingFlags.Static)
            ?? throw RuntimeApiMismatch("Vintagestory.GameContent.AiTaskRegistry.TaskTypes is unavailable");
        object tasks = field.GetValue(null)
            ?? throw RuntimeApiMismatch("AiTaskRegistry.TaskTypes is null");

        return Entries(tasks).ToDictionary(
            entry => entry.Key.ToString()!,
            entry => (entry.Value as Type)?.FullName ?? throw RuntimeApiMismatch($"Task '{entry.Key}' is not mapped to a runtime type"),
            StringComparer.Ordinal);
    }

    private static string RegisteredBehaviorTypeWithEntityConstructor(string code, string expectedTypeName)
    {
        Type? behaviorType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(expectedTypeName, throwOnError: false))
            .FirstOrDefault(type => type is not null);
        Assert.NotNull(behaviorType);
        Assert.True(typeof(EntityBehavior).IsAssignableFrom(behaviorType),
            $"Registered behavior '{code}' has non-behavior type {behaviorType.FullName}.");
        Assert.NotNull(behaviorType.GetConstructor([typeof(Entity)]));
        return behaviorType.FullName!;
    }

    private static IEnumerable<(object Key, object Value)> Entries(object value)
    {
        if (value is not IEnumerable entries) throw RuntimeApiMismatch($"{value.GetType().FullName} is not enumerable");
        foreach (object? entry in entries)
        {
            if (entry is null) continue;
            Type entryType = entry.GetType();
            object? key = entryType.GetProperty("Key")?.GetValue(entry);
            object? item = entryType.GetProperty("Value")?.GetValue(entry);
            if (key is not null && item is not null) yield return (key, item);
        }
    }

    private static void AssertSet(string label, IEnumerable<string> expectedValues, IEnumerable<string> actualValues, string expectedGameVersion)
    {
        HashSet<string> expected = new(expectedValues, StringComparer.Ordinal);
        HashSet<string> actual = new(actualValues, StringComparer.Ordinal);
        string[] missing = expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] added = actual.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(missing.Length == 0 && added.Length == 0,
            $"{label} in Vintage Story {GameVersion.ShortGameVersion} differs from the {expectedGameVersion} manifest. Missing: [{string.Join("; ", missing)}]. Added: [{string.Join("; ", added)}].");
    }

    private static void AssertDictionary(string label, IReadOnlyDictionary<string, string> expected, IReadOnlyDictionary<string, string> actual, string expectedGameVersion)
    {
        string[] missing = expected.Keys.Except(actual.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] added = actual.Keys.Except(expected.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] changed = expected.Keys.Intersect(actual.Keys, StringComparer.Ordinal)
            .Where(key => !string.Equals(expected[key], actual[key], StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(key => $"{key}: expected {expected[key]}, actual {actual[key]}")
            .ToArray();
        Assert.True(missing.Length == 0 && added.Length == 0 && changed.Length == 0,
            $"{label} in Vintage Story {GameVersion.ShortGameVersion} differs from the {expectedGameVersion} manifest. Missing: [{string.Join("; ", missing)}]. Added: [{string.Join("; ", added)}]. Changed: [{string.Join("; ", changed)}].");
    }

    private static InvalidOperationException RuntimeApiMismatch(string detail) =>
        new($"Unsupported Vintage Story entity registry shape: {detail}.");

    private void EnsureSpecialTaskRegistrationsLoaded()
    {
        string[] owners = ["Vintagestory.GameContent.EntityEidolon", "Vintagestory.GameContent.EntityFish"];
        Type[] types = owners.Select(owner => AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(owner, throwOnError: false))
                .FirstOrDefault(candidate => candidate is not null)
                ?? throw RuntimeApiMismatch($"AI task registration owner '{owner}' is unavailable"))
            .ToArray();
        Server.RunOnGameThread(() =>
        {
            foreach (Type type in types) RuntimeHelpers.RunClassConstructor(type.TypeHandle);
        });
    }
}
