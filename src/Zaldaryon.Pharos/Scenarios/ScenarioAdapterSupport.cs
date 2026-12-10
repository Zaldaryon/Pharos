using System.Collections.Concurrent;
using System.Reflection;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Scenarios;

/// <summary>
/// What the NUnit, MSTest and TUnit adapters share. Each hands a scenario to
/// <see cref="ScenarioEngine.ExecuteAsync"/>, which builds a fresh instance of the test class for
/// every attempt: the instance the framework builds itself never runs the scenario.
/// </summary>
internal static class ScenarioAdapterSupport
{
    private static readonly ConcurrentDictionary<(Type Class, string Framework), string?> s_conflicts = new();

    /// <summary>
    /// Why <paramref name="testClass"/> cannot run as a Pharos scenario under
    /// <paramref name="framework"/>, or null when it can: a method of the class, or of a base class,
    /// carries one of the framework's hooks (<paramref name="hookAttributes"/>, full type names) on
    /// an instance method, or a property has one of <paramref name="injectedPropertyTypes"/>. Those
    /// run on, or are given to, the framework's own instance, never the one the scenario runs on,
    /// so the scenario would silently miss them. A static hook is fine: what it sets is shared.
    /// </summary>
    public static string? Conflict(Type testClass, string framework, IReadOnlyCollection<string> hookAttributes, IReadOnlyCollection<string> injectedPropertyTypes)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        return s_conflicts.GetOrAdd((testClass, framework), key =>
        {
            const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (Type? type = key.Class; type != null && type != typeof(object); type = type.BaseType)
            {
                foreach (MethodInfo method in type.GetMethods(Instance))
                {
                    if (method.GetCustomAttributesData().FirstOrDefault(a => hookAttributes.Contains(a.AttributeType.FullName)) is { } hook)
                    {
                        return $"{type.FullName}.{method.Name} has [{ShortName(hook.AttributeType)}], which {framework} runs on its own instance of the class, " +
                            "not on the one the Pharos scenario runs on. Move that code into an override of InitializeAsync or DisposeAsync, " +
                            "or into the test body.";
                    }
                }

                foreach (PropertyInfo property in type.GetProperties(Instance))
                {
                    if (injectedPropertyTypes.Contains(property.PropertyType.FullName))
                    {
                        return $"{type.FullName}.{property.Name} is a {property.PropertyType.Name} that {framework} sets on its own instance of the class, " +
                            "not on the one the Pharos scenario runs on. Remove the property: Pharos writes the scenario's output to the test result.";
                    }
                }
            }

            return null;
        });
    }

    /// <summary>
    /// The failure message an adapter reports: the exception's own message, and its type when that
    /// tells more than the message does.
    /// </summary>
    public static string FailureMessage(Exception exception) =>
        exception is ScenarioFailedException or ScenarioTimeoutException or InvalidOperationException
            ? exception.Message
            : $"{exception.GetType().FullName}: {exception.Message}";

    private static string ShortName(Type attribute) =>
        attribute.Name.EndsWith("Attribute", StringComparison.Ordinal) ? attribute.Name[..^"Attribute".Length] : attribute.Name;
}
