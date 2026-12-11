using System.Reflection;

namespace Zaldaryon.Pharos.Performance;

/// <summary>
/// Declares a frame performance budget series for a scenario class or test method.
/// Bump <see cref="Version"/> when the scene or workload changes so history-backed budgets
/// start a new series instead of comparing against older runs.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class FrameBudgetAttribute : Attribute
{
    private int _version = 1;

    /// <summary>
    /// Series version (default <c>1</c>). Increment when the measured scene changes.
    /// </summary>
    public int Version
    {
        get => _version;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _version = value;
        }
    }

    /// <summary>
    /// Resolves the frame budget series version for <paramref name="testClass"/> and optional
    /// <paramref name="method"/>. Precedence is method, then class, defaulting to <c>1</c>.
    /// </summary>
    public static int ResolveVersion(Type testClass, MethodInfo? method)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        if (method?.GetCustomAttribute<FrameBudgetAttribute>(inherit: true) is { } methodAttr)
        {
            return methodAttr.Version;
        }

        if (testClass.GetCustomAttribute<FrameBudgetAttribute>(inherit: true) is { } classAttr)
        {
            return classAttr.Version;
        }

        return 1;
    }
}
