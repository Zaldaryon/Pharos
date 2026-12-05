using System.Reflection;
using Zaldaryon.Pharos.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// The members of the game's own classes, found by name: Pharos does not build against the
/// essentials and survival mods. A member the game renamed is reported by name.
/// </summary>
internal static class GameMembers
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    /// <summary>Finds a required field on a known game type.</summary>
    public static FieldInfo RequireField(Type targetType, string name)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        FieldInfo[] fields = targetType.GetFields(Flags).Where(field => field.Name == name).ToArray();
        if (fields.Length > 1) throw Ambiguous(targetType, name, fields);
        return fields.Length == 1 ? fields[0] : throw GameContractException.Missing(targetType, name);
    }

    /// <summary>Reads a property or a field by name.</summary>
    public static object? Get<TTarget>(TTarget target, string name)
    {
        ArgumentNullException.ThrowIfNull(target);
        Type type = target.GetType();
        PropertyInfo[] properties = Properties(type, name);
        if (properties.Length > 1) throw Ambiguous(type, name, properties);
        if (properties is [PropertyInfo property]) return property.GetValue(target);

        FieldInfo[] fields = Fields(type, name);
        if (fields.Length > 1) throw Ambiguous(type, name, fields);
        if (fields is [FieldInfo field]) return field.GetValue(target);
        throw GameContractException.Missing(type, name);
    }

    /// <summary>Reads a property or a field by name, or null when the member is not there.</summary>
    public static object? TryGet<TTarget>(TTarget target, string name)
    {
        ArgumentNullException.ThrowIfNull(target);
        Type type = target.GetType();
        PropertyInfo[] properties = Properties(type, name);
        if (properties.Length > 1) throw Ambiguous(type, name, properties);
        if (properties is [PropertyInfo property]) return property.GetValue(target);

        FieldInfo[] fields = Fields(type, name);
        if (fields.Length > 1) throw Ambiguous(type, name, fields);
        if (fields is [FieldInfo field]) return field.GetValue(target);
        return null;
    }

    /// <summary>Writes a property or a field by name.</summary>
    public static void Set<TTarget>(TTarget target, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(target);
        Type type = target.GetType();
        PropertyInfo[] properties = Properties(type, name).Where(property => property.CanWrite).ToArray();
        if (properties.Length > 1) throw Ambiguous(type, name, properties);
        if (properties is [PropertyInfo property])
        {
            property.SetValue(target, value);
            return;
        }

        FieldInfo[] fields = Fields(type, name);
        if (fields.Length > 1) throw Ambiguous(type, name, fields);
        if (fields is [FieldInfo field])
        {
            field.SetValue(target, value);
            return;
        }
        throw GameContractException.Missing(type, name);
    }

    /// <summary>Calls a method by name.</summary>
    public static object? Call<TTarget>(TTarget target, string name, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(target);
        Type type = target.GetType();
        ArgumentNullException.ThrowIfNull(args);
        MethodInfo[] candidates = type.GetMethods(Flags)
            .Where(method => method.Name == name && IsApplicable(method, args))
            .ToArray();
        MethodInfo method = SelectBest(type, name, candidates, args);
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private static MethodInfo SelectBest(Type targetType, string name, MethodInfo[] candidates, object?[] args)
    {
        if (candidates.Length == 0) throw GameContractException.Missing(targetType, name);
        if (candidates.Length == 1) return candidates[0];

        int highestScore = candidates.Max(candidate => ExactArgumentCount(candidate, args));
        MethodInfo[] best = candidates.Where(candidate => ExactArgumentCount(candidate, args) == highestScore).ToArray();
        if (best.Length == 1) return best[0];

        MethodInfo[] mostSpecific = best.Where(candidate => best.All(other => candidate == other || IsMoreSpecific(candidate, other, args))).ToArray();
        if (mostSpecific.Length == 1) return mostSpecific[0];

        string[] signatures = best.Select(Signature).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        throw GameContractException.Ambiguous(targetType, name, signatures);
    }

    private static bool IsApplicable(MethodInfo method, object?[] args)
    {
        ParameterInfo[] parameters = method.GetParameters();
        if (parameters.Length != args.Length) return false;

        for (int index = 0; index < parameters.Length; index++)
        {
            ParameterInfo parameter = parameters[index];
            Type parameterType = ParameterValueType(parameter);
            object? argument = args[index];
            if (argument == null)
            {
                if (parameter.IsOut) continue;
                if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) == null) return false;
            }
            else if (!parameterType.IsInstanceOfType(argument))
            {
                return false;
            }
        }

        return true;
    }

    private static int ExactArgumentCount(MethodInfo method, object?[] args)
    {
        ParameterInfo[] parameters = method.GetParameters();
        int exact = 0;
        for (int index = 0; index < parameters.Length; index++)
        {
            if (args[index] != null && ParameterValueType(parameters[index]) == args[index]!.GetType()) exact++;
        }
        return exact;
    }

    private static bool IsMoreSpecific(MethodInfo candidate, MethodInfo other, object?[] args)
    {
        ParameterInfo[] candidateParameters = candidate.GetParameters();
        ParameterInfo[] otherParameters = other.GetParameters();
        bool strictlyMoreSpecific = false;

        for (int index = 0; index < candidateParameters.Length; index++)
        {
            Type candidateType = ParameterValueType(candidateParameters[index]);
            Type otherType = ParameterValueType(otherParameters[index]);
            if (candidateType == otherType) continue;
            if (otherType.IsAssignableFrom(candidateType))
            {
                strictlyMoreSpecific = true;
                continue;
            }
            if (candidateType.IsAssignableFrom(otherType)) return false;

            // Two unrelated reference types can both accept null, but neither is more specific.
            if (args[index] == null) return false;
            if (!candidateType.IsInstanceOfType(args[index]) || otherType.IsInstanceOfType(args[index])) return false;
            strictlyMoreSpecific = true;
        }

        return strictlyMoreSpecific;
    }

    private static Type ParameterValueType(ParameterInfo parameter) => parameter.ParameterType.IsByRef
        ? parameter.ParameterType.GetElementType()!
        : parameter.ParameterType;

    private static string Signature(MethodInfo method) =>
        $"{method.ReturnType.FullName ?? method.ReturnType.Name} {method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.FullName ?? parameter.ParameterType.Name))})";

    private static PropertyInfo[] Properties(Type type, string name) => type.GetProperties(Flags)
        .Where(property => property.Name == name && property.GetIndexParameters().Length == 0)
        .ToArray();

    private static FieldInfo[] Fields(Type type, string name) => type.GetFields(Flags)
        .Where(field => field.Name == name)
        .ToArray();

    private static GameContractException Ambiguous(Type type, string name, IEnumerable<MemberInfo> members) =>
        GameContractException.Ambiguous(type, name, members.Select(Signature).Order(StringComparer.Ordinal).ToArray());

    private static string Signature(MemberInfo member) => member switch
    {
        FieldInfo field => $"{field.FieldType.FullName ?? field.FieldType.Name} {field.Name}",
        PropertyInfo property => $"{property.PropertyType.FullName ?? property.PropertyType.Name} {property.Name}",
        MethodInfo method => Signature(method),
        _ => member.ToString() ?? member.Name,
    };

    /// <summary>
    /// The behavior of an entity whose type, or one of the types it derives from, has the given
    /// name. The game's own behaviors live in its mods, so they are found by name.
    /// </summary>
    public static object? FindBehavior(Entity entity, string typeName)
    {
        foreach (EntityBehavior behavior in entity.SidedProperties.Behaviors)
        {
            if (behavior == null) continue;
            for (Type? type = behavior.GetType(); type != null; type = type.BaseType)
            {
                if (type.Name == typeName) return behavior;
            }
        }

        return null;
    }

    /// <summary>The block entity at a position whose type has the given name, or null when there is none.</summary>
    public static object? FindBlockEntity(IBlockAccessor blockAccessor, BlockPos pos, string typeName)
    {
        BlockEntity? blockEntity = blockAccessor.GetBlockEntity(pos);
        if (blockEntity == null) return null;
        if (blockEntity.GetType().Name == typeName) return blockEntity;

        return null;
    }

}
