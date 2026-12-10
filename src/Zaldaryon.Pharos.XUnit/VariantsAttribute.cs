using System.Reflection;
using Xunit.Sdk;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Variants;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Runs a scenario theory once per feature variant, optionally repeated and interleaved, on a
/// shared pooled host with rollback between rows.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class VariantsAttribute : DataAttribute, IVariantAttribute
{
    /// <summary>Creates one row for each inline variant name.</summary>
    public VariantsAttribute(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        InlineNames = Array.AsReadOnly((string[])names.Clone());
    }

    /// <summary>Creates rows from a <see cref="VariantSet"/> type.</summary>
    public VariantsAttribute(Type variantSetType)
    {
        VariantSetType = variantSetType ?? throw new ArgumentNullException(nameof(variantSetType));
        InlineNames = [];
    }

    /// <inheritdoc />
    public Type? VariantSetType { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> InlineNames { get; }

    /// <summary>How many times each variant runs; at least 1.</summary>
    public int Repeat { get; set; } = 1;

    /// <summary>Whether repeated rows interleave variants in balanced pairs (default: true).</summary>
    public bool Interleave { get; set; } = true;

    /// <inheritdoc />
    public override IEnumerable<object[]> GetData(MethodInfo testMethod) =>
        ScenarioMatrixRows.Variants(testMethod, this).Select(row => new object[] { row.Arguments[0]! });
}
