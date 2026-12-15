using System.Collections;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Server;

/// <summary>One loaded clutter or bookshelf variant and the attributes needed to place it.</summary>
/// <param name="BlockCode">The block code that owns the variant.</param>
/// <param name="Type">The shape or shelf type.</param>
/// <param name="Variant">The bookshelf variant group, when the block has one.</param>
/// <param name="Material">The material for a material-shaped bookshelf.</param>
/// <param name="Type2">The second shape on a double-sided clutter bookshelf.</param>
/// <param name="LoreCode">The lore category for a lore bookshelf.</param>
public sealed record ClutterType(
    string BlockCode,
    string Type,
    string? Variant = null,
    string? Material = null,
    string? Type2 = null,
    string? LoreCode = null)
{
    /// <summary>A stable descriptive code for this loaded variant.</summary>
    public string Code => string.Join("/", new[] { BlockCode, Variant, Type, Type2, Material }.Where(part => !string.IsNullOrWhiteSpace(part)));
}

/// <summary>A clutter variant placed inside a bounded test plot.</summary>
/// <param name="Type">The loaded variant that was placed.</param>
/// <param name="Position">Its world position.</param>
public sealed record ClutterPlacement(ClutterType Type, BlockPos Position);

/// <summary>Lists and places loaded clutter and bookshelf variants.</summary>
public sealed class ClutterDriver
{
    private readonly EmbeddedServerHost _host;

    internal ClutterDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>All loaded block clutter, clutter-bookshelf and bookshelf variants.</summary>
    public IReadOnlyList<ClutterType> Types => _host.RunOnGameThread(() =>
        (IReadOnlyList<ClutterType>)ReadTypes(_host.Api.World.Blocks).OrderBy(type => type.Code, StringComparer.Ordinal).ToArray());

    /// <summary>
    /// Places every loaded variant in a test plot, setting the shape and material attributes the
    /// game's placement behavior normally copies into each block entity. The plot is restored when
    /// it is disposed.
    /// </summary>
    /// <param name="region">A dedicated bounded plot large enough for all loaded variants.</param>
    /// <returns>The variant and world position for each placement.</returns>
    /// <exception cref="ArgumentException">The plot belongs to a different server.</exception>
    /// <exception cref="InvalidOperationException">The plot has insufficient cells for every loaded variant.</exception>
    [TimeDomain(TimeDomain.None)]
    public IReadOnlyList<ClutterPlacement> PlaceAll(TestPlot region)
    {
        ArgumentNullException.ThrowIfNull(region);
        if (!ReferenceEquals(region.Host, _host)) throw new ArgumentException("The plot must belong to this embedded server.", nameof(region));

        ClutterType[] types = Types.ToArray();
        return region.PlaceVariants(types);
    }

    private static IEnumerable<ClutterType> ReadTypes(IEnumerable<Block> blocks)
    {
        foreach (Block block in blocks)
        {
            if (IsSurvivalType(block, "BlockClutterBookshelf"))
            {
                foreach (ClutterType type in BookshelfClutterTypes(block)) yield return type;
                continue;
            }

            if (IsSurvivalType(block, "BlockClutter"))
            {
                if (GameMembers.Get(block, "AllTypes") is IEnumerable props)
                {
                    foreach (object? prop in props)
                    {
                        if (prop is null) continue;
                        string? typeCode = GameMembers.Get(prop, "Code") as string;
                        if (typeCode is not null) yield return new ClutterType(block.Code.ToString(), typeCode);
                    }
                }
                continue;
            }

            if (IsSurvivalType(block, "BlockBookshelf"))
            {
                foreach (ClutterType type in StandardBookshelfTypes(block)) yield return type;
            }
        }
    }

    private static IEnumerable<ClutterType> BookshelfClutterTypes(Block block)
    {
        bool hasLore = IsSurvivalType(block, "BlockClutterBookshelfWithLore");
        string? loreCode = hasLore ? "jonas" : null;
        if (GameMembers.RequireField(SurvivalType("BlockClutterBookshelf"), "variantGroupsByCode").GetValue(block) is not IEnumerable groups) yield break;
        FieldInfo doubleSidedField = GameMembers.RequireField(SurvivalType("BookShelfVariantGroup"), "DoubleSided");
        FieldInfo typesByCodeField = GameMembers.RequireField(SurvivalType("BookShelfVariantGroup"), "typesByCode");

        foreach (object? groupPair in groups)
        {
            if (groupPair is null) continue;
            string? variant = GameMembers.Get(groupPair, "Key") as string;
            object? group = GameMembers.Get(groupPair, "Value");
            if (variant is null || group is null || typesByCodeField.GetValue(group) is not IEnumerable typePairs) continue;

            string[] codes = typePairs.Cast<object>()
                .Select(pair => GameMembers.Get(pair, "Key") as string)
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Select(code => code!)
                .Order(StringComparer.Ordinal)
                .ToArray();
            if ((bool)(doubleSidedField.GetValue(group) ?? false))
            {
                foreach (string first in codes)
                foreach (string second in codes)
                    yield return new ClutterType(block.Code.ToString(), first, variant, Type2: second, LoreCode: loreCode);
            }
            else
            {
                foreach (string code in codes)
                    yield return new ClutterType(block.Code.ToString(), code, variant, LoreCode: loreCode);
            }
        }
    }

    private static IEnumerable<ClutterType> StandardBookshelfTypes(Block block)
    {
        if (GameMembers.RequireField(SurvivalType("BlockBookshelf"), "UsableSlots").GetValue(block) is not IEnumerable usableSlots
            || GameMembers.RequireField(SurvivalType("BlockShapeMaterialFromAttributes"), "types").GetValue(block) is not IEnumerable types
            || GameMembers.RequireField(SurvivalType("BlockShapeMaterialFromAttributes"), "materials").GetValue(block) is not IEnumerable materials) yield break;

        HashSet<string> usableTypes = usableSlots.Cast<object>()
            .Select(pair => GameMembers.Get(pair, "Key") as string)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code!)
            .ToHashSet(StringComparer.Ordinal);
        string[] materialCodes = materials.Cast<object>().OfType<string>().Order(StringComparer.Ordinal).ToArray();
        foreach (string type in types.Cast<object>().OfType<string>().Where(usableTypes.Contains).Order(StringComparer.Ordinal))
        foreach (string material in materialCodes)
            yield return new ClutterType(block.Code.ToString(), type, Material: material);
    }

    private static bool IsSurvivalType(object instance, string name)
    {
        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName == $"Vintagestory.GameContent.{name}" && type.Assembly.GetName().Name == "VSSurvivalMod") return true;
        }

        return false;
    }

    private static Type SurvivalType(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(assembly => assembly.GetName().Name == "VSSurvivalMod")?
        .GetType($"Vintagestory.GameContent.{name}", throwOnError: false)
        ?? throw new InvalidOperationException($"The Survival mod type '{name}' is not loaded.");
}
